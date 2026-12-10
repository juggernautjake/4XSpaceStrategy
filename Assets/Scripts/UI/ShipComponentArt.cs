using UnityEngine;

// ============================================================================================
// SHIP COMPONENT ART — the designer's per-component art API (2026-12-09; since 2026-12-10 a facade)
//
// The art itself now lives in two files:
//   * Data/ShipBlockStyle.cs — each block's motif, sub-motif and colours (also read by the 3D models);
//   * UI/ShipBlockArt.cs     — the 24 px tile painter: connected (autotiled) tiles for the designer grid
//                              (ShipBlockArt.Board) and the single-block icons below.
// This class keeps the old entry points so callers don't change:
//   Colour / Hex — the system's identity colour (ShipBlockStyle.hue);
//   Primary      — the block alone, as its system's main tile (palette icon);
//   Filler       — the block alone, as one of its system's other tiles.
// Bow is to the RIGHT: barrels point right, nozzles left.
// ============================================================================================
public static class ShipComponentArt
{
    public const int Size = ShipBlockArt.Size;

    /// The system's colour: per kind, per family for weapons (ShipBlockStyle.hue).
    public static Color Colour(ComponentDef c)
    {
        if (c == null) return new Color(0.5f, 0.5f, 0.5f);
        return ShipBlockStyle.For(c).hue;
    }

    public static string Hex(ComponentDef c) => ColorUtility.ToHtmlStringRGB(Colour(c));

    public static Texture2D Primary(ComponentDef c) => ShipBlockArt.Icon(c, true);
    public static Texture2D Filler(ComponentDef c) => ShipBlockArt.Icon(c, false);
}
