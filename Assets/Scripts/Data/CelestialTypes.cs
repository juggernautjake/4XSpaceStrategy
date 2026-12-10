public enum CelestialBodyType
{
    Asteroid,
    Moon,
    RockyPlanet,
    IcePlanet,
    VolcanicPlanet,
    GasGiant,
    BarrenPlanet,
    OceanPlanet
}

public enum StarType
{
    G,
    F,
    K,
    M,
    A,
    B,
    O
}

// APPEND ONLY: ordinals are saved (BodyDTO resources). Food (2026-12-10) is the empire's banked food
// surplus (FoodStock), spent by the Sylvans (SpeciesCosts).
public enum ResourceType
{
    Metal,
    Energy,
    Water,
    Food
}