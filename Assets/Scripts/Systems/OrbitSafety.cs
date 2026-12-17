using System.Collections.Generic;
using UnityEngine;

// The single authority on how much room an orbiting body needs, and the guarantee that no two orbits
// in a system ever intersect.
//
// WHY THIS CAN BE GUARANTEED AT ALL
// Two bodies orbiting one centre are each at some distance from it. By the triangle inequality the gap
// between them is at least the difference of those distances — no tilt, phase or eccentricity can beat
// that. So "orbits never collide" reduces to a one-dimensional problem: reserve a non-overlapping BAND
// of radius for each body, and nothing can ever touch. Everything below is bookkeeping on those bands.
//
// A planet's band is not its orbit line. It is its own disc PLUS the entire reach of its moon system,
// because the moons sweep inward and outward as the planet goes round. Two planets whose bands overlap
// will eventually collide even if their orbit radii differ.
//
// The numbers here are the ONLY place body sizes are defined. They used to be copied into
// SystemVisualizer and both generators, so a change in one silently broke spacing in the others.
public static class OrbitSafety
{
    // ---- Visual size ----
    // Now derived from MASS (MassRules.VisualDiameter), not from surfaceSize. surfaceSize is a rounded,
    // clamped integer, and running the render size through it flattened every body under ~mass 2.3 to one
    // identical dot — a 0.1 moon and a 2.0 moon drew the same. See the note in MassRules.
    //
    // These constants are kept only to size a body whose mass is missing (pre-Mass saves, before the
    // backfill runs). Nothing in normal generation reaches them.
    public const float PlanetScalePerSize = 0.08f;
    public const float PlanetScaleMin = 0.6f;
    public const float MoonScalePerSize = 0.05f;
    public const float MoonScaleMin = 0.35f;

    // ---- Clearances ----
    public const float MoonSurfaceGap = 0.9f;   // air between a planet's surface and its innermost moon
    public const float MoonGap = 1.4f;          // air between one moon's disc and the next
    // Tightened from 6 / 8. These are pure padding between reserved bands, and they compound: every lane
    // gap pushes each subsequent planet further out, so an eight-planet system spent 48 units on nothing
    // but air. Enough to keep orbit rings visibly separate, small enough that a whole system fits on
    // screen at once — which is the thing that had stopped being true.
    public const float LaneGap = 3.2f;          // air between one planet's band and the next
    // 4.5 -> 3.5 when stars grew 1.5x (2026-10-09), so a G-type's ring-1 world still fits inside its
    // placement ring instead of being shoved outward toward the habitable zone.
    public const float StarClearance = 3.5f;    // air between the star and the innermost planet's band

    /// Rendered diameter of a body, exactly as SystemVisualizer scales it.
    public static float Scale(CelestialBody b)
    {
        if (b == null) return PlanetScaleMin;
        bool isMoon = b.parentBody != null || b.type == CelestialBodyType.Moon;

        // A pre-Mass save can arrive with mass 0 before the backfill runs. Fall back to the old
        // surfaceSize formula in that case rather than rendering it at the floor.
        if (b.mass <= 0.0001f)
            return isMoon
                ? Mathf.Max(MoonScaleMin, b.surfaceSize * MoonScalePerSize)
                : Mathf.Max(PlanetScaleMin, b.surfaceSize * PlanetScalePerSize);

        float d = MassRules.VisualDiameter(b.mass, isMoon);
        // A moon stays small beside its planet (MassRules.MoonMaxOfHost).
        if (isMoon && b.parentBody != null && b.parentBody != b && b.parentBody.mass > 0.0001f)
            d = Mathf.Min(d, Mathf.Max(0.10f, Scale(b.parentBody) * MassRules.MoonMaxOfHost));
        return d;
    }

    /// Rendered RADIUS of a body (scale is a diameter — forgetting the halving is an easy way to
    /// reserve twice the room you need, or half).
    public static float DiscRadius(CelestialBody b) => Scale(b) * 0.5f;

    /// How far the STAR (or bound star cluster) reaches from the system barycenter — the amount the
    /// innermost planet has to clear. For a single sun it's just its render radius; for a binary/ternary
    /// it's the whole cluster's reach (StarData.clusterRadius, set from the same layout the renderer uses),
    /// so planets can't be placed inside a pair of suns.
    public static float StarRadius(StarData star)
    {
        if (star == null) return 1f;
        return star.clusterRadius > 0.001f ? star.clusterRadius : star.visualScale * 0.5f;
    }

    /// How far a planet's whole system reaches from its orbit line: its own disc, or its outermost
    /// moon's orbit plus that moon's disc — whichever is further.
    public static float SystemReach(CelestialBody b)
    {
        if (b == null) return 0f;
        float reach = DiscRadius(b);
        if (b.moons != null)
            foreach (var m in b.moons)
                if (m != null) reach = Mathf.Max(reach, m.orbitRadius + DiscRadius(m));
        return reach;
    }

