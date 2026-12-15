using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPECIES ECONOMY — one profile per race (2026-12-10)
//
// "Every race gets its own economy." Every race builds with the SAME SurfaceBuildingType members (so every
// system that looks for a capitol, a town or a farm keeps working); what makes a race's economy its own is
// a SpeciesEconomyProfile, looked up by SpeciesDatabase index. A profile holds:
//
//   COSTS     how an authored (metal, energy) price is paid: the share of the metal kept for an ordinary
//             building, a large one (largeTiles+ tiles) and a ship / station / yard tier, and what the rest
//             of the metal turns into (food, at foodPerMetal). SpeciesCosts applies it everywhere a price is
//             checked, spent, refunded or shown. The DEFAULT profile changes nothing (metal share 1).
//   NAMES     display-name and description-prefix overrides per building type (SurfaceBuildingInfo.name /
//             description read them for the player's race).
//   ART       an art-variant suffix: BuildingArt draws "@Type kind<suffix>" drawing-script entries in place
//             of the shared drawing where they exist (".sylvan" for the Sylvans).
//   OUTPUT    multipliers per building type (falling back to per category) on what a building makes:
//             SurfaceOutput.Metal / Water / Research / Energy (PowerGrid's generation reads Energy) and a
//             farm's food (Carrying).
//   AVAILABLE types a race never builds (SurfaceBuildManager.OfferedOn / CanPlaceType ask Unavailable).
//   SEATS     per-type extra housing, growth and food (the Sylvan capitol IS the Mother Tree), plus a small
//             food yield from every other building (buildingFood — a race of plants).
//   SPACE     an organic finish for orbital structures (OrbitalStructureVisuals: tint + leaf pods + vines).
//   START     opening Food stockpile (a race that pays in food must be able to afford its first builds).
//
// HOW ANOTHER RACE PLUGS IN: write a builder like SylvanWays.Profile() that fills a SpeciesEconomyProfile
// (numbers from DesignBalance), add one line to Build() below, and optionally add "kind.<suffix>" art
// entries to BuildingArtScript.cs. Nothing else needs to know the race exists.
//
// Whose world it is: the owner's species (player, or a rival's FactionAI profile), as BuildingArt.SpeciesOf.
// Names, costs and the start follow the PLAYER's species (they are the player's words and the player's
// purse). Profiles are rebuilt whenever DesignBalance.Current is replaced, so sandbox edits apply.
// ============================================================================================
public class SpeciesEconomyProfile
{
    public int species = -1;

    // ---- Costs (SpeciesCosts) ----
    public float metalShare = 1f, largeMetalShare = 1f, shipMetalShare = 1f;
    public float foodPerMetal = 0f;       // what the metal NOT kept becomes; 0 with a share of 1 = no change
    public int largeTiles = 4;
    public float startFood = 0f;

    // ---- Presentation ----
    public string artSuffix;              // e.g. ".sylvan"; null = shared art only
    public readonly Dictionary<SurfaceBuildingType, string> names = new Dictionary<SurfaceBuildingType, string>();
    public readonly Dictionary<SurfaceBuildingType, string> blurbs = new Dictionary<SurfaceBuildingType, string>();
    public string defaultBlurb;           // in front of every description without its own blurb (null = none)
    public readonly HashSet<SurfaceBuildingType> noBlurb = new HashSet<SurfaceBuildingType>();

    // ---- Availability ----
    /// Types this race never builds (hidden from its tray, refused by CanPlaceType), with the reason.
    public readonly Dictionary<SurfaceBuildingType, string> unavailable = new Dictionary<SurfaceBuildingType, string>();

    // ---- Output ----
    public readonly Dictionary<SurfaceBuildingType, float> typeOutput = new Dictionary<SurfaceBuildingType, float>();
    public readonly Dictionary<SurfaceBuildingCategory, float> categoryOutput = new Dictionary<SurfaceBuildingCategory, float>();

