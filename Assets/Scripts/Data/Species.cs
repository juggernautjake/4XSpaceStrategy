using System;
using System.Collections.Generic;
using UnityEngine;

// A playable species. Each has signature attributes and, crucially, its own environmental
// preferences — so the "habitable zone" and per-world habitability scores differ by whose eyes you
// look through. A blistering volcanic world that is lethal to Terrans is home to the Pyrothians.
public class Species
{
    public string name;
    public string signature;      // the attribute they are famous for
    public string description;
    public string biology;        // biological make-up
    public string habitat;        // the kinds of worlds they inhabit naturally
    public string strengths;      // propensities
    public string weaknesses;     // vulnerabilities
    public Color color;

    // Attributes, 1..10.
    public int iq, longevity, fertility, durability, adaptability;

    // Environmental preference.
    // idealTemp is a point on ClimateScale (2026-12-15), the one 0..1 -> °C curve every system reads:
    // 0.16 = -160 °C, 0.5 = 22 °C, 0.85 = 450 °C. tolerance widens the comfortable band around it, as a
    // fraction of absolute temperature (ClimateScale.HalfWidthC) — and so the species' zone around a star.
    public float idealTemp;       // 0 = frigid, 0.5 = temperate, 1 = scorching
    public float tolerance;       // habitable-zone width multiplier (durable/adaptable = wider)

    /// The kinds of sun this species' home system may form around (2026-12-15) — GalaxyGenerator
    /// .RollHomeCluster draws each home sun from it (a solHomeStar species' PRIMARY is still a G). Every
    /// class here has a habitable zone, and the species' own band is the same multiple of the star's
    /// Earth-warmth distance around any of them, so this is flavour, never a constraint on the cradle.
    public StarType[] homeStarTypes = { StarType.G, StarType.K };

    // The band of atmospheric pressure this species can live in unaided, in ATMOSPHERES (1 = Earth).
    // Terrans want 1..4; the silicate Pyrothians want the crushing 5..9 that would kill a Terran.
    //
    // Deliberately OVERLAPPING between species: a 3-atmosphere world is comfortable for Terrans and
    // Aquarii both, so worlds are contested rather than neatly partitioned. Outside the band a world is
    // not off-limits, just uninhabitable without technology — domes, pressure suits, sealed cities.
    public float minAtmospheres = 1f, maxAtmospheres = 4f;

    // ============================================================================================
    // THE CRADLE'S MASS — stated per species rather than solved for
    //
    // A homeworld's mass used to be back-derived from the species' breathing range, because atmosphere
    // was one atmosphere per unit of mass and that was the only way to guarantee a Pyrothian cradle held
    // Pyrothian air. It cannot be any more: terrestrial worlds run 0.6 to 4 Earths now, and the
    // Pyrothians want five to nine atmospheres, so no legal terrestrial mass produces their pressure.
    //
    // The two are DECOUPLED instead, and that is more honest than the derivation was. A cradle's
    // atmosphere is granted outright — it is the one world in the galaxy that is exactly what its
    // inhabitants need — and its MASS is a separate fact about the species' origin, stated here.
    // Pyrothians come from a heavy world and Cryithn from a light one because that is who they are, and
    // you can read it off the Overview.
    //
    // THE TERRAN CRADLE IS EXACTLY ONE. "1 Mass would be 1 Earth", and the Terran homeworld is Earth —
    // which is the anchor the entire mass scale is calibrated against, so it is the one value here that
    // is a definition rather than a choice.
    public float cradleMass = 1f;

    /// This species' home star is pinned to a G-type — a Sol.
    ///
    /// True only for the Terrans, and for the same reason their cradle is exactly one Earth: their start
    /// is the game's reference point, the thing every other world and star is implicitly compared
    /// against, and a reference point that came out an orange dwarf half the time is not one. A flag on
    /// the species rather than a name comparison in the galaxy generator, so the rule lives with the
    /// thing it is a fact about and a sixth species can opt in without editing generation code.
    public bool solHomeStar = false;

    /// This species lives IN the water, not beside it, and builds there.
    ///
    /// True only for the Aquarii. It is what lets them put their capitol, their housing and most civil
    /// and industrial structures on shallow or open-ocean tiles (SurfaceBuildingInfo.aquaticWater), farm
    /// the sea as kelp beds (SurfaceIndex's Fertile Index reads water for them), and found on a true ocean
    /// world — their cradle is one (GalaxyGenerator.ForceHomeWorld). Every other species still needs dry
    /// ground. A flag on the species rather than a name comparison, for the same reason as solHomeStar.
    public bool aquatic = false;