    /// The band [inner, outer] of radius a planet's system occupies.
    public static void Band(CelestialBody b, out float inner, out float outer)
    {
        float reach = SystemReach(b);
        inner = b.orbitRadius - reach;
        outer = b.orbitRadius + reach;
    }

    // ---- Moons ----
    /// Re-space a planet's moons so the innermost clears the planet's surface and each clears the one
    /// before it. Idempotent, and safe to call after anything changes a planet's size or moon list.
    public static void SpaceMoons(CelestialBody planet)
    {
        if (planet?.moons == null || planet.moons.Count == 0) return;

        float r = DiscRadius(planet) + MoonSurfaceGap;
        foreach (var m in planet.moons)
        {
            if (m == null) continue;
            float md = DiscRadius(m);
            r += md;                       // this moon's near edge must clear what came before
            if (m.orbitRadius < r) m.orbitRadius = r;
            else r = m.orbitRadius;        // already further out: keep the generator's spacing
            r += md + MoonGap;             // reserve its far edge plus air for the next
            m.orbitSpeed = OrbitalMechanics.MoonAngularSpeed(planet, m.orbitRadius);
        }
    }

    // ---- Systems ----
    /// THE GUARANTEE. Walks a system outward and pushes any planet whose band overlaps its inner
    /// neighbour (or the star) far enough out to clear it. Also re-spaces every moon system first, so a
    /// planet's band is correct before it's used.
    ///
    /// Idempotent: running it on an already-safe system changes nothing. Call it after generation and
    /// after ANYTHING moves or resizes a body.
    ///
    /// `moved`, if given, collects every body whose distance from the star this changed. A world's climate
    /// is derived from its orbit, so a world pushed outward here is still carrying the heat of the radius
    /// it was rolled at — the generators re-derive each one (SolarSystemGenerator.RederiveMoved). Without
    /// that, a planet rolled at 0.93x the Earth-warmth distance and pushed to 1.26x kept the warmth of
    /// 0.93x, and WorldConsistency caught it after the fact ("starlight heat 1.07 is outside what its
    /// orbit gives").
    public static void EnforceSystem(List<CelestialBody> bodies, StarData star, List<CelestialBody> moved = null)
    {
        if (bodies == null || bodies.Count == 0) return;

        foreach (var b in bodies) SpaceMoons(b);

        // Work outward. Sorting a copy means the caller's list order (which save/load and the UI rely
        // on) is left alone.
        var sorted = new List<CelestialBody>(bodies);
        sorted.Sort((x, y) => x.orbitRadius.CompareTo(y.orbitRadius));

        float starRadius = StarRadius(star);
        float prevOuter = starRadius + StarClearance;

        // ---- BELTS SHARE A LANE, AND THAT IS THE ONE CASE SHARING IS SAFE ----
        //
        // The guarantee this whole file provides is built on giving every body a band of radius nobody
        // else occupies. An asteroid belt breaks that rule on purpose: its rocks sit at the SAME radius
        // and — crucially — turn at the SAME angular speed, so they hold their formation exactly and can
        // never converge however long the game runs. Pushing them apart would not make them safer, it
        // would spread one belt across five lanes and eat the rest of the system.
        //
        // So a belt is walked as ONE lane: the first member decides where the lane sits, every other
        // member is snapped to that same radius and speed, and the lane reserves the widest reach any of
        // them needs. `beltRadius` is what carries that decision from the first member to the rest.
        int currentBelt = 0;
        float beltRadius = 0f, beltSpeed = 0f;

        foreach (var b in sorted)
        {
            if (b == null) continue;
            float reach = SystemReach(b);

            // A later member of a belt already placed: copy, do not re-place.
            if (b.beltId != 0 && b.beltId == currentBelt)
            {
                if (moved != null && Mathf.Abs(b.distanceFromStar - beltRadius) > 0.0001f && !moved.Contains(b)) moved.Add(b);
                b.orbitRadius = beltRadius;
                b.distanceFromStar = beltRadius;
                b.orbitSpeed = beltSpeed;
                prevOuter = Mathf.Max(prevOuter, beltRadius + reach + LaneGap);
                continue;
            }

            float minRadius = prevOuter + reach;

            if (b.orbitRadius < minRadius)
            {
                if (moved != null && Mathf.Abs(b.distanceFromStar - minRadius) > 0.0001f && !moved.Contains(b)) moved.Add(b);
                b.orbitRadius = minRadius;
                b.distanceFromStar = minRadius;
                if (star != null) b.orbitSpeed = OrbitalMechanics.PlanetAngularSpeed(star, minRadius);
                // Moons share their planet's solar distance, and their climate is derived from it.
                if (b.moons != null)
                    foreach (var m in b.moons) if (m != null) m.distanceFromStar = minRadius;
            }

            if (b.beltId != 0)
            {
                currentBelt = b.beltId;
                beltRadius = b.orbitRadius;
                beltSpeed = b.orbitSpeed;
            }

            prevOuter = b.orbitRadius + reach + LaneGap;
        }
    }

