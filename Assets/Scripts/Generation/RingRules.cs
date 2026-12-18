using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RING RULES (2026-12-17) — who gets a ring, how big, and how much room it may take
//
// Decisions (docs/sphere-surface-questions.md, docs/rings-and-scale.md):
//   * gas giants ~70%, ice giants (the blue Methane / Cobalt giants) ~35%, rocky planets ~5%; moons and
//     belt rocks never;
//   * most rings are thin or faint, some are big and Saturn-like, a few are very wide and dense;
//   * DETERMINISTIC from the body (id + generated terrain seed) through DebrisHash — the shared
//     UnityEngine.Random stream is never touched, so every other roll in a system is unchanged;
//   * ORBITS DO NOT MOVE. A ring is not part of OrbitSafety's band (SystemReach): instead it is FITTED
//     into the radial room the existing layout already leaves between this planet's band and its
//     neighbours' (Fit). So rolling rings can never push a planet, change a travel time or move a world
//     out of its habitable zone. A ring that does not fit is trimmed, and dropped if nothing is left;
//   * moons: a ring is free to extend past moon orbits, but every moon clears a GAP in it (MoonClear),
//     the width of its whole radial excursion (eccentricity included) plus its disc and a pad — the
//     Encke-gap picture. Nothing is ever placed on a moon's path.
//
// World-unit numbers and why they are what they are: docs/rings-and-scale.md.
// ============================================================================================
public static class RingRules
{
    // ---- Incidence ----
    public const float GiantChance = 0.60f;   // Jacob 12-17: ~60%; size still varies per planet (Faint / Saturn / Wide)
    public const float IceGiantChance = 0.35f;
    public const float RockyChance = 0.05f;

    // ---- Room ----
    /// Share of the free gap to a neighbour a ring may take: half if the neighbour has debris of its own
    /// (a ring or a belt), most of it otherwise. LaneGap is always kept clear on top.
    public const float ShareWithDebris = 0.5f;
    public const float ShareClear = 0.8f;
    /// Narrower than this (planet radii) after fitting, and the ring is dropped: the neighbours left it
    /// no room at all. A ring that was ROLLED thin is never dropped (the narrowest roll is 0.25).
    public const float MinWidthRadii = 0.15f;
    /// Air kept either side of a moon's radial excursion.
    public const float MoonGapPad = 0.35f;
    const float MoonGapSoft = 0.35f;

    // ---- The rock slab ----
    /// Half-thickness of a ring's (or belt's) 3D rock layer: thicker for wider fields, so a wide ring
    /// is a volume ships can fight in rather than a sheet they cross.
    public static float HalfThickness(float widthWorld) => Mathf.Clamp(0.08f * widthWorld, 0.6f, 2.0f);

    /// No rocks this close to a planet's surface: the docking orbits (CombatSpace.RestPos puts docked
    /// hulls 0.8..2.0 off the surface). The texture still covers it; only the 3D rocks keep off.
    public const float DockLaneOuter = 2.3f, DockLaneInner = 1.6f;

    // ============================================================================================
    // ROLL
    // ============================================================================================

    public static bool CanHaveRing(CelestialBody b)
        => b != null && b.parentBody == null && b.type != CelestialBodyType.Moon
           && b.type != CelestialBodyType.Asteroid && b.beltId == 0;

    public static bool IsGiant(CelestialBody b) => b != null && b.mass >= WorldClassifier.GasGiantMassFloor;

    /// A blue giant (GasGiantPalette Methane / Cobalt) — this game's ice giants.
    public static bool IsIceGiant(CelestialBody b)
    {
        if (!IsGiant(b)) return false;
        var v = GasGiantPalette.Of(b);
        return v == GasGiantPalette.Variant.Methane || v == GasGiantPalette.Variant.Cobalt;
    }

    /// The body's own seed for everything ring-related. The natural (generated) terrain seed, so a Dev
    /// terrain reroll does not change the ring.
    public static uint SeedOf(CelestialBody b)
    {
        float ts = b.naturalSeed != 0f ? b.naturalSeed : b.terrainSeed;
        unchecked { return DebrisHash.Mix((uint)(b.id * 2654435761u) ^ (uint)Mathf.RoundToInt(ts * 977f) ^ 0xA5A5F00Du); }
    }