    /// How much drinking water this species needs, as a multiple of DesignBalance.waterPerPop per
    /// population unit per day. 0 = it does not drink from the empire's stockpile at all (2026-12-09).
    ///
    /// Terrans only, for now (1): their colonies draw water as UPKEEP, run dry without it, and must found
    /// their cities near a lake or coast (WaterSupply). A field rather than a name check so another species
    /// opts in by setting a number — the Sylvans or Aquarii could drink at 0.5 or 1.5 later.
    public float waterNeed = 0f;

    /// How well this world's air suits this species: 1 inside the band, falling off outside it.
    ///
    /// The falloff is scaled by `tolerance`, so the adaptable Sylvans and the armoured Pyrothians are
    /// punished far less by being off-band than a Terran is — the same number that already widens their
    /// temperature range widens this one, rather than inventing a second adaptability stat.
    public float AtmosphereSuitability(float atmospheres)
    {
        if (atmospheres >= minAtmospheres && atmospheres <= maxAtmospheres) return 1f;

        float slack = Mathf.Max(0.35f, tolerance) * 1.5f;
        float distance = atmospheres < minAtmospheres
            ? minAtmospheres - atmospheres
            : atmospheres - maxAtmospheres;

        return Mathf.Clamp01(1f - distance / slack);
    }

    /// A one-line statement of what this species needs to breathe, for the species panel.
    public string AtmosphereLine()
        => $"Breathes {minAtmospheres:0.#}–{maxAtmospheres:0.#} atmospheres" +
           (maxAtmospheres < 1f ? " — thinner than Earth" : minAtmospheres > 1.5f ? " — far heavier than Earth" : "");
    float[] typeAffinity = new float[8]; // indexed by (int)CelestialBodyType, 0..1 ceiling

    public float Affinity(CelestialBodyType t)
    {
        int i = (int)t;
        return (i >= 0 && i < typeAffinity.Length) ? typeAffinity[i] : 0.5f;
    }

    public void SetAffinity(CelestialBodyType t, float v) { typeAffinity[(int)t] = v; }

    // The kind of world this species would build for itself if it could — the target that planetary
    // remodelling converts a world toward. Terrans want temperate rock, Aquarii want ocean, Pyrothians
    // want a furnace, Cryithn want ice.
    public CelestialBodyType BestType()
    {
        CelestialBodyType best = CelestialBodyType.RockyPlanet;
        float bestV = -1f;
        foreach (CelestialBodyType t in System.Enum.GetValues(typeof(CelestialBodyType)))
        {
            // Only real planets are remodelling targets — nobody converts a world into an asteroid.
            if (t == CelestialBodyType.Asteroid || t == CelestialBodyType.Moon || t == CelestialBodyType.GasGiant) continue;
            float v = Affinity(t);
            if (v > bestV) { bestV = v; best = t; }
        }
        return best;
    }

    // Does this species want a wet world or a dry one? This is what makes the same ocean planet an
    // 86% paradise for the Aquarii and a 24% drowning hazard for the silicate Pyrothians.
    public bool PrefersDry => Affinity(CelestialBodyType.OceanPlanet) < 0.35f;

    public string AttributeLine()
        => $"IQ {iq} · Longevity {longevity} · Fertility {fertility} · Durability {durability} · Adaptability {adaptability}";
}

public static class SpeciesDatabase
{
    static List<Species> _all;

    public static List<Species> All { get { if (_all == null) Build(); return _all; } }

    public static Species Get(int index)
    {
        var a = All;
        return a[Mathf.Clamp(index, 0, a.Count - 1)];
    }