    /// The radius range a body may occupy without touching its neighbours in this system.
    /// Returns false when there's no legal room at all (so: don't move it).
    public static bool AllowedRange(List<CelestialBody> system, CelestialBody body, StarData star,
                                    out float lo, out float hi)
    {
        lo = 0f; hi = 0f;
        if (system == null || body == null) return false;

        float reach = SystemReach(body);
        float starRadius = StarRadius(star);
        lo = starRadius + StarClearance + reach;
        hi = float.MaxValue;

        foreach (var other in system)
        {
            if (other == null || other == body) continue;
            float otherReach = SystemReach(other);
            float need = reach + otherReach + LaneGap;

            if (other.orbitRadius < body.orbitRadius) lo = Mathf.Max(lo, other.orbitRadius + need);
            else hi = Mathf.Min(hi, other.orbitRadius - need);
        }
        return hi > lo;
    }

    /// Clamp a desired radius into the room the neighbours leave. Returns false if there's no room,
    /// in which case the body must not move at all.
    public static bool ClampRadius(List<CelestialBody> system, CelestialBody body, StarData star,
                                   float desired, out float safe)
    {
        safe = body != null ? body.orbitRadius : 0f;
        if (!AllowedRange(system, body, star, out float lo, out float hi)) return false;
        safe = Mathf.Clamp(desired, lo, hi);
        return true;
    }

    /// The min and max orbit RADIUS a planet may sensibly occupy around its star, derived from the star's
    /// SIZE and how far its light and gravity reach (its luminosity — the same distance scale the habitable
    /// zone uses). The Dev-Mode orbit editor uses this as the radius slider's range, so you can fly a planet
    /// from just clear of the star's surface out toward the edge of the system and back. The minimum keeps a
    /// planet from clipping into the star (star radius + the same StarClearance generation reserves); the
    /// maximum keeps it within the star's reach — a big, bright sun holds planets far further out than a dim
    /// red dwarf. Callers should still widen `max` to at least the body's current radius so an already-outer
    /// world isn't clamped inward.
    public static void OrbitLimits(StarData star, out float min, out float max)
    {
        float starRadius = StarRadius(star);
        min = starRadius + StarClearance;
        // Through the shared compressed distance law, like everything else that measures a star's reach.
        // Raw sqrt(luminosity) here gave an O-type a limit near 37,000 units, which is meaningless next
        // to a system whose outermost world sits around 150.
        //
        // Worth knowing: `max` currently has NO consumer — OrbitControlPanel takes `min` and derives its
        // own upper bound from the outermost planet. This is changed for consistency, so the next caller
        // to want it gets a number on the same scale as everything else, not because a slider was broken.
        max = min + StarDatabase.ReferenceDistance(star) * 12f;
    }

    // ---- Diagnostics ----
    /// Any overlapping bands in this system? Used by the generators to assert their own output.
    public static bool Validate(List<CelestialBody> bodies, out string problem)
    {
        problem = null;
        if (bodies == null) return true;

        var sorted = new List<CelestialBody>(bodies);
        sorted.Sort((x, y) => x.orbitRadius.CompareTo(y.orbitRadius));

        for (int i = 1; i < sorted.Count; i++)
        {
            // Two rocks of the same belt are SUPPOSED to overlap in radius — they share the lane and the
            // speed, so they hold their formation and never meet. Flagging that as a fault would make
            // this warn on every system with a belt in it, which is how a diagnostic stops being read.
            if (sorted[i].beltId != 0 && sorted[i].beltId == sorted[i - 1].beltId) continue;

            Band(sorted[i - 1], out _, out float prevOuter);
            Band(sorted[i], out float inner, out _);
            if (inner < prevOuter)
            {
                problem = $"{sorted[i].name} (band from {inner:F1}) overlaps {sorted[i - 1].name} " +
                          $"(band to {prevOuter:F1})";
                return false;
            }
        }

        // Moons inside their own planet, or through each other.
        foreach (var b in sorted)
        {
            if (b?.moons == null) continue;
            float planetEdge = DiscRadius(b);
            float prevEdge = planetEdge;
            var ms = new List<CelestialBody>(b.moons);
            ms.Sort((x, y) => x.orbitRadius.CompareTo(y.orbitRadius));
            foreach (var m in ms)
            {
                if (m == null) continue;
                float md = DiscRadius(m);
                if (m.orbitRadius - md < prevEdge)
                {
                    problem = $"moon {m.name} (inner edge {m.orbitRadius - md:F2}) intersects " +
                              $"{(prevEdge == planetEdge ? b.name + "'s surface" : "the moon inside it")} " +
                              $"(edge {prevEdge:F2})";
                    return false;
                }
                prevEdge = m.orbitRadius + md;
            }
        }
        return true;
    }
}