    // ---- Seats and food ----
    public readonly Dictionary<SurfaceBuildingType, float> housingBonus = new Dictionary<SurfaceBuildingType, float>();
    public readonly Dictionary<SurfaceBuildingType, float> growthBonus = new Dictionary<SurfaceBuildingType, float>();
    public readonly Dictionary<SurfaceBuildingType, float> foodOf = new Dictionary<SurfaceBuildingType, float>();   // per building, flat
    public float buildingFood = 0f;       // every other building (not farms, not noFood), x size
    public readonly HashSet<SurfaceBuildingType> noFood = new HashSet<SurfaceBuildingType>();

    // ---- Space structures (OrbitalStructureVisuals) ----
    public bool organicStations;          // grown hulls: tinted toward stationTint, with leaf pods and a vine ring
    public Color stationTint = Color.gray, stationAccent = Color.green;

    public bool PaysInFood => foodPerMetal > 0f && (metalShare < 1f || largeMetalShare < 1f || shipMetalShare < 1f);
}

public static class SpeciesEconomy
{
    static readonly Dictionary<int, SpeciesEconomyProfile> profiles = new Dictionary<int, SpeciesEconomyProfile>();
    static readonly SpeciesEconomyProfile none = new SpeciesEconomyProfile();
    static DesignBalanceData builtFrom;

    // Sandbox sliders edit DesignBalance in place and announce it; a replaced Current is caught by Ensure.
    static SpeciesEconomy() { DesignBalance.OnChanged += Invalidate; }

    static void Ensure()
    {
        var bal = DesignBalance.Current;
        if (ReferenceEquals(builtFrom, bal) && profiles.Count > 0) return;
        builtFrom = bal;
        profiles.Clear();
        // ---- One line per race that has its own economy ----
        Add(SylvanWays.Profile(bal));
        // 2026-12-14: the other four races' smaller profiles (Systems/RaceWays.cs) — output leanings, a few
        // names and blurbs; costs, art and stations as before.
        Add(RaceWays.Terran(bal));
        Add(RaceWays.Aquarius(bal));
        Add(RaceWays.Pyrothian(bal));
        Add(RaceWays.Cryithn(bal));
    }

    static void Add(SpeciesEconomyProfile p) { if (p != null && p.species >= 0) profiles[p.species] = p; }

    /// Force a rebuild (after a sandbox edit changed DesignBalance in place).
    public static void Invalidate() { builtFrom = null; }

    /// The profile of a species (SpeciesDatabase index); the do-nothing default if it has none.
    public static SpeciesEconomyProfile For(int species)
    {
        Ensure();
        return profiles.TryGetValue(species, out var p) ? p : none;
    }

    public static SpeciesEconomyProfile Player => For(SpeciesManager.CurrentIndex);

    /// The species whose world this is: its owner's (player or rival), the player's for an unowned one.
    public static int SpeciesOfWorld(CelestialBody b)
    {
        if (b == null || b.owner == null || b.owner == FactionManager.Player) return SpeciesManager.CurrentIndex;
        var prof = FactionAI.ProfileFor(b.owner);
        return prof != null ? prof.speciesIndex : SpeciesManager.CurrentIndex;
    }

    public static SpeciesEconomyProfile OfWorld(CelestialBody b) => For(SpeciesOfWorld(b));

    /// The race's economic leanings in one line for the codex (SpeciesWindow), e.g. "Mines +20% · Hydro
    /// Plants -25%"; "" when it has none. Uses the SHARED names (BaseName), since the codex compares races.
    /// Allocates: UI-build time only (2026-12-14).
    public static string TraitLine(int species)
    {
        var p = For(species);
        var sb = new System.Text.StringBuilder();
        foreach (var kv in p.categoryOutput)
            Trait(sb, kv.Key + " buildings", kv.Value);
        foreach (var kv in p.typeOutput)
        {
            var info = SurfaceBuildingDatabase.Get(kv.Key);
            Trait(sb, info != null ? info.BaseName : kv.Key.ToString(), kv.Value);
        }
        if (p.PaysInFood) { if (sb.Length > 0) sb.Append(" · "); sb.Append("builds with Food in place of most metal"); }
        foreach (var kv in p.unavailable) { if (sb.Length > 0) sb.Append(" · "); sb.Append("no ").Append(SurfaceBuildingDatabase.Get(kv.Key)?.BaseName ?? kv.Key.ToString()); }
        return sb.ToString();
    }