    static void Build()
    {
        _all = new List<Species>();

        var terrans = new Species
        {
            name = "Terrans", signature = "Intelligence",
            description = "Balanced, curious tool-makers. Masters of adaptation through technology rather than biology.",
            biology = "Carbon-based warm-blooded bipeds; oxygen-nitrogen breathers with liquid water metabolism.",
            habitat = "Temperate rocky and ocean worlds with moderate climates and breathable air.",
            strengths = "Brilliant researchers and engineers; flexible generalists who thrive through technology.",
            weaknesses = "Fragile bodies and unremarkable lifespans; poorly suited to extreme heat, cold or vacuum.",
            color = new Color(0.4f, 0.7f, 1f),
            iq = 9, longevity = 5, fertility = 5, durability = 5, adaptability = 6,
            idealTemp = 0.50f, tolerance = 1.0f,
            // Oxygen-nitrogen breathers: Earth-normal, and domes beyond 4.
            minAtmospheres = 1f, maxAtmospheres = 4f,
            // Earth, around Sol. The anchor the whole mass scale — and the star catalogue — is
            // calibrated against, so neither gets a variance roll.
            cradleMass = 1f, solHomeStar = true,
            // Liquid-water metabolism: Terran populations drink from the stockpile (WaterSupply).
            waterNeed = 1f
        };
        SetAff(terrans, rocky: 1.0f, ocean: 0.9f, ice: 0.4f, volcanic: 0.25f, barren: 0.35f, gas: 0.15f, moon: 0.5f, ast: 0.2f);

        var aquarii = new Species
        {
            name = "Aquarii", signature = "Fertility",
            description = "Amphibious and fast-breeding. Their colonies bloom across any world with liquid or frozen water.",
            biology = "Amphibious, gilled semi-aquatics with permeable skin; require constant moisture.",
            habitat = "Ocean worlds, coastal shallows, reefs and thawing ice worlds — anywhere with water.",
            strengths = "Explosive population growth and rapid colonization of any wet world.",
            // 2026-12-14: "and short-lived" dropped — their longevity is 5, the same as the Terrans' "unremarkable
            // lifespans", so the codex promised a weakness the numbers never had.
            weaknesses = "Desiccate quickly on arid or scorching worlds; physically frail.",
            color = new Color(0.3f, 0.85f, 0.8f),
            iq = 6, longevity = 5, fertility = 9, durability = 4, adaptability = 5,
            idealTemp = 0.42f, tolerance = 1.15f,
            // Gilled and permeable-skinned — thin air dries them out, and deep pressure is fine but
            // they are shallow-water dwellers rather than deep-ocean ones.
            minAtmospheres = 1f, maxAtmospheres = 3f,
            // A shade heavier than Earth: more water to hold, and more gravity holding it.
            cradleMass = 1.2f,
            // They build underwater, and their homeworld is an ocean world.
            aquatic = true,
            // A steady G or a mild K: cool seas, a long calm.
            homeStarTypes = new[] { StarType.G, StarType.K }
        };
        SetAff(aquarii, rocky: 0.6f, ocean: 1.0f, ice: 0.7f, volcanic: 0.2f, barren: 0.2f, gas: 0.1f, moon: 0.4f, ast: 0.15f);

        var pyrothians = new Species
        {
            name = "Pyrothians", signature = "Durability",
            description = "Silicate-bodied and heat-loving. They flourish in furnace worlds that would kill anyone else.",
            biology = "Silicon-based crystalline lifeforms; metabolize heat and sulphur, need no liquid water.",
            habitat = "Volcanic and barren worlds, magma fields, and hot rocky planets close to their star.",
            strengths = "Nearly indestructible; shrug off heat, radiation and pressure that vaporize others.",
            weaknesses = "Sluggish breeders that struggle in cold or wet climates; slow to expand.",
            color = new Color(1f, 0.5f, 0.25f),
            iq = 5, longevity = 7, fertility = 3, durability = 10, adaptability = 7,
            idealTemp = 0.85f, tolerance = 1.5f,
            // Silicate crystal under real pressure: a Terran-normal world is a near-vacuum to them.
            // NARROWED FROM 5-9, and it had to be. Atmosphere is one per unit of mass plus at most two
            // from tectonic outgassing (AtmosphereRules), and terrestrial worlds now stop at four Earths —
            // so six atmospheres is the most any world a Pyrothian could stand on will ever hold, and a
            // 5-9 band left them a galaxy in which nothing was habitable and nothing could be terraformed
            // to become so. 4-7 keeps them the crushing-pressure species relative to the Terrans' 1-4
            // while being a band worlds can actually reach.
            minAtmospheres = 4f, maxAtmospheres = 7f,
            // A heavy world: silicate bodies under a crushing sky need the gravity to keep it there.
            cradleMass = 3.5f,
            // A bright F or G sun: furnace worlds in close.
            homeStarTypes = new[] { StarType.F, StarType.G }
        };
        SetAff(pyrothians, rocky: 0.5f, ocean: 0.15f, ice: 0.1f, volcanic: 1.0f, barren: 0.8f, gas: 0.2f, moon: 0.55f, ast: 0.45f);

        var cryithn = new Species
        {
            name = "Cryithn", signature = "Longevity",
            description = "Slow, ancient and patient minds of the cold dark. They thrive far from the warmth of stars.",
            biology = "Cryogenic ammonia-based metabolism; subsurface dwellers that burrow beneath ice and rock.",
            habitat = "Frozen worlds, glaciers, and cold barren outer planets — often living underground.",
            strengths = "Extraordinarily long-lived and wise; centuries of accumulated knowledge.",
            weaknesses = "Barely reproduce and abhor heat; warm worlds are lethal to them.",
            // 2026-12-14: ice-lilac, was icy blue (0.6, 0.85, 1) — nearly the Terrans' (0.4, 0.7, 1) side by side in
            // the codex and on the thumbnail rings, and at odds with their own frosted-violet ships, buildings and
            // shots (RacePalette, RaceVfx, BuildingArtSpecies). Presentation only; never saved.
            color = new Color(0.76f, 0.74f, 1f),
            iq = 8, longevity = 10, fertility = 3, durability = 6, adaptability = 6,
            idealTemp = 0.16f, tolerance = 1.35f,
            // Subsurface burrowers, so surface pressure matters less; ammonia needs some air to stay
            // liquid, but they are the only species comfortable below Earth-normal.
            minAtmospheres = 0.8f, maxAtmospheres = 3.5f,
            // A small, cold world out on the edge of its system.
            cradleMass = 0.9f,
            // A dim, long-lived K or M dwarf — a sun that outlives every other, for the longest-lived minds.
            homeStarTypes = new[] { StarType.K, StarType.M }
        };
        SetAff(cryithn, rocky: 0.5f, ocean: 0.4f, ice: 1.0f, volcanic: 0.1f, barren: 0.7f, gas: 0.2f, moon: 0.6f, ast: 0.4f);

        var sylvans = new Species
        {
            name = "Sylvans", signature = "Adaptability",
            description = "Photosynthetic and endlessly resourceful. They take root almost anywhere and spread with ease.",
            biology = "Plant-like photosynthetic collective organisms; draw energy from starlight and soil.",
            habitat = "Lush jungles, grasslands, forested rocky worlds and warm shallow seas — but they tolerate most climates.",
            strengths = "Astonishingly adaptable; can gain a foothold on nearly any world with light.",
            weaknesses = "Physically delicate and dependent on adequate sunlight; wither in the dark outer system.",
            color = new Color(0.5f, 0.9f, 0.4f),
            iq = 5, longevity = 6, fertility = 8, durability = 4, adaptability = 9,
            idealTemp = 0.55f, tolerance = 1.6f,
            // Photosynthetic and famously adaptable — the widest band of anyone.
            minAtmospheres = 0.9f, maxAtmospheres = 5f,
            // A big garden world: deep air, long days, and room for a forest to cover it.
            cradleMass = 1.8f,
            // Photosynthesis wants light: a G or a bright F.
            homeStarTypes = new[] { StarType.G, StarType.F }
        };
        SetAff(sylvans, rocky: 0.9f, ocean: 0.9f, ice: 0.5f, volcanic: 0.4f, barren: 0.5f, gas: 0.3f, moon: 0.55f, ast: 0.3f);

        _all.Add(terrans); _all.Add(aquarii); _all.Add(pyrothians); _all.Add(cryithn); _all.Add(sylvans);
    }

