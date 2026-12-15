using UnityEngine;

// ============================================================================================
// RACE PALETTE — one set of colours per species, for everything that should LOOK like its race
// (2026-12-14, "differentiate visuals and stuff based on the different races")
//
// Before this file every race's colours were written down separately in four places that did not agree:
// Species.color (the codex title, the thumbnail ring), CivShipStyle (the generated hulls), RaceVfx (plumes,
// shots, shields) and OrbitalStructureVisuals (every station the same grey, the Sylvans' bark finish aside).
// The Cryithn were the worst of it: icy BLUE in the UI — nearly the Terrans' blue — but frosted VIOLET on
// their ships, their buildings and their shots. This is the one table the colour-only consumers read now:
//
//   hull      the main body of a generated ship (CivShipStyle.Defaults reads it)
//   accent    livery / working parts on that hull (CivShipStyle)
//   emissive  the race's glow: seams, lenses, cores (CivShipStyle)
//   station   the hull colour of its orbital structures, before the owner's 18% (OrbitalStructureVisuals)
//   panel     a station's solar / radiator panels (OrbitalStructureVisuals)
//   ui        the race's UI accent: codex card title + outline, the HUD's race stripe and name, the
//             thumbnail ring. It IS Species.color (read through, so there is still one value).
//   uiDim     ui at ~55%, for outlines and borders on dark panels.
//
// The looks (all procedural, nothing new to ship):
//   Terrans     clean grey steel, cobalt livery, cool blue-white light — industrial, lamps not glow
//   Aquarii     pearl-teal, coral livery, teal bioluminescence — smooth and wet
//   Pyrothians  basalt black-brown, ember-red livery, molten orange seams — heavy and hot
//   Cryithn     ice white-blue, aurora-violet livery, pale ice-violet light — crystal and cold
//   Sylvans     moss green, bark-brown livery, leaf-green glow — grown wood
//
// FOR THE SHIP DESIGNER / MODEL CODE: read RacePalette.For(species) (or ForCiv(UnitModelLibrary.CivIndex))
// for any per-race tint; do not write new per-race colour literals elsewhere. Index = SpeciesDatabase order
// (0 Terrans, 1 Aquarii, 2 Pyrothians, 3 Cryithn, 4 Sylvans), the same as the civ index the meshes use.
// Out-of-range (-1 = unknown race) gives the neutral Terran-grey set.
//
// Cost: a struct copied out of a static array — no allocation. The ui/uiDim pair is copied from Species.color
// on the first call (Ensure), so make that first call on the main thread (any UI or CivShipStyle read does);
// after it the table is read-only and a worker thread may read it. Not saved: colours are presentation, so no
// save carries them and no old save can disagree.
// ============================================================================================
public struct RaceColours
{
    public Color hull, accent, emissive;
    public Color station, panel;
    public Color ui, uiDim;
}

public static class RacePalette
{
    public const int Count = 5;

    // Ship and station colours. CivShipStyle's ship-styles.json override still wins for the generated hulls
    // (an F10 hand edit), exactly as before; these are the defaults it overrides.
    static readonly RaceColours[] table =
    {
        // 0 Terrans — the CivShipStyle values they always had: grey steel, cobalt stripe, blue-white light.
        new RaceColours {
            hull = new Color(0.66f, 0.68f, 0.72f), accent = new Color(0.16f, 0.40f, 0.86f), emissive = new Color(0.55f, 0.80f, 1f),
            station = new Color(0.42f, 0.45f, 0.52f), panel = new Color(0.25f, 0.35f, 0.60f) },
        // 1 Aquarii — unchanged ship colours (pearl-teal and coral match their reef buildings); stations
        // become pearl-teal instead of steel, with sea-green panels.
        new RaceColours {
            hull = new Color(0.52f, 0.74f, 0.76f), accent = new Color(0.95f, 0.66f, 0.22f), emissive = new Color(0.20f, 1f, 0.85f),
            station = new Color(0.36f, 0.56f, 0.58f), panel = new Color(0.12f, 0.45f, 0.42f) },
        // 2 Pyrothians — unchanged basalt / ember / molten; stations go basalt with ember-red panels.
        new RaceColours {
            hull = new Color(0.24f, 0.20f, 0.19f), accent = new Color(0.78f, 0.26f, 0.08f), emissive = new Color(1f, 0.42f, 0.05f),
            station = new Color(0.27f, 0.22f, 0.20f), panel = new Color(0.55f, 0.16f, 0.05f) },
        // 3 Cryithn — 2026-12-14: hull pulled from lavender-grey (0.80, 0.78, 0.92) to ice white-blue, the
        // livery stays aurora violet (their buildings and shots are frosted violet), the glow a paler ice-violet
        // (was 0.72, 0.62, 1). Reads "ice with an aurora in it" rather than "lilac".
        new RaceColours {
            hull = new Color(0.80f, 0.87f, 0.96f), accent = new Color(0.50f, 0.40f, 0.92f), emissive = new Color(0.70f, 0.80f, 1f),
            station = new Color(0.66f, 0.74f, 0.86f), panel = new Color(0.45f, 0.40f, 0.85f) },
        // 4 Sylvans — 2026-12-14: the livery was violet (0.62, 0.36, 0.76), which nothing else Sylvan is; it is
        // bark brown now, on the moss hull, with the leaf-green glow they already had. Station = the bark tint
        // their organic finish leans to (SylvanWays.stationTint).
        new RaceColours {
            hull = new Color(0.40f, 0.48f, 0.30f), accent = new Color(0.50f, 0.34f, 0.18f), emissive = new Color(0.55f, 1f, 0.40f),
            station = new Color(0.40f, 0.30f, 0.20f), panel = new Color(0.30f, 0.62f, 0.25f) },
    };

    static readonly RaceColours neutral = new RaceColours {
        hull = new Color(0.66f, 0.68f, 0.72f), accent = new Color(0.40f, 0.50f, 0.62f), emissive = new Color(0.55f, 0.80f, 1f),
        station = new Color(0.42f, 0.45f, 0.52f), panel = new Color(0.25f, 0.35f, 0.60f),
        ui = new Color(0.55f, 0.65f, 0.78f), uiDim = new Color(0.30f, 0.36f, 0.43f) };

    static bool uiFilled;

    // Species.color is the UI colour; copy it in once (SpeciesDatabase builds on first touch, main thread).
    static void Ensure()
    {
        if (uiFilled) return;
        var all = SpeciesDatabase.All;
        for (int i = 0; i < table.Length && i < all.Count; i++)
        {
            var c = all[i].color;
            table[i].ui = new Color(c.r, c.g, c.b, 1f);
            table[i].uiDim = new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, 1f);
        }
        uiFilled = true;
    }

    /// The colours of a species (SpeciesDatabase index); the neutral set for -1 / out of range.
    public static RaceColours For(int species)
    {
        if (species < 0 || species >= table.Length) return neutral;
        Ensure();
        return table[species];
    }

    /// The player's race.
    public static RaceColours Player => For(SpeciesManager.CurrentIndex);

    /// Just the UI accent of a species (Species.color, opaque).
    public static Color Ui(int species) => For(species).ui;

    /// "RRGGBB" of a species' UI accent, for TMP rich text. Allocates a short string: UI-build time only.
    public static string UiHex(int species) => ColorUtility.ToHtmlStringRGB(Ui(species));
}