    /// Roll this planet's ring, or null for none. Pure: same body, same answer.
    public static PlanetRing Roll(CelestialBody b)
    {
        if (!CanHaveRing(b)) return null;
        uint s = SeedOf(b);
        bool giant = IsGiant(b), ice = IsIceGiant(b);
        float chance = giant ? (ice ? IceGiantChance : GiantChance) : RockyChance;
        if (DebrisHash.U01(ref s) >= chance) return null;

        // Style. Most rings are thin or faint; the giants are where the big ones live.
        float st = DebrisHash.U01(ref s);
        PlanetRing.Style style;
        if (giant && !ice) style = st < 0.50f ? PlanetRing.Style.Faint : st < 0.82f ? PlanetRing.Style.Saturn : PlanetRing.Style.Wide;
        else if (ice)      style = st < 0.65f ? PlanetRing.Style.Faint : st < 0.90f ? PlanetRing.Style.Saturn : PlanetRing.Style.Wide;
        else               style = st < 0.75f ? PlanetRing.Style.Faint : st < 0.95f ? PlanetRing.Style.Saturn : PlanetRing.Style.Wide;

        var r = new PlanetRing { style = (int)style };
        float a = DebrisHash.U01(ref s), w = DebrisHash.U01(ref s), d = DebrisHash.U01(ref s);
        switch (style)
        {
            case PlanetRing.Style.Faint:
                r.inner = Mathf.Lerp(1.35f, 1.9f, a);
                r.outer = r.inner + Mathf.Lerp(0.25f, 1.1f, w);
                r.density = Mathf.Lerp(0.12f, 0.38f, d);
                break;
            case PlanetRing.Style.Saturn:
                r.inner = Mathf.Lerp(1.2f, 1.45f, a);
                r.outer = Mathf.Lerp(2.6f, 4.4f, w);
                r.density = Mathf.Lerp(0.55f, 0.9f, d);
                break;
            default:
                r.inner = Mathf.Lerp(1.25f, 1.5f, a);
                r.outer = Mathf.Lerp(4.5f, 8f, w);
                r.density = Mathf.Lerp(0.65f, 1f, d);
                break;
        }

        // Tilt: mostly gentle (a ring lies in its planet's equator, and most axes are near upright), a
        // few steep ones for variety. Small tilts also keep the rock slab across the plane fleets fly in.
        float t = DebrisHash.U01(ref s);
        r.tilt = DebrisHash.U01(ref s) < 0.15f ? Mathf.Lerp(14f, 28f, t) : Mathf.Lerp(1.5f, 10f, t * t);
        r.node = DebrisHash.U01(ref s) * 360f;
        r.color = BaseColor(b, ref s);
        r.seed = (int)DebrisHash.Mix(s ^ 0xBEEFu);
        return r;
    }