    static void SetAff(Species s, float rocky, float ocean, float ice, float volcanic, float barren, float gas, float moon, float ast)
    {
        s.SetAffinity(CelestialBodyType.RockyPlanet, rocky);
        s.SetAffinity(CelestialBodyType.OceanPlanet, ocean);
        s.SetAffinity(CelestialBodyType.IcePlanet, ice);
        s.SetAffinity(CelestialBodyType.VolcanicPlanet, volcanic);
        s.SetAffinity(CelestialBodyType.BarrenPlanet, barren);
        s.SetAffinity(CelestialBodyType.GasGiant, gas);
        s.SetAffinity(CelestialBodyType.Moon, moon);
        s.SetAffinity(CelestialBodyType.Asteroid, ast);
    }
}

// Tracks which species' perspective the player is viewing worlds through.
public static class SpeciesManager
{
    public static int CurrentIndex { get; private set; } = 0;
    public static Species Current => SpeciesDatabase.Get(CurrentIndex);

    // Fired after the species changes AND all body habitability has been recomputed.
    public static event Action OnSpeciesChanged;

    public static void Select(int index)
    {
        CurrentIndex = Mathf.Clamp(index, 0, SpeciesDatabase.All.Count - 1);
        // The Fertile Index reads open water as kelp beds for an aquatic species and as nothing for the
        // rest (SurfaceIndex.Fertile), so every cached index band was drawn for the previous species.
        SurfaceIndex.InvalidateAll();
        RecomputeWorld();
        OnSpeciesChanged?.Invoke();
    }

    // Recomputes every body's habitability from the current species' perspective and refreshes the
    // habitable-zone visuals.
    public static void RecomputeWorld()
    {
        var fallback = GameManager.Instance != null ? GameManager.Instance.CurrentStar : null;
        foreach (var b in SystemContext.AllBodies())
        {
            if (b.habitabilityLocked) continue;      // home world keeps its difficulty rating
            var star = b.hostStar != null ? b.hostStar : fallback;
            if (star == null) continue;
            b.isHabitable = Habitability.IsHabitable(star, Current, b.type, b.distanceFromStar);
            b.habitability = Habitability.Rate(star, Current, b);
            b.terraformability = Habitability.Terraformability(star, Current, b);
        }

        if (SystemContext.Zone != null) SystemContext.Zone.Refresh();
    }
}
