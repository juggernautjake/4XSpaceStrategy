using UnityEngine;

// ============================================================================================
// THE ONE TEMPERATURE SCALE (2026-12-15)
//
// "I really want you to think about what the habitable zones should be for each race depending on each
// kind of star(s) at the center of the systems."
//
// Species.idealTemp has always been a 0..1 number ("0 = frigid, 0.5 = temperate, 1 = scorching"), and
// until today it was turned into degrees by TWO different curves: Lerp(5, 42) for the liquid-water
// species (GalaxyGenerator.CradleTargetCelsius) and Lerp(-150, 450) for the others
// (Habitability.IdealCelsius) — so 0.5 meant 23 °C to one species and 150 °C to another, and a third
// curve, Lerp(0.55, 1.7) of heat, lived in TerraformVisuals. This class is the only place 0..1 becomes
// °C now, and everything that asks "what does this species want" — the rating, the species' zone, the
// cradle's climate, terraforming's target — reads it.
//
// ---- THE SCALE ---------------------------------------------------------------------------------
//
// Piecewise linear through six anchors. The middle is shallow because that is where liquid-water life
// lives and a few degrees matter there; the ends are steep because a furnace or a cryogenic world is
// measured in hundreds of degrees.
//
//     0.00   -250 °C   a rock in deep space
//     0.16   -160 °C   Cryithn — ammonia-water brines under ice, past the frost line
//     0.35     +2 °C   the cold end of liquid water
//     0.50    +22 °C   Terrans — Earth-normal (the anchor)
//     0.65    +42 °C   the warm end of comfortable liquid water
//     0.85   +450 °C   Pyrothians — silicate life on a furnace world
//     1.00  +1000 °C   a molten surface (PlanetTemperature.MaxCelsius)
//
// ---- HOW WIDE A SPECIES' COMFORT IS -------------------------------------------------------------
//
// A FRACTION OF ABSOLUTE TEMPERATURE, not a fixed number of degrees. ±16 °C around 295 K is the same
// thermal stress as ±6 °C around 113 K or ±40 °C around 720 K; counting in plain degrees gave the
// Cryithn a ±39 °C band that spanned three orbital rings of the flat cold outer system, and the
// Pyrothians a band no world could miss. So:
//
//     half-width (K) = tolerance × (BaseFraction + Spread × (idealTemp − 0.5)²) × ideal (K)
//
// The second term widens comfort the further a species' chemistry sits from temperate — a furnace or
// ice biology evolved through bigger swings than ours did — which is the reason the old formula had a
// "+|ideal − 20| × 0.25" term, kept here in a form that respects the Kelvin scale.
//
// LIQUID-WATER SPECIES (GalaxyGenerator.CradleWantsLife) have their IDEAL held inside the window a
// biosphere starts in (BiosphereRules: 0..50 °C, less a margin), as CradleTargetCelsius always did, so a
// cradle built at the ideal is always alive.
//
// THE RESULT (docs/habitable-zones.md has the full table, per star class):
//
//     species      ideal     ±       zone (× R, the star's Earth-warmth distance)   rings
//     Pyrothians   450 °C   110      0.44 – 0.80   close in, inside the liquid-water zone   2-3
//     Sylvans       29 °C    27      0.80 – 1.55   the whole liquid-water zone (widest)     4-5
//     Terrans       22 °C    16      0.80 – 1.32   Earth's orbit at 0.99                    4-5
//     Aquarii       11 °C    19      0.88 – 1.55   a little further out, cooler seas        4-5
//     Cryithn     -160 °C    15      2.25 – 2.81   far out, past the frost line             7
// ============================================================================================
public static class ClimateScale
{
    static readonly float[] Units   = { 0.00f,  0.16f,  0.35f, 0.50f, 0.65f, 0.85f, 1.00f };
    static readonly float[] Celsius = { -250f, -160f,   2f,   22f,   42f,   450f, 1000f };

    /// Comfort half-width at a temperate ideal, as a fraction of the ideal in Kelvin, per unit tolerance.
    public const float BaseFraction = 0.055f;
    /// How fast that fraction grows with distance from temperate on the 0..1 scale (squared).
    public const float Spread = 0.38f;

    /// Degrees Celsius for a point on the 0..1 scale. Clamped to the scale's ends. Pure.
    public static float ToCelsius(float unit)
    {
        float t = Mathf.Clamp01(unit);
        for (int i = 1; i < Units.Length; i++)
            if (t <= Units[i])
                return Mathf.Lerp(Celsius[i - 1], Celsius[i], Mathf.InverseLerp(Units[i - 1], Units[i], t));
        return Celsius[Celsius.Length - 1];
    }

    /// The point on the 0..1 scale for a temperature — the exact inverse of ToCelsius inside its range.
    public static float ToUnit(float celsius)
    {
        if (celsius <= Celsius[0]) return 0f;
        for (int i = 1; i < Celsius.Length; i++)
            if (celsius <= Celsius[i])
                return Mathf.Lerp(Units[i - 1], Units[i], Mathf.InverseLerp(Celsius[i - 1], Celsius[i], celsius));
        return 1f;
    }

    /// The temperature this species is most at home in, °C. The one number the rating, the species'
    /// zone, the cradle and terraforming all aim at.
    public static float IdealCelsius(Species species)
    {
        if (species == null) return 22f;
        float c = ToCelsius(species.idealTemp);
        if (GalaxyGenerator.CradleWantsLife(species))
            c = Mathf.Clamp(c, BiosphereRules.MinLiquidC + 5f, BiosphereRules.MaxLiquidC - 8f);
        return c;
    }

    /// How far either side of its ideal this species is still comfortable, °C. At this distance the
    /// rating's temperature term has fallen to one half (Habitability.Rate), and the species' zone ends.
    public static float HalfWidthC(Species species)
    {
        if (species == null) return 16f;
        float d = Mathf.Clamp01(species.idealTemp) - 0.5f;
        float fraction = Mathf.Clamp(species.tolerance, 0.5f, 2f) * (BaseFraction + Spread * d * d);
        return Mathf.Max(4f, fraction * (IdealCelsius(species) + 273.15f));
    }

    /// The species' comfortable band, °C.
    public static void BandCelsius(Species species, out float coldC, out float hotC)
    {
        float ideal = IdealCelsius(species), w = HalfWidthC(species);
        coldC = ideal - w;
        hotC = ideal + w;
    }
}
