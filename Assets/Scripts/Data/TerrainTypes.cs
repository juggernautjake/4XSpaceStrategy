// Master list of terrain / biome types used across generation, colouring and the surface viewer.
// NOTE: If you add a value here, also add a colour for it in TerrainColorMap so it never renders magenta.
public enum TerrainType
{
    // --- Original core set ---
    Plains,
    Mountains,
    Forest,
    Ice,
    MagmaField,
    Volcano,
    Desert,
    Ocean,
    Island,
    Crater,
    Barren,

    // --- Temperate / life-bearing ---
    Grassland,
    Jungle,
    Swamp,
    Savanna,
    Steppe,
    Tundra,
    Taiga,
    Hills,
    Highlands,
    Beach,
    Lake,
    River,
    Reef,

    // --- Cold worlds ---
    Snow,
    Glacier,
    FrozenSea,

    // --- Hot / dry worlds ---
    Dunes,
    SaltFlat,
    Canyon,
    Badlands,
    Wasteland,

    // --- Volcanic / hostile ---
    AshWaste,
    ObsidianFlat,
    LavaRock,
    GeyserField,
    CrackedGround,

    // --- Exotic / mineral ---
    CrystalField,
    MetallicCrust,
    GasClouds,
    Storm,

    // --- Appended, never inserted: saves store terrain as its number ---
    // Fine grey dust over smooth airless ground.
    Regolith,
    // A frozen world's vent: water and volatiles under pressure, not lava (2026-10-09).
    CryoVolcano,
    // Pooled melt lying on a furnace world's low or vent-heated ground — a COVER, like a sea: the
    // tile's `ground` is the rock under it, and cooling the world uncovers it (2026-12-10).
    MoltenRock
}