    static void Trait(System.Text.StringBuilder sb, string what, float mult)
    {
        int pct = Mathf.RoundToInt((mult - 1f) * 100f);
        if (pct == 0) return;
        if (sb.Length > 0) sb.Append(" · ");
        sb.Append(what).Append(pct > 0 ? " +" : " ").Append(pct).Append('%');
    }

    /// The species of a faction: the player's, or a rival's FactionAI profile (the player's if unknown).
    public static int SpeciesOfFaction(Faction f)
    {
        if (f == null || f == FactionManager.Player) return SpeciesManager.CurrentIndex;
        var prof = FactionAI.ProfileFor(f);
        return prof != null ? prof.speciesIndex : SpeciesManager.CurrentIndex;
    }

    // ---- Presentation (the player's race) ----

    /// The player's race's name for a type, or null for the shared one. No allocation.
    public static string NameOf(SurfaceBuildingType t)
        => Player.names.TryGetValue(t, out var s) ? s : null;

    /// The player's race's line in front of a type's description, or null.
    public static string BlurbOf(SurfaceBuildingType t)
    {
        var p = Player;
        if (p.noBlurb.Contains(t)) return null;
        return p.blurbs.TryGetValue(t, out var s) ? s : p.defaultBlurb;
    }

    /// Why the player's race never builds this type, or null when it may (SurfaceBuildManager gates).
    public static string Unavailable(SurfaceBuildingType t)
        => Player.unavailable.TryGetValue(t, out var why) ? why : null;

    public static bool Available(SurfaceBuildingType t) => !Player.unavailable.ContainsKey(t);

    /// The art-variant suffix of a species (BuildingArt), or null.
    public static string ArtSuffix(int species) => For(species).artSuffix;

    // ---- Output ----

    /// What this race's version of a building makes, relative to everyone else's (1 = the same).
    public static float OutputMult(CelestialBody b, PlacedBuilding p)
        => p == null ? 1f : OutputMult(OfWorld(b), p.Type);

    public static float OutputMult(SpeciesEconomyProfile prof, SurfaceBuildingType t)
    {
        if (prof.typeOutput.TryGetValue(t, out float m)) return Mathf.Max(0f, m);
        var info = SurfaceBuildingDatabase.Get(t);
        if (info != null && prof.categoryOutput.TryGetValue(info.category, out m)) return Mathf.Max(0f, m);
        return 1f;
    }

    // ---- Seats and food ----

    public static float HousingBonus(CelestialBody b, PlacedBuilding p)
        => p != null && OfWorld(b).housingBonus.TryGetValue(p.Type, out float v) ? v : 0f;

    public static float GrowthBonus(CelestialBody b, PlacedBuilding p)
        => p != null && OfWorld(b).growthBonus.TryGetValue(p.Type, out float v) ? v : 0f;

    /// People (population units) one non-farm building feeds, beside what farms grow (x condition).
    public static float FoodOf(SpeciesEconomyProfile prof, PlacedBuilding p)
    {
        if (p == null) return 0f;
        var t = p.Type;
        if (t == SurfaceBuildingType.Farm || prof.noFood.Contains(t)) return 0f;
        float f = prof.foodOf.TryGetValue(t, out float v) ? v : prof.buildingFood * p.SizeMult;
        return f * Mathf.Clamp01(p.health);
    }

    /// Everything a world's non-farm buildings feed (0 for a race whose buildings feed nobody).
    public static float BuildingFood(CelestialBody b)
    {
        var prof = OfWorld(b);
        if (prof.buildingFood <= 0f && prof.foodOf.Count == 0) return 0f;
        float sum = 0f;
        foreach (var p in SurfaceBuildManager.On(b)) sum += FoodOf(prof, p);
        return sum;
    }
}