    static Color BaseColor(CelestialBody b, ref uint s)
    {
        Color c;
        if (IsIceGiant(b)) c = new Color(0.50f, 0.53f, 0.58f);                 // dark, Uranian
        else if (IsGiant(b))
            c = GasGiantPalette.Of(b) == GasGiantPalette.Variant.Ember
                ? new Color(0.84f, 0.66f, 0.50f)                               // rusty
                : new Color(0.88f, 0.82f, 0.70f);                              // icy tan, Saturnian
        else c = new Color(0.58f, 0.53f, 0.48f);                               // dusty rock
        float k = Mathf.Lerp(0.9f, 1.08f, DebrisHash.U01(ref s));
        return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), 1f);
    }

    /// Roll every planet's ring in a system, then fit them into the room the layout leaves. Call after
    /// OrbitSafety.EnforceSystem, once orbits are final.
    public static void RollSystem(List<CelestialBody> bodies, StarData star)
    {
        if (bodies == null) return;
        foreach (var b in bodies) if (b != null) b.ring = Roll(b);
        Fit(bodies, star);
    }

    // ============================================================================================
    // WORLD UNITS
    // ============================================================================================

    public static float PlanetRadius(CelestialBody b) => OrbitSafety.DiscRadius(b);
    public static float InnerWorld(CelestialBody b) => b?.ring == null ? 0f : b.ring.inner * PlanetRadius(b);
    public static float OuterWorld(CelestialBody b) => b?.ring == null ? 0f : b.ring.outer * PlanetRadius(b);

    /// Ring material density at a world-unit distance `r` from the planet's centre: the ring's banding
    /// times its peak density times every moon's gap. 0 outside the ring.
    public static float DensityAt(CelestialBody b, float r)
    {
        var ring = b?.ring;
        if (ring == null) return 0f;
        float rin = InnerWorld(b), rout = OuterWorld(b);
        if (r <= rin || r >= rout) return 0f;
        float v = ring.density * ring.Profile((r - rin) / (rout - rin));
        return v <= 0f ? 0f : v * MoonClear(b, r);
    }

    /// 1 away from every moon's path, falling to 0 across it. A moon's path is its whole radial
    /// excursion (a(1-e) .. a(1+e)) widened by its disc and MoonGapPad.
    public static float MoonClear(CelestialBody b, float r)
    {
        if (b?.moons == null) return 1f;
        float k = 1f;
        for (int i = 0; i < b.moons.Count; i++)
        {
            var m = b.moons[i];
            if (m == null) continue;
            float md = OrbitSafety.DiscRadius(m) + MoonGapPad;
            float e = Mathf.Clamp01(m.eccentricity);
            float lo = m.orbitRadius * (1f - e) - md, hi = m.orbitRadius * (1f + e) + md;
            if (r < lo - MoonGapSoft || r > hi + MoonGapSoft) continue;
            float edge = Mathf.Min(r - (lo - MoonGapSoft), (hi + MoonGapSoft) - r);   // >0 inside
            k *= 1f - Mathf.Clamp01(edge / MoonGapSoft);
            if (k <= 0f) return 0f;
        }
        return k;
    }

    /// Rocks keep out of the docking orbits (see DockLaneOuter). 0 inside, 1 beyond.
    public static float DockClear(float planetRadius, float r)
        => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(planetRadius + DockLaneInner, planetRadius + DockLaneOuter, r));

    // ============================================================================================
    // FIT — trim every ring into the room its neighbours leave, without moving anything
    // ============================================================================================

    /// Trim (or drop) rings that would reach into a neighbour's room. Idempotent; never moves an orbit.
    public static void Fit(List<CelestialBody> bodies, StarData star)
    {
        if (bodies == null) return;
        for (int i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            if (b?.ring == null) continue;
            if (!CanHaveRing(b)) { b.ring = null; continue; }
            float R = Mathf.Max(0.01f, PlanetRadius(b));
            float room = Room(bodies, b, star);
            if (b.ring.outer * R > room) b.ring.outer = room / R;
            if (b.ring.outer - b.ring.inner < MinWidthRadii) b.ring = null;
        }
    }

    /// Fit every system of a loaded galaxy (body sizes can change between versions; the stored ring is
    /// in planet radii, so a bigger world asks for more room).
    public static void FitAll(Galaxy galaxy)
    {
        if (galaxy?.systems == null) return;
        foreach (var sys in galaxy.systems) if (sys != null) Fit(sys.bodies, sys.combinedStar);
    }

    /// How far from `b`'s centre (world units) its ring may reach.
    public static float Room(List<CelestialBody> bodies, CelestialBody b, StarData star)
    {
        float reach = OrbitSafety.SystemReach(b);
        float myIn = b.orbitRadius - reach, myOut = b.orbitRadius + reach;

        // Inward: the nearest band inside ours, or the star.
        float gapIn = myIn - (OrbitSafety.StarRadius(star) + OrbitSafety.StarClearance);
        bool debrisIn = false;
        float gapOut = float.MaxValue;
        bool debrisOut = false;
        foreach (var o in bodies)
        {
            if (o == null || o == b) continue;
            float oReach = OrbitSafety.SystemReach(o);
            if (o.orbitRadius < b.orbitRadius)
            {
                float g = myIn - (o.orbitRadius + oReach);
                if (g < gapIn) { gapIn = g; debrisIn = HasDebris(o); }
            }
            else
            {
                float g = (o.orbitRadius - oReach) - myOut;
                if (g < gapOut) { gapOut = g; debrisOut = HasDebris(o); }
            }
        }
        float roomIn = reach + Mathf.Max(0f, gapIn - OrbitSafety.LaneGap) * (debrisIn ? ShareWithDebris : ShareClear);
        float roomOut = gapOut >= float.MaxValue * 0.5f
            ? float.MaxValue
            : reach + Mathf.Max(0f, gapOut - OrbitSafety.LaneGap) * (debrisOut ? ShareWithDebris : ShareClear);
        return Mathf.Min(roomIn, roomOut);
    }

    static bool HasDebris(CelestialBody o) => o.beltId != 0 || o.ring != null;

    // ============================================================================================
    // STAR BELTS — the same debris treatment for the asteroid lanes around a star
    // ============================================================================================

    /// Half the radial width of a star belt's debris band, world units: the lane's own reach plus a share
    /// of the free room either side, at most 6% of the radius + 1.5 (a belt is a band, not a disc).
    public static float BeltHalfWidth(List<CelestialBody> bodies, int beltId, StarData star)
    {
        if (bodies == null || beltId == 0) return 0f;
        float radius = 0f, reach = 0f;
        foreach (var b in bodies)
            if (b != null && b.beltId == beltId) { radius = b.orbitRadius; reach = Mathf.Max(reach, OrbitSafety.SystemReach(b)); }
        if (radius <= 0f) return 0f;

        float gapIn = (radius - reach) - (OrbitSafety.StarRadius(star) + OrbitSafety.StarClearance);
        float gapOut = float.MaxValue;
        bool dIn = false, dOut = false;
        foreach (var o in bodies)
        {
            if (o == null || o.beltId == beltId) continue;
            float oReach = OrbitSafety.SystemReach(o);
            float oRing = o.ring != null ? OuterWorld(o) : 0f;
            float oEdge = Mathf.Max(oReach, oRing);
            if (o.orbitRadius < radius)
            {
                float g = (radius - reach) - (o.orbitRadius + oEdge);
                if (g < gapIn) { gapIn = g; dIn = HasDebris(o); }
            }
            else
            {
                float g = (o.orbitRadius - oEdge) - (radius + reach);
                if (g < gapOut) { gapOut = g; dOut = HasDebris(o); }
            }
        }
        float hIn = reach + Mathf.Max(0f, gapIn - OrbitSafety.LaneGap) * (dIn ? ShareWithDebris : ShareClear);
        float hOut = gapOut >= float.MaxValue * 0.5f ? float.MaxValue
                   : reach + Mathf.Max(0f, gapOut - OrbitSafety.LaneGap) * (dOut ? ShareWithDebris : ShareClear);
        return Mathf.Clamp(Mathf.Min(hIn, hOut, 0.06f * radius + 1.5f), 0.6f, 12f);
    }

    /// A belt's banding across its width (u = 0..1): a soft bell with clumps. Peak density 0.4..0.8.
    public static float BeltDensity(uint seed, float u)
    {
        if (u <= 0f || u >= 1f) return 0f;
        uint s = seed;
        float peak = Mathf.Lerp(0.4f, 0.8f, DebrisHash.U01(ref s));
        float bell = Mathf.Sin(u * Mathf.PI); bell *= bell;
        float clump = 0.55f + 0.45f * DebrisHash.ValueNoise(u * 9f, seed ^ 0x4004u);
        return peak * bell * clump;
    }

    public static uint BeltSeed(StarSystemData sys, int beltId)
    {
        // FNV-1a over the system's name (string.GetHashCode is not guaranteed stable across runtimes), with
        // the belt id mixed in so two belts in one system differ. Not saved: re-derived the same every run.
        uint h = 2166136261u;
        string n = sys?.name ?? "";
        unchecked
        {
            for (int i = 0; i < n.Length; i++) { h ^= n[i]; h *= 16777619u; }
            return DebrisHash.Mix(h ^ ((uint)beltId * 0x9E3779B1u) ^ 0x0BE17u);
        }
    }
}
