using System.Collections.Generic;
using UnityEngine;

// Placing structures on a planet's surface grid.
//
// Placement is the packing puzzle: a footprint must be in bounds, on dry ground, and clear of anything
// already standing. Where you put it is not cosmetic — a building's efficiency is the average of its
// driving survey index across its own cells, locked in the moment you place it. A mine on a seam pays
// forever; a mine on dead rock is a permanent mistake.
public static class SurfaceBuildManager
{
    // THERE IS NO LONGER A ONE-OF-EACH CAP.
    //
    // A world used to hold exactly one of every structure — a testing measure from before the surface
    // economy existed, kept behind a `OneOfEachPerWorld` constant. It is gone, and its removal is not a
    // tuning change so much as the precondition for the whole drawing mechanic: a cap of one makes
    // "extend the farm you already have" and "site a second mine on the better seam" both impossible,
    // and it made the adjacency merging in this file unreachable by construction.
    //
    // The genuinely unique classes are still unique, via SurfaceBuildingInfo.uniquePerWorld — a second
    // capitol is wrong for reasons that have nothing to do with economy tuning, and that flag says so
    // per-class rather than as a blanket rule over everything.

    // ---- Queries ----
    public static List<PlacedBuilding> On(CelestialBody b)
        => b != null && b.placedBuildings != null ? b.placedBuildings : new List<PlacedBuilding>();

    /// The building occupying a cell, or null.
    public static PlacedBuilding At(CelestialBody b, int x, int y)
    {
        foreach (var p in On(b))
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
                if (c.x == x && c.y == y) return p;
        return null;
    }

    public static int CountOf(CelestialBody b, SurfaceBuildingType t)
    {
        int n = 0;
        foreach (var p in On(b)) if (p.Type == t) n++;
        return n;
    }

    public static PlacedBuilding FirstOf(CelestialBody b, SurfaceBuildingType t)
    {
        foreach (var p in On(b)) if (p.Type == t) return p;
        return null;
    }

    /// Every cell currently covered by a structure.
    public static HashSet<Vector2Int> Occupied(CelestialBody b)
    {
        var set = new HashSet<Vector2Int>();
        foreach (var p in On(b))
            foreach (var c in SurfaceBuildingDatabase.Footprint(p)) set.Add(c);
        return set;
    }

    // ---- Validity ----
    /// Can this cell hold part of a structure at all?
    public static bool CellBuildable(CelestialBody b, SurfaceBuildingInfo info, int x, int y, out string why)
    {
        why = null;
        if (b == null || b.surface == null) { why = "no surface data"; return false; }
        if (x < 0 || y < 0 || x >= b.surface.width || y >= b.surface.height) { why = "off the edge of the map"; return false; }

        var tile = b.surface.tiles[x, y];
        if (tile == null) { why = "no ground here"; return false; }
        // THE POLAR CAPS (SphereGrid): the grid's rows pinch together at each pole, so the cap rows
        // carry terrain and resources but no construction.
        if (SphereGrid.InPolarCap(b.surface, y)) { why = "too close to the pole: the polar cap can't be built on"; return false; }
        if (PlanetTerrainGenerator.IsWater(tile.type) && !WaterAllowed(b, info))
        {
            // The two water-reading plants are the ones a player most often tries to drop INTO the sea,
            // because the Hydro Index reads 100 there — so they get the sentence that says where to go.
            // An aquatic species is told it is THIS class that needs land, not that water is off-limits:
            // most of what they build goes on it.
            why = info.index == SurfaceIndexKind.Water
                ? "this stands beside the water, not in it — pick dry ground on the highlighted shore"
                : AquaticBuilder(b)
                    ? $"even the {BuilderName(b)} can't build a {info.name} on open water — {LandReason(info)}"
                    : "can't build on open water — pick dry ground";
            return false;
        }

        // MOLTEN ROCK (2026-12-10) — pooled melt on a furnace world. Nothing stands in it except a plant
        // built to drink its heat: the Geothermal Plant, which also reads high there (SurfaceIndex.
        // Geothermal, MoltenGeothermal). Cool the world and the melt goes back to rock you can build on.
        if (tile.type == TerrainType.MoltenRock && info.type != SurfaceBuildingType.GeothermalPlant)
        {
            why = "molten rock — only a Geothermal Plant can stand in it; cool the world to build here";
            return false;
        }

        // ============================================================================================
        // A STRUCTURE THAT READS AN INDEX MAY ONLY STAND ON THAT INDEX'S GROUND
        //
        // The map highlights where a mine, a farm or a turbine belongs. It used to be ADVICE: you could
        // draw a mine anywhere and it would stand there at whatever efficiency the ground gave, which
        // since the 70% floor means it would stand there producing exactly nothing — a building that
        // cost metal, occupies tiles, draws power and yields zero, with nothing at the moment of
        // placement to say so. That is not a decision the player made, it is one they were allowed to
        // make by accident.
        //
        // So the highlight is now the RULE, and the two can never drift apart because this asks
        // SurfaceIndex.Shown — the same question the overlay paints with and the yield numbers print.
        // If there is colour under the cursor you may build; if there is not, you may not, and the
        // refusal says which map to go and look at.
        //
        // HERE, in the per-cell test, rather than in CanPlace's footprint average, because everything
        // that reads an index is a DRAWN class: the brush paints tile by tile and has to refuse the tile
        // under the cursor as it goes, at the tile, rather than letting a shape be drawn across dead
        // ground and rejecting the whole thing at the end. CanPlace runs every cell through here too, so
        // the fixed-footprint path is covered by the same rule without a second copy of it.
        // ============================================================================================
        if (info.index != SurfaceIndexKind.None && !GameMode.DevMode)
        {
            // A rival builds on its own world from its own knowledge of it (RivalFleets.Develop): the
            // survey gate is about what the PLAYER has read, so it only applies to the player's builds.
            bool rivalWorld = b.owner != null && b.owner != FactionManager.Player;
            // The water collectors are exempt (2026-12-09): where the sea and the lakes are is plain on the
            // terrain map, and a new Terran colony must not die of thirst waiting for a science ship to
            // reach the Hydro Index, the last one a survey reads. Their output still follows the index.
            if (!rivalWorld && !SurfaceIndex.Unlocked(b, info.index) && !WaterSupply.IsCollector(info.type))
            {
                why = $"{SurfaceIndex.ShortName(info.index)} not surveyed — {SurfaceIndex.LockReason(b, info.index)}";
                return false;
            }
            if (!SurfaceIndex.Shown(b, info.index, x, y, out _))
            {
                // THE NUMBERS, not just the rule: what this tile reads, what it needs, and — when the
                // whole world falls short — that moving the cursor will not help. "Mineral Index here
                // 34%, needs 70%" tells the player how far off they are and which map to look at.
                // 2026-12-14 Index 2.0: said in multipliers. A tile under the floor is not "x0.60", it is
                // no index ground at all; a world with none anywhere has the index ABSENT, and says why.
                why = !Index2.Exists(b, info.index)
                    ? $"{Index2.AbsentText(b, info.index)} — nowhere here will take a {info.name}"
                    : $"no {SurfaceIndex.ShortName(info.index)} ground here (a {info.name} needs ×{Index2.MinMult:0.00} or better; " +
                      $"this world's best is {Index2.Format(Index2.BestMult(b, info.index))}) — try the highlighted ground";
                return false;
            }
        }

        // CITY LIMITS (2026-12-08; merged with power reach 2026-12-09): growth radiates from the cities, as
        // far as their power is carried (CapitalRange). Until 2026-12-14 a cell past the limits was refused
        // here. Jacob reversed that — "Allow at -20%/tile, and the penalty should increase the further away
        // you get from what is needed, to the point of non-function" — so the player's gate no longer asks:
        // the building goes up and CapitalRange.OutputMult charges for the distance. The GAME's own
        // placements still stay inside (FindSpot, FindDrawnSite: CapitalRange.InsideLimits).

        return true;
    }

    // ============================================================================================
    // BUILDING ON WATER — the aquatic species (2026-10-11)
    //
    // The Aquarii live in the sea, so for them most structures may stand on shallow or open-ocean
    // tiles: the capitol, housing, labs, industry, the grid, the spaceport and shipyard, and farms as kelp
    // beds (SurfaceBuildingInfo.aquaticWater says which; SurfaceIndex reads open water as Fertile for
    // them). Everything that needs LAND still needs it — a mine or a combustion plant digs mineral
    // ground — and every other species needs dry ground for all of it, exactly as before.
    //
    // THE BUILDER IS THE PLAYER'S SPECIES. Only the player places surface structures (CanPlaceType
    // refuses any world that is not theirs), and the founding capitol is placed on a world nobody owns
    // yet, so the species asked is always SpeciesManager.Current — which also keeps the Fertile Index's
    // cache valid across a change of owner (it is invalidated on a change of species).
    // ============================================================================================

    /// The species whose rules apply to building on this world.
    public static Species BuilderOf(CelestialBody b) => SpeciesManager.Current;

    /// Does the species building here build on water?
    public static bool AquaticBuilder(CelestialBody b)
    {
        var s = BuilderOf(b);
        return s != null && s.aquatic;
    }

    /// The builder's name for messages ("Aquarii").
    public static string BuilderName(CelestialBody b)
    {
        var s = BuilderOf(b);
        return s != null ? s.name : "your people";
    }

    /// May this class stand on a water tile on this world? Everyone's `allowsWater`, or the aquatic
    /// allowance for an aquatic builder.
    public static bool WaterAllowed(CelestialBody b, SurfaceBuildingInfo info)
        => info != null && (info.allowsWater || (info.aquaticWater && AquaticBuilder(b)));

    /// Is this cell water (shallow or open ocean, lake, river, reef, frozen sea)?
    public static bool IsWaterCell(CelestialBody b, int x, int y)
        => InBounds(b, x, y) && b.surface.tiles[x, y] != null && PlanetTerrainGenerator.IsWater(b.surface.tiles[x, y].type);

    /// Could this tile hold a building at all, for this world's builder — dry ground for most species,
    /// any ground for an aquatic one? Used where "how much of the world is buildable" is counted.
    public static bool BuildableGround(CelestialBody b, TerrainTile t)
        => t != null && (!PlanetTerrainGenerator.IsWater(t.type) || AquaticBuilder(b));

    /// The visible note on a card, a cursor readout or a placement message: "Aquarii can build on
    /// water" (and, for a farm, that it is a kelp bed there). Null when it does not apply.
    public static string WaterBuildNote(CelestialBody b, SurfaceBuildingInfo info)
    {
        if (info == null || info.allowsWater || !info.aquaticWater || !AquaticBuilder(b)) return null;
        string who = BuilderName(b);
        return info.type == SurfaceBuildingType.Farm
            ? $"{who} can build on water — out at sea a farm is a kelp bed, and the Fertile Index reads the shallows"
            : $"{who} can build on water";
    }

    /// Why a class an aquatic builder may NOT put on water needs land, for the refusal.
    static string LandReason(SurfaceBuildingInfo info)
    {
        switch (info.index)
        {
            case SurfaceIndexKind.Mineral: return "it needs mineral ground, so look for an island the Mineral Index lights";
            case SurfaceIndexKind.Solar: return "panels need dry ground under open sky";
            case SurfaceIndexKind.Wind: return "turbines need dry, exposed ground";
            default: return "it needs dry ground";
        }
    }

    /// Can the whole footprint go down here?
    /// Everything about "may this KIND of thing be built on this world at all" — ownership, settlement,
    /// tech, uniqueness, and the classes that are grown or upgraded into rather than placed.
    ///
    /// Split out of CanPlace so the DRAWN path can ask the same questions. Without it a painted
    /// footprint bypassed every one of these: a fusion reactor before researching fusion, a second
    /// shipyard, a capitol built from scratch, a factory on a world you do not own. Geometry is not
    /// included, because a drawn building has no authored footprint to test.
    public static bool CanPlaceType(CelestialBody b, SurfaceBuildingType t, out string why)
    {
        why = null;
        var info = SurfaceBuildingDatabase.Get(t);

        if (b == null) { why = "no world"; return false; }
        if (info == null) { why = "unknown structure"; return false; }
        if (b.owner != FactionManager.Player) { why = "this world isn't yours — settle it with a colony ship first"; return false; }
        if (!b.Surveyed) { why = "survey this world first"; return false; }

        // A COLONY SHIP LANDING IS THE EXCEPTION TO TWO RULES HERE, and it has to be, because it is the
        // event that makes them true. The world is not settled — placing this hull is what settles it —
        // and the class is normally unbuildable further down precisely so a player cannot conjure one
        // from the build menu. While a landing is genuinely pending on THIS world, that one placement of
        // that one class is exactly what the game is asking the player for. See ColonyLanding.
        bool landing = ColonyLanding.AwaitingOn(b) && t == SurfaceBuildingType.ColonyShipBase;
        // The same exception for the new game's capitol: placing it is what settles the starting world
        // (HomeworldOnboarding), and it is never offered from the build menu.
        bool founding = Founding(b, t);

        if (!b.settled && !landing && !founding && !GameMode.DevMode)
        {
            why = b.habitability >= Colony.FoundThreshold
                ? "nobody lives here yet — settle it with a colony ship"
                : $"nobody lives here — terraform to {Colony.FoundThreshold:F0}% (now {b.habitability:F0}%), then settle it";
            return false;
        }

        if (!string.IsNullOrEmpty(info.requiredTech) && !GameMode.DevMode && !TechManager.IsResearched(info.requiredTech))
        {
            var tech = TechDatabase.Get(info.requiredTech);
            why = $"research {(tech != null ? tech.name : info.requiredTech)} first";
            return false;
        }

        if (info.uniquePerWorld && CountOf(b, t) > 0)
        { why = $"this world already has a {info.name.ToLower()}"; return false; }

        // LIMITED PER EMPIRE (2026-12-08): the high-tier buildings, one across all your worlds — built
        // or under construction.
        if (info.empireUnique && !GameMode.DevMode && CoreBuildings.EmpireCount(t) > 0)
        { why = $"your empire already has a {info.name} (limited: one per empire)"; return false; }

        // ...and one that is still GOING UP counts. Fixed structures are queued like everything else, so
        // without this a second shipyard could be confirmed while the first was under construction, and
        // the second to finish would be refused at completion after the player had paid for both.
        if (info.uniquePerWorld && SurfaceBuildQueue.CountQueued(b, t) > 0)
        { why = $"a {info.name.ToLower()} is already under construction here"; return false; }

        // SOLAR IS OFF THE MENU UNDER A THICK SKY.
        //
        // Each atmosphere above Earth-normal costs 20% of a panel's output, so at 5 the number is zero —
        // not "poor", zero. Offering a building that cannot produce anything is worse than hiding it: the
        // player pays, waits out the build, and gets a structure that does nothing, with no explanation.
        //
        // Phrased with the threshold in it because this is REVERSIBLE for NEW builds: thinning the air
        // back under the line puts solar on the menu again, which is the sort of consequence that makes
        // an atmosphere project worth running. Deliberately NOT promising it improves arrays already
        // standing — PlacedBuilding.efficiency was frozen at placement.
        // 2026-12-14 Index 2.0: no longer frozen. Standing buildings are re-read from their ground as
        // terraforming changes it (Index2.Recheck), so thinning the air now improves arrays already up.
        // ---- AN ABSENT INDEX TAKES ITS BUILDINGS OFF THE MENU (2026-12-14, Index 2.0) ----
        //
        // "Worlds may lack Mineral, Geothermal, Water, Solar, Weather, etc." A world with no plates has no
        // geothermal ground, a dry one no hydrology, a sterile one no farmland, an airless one no weather:
        // the index is ABSENT (Index2.Exists), its toggle is not offered, and nothing that reads it can be
        // built — said here, on the card, with the reason, rather than by refusing every tile one by one.
        // A Solar Array keeps its own fuller wording just below (the air-pressure arithmetic).
        if (info.index != SurfaceIndexKind.None && t != SurfaceBuildingType.SolarArray && !GameMode.DevMode
            && !Index2.Exists(b, info.index))
        {
            why = Index2.AbsentText(b, info.index);
            return false;
        }

        if (t == SurfaceBuildingType.SolarArray && !SurfaceIndex.SolarViable(b) && !GameMode.DevMode)
        {
            why = $"no ground on this world reaches {SurfaceIndex.Floor(SurfaceIndexKind.Solar) * 100f:F0}% Solar — " +
                  $"too far from its star, or under too much air ({b.atmospheres:0.#} atmospheres, " +
                  $"-{SurfaceIndex.SolarLossPerAtmosphere * 100f:F0} points each). Thinning the air brings panels back";
            return false;
        }

        // A type the player's race never builds (2026-12-10, SpeciesEconomy profile).
        string notOurs = SpeciesEconomy.Unavailable(t);
        if (notOurs != null) { why = notOurs; return false; }
        // PRE-SPACE AGE plants (2026-12-18: Combustion Plant, Steam Turbine) — not for a space-age empire, Dev Mode
        // included, so the tray shows the ladder a space-age empire really builds. Standing ones keep working.
        if (!SurfaceBuildingDatabase.EraAllows(info))
        { why = "a Pre-Space Age plant — your civilisation has moved past it; build sun, wind, water, heat or reactor power instead"; return false; }
        // RETIRED classes are never built new (the Storage Depot; the Sylvans' old placeable Mother Tree,
        // 2026-12-10 — their capitol is the Mother Tree now). Standing ones keep working.
        if (info.retired)
        {
            why = t == SurfaceBuildingType.MotherTree
                ? "a Sylvan world's Mother Tree is its capitol now — upgrade the Seed Ark into one"
                : "no longer built";
            return false;
        }
        if (t == SurfaceBuildingType.PlanetCapitol && !founding)
        { why = "upgrade this world's Colony Ship Base into a capitol instead"; return false; }
        if (t == SurfaceBuildingType.ColonyShipBase && !landing && !GameMode.DevMode)
        { why = "a colony ship becomes this when it settles a world"; return false; }
        // The Town is the one grown class that is also placeable (2026-12-09): it starts a new city.
        if (CityGrowth.IsSettlement(t) && t != SurfaceBuildingType.Town && !GameMode.DevMode)
        { why = "settlements grow on their own as the colony's population rises"; return false; }
        // A NEW CITY needs an established one on the world first: a Planet Capitol, a City Center or a
        // grown City. A landed colony ship is not a city yet — upgrade it.
        if ((t == SurfaceBuildingType.Town || t == SurfaceBuildingType.CityCenter) && !GameMode.DevMode && !HasCity(b))
        { why = "a new city needs a city on this world already — upgrade the Colony Ship Base into a Planet Capitol first"; return false; }
        // HOUSING FOLLOWS THE SEAT: Habitats while the world is run from a landed colony ship, City blocks
        // once it has a Planet Capitol. Standing habitats keep working; only new ones are refused.
        if (t == SurfaceBuildingType.Habitat && !GameMode.DevMode && HasCapitol(b))
        { why = "this world has a Planet Capitol — build City blocks instead of Habitats"; return false; }
        if (t == SurfaceBuildingType.CityBlock && !GameMode.DevMode && !HasCapitol(b))
        { why = "City blocks need a Planet Capitol — until the Colony Ship Base is upgraded, the colony builds Habitats"; return false; }
        if (t == SurfaceBuildingType.SurfaceShipyard && b.shipyardLevel >= 1)
        { why = "this world already has a shipyard — upgrade its tier from the Production tab"; return false; }
        // The same rule OfferedOn hides the card by, for every path that bypasses the tray.
        if (t == SurfaceBuildingType.GeothermalPlant && !GameMode.DevMode && !GeothermalMap.Active(b))
        { why = "this world has no geothermal activity — no plates and no hotspots, so no heat to tap"; return false; }
        // The Pyrothian Magma Forge reads the same heat (2026-12-09).
        if (t == SurfaceBuildingType.MagmaForge && !GameMode.DevMode && !GeothermalMap.Active(b))
        { why = "this world has no geothermal activity — no magma close enough to the surface for a forge"; return false; }
        // SPECIES-UNIQUE buildings (2026-12-09): only the race that designed one may build it. Dev Mode too,
        // so the tray never shows another race's architecture by accident.
        if (info.requiredSpecies >= 0 && info.requiredSpecies != SpeciesManager.CurrentIndex)
        {
            var owner = SpeciesDatabase.Get(info.requiredSpecies);
            why = $"only the {(owner != null ? owner.name : "species that designed it")} can build a {info.name}";
            return false;
        }

        return true;
    }

    /// Is this world run from a Planet Capitol (rather than a landed colony ship, or nothing)? Decides
    /// Habitat vs City block (2026-12-09).
    public static bool HasCapitol(CelestialBody b) => b != null && CountOf(b, SurfaceBuildingType.PlanetCapitol) > 0;

    /// Does this world already have a CITY — a Planet Capitol, a City Center or a grown City? What a new
    /// city (Town, City Center) needs before it can be founded.
    public static bool HasCity(CelestialBody b)
    {
        if (b == null) return false;
        foreach (var p in On(b))
            if (p != null && (p.Type == SurfaceBuildingType.PlanetCapitol || p.Type == SurfaceBuildingType.CityCenter
                              || p.Type == SurfaceBuildingType.City)) return true;
        return false;
    }

    /// Is this class OFFERED in this world's Build tray at all? Only the housing swap hides a card outright
    /// (Habitat under a Colony Ship Base, City blocks under a Planet Capitol) — the other gates leave the
    /// card visible with its reason, so the player can see what they are working toward.
    public static bool OfferedOn(CelestialBody b, SurfaceBuildingType t)
    {
        // Species-unique architecture (2026-12-09) is offered only to its own species — before the Dev
        // Mode pass, so the tray stays one race's catalogue.
        var uinfo = SurfaceBuildingDatabase.Get(t);
        if (uinfo != null && uinfo.requiredSpecies >= 0 && uinfo.requiredSpecies != SpeciesManager.CurrentIndex) return false;
        // ...and a type the player's race never builds (SpeciesEconomy profile, e.g. no Sylvan Combustion Plant).
        if (!SpeciesEconomy.Available(t)) return false;
        // ...and a Pre-Space Age plant for a space-age empire (2026-12-18), Dev Mode included.
        if (!SurfaceBuildingDatabase.EraAllows(uinfo)) return false;
        if (GameMode.DevMode || b == null) return true;
        if (t == SurfaceBuildingType.Habitat) return !HasCapitol(b);
        if (t == SurfaceBuildingType.MagmaForge) return GeothermalMap.Active(b);
        if (t == SurfaceBuildingType.CityBlock) return HasCapitol(b);
        // No geothermal activity at all (no plates, no hotspots): the plant is not offered (2026-12-09).
        // The world-level test, not the survey-locked index, so the tray does not change as surveys land.
        if (t == SurfaceBuildingType.GeothermalPlant) return GeothermalMap.Active(b);
        return true;
    }

    /// Is this the new game's founding capitol, on the world being founded? Free, and allowed on a world
    /// nobody lives on yet. See HomeworldOnboarding.
    static bool Founding(CelestialBody b, SurfaceBuildingType t)
        => t == SurfaceBuildingType.PlanetCapitol && HomeworldOnboarding.AwaitingCapitol(b);

    public static bool CanPlace(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation, out string why)
        => CanPlace(b, t, x, y, rotation, out why, false);

    /// As above, with the option to skip the "a relay must start from power" gate.
    ///
    /// Exactly one caller passes true: the node-chain drag, which is committing a RUN of pylons where
    /// each is supplied by the one before it. Those pylons do not exist yet, so the live grid cannot
    /// answer for them and the chain has to vouch for itself (see PlanetViewWindow's CommitDraw). Every
    /// other gate still applies — the exemption is narrow on purpose, because a general "skip the
    /// checks" flag is how a placement path quietly stops enforcing anything.
    public static bool CanPlace(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation,
                                out string why, bool ignoreNodePower)
    {
        why = null;
        var info = SurfaceBuildingDatabase.Get(t);

        // EVERY "may this kind of thing be built on this world at all" gate — ownership, survey,
        // settlement (with the landing and founding exceptions), tech, uniqueness (queued jobs included),
        // the grown and upgraded-into classes, a second shipyard, solar under a thick sky — lives in
        // CanPlaceType, and is asked from here rather than copied. This method used to carry its own copy
        // of all of them, and the copy had already drifted: it lacked the solar gate, so a fixed-footprint
        // path and a drawn one could give the same player two different answers about the same building.
        if (!CanPlaceType(b, t, out why)) return false;

        // Still needed below: the founding capitol is free.
        bool founding = Founding(b, t);

        // A CUBE-SPHERE FACE EDGE (2026-12-18): a footprint stays on one face (SphereGrid.FootprintFits).
        if (b.surface != null && !SurfGrid.ShapeFits(b.surface, x, y, SurfaceBuildingDatabase.CellsOf(t, rotation)))
        { why = SurfGrid.FaceEdgeWhy; return false; }

        // A RELAY HAS TO START FROM POWER. Checked here, per placement, rather than in CanPlaceType,
        // because unlike every other gate in that method this one is about the SPOT rather than about
        // the world: a node is perfectly buildable on this planet, just not in that particular desert.
        // See PowerGrid.CanPlantNodeAt.
        if (t == SurfaceBuildingType.PowerNode && !ignoreNodePower && !GameMode.DevMode &&
            !PowerGrid.CanPlantNodeAt(b, SurfaceBuildingDatabase.Footprint(t, x, y, rotation), out why))
            return false;

        var occupied = Occupied(b);

        // Ground a QUEUED job is holding is not free either, even though nothing stands on it yet.
        // `Occupied` only knows about buildings that exist, which is the right answer for it and the
        // wrong one here: a half-built factory's site is spoken for. Without this a fixed-footprint
        // structure — a spaceport, a shipyard — could be dropped straight on top of a construction site,
        // and the drawn building underneath it would reach completion, find its ground taken and refund
        // itself. The player would have watched a build run to 100% and then evaporate.
        var pending = SurfaceBuildQueue.PendingCells(b);

        var foot = SurfaceBuildingDatabase.Footprint(t, x, y, rotation);
        foreach (var c in foot)
        {
            if (!CellBuildable(b, info, c.x, c.y, out why)) return false;
            if (occupied.Contains(c)) { why = "something is already built here"; return false; }
            if (pending.Contains(c)) { why = "another project is already going up here"; return false; }
        }

        // WATER (2026-12-09, WaterSupply): a drinking species' city seats must stand near a lake or coast,
        // a Desalination Plant must touch the open sea, a Hydro Pump must be near a lake or river. About the
        // footprint's NEIGHBOURS, so here rather than in the per-cell test.
        if (!GameMode.DevMode && !WaterSupply.SiteOk(b, t, foot, founding, out why)) return false;

        // SITING REQUIREMENT, and it is now a BACKSTOP rather than the gate. CellBuildable above already
        // refused every cell that is not on highlighted ground, and the highlight floor (70%) is above
        // every minIndex any class declares — so on a legal footprint this cannot fire.
        //
        // Kept because it is the check that can still say something the per-cell one cannot: that the
        // WHOLE WORLD is too poor for this class, which is a fact about the planet rather than about the
        // tile, and is the difference between "move it a bit" and "not here, go and find somewhere else".
        if (info.minIndex > 0f && info.index != SurfaceIndexKind.None && !GameMode.DevMode)
        {
            float here = EfficiencyAt(b, t, x, y, rotation);
            if (here < info.minIndex)
            {
                // 2026-12-14 Index 2.0: in multipliers, and an absent index named as absent.
                why = Index2.Exists(b, info.index)
                    ? $"{SurfaceIndex.Name(info.index)} only {Index2.Format(Index2.Mult(info.index, here))} here. Try the highlighted sites."
                    : $"{Index2.AbsentText(b, info.index)}. Look for a world that highlights this index.";
                return false;
            }
        }

        int m = ColonyManager.DiscCost(info.costMetal), e = ColonyManager.DiscCost(info.costEnergy);
        var kind = SpeciesCosts.KindForTiles(foot.Count);   // a Sylvan pays a large building in more metal
        if (!GameMode.DevMode && !founding && !PlayerEconomy.CanAfford(m, e, kind)) { why = ShortfallText(m, e, kind); return false; }
        return true;
    }

    // ============================================================================================
    // THE ANSWERS THE BUILD UI ASKS BEFORE ANYTHING IS DRAWN
    //
    // CanPlace tests a type's AUTHORED footprint at an origin, which is the right question for a fixed
    // structure and the wrong one for everything the player draws: a farm's authored shape is a 2x3, so
    // asking CanPlace about a farm at the cursor refused a perfectly good single tile whenever the 2x3
    // beside it clipped water — and quoted that refusal as the reason. These answer for the cell the
    // cursor is actually on, with the cost of the SMALLEST legal building of the class.
    // ============================================================================================

    /// What the smallest legal building of this class costs. A fixed structure's authored cost is for the
    /// whole structure; a drawn class pays for its minimum tile count on the BuildScaling curve, so a
    /// square reactor's card quotes the 2x2 it must be, not the price of one tile it can never be.
    public static void MinimumCost(SurfaceBuildingInfo info, out int metal, out int energy)
    {
        metal = energy = 0;
        if (info == null) return;
        float mult = info.drawMode == BuildDrawMode.Fixed ? 1f : BuildScaling.CostMultiplier(Mathf.Max(1, info.minTiles));
        metal = Mathf.RoundToInt(ColonyManager.DiscCost(info.costMetal) * mult);
        energy = Mathf.RoundToInt(ColonyManager.DiscCost(info.costEnergy) * mult);
    }

    /// Could a drawn building of this class START on this cell? The cursor's question while one is held.
    public static bool CanStartAt(CelestialBody b, SurfaceBuildingType t, Vector2Int c, out string why)
    {
        if (!CanPlaceType(b, t, out why)) return false;
        var info = SurfaceBuildingDatabase.Get(t);
        if (!CellBuildable(b, info, c.x, c.y, out why)) return false;
        if (At(b, c.x, c.y) != null) { why = "something is already built here"; return false; }
        if (SurfaceBuildQueue.JobAt(b, c.x, c.y) != null) { why = "another project is already going up here"; return false; }

        // The relay rule is about the spot, exactly as in CanPlace.
        if (t == SurfaceBuildingType.PowerNode && !GameMode.DevMode &&
            !PowerGrid.CanPlantNodeAt(b, new[] { c }, out why))
            return false;

        if (!GameMode.DevMode && !Founding(b, t))
        {
            MinimumCost(info, out int m, out int e);
            string short_ = ShortfallText(m, e, SpeciesCosts.KindFor(info));
            if (short_ != null) { why = short_; return false; }
        }
        return true;
    }

    /// "need 120 metal (have 86)" — the shortfall as have-versus-need, or null when the empire can pay.
    ///
    /// Only the resources actually short are named, and a price above the storage CEILING says so: no
    /// amount of waiting reaches a number the warehouses cannot hold, and "need 3,400 metal" alone would
    /// send the player off to wait for it.
    ///
    /// Prices are AUTHORED (metal, energy); the wording is in what the player's species actually pays
    /// (SpeciesCosts — a Sylvan is short of food, not of the metal it no longer spends). `kind` is what is
    /// being bought (an ordinary building unless said otherwise).
    public static string ShortfallText(int metal, int energy, CostKind kind = CostKind.Building)
        => SpeciesCosts.Shortfall(metal, energy, kind);

    /// What the grid will do to a building that needs it, sited on these cells — or null when there is
    /// nothing to warn about. Not a refusal: an off-grid consumer is a poor building, not an illegal one
    /// (PowerGrid.UnpoweredFactor), so this is said beside the verdict rather than instead of it.
    public static string PowerWarning(CelestialBody b, SurfaceBuildingInfo info, IEnumerable<Vector2Int> cells)
    {
        if (b == null || info == null || cells == null) return null;
        if (info.powerDraw <= 0f && info.powerStorage <= 0f) return null;
        var net = PowerGrid.NetForCells(b, cells);
        if (net == null)
            return info.powerDraw > 0f
                ? $"no power reaches here — it runs at {PowerGrid.UnpoweredFactor * 100f:F0}% until a grid does (build a plant nearby, or chain Power Nodes to it)"
                : "no power reaches here — it banks nothing until a grid does";
        if (net.Dead)
            return $"Grid {net.index} here has no plant on it — build one, or it runs at {PowerGrid.UnpoweredFactor * 100f:F0}%";
        return null;
    }

    /// What a structure would actually PRODUCE at this spot, per second, at tech level 1 — the number
    /// the hover readout quotes. Distinct from the index: the index is the ground, this is the payoff.
    public static string PredictedYield(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        // 2026-12-14 Index 2.0: the figures are what the tick will pay — the authored rate x the index's
        // base x this footprint's multiplier (Index2.SitingYield, as PlacedBuilding.OutputMult applies it)
        // x the race's ground (RaceResources.GroundMultAt, as SurfaceOutput applies it). The two factors
        // themselves are printed as separate lines by Index2.SiteText, beside this, never inside it.
        var cells = SurfaceBuildingDatabase.Footprint(t, x, y, rotation);
        float site = Index2.SitingYield(info.index, EfficiencyAt(b, t, x, y, rotation));
        // The ground scales metal, water, research and power only (never growth or Industry), as SurfaceOutput.
        float eff = site * (RaceResources.Produces(info) ? RaceResources.GroundMultAt(b, cells) : 1f);

        var parts = new List<string>();
        // Symbol + number (ResourceIcons, 2026-12-09) — this string is only ever shown in TMP text.
        if (info.metalPerSec > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Metal)}{info.metalPerSec * eff * TechEffects.OreYieldMult:0.00}/s");
        if (info.energyPerSec > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Energy)}{info.energyPerSec * eff:0.00}/s");
        if (info.waterPerSec > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Water)}{info.waterPerSec * eff:0.00}/s");
        if (info.researchPerSec > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Research)}{info.researchPerSec * eff:0.00}/s ({ResearchMixText(info)})");
        if (info.popGrowthPerSec > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Population)}{info.popGrowthPerSec * site:0.0}/s growth");
        if (info.storageCapacity > 0f) parts.Add($"{ResourceIcons.Tag(ResourceKind.Storage)}+{info.storageCapacity:0}");
        if (t == SurfaceBuildingType.Factory)
            parts.Add($"{ResourceIcons.Tag(ResourceKind.Industry)}{Industry.PerFactory * site:0.0} (+{Industry.PerFactory * site * Industry.SpeedPerPoint * 100f:0}% build speed)");

        // Power, from the placing player's point of view: what it will feed the grid, what it will take
        // out of it, and how far it will carry it. Quoted here rather than only on the card because
        // this is the readout under the cursor, and "will this reach?" is a question about a SPOT.
        //
        // The lookup walks the whole FOOTPRINT, exactly as the real connection rule does. Asking about
        // the origin cell alone would tell you "no grid here" for a four-tile plant whose origin sits
        // one tile off the light — and then power it fully the moment you placed it anyway.
        // Only if it actually PROJECTS. powerRange survives on classes that no longer light anything
        // beyond their own footprint, and quoting "lights 3 tiles" for a switchyard that lights none
        // would be the card contradicting the map.
        if (PowerGrid.Projects(info)) parts.Add($"lights {info.powerRange:0.#} tiles");

        // Synergy and the power ROUTE (lit directly, via N adjacent buildings, or too far) — the same
        // functions the economy and the building card use (SurfaceSynergy, PowerGrid.ProspectFor), so
        // "+25% from adjacent Mine" here is what the tick will pay.
        string syn = SurfaceSynergy.PreviewText(b, t, cells);
        if (syn != null) parts.Add(syn);
        // The player's race's take on this ground (2026-12-14, RaceResources) is no longer a part of this
        // line: it is in the figures above, and Index2.SiteText prints it as its own line next to the index
        // multiplier, so the two factors read separately and neither is counted twice (Index 2.0).
        string route = PowerGrid.ProspectText(b, info, cells, cells.Count, false);
        if (route != null) parts.Add(route);

        if (parts.Count == 0) return "no direct output";
        return string.Join(" · ", parts);
    }

    /// How well a structure would perform here: the average of its driving index across its footprint.
    /// This is the number the whole placement puzzle is about, so the UI shows it live under the ghost.
    public static float EfficiencyAt(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        if (info.index == SurfaceIndexKind.None) return 1f;   // terrain-agnostic: always full output

        var cells = SurfaceBuildingDatabase.Footprint(t, x, y, rotation);
        if (cells.Count == 0) return 0f;
        float sum = 0f;
        foreach (var c in cells) sum += SurfaceIndex.Productive(info.index, SurfaceIndex.Get(b, info.index, c.x, c.y));
        return Mathf.Clamp01(sum / cells.Count);
    }

    // ---- Mutation ----
    public static bool Place(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation)
    {
        if (!CanPlace(b, t, x, y, rotation, out _)) return false;
        var info = SurfaceBuildingDatabase.Get(t);

        int m = ColonyManager.DiscCost(info.costMetal), e = ColonyManager.DiscCost(info.costEnergy);
        // The founding capitol is free — it is the civilisation's seat, not a purchase.
        if (!GameMode.DevMode && !Founding(b, t) && !PlayerEconomy.SpendAt(m, e, SpeciesCosts.KindForTiles(info.Cells), b, new Vector2Int(x, y), null)) return false;   // 2026-12-14: drawn from the nearest city first

        if (b.placedBuildings == null) b.placedBuildings = new List<PlacedBuilding>();
        float eff = EfficiencyAt(b, t, x, y, rotation);
        b.placedBuildings.Add(new PlacedBuilding { type = (int)t, x = x, y = y, rotation = rotation, efficiency = eff });
        PowerGrid.Invalidate();   // this may have just joined two grids into one

        // Mark the ground so the terrain viewer and anything else reading `occupied` agrees with us.
        foreach (var c in SurfaceBuildingDatabase.Footprint(t, x, y, rotation))
            if (InBounds(b, c.x, c.y)) b.surface.tiles[c.x, c.y].occupied = true;

        SyncFacilityTiers(b);

        SimpleAudio.Instance?.PlayClick();
        return true;
    }

    // ============================================================================================
    // A WORLD'S SHIPYARD AND LABORATORY TIERS ARE PROPERTIES OF WHAT IS STANDING ON IT
    //
    // `shipyardLevel` and `researchCenterLevel` are read all over the game — build power, research
    // capacity, which hulls may be laid down, how many ore samples a world can study. They used to be
    // raised by an ABSTRACT facility: a word added to a list by a button, with nothing on the map. That
    // whole system is gone (see the note in Building.cs), so the tiers now follow the structures.
    //
    // ONE PLACE, not four. Place, place-drawn, upgrade and demolish each used to raise or clear the yard
    // tier by hand, and a fifth call site that forgot would leave a world claiming a shipyard it no
    // longer has. This is that one place, and it now covers the laboratory too.
    //
    // ---- THE TWO LADDERS ARE NOT THE SAME LADDER, and this must not conflate them ----
    //
    // A PlacedBuilding's `level` runs 1..3 (PlacedBuilding.MaxLevel) and is the STRUCTURE's tech tier.
    // A world's shipyardLevel runs 1..5 (Colony.MaxShipyardLevel) and is the FACILITY's tier, upgraded
    // from the Orbit tab through ColonyManager's own cost table. Copying one into the other would cap a
    // level-5 yard at 3 and silently delete two upgrades the player paid for.
    //
    // So the rule is deliberately weak in one direction and strong in the other:
    //   A STRUCTURE EXISTS  -> the world has at least tier 1, and at least the structure's own tier.
    //                          Never lowered, so the facility ladder above 3 is untouched.
    //   THE LAST ONE GOES   -> the tier is cleared, but only on a world whose tier came from a structure
    //                          in the first place (see hadSurfaceFacility). A save written before these
    //                          buildings existed carries the numbers and no structures, and clearing
    //                          strictly from the map would strip the capital of both on load.
    // ============================================================================================
    public static void SyncFacilityTiers(CelestialBody b)
    {
        if (b == null) return;

        int yard = 0, lab = 0;
        foreach (var p in On(b))
        {
            if (p.Type == SurfaceBuildingType.SurfaceShipyard) yard = Mathf.Max(yard, p.level);
            if (p.Type == SurfaceBuildingType.ResearchCenter) lab = Mathf.Max(lab, p.level);
            // A RESEARCH LAB CARRIES THE FACILITY TOO, at tier 1 and no higher whatever its structure
            // level. A capital now opens with a Lab rather than a campus, and without this the world
            // would claim a laboratory tier with nothing on the map answering for it — so demolishing
            // the Lab would leave the tier standing forever, which is the exact bug the "last one goes"
            // rule below exists to prevent.
            else if (p.Type == SurfaceBuildingType.ResearchOutpost) lab = Mathf.Max(lab, 1);
        }

        int wasYard = b.shipyardLevel, wasLab = b.researchCenterLevel;

        if (yard > 0)
        {
            b.shipyardLevel = Mathf.Clamp(Mathf.Max(b.shipyardLevel, yard), 1, Colony.MaxShipyardLevel);
            NoteSurfaceFacility(b, SurfaceBuildingType.SurfaceShipyard);
        }
        else if (HadSurfaceFacility(b, SurfaceBuildingType.SurfaceShipyard)) b.shipyardLevel = 0;

        if (lab > 0)
        {
            b.researchCenterLevel = Mathf.Clamp(Mathf.Max(b.researchCenterLevel, lab), 1, Colony.MaxResearchCenterLevel);
            NoteSurfaceFacility(b, SurfaceBuildingType.ResearchCenter);
        }
        else if (HadSurfaceFacility(b, SurfaceBuildingType.ResearchCenter)) b.researchCenterLevel = 0;

        if (b.shipyardLevel != wasYard) UnitManager.Instance?.NotifyBuildChanged();
        if (b.researchCenterLevel != wasLab) TechManager.NotifyChanged();
    }

    // Worlds whose tier came from a structure they have since lost. Without this the "leave a declared
    // tier alone" rule above would also leave a DEMOLISHED one alone, and tearing a shipyard down would
    // keep its build power in the empire pool forever.
    //
    // A HashSet rather than a field on CelestialBody: it is a fact about this session's edits, not about
    // what the world is, and adding a serialized field to the most over-subscribed type in the project
    // to record "you used to have a shipyard here" is not worth a save-format change. A world missing
    // from it on load simply keeps whatever tier the save recorded, which is the correct answer.
    static readonly HashSet<(CelestialBody, SurfaceBuildingType)> hadSurfaceFacility
        = new HashSet<(CelestialBody, SurfaceBuildingType)>();

    static bool HadSurfaceFacility(CelestialBody b, SurfaceBuildingType t)
        => hadSurfaceFacility.Contains((b, t));

    static void NoteSurfaceFacility(CelestialBody b, SurfaceBuildingType t)
    {
        if (t == SurfaceBuildingType.SurfaceShipyard || t == SurfaceBuildingType.ResearchCenter)
            hadSurfaceFacility.Add((b, t));
    }

    /// Drop the "used to have one" record. Called when the galaxy these worlds belong to is replaced.
    public static void ForgetFacilityHistory() => hadSurfaceFacility.Clear();

    // ============================================================================================
    // PLACE A DRAWN FOOTPRINT
    //
    // The completion half of a build job: the cells were painted by the player, validated and paid for
    // when the job was queued, and the building goes up now that the work is done. So no cost is taken
    // here — charging again at completion would charge twice for one building.
    //
    // Efficiency is averaged over the cells ACTUALLY drawn and locked in, exactly as it always was for
    // an authored footprint: a mine drawn across a rich seam pays forever, and one drawn across dead
    // rock is a permanent mistake. Drawing does not change that rule, it just lets the player choose
    // which ground the rule applies to.
    // ============================================================================================
    public static PlacedBuilding PlaceDrawn(CelestialBody b, SurfaceBuildingType t, List<Vector2Int> cells)
    {
        if (b?.surface == null || cells == null || cells.Count == 0) return null;

        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null) return null;

        // Across a cube face edge: one piece per face, all-or-nothing (as SurfaceBuildQueue.Enqueue).
        if (!SurfGrid.OneFace(b.surface, cells))
        {
            var pieces = SurfGrid.SplitByFace(b.surface, cells);
            var occ = Occupied(b);
            foreach (var piece in pieces)
                foreach (var c in piece)
                    if (!InBounds(b, c.x, c.y) || !CellBuildable(b, info, c.x, c.y, out _) || occ.Contains(c)) return null;
            PlacedBuilding first = null;
            foreach (var piece in pieces) { var p1 = PlaceDrawn(b, t, piece); if (first == null) first = p1; }
            return first;
        }

        // Re-checked at COMPLETION, not just at queue time. A build takes real time, and the ground can
        // change underneath it — another building finishing on the same tiles, an earthquake, a
        // terraforming project flooding the site. Refusing here is better than two buildings on one cell.
        var occupied = Occupied(b);
        foreach (var c in cells)
        {
            if (!InBounds(b, c.x, c.y)) return null;
            if (!CellBuildable(b, info, c.x, c.y, out _)) return null;
            if (occupied.Contains(c)) return null;
        }
        // One cube face only (the drawn counterpart of CanPlace's face-edge rule).
        if (!SurfGrid.OneFace(b.surface, cells)) return null;

        if (b.placedBuildings == null) b.placedBuildings = new List<PlacedBuilding>();

        // A building that does not CARE about terrain is fully efficient anywhere — the same guard
        // EfficiencyAt carries. Without it every index-agnostic class (habitat, factory, spaceport,
        // storage, shipyard, and every reactor) would be born at efficiency 0 and produce nothing
        // forever, because efficiency is locked in at placement. A fusion reactor lighting a grid with
        // zero generation is the kind of bug that reads as "the power system is broken".
        float eff = 1f;
        if (info.index != SurfaceIndexKind.None)
        {
            float sum = 0f;
            foreach (var c in cells) sum += SurfaceIndex.Productive(info.index, SurfaceIndex.Get(b, info.index, c.x, c.y));
            eff = Mathf.Clamp01(cells.Count > 0 ? sum / cells.Count : 0f);
        }

        var p = new PlacedBuilding { type = (int)t, rotation = 0, efficiency = eff };
        p.SetDrawnShape(cells);
        b.placedBuildings.Add(p);

        PowerGrid.Invalidate();      // this may have just joined two grids into one
        SurfaceLabor.Invalidate();   // ...and it may have just added to the workforce

        foreach (var c in cells)
            if (InBounds(b, c.x, c.y)) b.surface.tiles[c.x, c.y].occupied = true;

        SyncFacilityTiers(b);

        return p;
    }

    // ============================================================================================
    // TWO OF THE SAME THING, TOUCHING, ARE ONE THING
    //
    // Draw a farm onto the edge of a farm and you have one farm, not two farms that happen to be
    // adjacent. That is the rule, and it is worth being precise about why it is a rule rather than a
    // convenience.
    //
    // WITHOUT IT the surface fills up with records. A player who extends their farmland four times ends
    // up with five PlacedBuildings, five entries in the built-here list, five efficiency figures to read
    // and compare, five things to select, and five separate applications of every per-building rule the
    // game has. The map shows one continuous field and the data says five farms. Every future feature
    // that asks a question about "a building" — an adjacency bonus, an upkeep, a worker requirement —
    // then has to decide which of those five it means, and there is no right answer.
    //
    // WITH IT, "one building" means what it looks like on the map, and extending is a first-class action
    // rather than a workaround.
    //
    // ---- WHAT MERGING ACTUALLY DOES TO THE NUMBERS ----
    //
    // EFFICIENCY IS AREA-WEIGHTED, not averaged and not replaced. A twenty-tile farm at 80% that gains
    // two tiles of 20% ground should barely move (to ~74%), and a two-tile farm at 80% that gains twenty
    // tiles of 20% ground should collapse (to ~25%). A plain average of the two figures gives 50% in
    // both cases, which is wrong in opposite directions and would make extending a good building onto
    // poor ground a catastrophe while extending a bad one onto good ground a free fix.
    //
    // THE LEVEL AND CONDITION ARE THE SURVIVOR'S. New tiles join an existing structure; they do not
    // upgrade it and they do not repair it. A level-3 farm that grows stays level 3.
    //
    // CHAIN MERGES ARE HANDLED. A drawn strip can bridge two standing farms that were not touching each
    // other, and then all three are one building — so this absorbs EVERY same-type neighbour of the
    // final shape, not just the one the player was aiming at.
    // ============================================================================================

    /// Every standing building of type `t` that touches any of `cells` edge-to-edge.
    public static List<PlacedBuilding> AdjacentSameType(CelestialBody b, SurfaceBuildingType t,
                                                        IEnumerable<Vector2Int> cells)
    {
        var found = new List<PlacedBuilding>();
        if (b == null || cells == null) return found;

        // The neighbourhood of the drawn shape, built once. Asking "is any cell of that building next to
        // any cell of my shape" the other way round is O(shape x building) per building; this is O(shape)
        // once and then O(building) per building.
        // On a cube-sphere only neighbours on the same face count, so a merge never straddles a seam.
        var near = new HashSet<Vector2Int>();
        var surf = b.surface;
        foreach (var c in cells)
            for (int k = 0; k < 4; k++) near.Add(SurfGrid.NbSameFace(surf, c, k));

        foreach (var p in On(b))
        {
            if (p.Type != t) continue;
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
                if (near.Contains(c)) { found.Add(p); break; }
        }
        return found;
    }

    /// Can this class merge at all?
    ///
    /// ONLY FREE-DRAWN CLASSES, which is a stronger rule than it first looks and is forced by the shape
    /// families. A merged footprint is the union of two shapes, and a union is not generally a member of
    /// the family either of them belonged to:
    ///
    ///   SQUARE      a 3x3 reactor with two tiles stuck on the side is not a square. Offering the merge
    ///               would mean either breaking the class's own shape rule or refusing the extension
    ///               after the player had drawn it — and "you may extend this, but only in ways that
    ///               happen to remain a perfect square" is not a rule anyone can hold in their head.
    ///   RECTANGLE   the same, for the same reason.
    ///   FIXED       a 3x3 spaceport that is now 3x3 plus a lump is not a spaceport.
    ///   NODECHAIN   a pylon is a mast. Two pylons side by side are two relays, and fusing them into one
    ///               two-tile relay would silently halve a chain's node count and its reach.
    ///
    /// Free is exactly the family with no shape constraint beyond "one connected piece", which a union
    /// of two touching connected pieces always is. So the merge is closed over Free and over nothing
    /// else — and Free is the resource-generator case the whole extend-your-farm idea is about anyway.
    ///
    /// The GROWN settlements are excluded separately: CityGrowth places them one at a time and fusing
    /// them would turn a spreading town into a single enormous "Settlement" record whose next growth
    /// tick has nothing recognisable to upgrade. The unique classes, because there is only ever one.
    public static bool CanMerge(SurfaceBuildingType t)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null) return false;
        if (info.uniquePerWorld) return false;
        if (info.drawMode != BuildDrawMode.Free) return false;
        if (CityGrowth.IsSettlement(t)) return false;
        return true;
    }

    /// Fold `cells` — and every same-type building they touch — into one structure, and return it.
    ///
    /// `into` is the building the player aimed at, if they were expanding a specific one; null lets the
    /// adjacency search pick. Either way the SURVIVOR is the largest participant, so the merged building
    /// keeps the identity of the thing that most of it already was.
    public static PlacedBuilding AbsorbInto(CelestialBody b, SurfaceBuildingType t,
                                            List<Vector2Int> cells, PlacedBuilding into)
    {
        if (b?.surface == null || cells == null || cells.Count == 0) return null;

        var neighbours = AdjacentSameType(b, t, cells);

        // The building the player was pointing at counts even if the final shape drifted away from it —
        // but only if it is still standing and really is adjacent, which AdjacentSameType has just
        // decided. A stale `into` (demolished mid-build) simply drops out here.
        if (into != null && !neighbours.Contains(into)) into = null;

        if (neighbours.Count == 0) return null;   // nothing to merge with; caller places a new building

        // The survivor: the biggest, so the merged record inherits the identity of the bulk of itself.
        // Ties broken by the first in the list, which is stable because On(b) is a stable list.
        PlacedBuilding keep = into;
        foreach (var p in neighbours)
            if (keep == null || p.TileCount > keep.TileCount) keep = p;

        // ---- Gather every cell the merged building will occupy ----
        var merged = new List<Vector2Int>();
        var seen = new HashSet<Vector2Int>();

        // The survivor's own cells first, so its origin stays its origin (SetDrawnShape takes the first
        // cell as the origin, and everything that draws a marker or reads a position uses it).
        foreach (var c in SurfaceBuildingDatabase.Footprint(keep))
            if (seen.Add(c)) merged.Add(c);

        // Area-weighted efficiency, accumulated as (efficiency x tiles) over every participant.
        float effWeighted = keep.efficiency * keep.TileCount;
        int effTiles = keep.TileCount;

        foreach (var p in neighbours)
        {
            if (p == keep) continue;
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
                if (seen.Add(c)) merged.Add(c);
            effWeighted += p.efficiency * p.TileCount;
            effTiles += p.TileCount;

            // BANKED CHARGE MOVES WITH THE TILES. Two capacitor banks merging into one is the same
            // hardware in the same place — deleting the absorbed one's charge would mean a player who
            // joined up their bank storage watched a chunk of their reserve vanish for tidying. Clamped
            // below, because the survivor's capacity may be smaller than the sum of the two banks.
            keep.stored += p.stored;

            b.placedBuildings.Remove(p);
        }

        // The newly drawn cells, with their own efficiency read from the ground they sit on.
        var info = SurfaceBuildingDatabase.Get(t);
        float newEff = 1f;
        if (info.index != SurfaceIndexKind.None)
        {
            float sum = 0f;
            foreach (var c in cells) sum += SurfaceIndex.Productive(info.index, SurfaceIndex.Get(b, info.index, c.x, c.y));
            newEff = Mathf.Clamp01(sum / cells.Count);
        }

        int added = 0;
        foreach (var c in cells) if (seen.Add(c)) { merged.Add(c); added++; }
        effWeighted += newEff * added;
        effTiles += added;

        keep.SetDrawnShape(merged);
        keep.efficiency = effTiles > 0 ? Mathf.Clamp01(effWeighted / effTiles) : keep.efficiency;

        // The charge carried over from absorbed banks, capped at what the survivor can actually hold.
        // (Zero for everything that is not a capacitor, so this is a no-op for every other class.)
        float cap = keep.Info.powerStorage * keep.LevelMult;
        if (keep.stored > cap) keep.stored = cap;

        foreach (var c in merged)
            if (InBounds(b, c.x, c.y)) b.surface.tiles[c.x, c.y].occupied = true;

        // The merged building is bigger, so it generates, draws and reaches differently — and the
        // buildings that were absorbed are gone, which on its own can change the grid's topology.
        PowerGrid.Invalidate();
        SurfaceLabor.Invalidate();
        SyncFacilityTiers(b);

        // The selection may have been pointing at one of the records that no longer exists.
        SurfaceSelection.Validate();

        return keep;
    }

    /// Where a NEW building of this type could be grown onto something already standing.
    ///
    /// Every empty, buildable cell touching a same-type structure — the "you may extend this one instead
    /// of starting another" highlight that appears the moment a class is picked in the build tray. It is
    /// the same question Placement Mode's guidance grids answer once you have started drawing, asked
    /// before you have started.
    public static HashSet<Vector2Int> ExpansionSites(CelestialBody b, SurfaceBuildingType t)
    {
        var sites = new HashSet<Vector2Int>();
        if (b?.surface == null || !CanMerge(t)) return sites;

        var info = SurfaceBuildingDatabase.Get(t);
        var occupied = Occupied(b);
        var pending = SurfaceBuildQueue.PendingCells(b);

        foreach (var p in On(b))
        {
            if (p.Type != t) continue;
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
                for (int k = 0; k < 4; k++)   // same face only on a cube: an extension may not cross a seam
                    TryExpansionSite(b, info, SurfGrid.NbSameFace(b.surface, c, k), occupied, pending, sites);
        }
        return sites;
    }

    static void TryExpansionSite(CelestialBody b, SurfaceBuildingInfo info, Vector2Int c,
                                 HashSet<Vector2Int> occupied, HashSet<Vector2Int> pending,
                                 HashSet<Vector2Int> into)
    {
        if (!InBounds(b, c.x, c.y)) return;
        if (occupied.Contains(c) || pending.Contains(c)) return;
        if (!CellBuildable(b, info, c.x, c.y, out _)) return;
        into.Add(c);
    }

    /// The standing building of type `t` that this cell would extend, or null.
    /// Used to turn a click on an expansion site into an expansion of the right structure.
    public static PlacedBuilding ExpansionTargetAt(CelestialBody b, SurfaceBuildingType t, Vector2Int cell)
    {
        if (!CanMerge(t)) return null;
        var touching = AdjacentSameType(b, t, new[] { cell });
        // The biggest, matching AbsorbInto's survivor rule — so the building the player is told they are
        // extending is the one the merge will actually keep.
        PlacedBuilding best = null;
        foreach (var p in touching) if (best == null || p.TileCount > best.TileCount) best = p;
        return best;
    }

    /// Place a structure with no cost and no checks. Used when the game itself puts something down —
    /// a colony ship grounding itself as the new colony's base.
    public static bool ForcePlace(CelestialBody b, SurfaceBuildingType t, int x, int y, int rotation)
    {
        if (b?.surface == null) return false;
        if (!SurfGrid.ShapeFits(b.surface, x, y, SurfaceBuildingDatabase.CellsOf(t, rotation))) return false;   // a cube face edge
        var occupied = Occupied(b);
        var info = SurfaceBuildingDatabase.Get(t);
        foreach (var c in SurfaceBuildingDatabase.Footprint(t, x, y, rotation))
        {
            if (!CellBuildable(b, info, c.x, c.y, out _)) return false;
            if (occupied.Contains(c)) return false;
        }

        if (b.placedBuildings == null) b.placedBuildings = new List<PlacedBuilding>();
        b.placedBuildings.Add(new PlacedBuilding
        { type = (int)t, x = x, y = y, rotation = rotation, efficiency = EfficiencyAt(b, t, x, y, rotation) });
        foreach (var c in SurfaceBuildingDatabase.Footprint(t, x, y, rotation))
            if (InBounds(b, c.x, c.y)) b.surface.tiles[c.x, c.y].occupied = true;
        PowerGrid.Invalidate();
        SyncFacilityTiers(b);
        return true;
    }

    /// Find somewhere a footprint fits, scanning outward from the middle of the map. Used to ground a
    /// colony ship somewhere sensible without asking the player to place it.
    public static bool FindSpot(CelestialBody b, SurfaceBuildingType t, out int fx, out int fy)
        => FindSpot(b, t, out fx, out fy, SpotRule.SiteRules);

    /// What FindSpot asks of a candidate beyond "dry, clear, legal ground" (2026-12-09).
    public enum SpotRule
    {
        Ground,        // only the per-cell rules — no water siting at all (the last-resort fallback)
        SiteRules,     // + WaterSupply.SiteOk, exactly as the player's own placement (the default)
        NearWater      // + a city seat must be near liquid water whoever is building (rivals' preference)
    }

    /// A seat of government for a world the GAME is settling (an old save's missing capitol, a founded
    /// city, a rival's capital): near water if the world has any, anywhere it fits if not — a settled
    /// world without a seat has no power at all (see EnsureColonySeat), which is worse than a dry one.
    public static bool FindSeatSpot(CelestialBody b, SurfaceBuildingType t, out int fx, out int fy)
    {
        if (WaterSupply.AnySeatSite(b) && FindSpot(b, t, out fx, out fy, SpotRule.NearWater)) return true;
        return FindSpot(b, t, out fx, out fy, SpotRule.Ground);
    }

    public static bool FindSpot(CelestialBody b, SurfaceBuildingType t, out int fx, out int fy, SpotRule rule)
    {
        fx = fy = -1;
        if (b?.surface == null) return false;
        var info = SurfaceBuildingDatabase.Get(t);
        var occupied = Occupied(b);
        int w = b.surface.width, h = b.surface.height;

        // Spiral-ish: try the centre first so a colony grows outward from its landing site.
        int cx = w / 2, cy = h / 2, rMax = Mathf.Max(w, h);

        // THE CITY LIMITS BOUND THE SEARCH (2026-12-13). A search that FAILS used to walk every ring out
        // to the full map width — ~1.6 million candidates on a big world, each allocating a footprint and
        // a "why not" string — and rival worlds (RivalFleets.Develop) run up to eight failing searches per
        // world every 18 days once their limits are full: the recurring half-second stall in the first
        // play-test's [Perf] log. With a seat on the world, nothing outside its limits can be built, so
        // spiral from the limits' middle over their bounding box only, and skip — without allocating —
        // any anchor so far outside that no footprint from it could reach in.
        bool limited = !GameMode.DevMode && info != null && !CapitalRange.Exempt(t) && CapitalRange.HasSeat(b);
        RectInt box = default;   // declared outside: `out var` inside && is not definitely assigned below
        bool boxed = limited && CapitalRange.LimitsBounds(b, out box);
        if (boxed)
        {
            cx = box.x + box.width / 2; cy = box.y + box.height / 2;
            rMax = Mathf.Max(box.width, box.height) / 2 + 2;
        }
        // 6: wider than any fixed footprint (2026-12-14: was softBand + 6; the soft band is gone).
        const float skipBeyond = 6f;

        // EACH CELL IS JUDGED ONCE (2026-12-15). A footprint of n cells overlaps n candidate anchors, so the
        // per-cell rules (terrain, index ground, occupancy, the limits' circles) ran n times per cell, on a
        // fresh footprint list each time — a rival world's failing searches still cost 80-1000 ms in the
        // second play-test's [Perf] log (Rival.BuildSearch). Cache the verdict per cell: 0 unknown, 1 ok, 2 no.
        var shape = SurfaceBuildingDatabase.CellsOf(t, 0);
        var verdict = new byte[w * h];
        var cells = new List<Vector2Int>(shape.Length);

        // A CUBE-SPHERE (2026-12-18): no east-west box and no flat rings. Candidates are the cells of the
        // city limits (CapitalRange.LimitsCells, which crosses face seams) or, with no limits, every cell
        // in rings outward over the ball (SurfGrid.Rings); each anchor's footprint must stay on its face.
        if (SphereGrid.IsCube(b.surface))
        {
            List<Vector2Int> cand = limited ? CapitalRange.LimitsCells(b) : null;
            if (cand == null)
            {
                cand = new List<Vector2Int>(w * h);
                SurfGrid.Rings(b.surface, Mathf.Clamp(cx, 0, w - 1), Mathf.Clamp(cy, 0, h - 1), w + h, cand);
            }
            for (int ci = 0; ci < cand.Count; ci++)
            {
                int x = cand[ci].x, y = cand[ci].y;
                if (!SurfGrid.ShapeFits(b.surface, x, y, shape)) continue;
                if (limited && CapitalRange.Excess(b, x, y) > skipBeyond) continue;
                if (SpotOk(b, info, t, rule, limited, occupied, shape, verdict, cells, x, y)) { fx = x; fy = y; return true; }
            }
            return false;
        }

        for (int r = 0; r < rMax; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;   // ring only
                    int x = cx + dx, y = cy + dy;
                    if (boxed) x = ((x % w) + w) % w;   // a box may cross the east-west seam (CapitalRange.LimitsBounds)
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    if (limited && CapitalRange.Excess(b, x, y) > skipBeyond) continue;
                    bool ok = true;
                    cells.Clear();
                    foreach (var o in shape)
                    {
                        int cxx = x + o.x, cyy = y + o.y;
                        if (cxx < 0 || cyy < 0 || cxx >= w || cyy >= h) { ok = false; break; }
                        int i = cyy * w + cxx;
                        if (verdict[i] == 0)
                        {
                            var c = new Vector2Int(cxx, cyy);
                            bool cellOk = CellBuildable(b, info, cxx, cyy, out _) && !occupied.Contains(c)
                                // INSIDE THE LIMITS ONLY (2026-12-14). The player may now build past them at a penalty,
                                // so CellBuildable no longer refuses there; the game's own placements (rivals, founding
                                // facilities, a seat's search) must not build at a penalty, so they ask here per cell.
                                && (!limited || CapitalRange.InsideLimits(b, info, cxx, cyy));
                            verdict[i] = cellOk ? (byte)1 : (byte)2;
                        }
                        if (verdict[i] != 1) { ok = false; break; }
                        cells.Add(new Vector2Int(cxx, cyy));
                    }
                    if (ok && rule == SpotRule.SiteRules && !GameMode.DevMode && !WaterSupply.SiteOk(b, t, cells, false, out _)) ok = false;
                    if (ok && rule == SpotRule.NearWater && WaterSupply.IsSeat(t) && !WaterSupply.SeatNearWater(b, cells)) ok = false;
                    if (ok) { fx = x; fy = y; return true; }
                }
        return false;
    }

    /// FindSpot's test of one anchor on a cube-sphere (the lat/long loop keeps its own inline copy, unchanged).
    /// The footprint is known to sit on one face, so x + o.x is a real neighbour there.
    static bool SpotOk(CelestialBody b, SurfaceBuildingInfo info, SurfaceBuildingType t, SpotRule rule, bool limited,
                       HashSet<Vector2Int> occupied, Vector2Int[] shape, byte[] verdict, List<Vector2Int> cells, int x, int y)
    {
        int w = b.surface.width, h = b.surface.height;
        cells.Clear();
        foreach (var o in shape)
        {
            int cxx = x + o.x, cyy = y + o.y;
            if (cxx < 0 || cyy < 0 || cxx >= w || cyy >= h) return false;
            int i = cyy * w + cxx;
            if (verdict[i] == 0)
            {
                var c = new Vector2Int(cxx, cyy);
                bool cellOk = CellBuildable(b, info, cxx, cyy, out _) && !occupied.Contains(c)
                    && (!limited || CapitalRange.InsideLimits(b, info, cxx, cyy));
                verdict[i] = cellOk ? (byte)1 : (byte)2;
            }
            if (verdict[i] != 1) return false;
            cells.Add(new Vector2Int(cxx, cyy));
        }
        if (rule == SpotRule.SiteRules && !GameMode.DevMode && !WaterSupply.SiteOk(b, t, cells, false, out _)) return false;
        if (rule == SpotRule.NearWater && WaterSupply.IsSeat(t) && !WaterSupply.SeatNearWater(b, cells)) return false;
        return true;
    }

    /// Make sure a settled world has its seat of government standing on the surface grid.
    ///
    /// A colony ship grounds itself into a Colony Ship Base when it settles a world, so worlds you
    /// colonise get one for free. TWO kinds of world never go through that path:
    ///
    ///   THE HOME WORLD — declared settled at generation (GalaxyGenerator), with people, a shipyard and
    ///                    a laboratory, but never a single structure on its surface grid.
    ///   OLD SAVES      — written before there was anything to place.
    ///
    /// That was harmless right up until the capitol started carrying the colony's founding reactor. Now
    /// a settled world with no seat is a settled world with NO POWER: every mine and factory on the
    /// empire's best world running at the unpowered floor, for reasons the player can't see and didn't
    /// cause. Hence an invariant rather than a fix in one place — "a settled world has a capitol" is
    /// true by construction, wherever the world came from.
    ///
    /// It places the CAPITOL, not a ship base: a world that has been settled since before the game
    /// began is an established world, not a landing site, and there is no grounded hull to represent.
    public static bool EnsureColonySeat(CelestialBody b)
    {
        if (b?.surface == null || !b.settled) return false;
        if (CountOf(b, SurfaceBuildingType.PlanetCapitol) > 0) return false;
        if (CountOf(b, SurfaceBuildingType.ColonyShipBase) > 0) return false;
        // 1) Near water if this world has any (WaterSupply), 2) on any clear dry ground if not — see
        // FindSeatSpot. The water rule is a PREFERENCE here, never a reason to fail: this runs on load.
        if (FindSeatSpot(b, SurfaceBuildingType.PlanetCapitol, out int x, out int y)
            && ForcePlace(b, SurfaceBuildingType.PlanetCapitol, x, y, 0)) return true;

        // 3) No clear ground at all — a world built out to the waterline, or an all-ocean world. Make room
        // rather than leave a settled world with no seat and so no founding reactor (2026-12-09).
        if (ClearSeatSite(b, SurfaceBuildingType.PlanetCapitol)) return true;

        // A rival's world is RivalFleets' to develop, and it retries on its own clock: nothing to report.
        if (b.owner != null && b.owner != FactionManager.Player) return false;

        // Truly impossible: not one 2x2 of map anywhere that is not held by a fixed structure or a job.
        Debug.LogWarning($"EnsureColonySeat: no room for a capitol on {b.name} even after clearing roads, fields and " +
                         $"housing — it will have no founding reactor, so its industry runs at the unpowered floor until a plant is built.");
        return false;
    }

    /// The last resort for a settled world that must have a seat (2026-12-09). Picks the 2x2 that costs
    /// least to take — fewest tiles of DRAWN buildings (fields, housing, mines: they lose only those
    /// tiles, via DemolishCells, so a big farm shrinks rather than vanishing) or single-tile pieces (roads,
    /// pylons, storage yards) in the way, with open water a last choice — clears it without refund (this is
    /// a repair, run on load before the stockpile is restored) and puts the seat down. Fixed structures
    /// (yards, labs, the seats themselves) and ground a queued job holds are never touched. On water, or on
    /// ground the per-cell rules would refuse, the record is placed directly: a seat standing in the
    /// shallows is a better answer than a colony with no power.
    static bool ClearSeatSite(CelestialBody b, SurfaceBuildingType t)
    {
        if (b?.surface == null || b.surface.tiles == null) return false;
        int w = b.surface.width, h = b.surface.height;
        var shape = SurfaceBuildingDatabase.CellsOf(t, 0);
        var owners = new Dictionary<Vector2Int, PlacedBuilding>();
        foreach (var p in On(b))
            foreach (var fc in SurfaceBuildingDatabase.Footprint(p)) owners[fc] = p;
        var pending = SurfaceBuildQueue.PendingCells(b);
        bool aquatic = AquaticBuilder(b);

        int bestCost = int.MaxValue, bx = -1, by = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int cost = 0;
                bool ok = SurfGrid.ShapeFits(b.surface, x, y, shape);   // one cube face (always true on lat/long)
                if (ok) foreach (var o in shape)
                {
                    int cx = x + o.x, cy = y + o.y;
                    if (cx >= w || cy >= h) { ok = false; break; }
                    var tile = b.surface.tiles[cx, cy];
                    if (tile == null) { ok = false; break; }
                    var cell = new Vector2Int(cx, cy);
                    if (pending.Contains(cell)) { ok = false; break; }
                    if (owners.TryGetValue(cell, out var occ))
                    {
                        if (!ClearableForSeat(occ)) { ok = false; break; }
                        cost += 1;
                    }
                    if (!aquatic && PlanetTerrainGenerator.IsWater(tile.type)) cost += 100;
                }
                if (ok && cost < bestCost) { bestCost = cost; bx = x; by = y; }
            }
        if (bx < 0) return false;

        var clear = new HashSet<Vector2Int>();
        foreach (var o in shape)
        {
            var at = new Vector2Int(bx + o.x, by + o.y);
            if (owners.ContainsKey(at)) clear.Add(at);
        }
        if (clear.Count > 0) DemolishCells(b, clear, refund: false);

        bool placed = ForcePlace(b, t, bx, by, 0);
        if (!placed)
        {
            if (b.placedBuildings == null) b.placedBuildings = new List<PlacedBuilding>();
            b.placedBuildings.Add(new PlacedBuilding { type = (int)t, x = bx, y = by, rotation = 0, efficiency = 1f });
            foreach (var o in shape) b.surface.tiles[bx + o.x, by + o.y].occupied = true;
            PowerGrid.Invalidate();
            SyncFacilityTiers(b);
        }
        Debug.Log($"EnsureColonySeat: {b.name} had no clear ground for its capitol; placed it at ({bx},{by})" +
                  (clear.Count > 0 ? $", clearing {clear.Count} tile(s) of roads/fields/housing" : "") +
                  (placed ? "." : " on ground the build rules would refuse (open water), so the colony keeps its power."));
        return true;
    }

    /// May the seat repair clear this building's tiles? Drawn classes (they lose only the tiles) and
    /// single-tile pieces; never a fixed multi-tile structure or another city seat.
    static bool ClearableForSeat(PlacedBuilding p)
    {
        var info = p?.Info;
        if (info == null || WaterSupply.IsSeat(p.Type)) return false;
        return info.drawMode != BuildDrawMode.Fixed || p.TileCount <= 1;
    }

    // ============================================================================================
    // A DECLARED FACILITY GETS A REAL BUILDING
    //
    // The same invariant EnsureColonySeat enforces for the seat of government, applied to the two
    // facilities that used to exist only as numbers. The home world is DECLARED to have a shipyard and a
    // laboratory at generation — that is what lets the player build a ship and research anything on turn
    // one — and until now neither had a structure anywhere on the map. You could not look at your
    // capital and see its yard, could not select it, could not lose it, and could not choose where it
    // sat. The Production tab said "Shipyard: Level 1" and that was the whole of it.
    //
    // So: if a world claims a tier and has no structure carrying it, put the structure down. This is not
    // a grant — it is the missing half of one that already happened — and from here on the world has a
    // building that can be selected, damaged and demolished like any other, which is the whole point.
    //
    // Also the repair path for every save written before this: an old capital loads with its numbers,
    // gets its yard and campus placed on the first spare ground, and from then on behaves like a world
    // that built them.
    //
    // THE WORLD'S TIER IS NOT TOUCHED. SyncFacilityTiers only ever raises it (see the note there, on why
    // the 1..3 structure ladder and the 1..5 facility ladder are not the same ladder), so a capital with
    // a level-4 yard gets a building for it and keeps the 4.
    public static void EnsureFoundingFacilities(CelestialBody b)
    {
        if (b?.surface == null || !b.settled) return;
        EnsureFacility(b, SurfaceBuildingType.SurfaceShipyard, b.shipyardLevel);

        // A RESEARCH LAB, NOT THE CAMPUS. The founding laboratory used to be a full Research Centre,
        // which is the biggest science building in the game and the one a world gets when it is
        // COMMITTED to research — a colony that has existed for a day owning one set the wrong opening
        // note, and left nothing for the player to build toward on their own capital. The Lab carries the
        // same tier-1 facility (see SyncFacilityTiers) so research still starts on turn one; it simply
        // produces what a field station produces, and the campus is now something you decide on.
        //
        // Only if there is no campus already — a loaded save whose capital DID build one keeps it, and
        // must not be handed a second laboratory on top.
        if (CountOf(b, SurfaceBuildingType.ResearchCenter) == 0)
            EnsureFacility(b, SurfaceBuildingType.ResearchOutpost, b.researchCenterLevel);
    }

    // ============================================================================================
    // THE STARTING CITY — a seat of government with something actually generating next to it
    //
    // A capital used to open as a capitol standing alone, running on the founding reactor built into it
    // and nothing else. That is a colony, not a city, and it taught the wrong first lesson: the whole
    // Electrical category, the grid, the reach rule and the pylon chain were things the player met later
    // by reading a tab, rather than things they woke up owning a working example of.
    //
    // So the capital is founded with a plant beside it, chosen by what the ground near it actually
    // offers — and choosing is the point, because the two candidates read two different index maps:
    //
    //   A STEAM TURBINE on nearby Hydro. Preferred, because it is the better plant (1.8/s against 1.0)
    //   and because water near a capital is the commonest case on a habitable world.
    //   A COMBUSTION PLANT on nearby Mineral. The fallback, and the right one on a dry world: something
    //   worth burning under a colony that has no water to raise steam with.
    //
    // If the plant lands outside the capitol's own reach, a chain of Power Nodes is laid between them —
    // so the player's first sight of their world includes a worked example of the one mechanic that
    // decides the shape of everything they build afterwards.
    //
    // EVERY SITE GOES THROUGH THE NORMAL RULES (CellBuildable, which now enforces the index highlight),
    // so the founding plant is sited on ground the player could have chosen themselves, at an efficiency
    // the map would have shown them. A world that offers neither hydro nor mineral ground near its
    // capital simply gets no plant, which is a true statement about that world rather than a failure.
    // ============================================================================================

    /// How far from the seat a founding plant may be sited. Beyond this it is not "the starting city"
    /// any more, it is an outpost the player did not ask for on the far side of the map.
    const int FoundingPlantRadius = 22;

    /// Tiles between pylons when wiring the plant back to the seat. Under the Power Node's own reach of
    /// 7, so consecutive masts light overlapping ground and are therefore one grid — which is the whole
    /// connection rule (see PowerGrid), not a margin for error.
    const int FoundingNodeStride = 5;

    public static void FoundStartingCity(CelestialBody b)
    {
        if (b?.surface == null || !b.settled) return;

        var seat = FirstOf(b, SurfaceBuildingType.PlanetCapitol) ?? FirstOf(b, SurfaceBuildingType.ColonyShipBase);
        if (seat == null) return;

        // Already generating? Then this world has been founded before, or the player has built since.
        foreach (var p in On(b))
            if (p.Info.energyPerSec > 0f && p.Type != SurfaceBuildingType.PlanetCapitol
                && p.Type != SurfaceBuildingType.ColonyShipBase) return;

        Vector2Int at = SeatCell(b, seat);

        // 2026-12-18: the Steam Turbine and Combustion Plant are Pre-Space Age now (SurfaceBuildingInfo.preSpaceAgeOnly):
        // a space-age founding gets a Hydro Plant on water ground, else a Fission Reactor (any ground; the starting
        // Fission Reactors tech). A Pre-Space Age founder keeps the old pair.
        PlacedBuilding plant;
        if (SurfaceBuildingDatabase.EraAllows(SurfaceBuildingType.SteamTurbine, b.owner))
            plant = TryFoundPlant(b, SurfaceBuildingType.SteamTurbine, at)
                 ?? (SpeciesEconomy.Available(SurfaceBuildingType.CombustionPlant)   // not for a race that won't burn (Sylvans)
                     ? TryFoundPlant(b, SurfaceBuildingType.CombustionPlant, at) : null);
        else
            plant = TryFoundPlant(b, SurfaceBuildingType.HydroPlant, at)
                 ?? TryFoundPlant(b, SurfaceBuildingType.FissionReactor, at);

        if (plant == null)
        {
            Debug.Log($"FoundStartingCity: {b.name} has no ground for a founding plant within {FoundingPlantRadius} " +
                      $"tiles of its capitol — it starts on the capitol's own reactor alone.");
            return;
        }

        WireToSeat(b, seat, plant);
    }

    /// Where the seat IS, for the purpose of measuring "near". The origin cell of a multi-tile footprint
    /// is a corner, so the centre of its cells is the honest answer — a 3x3 capitol's corner is a tile
    /// and a half from where the city actually is.
    static Vector2Int SeatCell(CelestialBody b, PlacedBuilding seat)
    {
        var cells = SurfaceBuildingDatabase.Footprint(seat);
        if (cells == null || cells.Count == 0) return new Vector2Int(seat.x, seat.y);
        // A cube footprint on two faces (an old save's): average on the ball, not in the atlas.
        if (!SurfGrid.OneFace(b.surface, cells))
        {
            Vector3 sum = Vector3.zero;
            foreach (var c in cells) if (InBounds(b, c.x, c.y)) sum += SphereGrid.CellDir(b.surface, c.x, c.y);
            return sum.sqrMagnitude > 1e-8f ? SphereGrid.CellAt(b.surface, sum) : new Vector2Int(seat.x, seat.y);
        }
        int sx = 0, sy = 0;
        foreach (var c in cells) { sx += c.x; sy += c.y; }
        return new Vector2Int(sx / cells.Count, sy / cells.Count);
    }

    /// Site and build one plant of this class as near the seat as its index allows, or null.
    static PlacedBuilding TryFoundPlant(CelestialBody b, SurfaceBuildingType t, Vector2Int near)
    {
        var cells = FindDrawnSite(b, t, near, FoundingPlantRadius);
        return cells == null ? null : PlaceDrawn(b, t, cells);
    }

    /// The smallest a founding building is drawn (see FindDrawnSite).
    const int FoundingSiteTiles = 2;

    /// The nearest legal patch of `minTiles` connected cells for a drawn class.
    ///
    /// Rings outward from `near` so the first hit is genuinely the closest, then grows a 4-connected
    /// blob from that cell by breadth-first search. Edge-to-edge growth rather than any-shape, because
    /// that is the rule the player's own brush follows (BuildPlacement) — a founding building the player
    /// could not have drawn themselves would be a special case standing on their map forever.
    static List<Vector2Int> FindDrawnSite(CelestialBody b, SurfaceBuildingType t, Vector2Int near, int radius)
    {
        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null || b?.surface == null) return null;

        // At least two tiles: drawn classes have no minimum any more (2026-10-09), and a founding plant
        // sized to the new minimum of one would start a colony on half the power it always had.
        int want = Mathf.Max(FoundingSiteTiles, info.minTiles);

        // Both sets hoisted out of the scan. Occupied and PendingCells each BUILD a fresh HashSet per
        // call, and the ring search asks about a few thousand cells — rebuilding both per cell would
        // turn a one-off founding pass into a measurable part of galaxy generation for nothing.
        var occupied = Occupied(b);
        var pending = SurfaceBuildQueue.PendingCells(b);

        // A cube-sphere: the same rings, walked over the ball so they cross face seams.
        if (SurfGrid.Cube(b) && InBounds(b, near.x, near.y))
        {
            var ring = new List<Vector2Int>();
            SurfGrid.Rings(b.surface, near.x, near.y, radius, ring);
            foreach (var start in ring)
            {
                if (!Usable(b, info, occupied, pending, start)) continue;
                var grown = Grow(b, info, occupied, pending, start, want);
                if (grown != null) return grown;
            }
            return null;
        }

        for (int r = 0; r <= radius; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;      // the ring only
                    var start = new Vector2Int(near.x + dx, near.y + dy);
                    if (!Usable(b, info, occupied, pending, start)) continue;

                    var grown = Grow(b, info, occupied, pending, start, want);
                    if (grown != null) return grown;
                }
        return null;
    }

    static bool Usable(CelestialBody b, SurfaceBuildingInfo info, HashSet<Vector2Int> occupied,
                       HashSet<Vector2Int> pending, Vector2Int c)
        => InBounds(b, c.x, c.y) && !occupied.Contains(c) && !pending.Contains(c)
           && CellBuildable(b, info, c.x, c.y, out _)
           // A founding plant is the GAME's placement: inside the city limits only (2026-12-14 — the player's
           // gate allows outside at a penalty now; this keeps the founding search where it always was).
           && (GameMode.DevMode || CapitalRange.InsideLimits(b, info, c.x, c.y));

    static List<Vector2Int> Grow(CelestialBody b, SurfaceBuildingInfo info, HashSet<Vector2Int> occupied,
                                 HashSet<Vector2Int> pending, Vector2Int start, int want)
    {
        var taken = new List<Vector2Int> { start };
        var seen = new HashSet<Vector2Int> { start };
        var frontier = new Queue<Vector2Int>();
        frontier.Enqueue(start);

        while (taken.Count < want && frontier.Count > 0)
        {
            var cur = frontier.Dequeue();
            // +x, -x, +y, -y (the old order); on a cube the same face only, as a drawn building must be.
            for (int kk = 0; kk < 4; kk++)
            {
                var n = SurfGrid.NbSameFace(b.surface, cur, GrowOrder[kk]);
                if (taken.Count >= want) break;
                if (!seen.Add(n)) continue;
                if (!Usable(b, info, occupied, pending, n)) continue;
                taken.Add(n);
                frontier.Enqueue(n);
            }
        }

        return taken.Count >= want ? taken : null;
    }

    static readonly int[] GrowOrder = { 0, 2, 1, 3 };

    /// Lay pylons from the seat toward the plant until the two are on one grid.
    ///
    /// Stepping along the straight line between them rather than pathfinding: the reach rule is about
    /// distance and nothing else, so the shortest route is the right one, and where a step lands
    /// somewhere unbuildable the nearby-cell search shifts it rather than routing around. Each pylon is
    /// checked with PowerGrid.CanPlantNodeAt exactly as the player's would be — a founding chain that
    /// broke the relay rule would be a chain they could not have built and could not repair.
    static void WireToSeat(CelestialBody b, PlacedBuilding seat, PlacedBuilding plant)
    {
        if (SameGrid(b, seat, plant)) return;

        Vector2Int from = SeatCell(b, seat), to = SeatCell(b, plant);
        var node = SurfaceBuildingDatabase.Get(SurfaceBuildingType.PowerNode);

        bool cube = SurfGrid.Cube(b);
        Vector3 fromDir = cube ? SphereGrid.CellDir(b.surface, from.x, from.y) : Vector3.zero;
        Vector3 toDir = cube ? SphereGrid.CellDir(b.surface, to.x, to.y) : Vector3.zero;
        float span = cube ? SphereGrid.CellDistance(b.surface, from, to) : Vector2.Distance(from, to);
        int steps = Mathf.CeilToInt(span / FoundingNodeStride);

        for (int i = 1; i <= steps + 2 && !SameGrid(b, seat, plant); i++)
        {
            float f = Mathf.Clamp01(i / (float)Mathf.Max(1, steps));
            var want = cube
                // A cube-sphere: along the great circle between them (it may cross a face seam).
                ? SphereGrid.CellAt(b.surface, Vector3.Slerp(fromDir, toDir, f))
                : new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(from.x, to.x, f)),
                                 Mathf.RoundToInt(Mathf.Lerp(from.y, to.y, f)));

            if (!PlantNodeNear(b, node, want)) break;   // nowhere legal left; stop rather than loop
        }

        if (!SameGrid(b, seat, plant))
            Debug.Log($"FoundStartingCity: {b.name}'s founding plant could not be wired back to the capitol — " +
                      $"it runs as its own grid until the player joins them.");
    }

    /// Plant one pylon at `want`, or at the nearest cell to it that will take one. Returns false when
    /// nothing within a few tiles qualifies, which is the signal to give up rather than to try further.
    static bool PlantNodeNear(CelestialBody b, SurfaceBuildingInfo node, Vector2Int want)
    {
        var occupied = Occupied(b);
        var pending = SurfaceBuildQueue.PendingCells(b);
        if (SurfGrid.Cube(b) && InBounds(b, want.x, want.y))
        {
            // A cube-sphere: the same three rings, over the ball.
            var ring = new List<Vector2Int>();
            SurfGrid.Rings(b.surface, want.x, want.y, 3, ring);
            foreach (var c in ring)
            {
                if (!Usable(b, node, occupied, pending, c)) continue;
                if (!PowerGrid.CanPlantNodeAt(b, new List<Vector2Int> { c }, out _)) continue;
                if (ForcePlace(b, SurfaceBuildingType.PowerNode, c.x, c.y, 0)) return true;
            }
            return false;
        }
        for (int r = 0; r <= 3; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    var c = new Vector2Int(want.x + dx, want.y + dy);
                    if (!Usable(b, node, occupied, pending, c)) continue;

                    var cells = new List<Vector2Int> { c };
                    if (!PowerGrid.CanPlantNodeAt(b, cells, out _)) continue;
                    if (ForcePlace(b, SurfaceBuildingType.PowerNode, c.x, c.y, 0)) return true;
                }
        return false;
    }

    static bool SameGrid(CelestialBody b, PlacedBuilding a, PlacedBuilding c)
    {
        var na = PowerGrid.NetOf(b, a);
        var nc = PowerGrid.NetOf(b, c);
        return na != null && nc != null && na.index == nc.index;
    }

    static void EnsureFacility(CelestialBody b, SurfaceBuildingType t, int level)
    {
        if (level < 1) return;                 // the world doesn't claim one
        if (CountOf(b, t) > 0) return;         // ...and if it does, it already has one standing

        if (!FindSpot(b, t, out int x, out int y))
        {
            // No room. Unlike the capitol this is not a crisis — the tier stays declared and everything
            // that reads it keeps working — so this is a warning about a missing MODEL, not about a
            // broken colony. Said out loud anyway, because "my shipyard has no building" is otherwise
            // indistinguishable from a bug.
            Debug.LogWarning($"EnsureFoundingFacilities: no room on {b.name} for its {SurfaceBuildingDatabase.Get(t).name} " +
                             $"— the world keeps tier {level}, but there is no structure on the map for it.");
            return;
        }

        if (!ForcePlace(b, t, x, y, 0)) return;

        // The structure comes up at the closest tier it can express to the world's. A level-5 yard's
        // building is a level-3 building, because that is the top of the structure ladder — the world
        // keeps its 5, and the model on the map is simply the biggest one there is.
        var placed = FirstOf(b, t);
        if (placed != null)
        {
            placed.level = Mathf.Clamp(level, 1, PlacedBuilding.MaxLevel);
            PowerGrid.Invalidate();   // the tier sets a plant's reach and every output; ForcePlace's invalidate predates it
        }
    }

    // ---- Upgrades ----
    // A Colony Ship Base becomes a Planet Capitol in place: same footprint, so it never has to find
    // room, and the colony visibly graduates from "a parked ship" to "a seat of government".
    public static bool CanUpgrade(CelestialBody b, PlacedBuilding p, out string why)
    {
        why = null;
        if (p == null || !HasUpgrade(p)) { why = "nothing to upgrade into"; return false; }
        // A founded Town becomes a City Center once the world has the people for a city (2026-12-09).
        if (p.Type == SurfaceBuildingType.Town && !GameMode.DevMode)
        {
            int need = DesignBalance.Current.townUpgradePop;
            int have = b != null ? b.population : 0;
            if (have < need)
            { why = $"needs {Population.Short(need)} people on this world (now {Population.Short(have)})"; return false; }
        }
        int m = ColonyManager.DiscCost(p.Info.upgradeMetal), e = ColonyManager.DiscCost(p.Info.upgradeEnergy);
        var kind = SpeciesCosts.KindForTiles(p.TileCount);
        if (!GameMode.DevMode && !PlayerEconomy.CanAfford(m, e, kind)) { why = ShortfallText(m, e, kind) ?? $"need {SpeciesCosts.Words(m, e, kind)}"; return false; }
        return true;
    }

    /// Does this standing building have an in-place upgrade at all? A Colony Ship Base (-> Planet Capitol)
    /// and a FOUNDED Town (-> City Center). A Town that grew from a settlement keeps growing on its own
    /// (CityGrowth) and is not offered one.
    public static bool HasUpgrade(PlacedBuilding p)
    {
        if (p == null || p.Info == null || !p.Info.upgradesTo.HasValue) return false;
        if (p.Type == SurfaceBuildingType.Town && !p.founded) return false;
        return true;
    }

    public static bool Upgrade(CelestialBody b, PlacedBuilding p)
    {
        CommandBus.NoteDirect("SurfaceBuildManager.Upgrade");   // co-op: player actions go through PlayerCommands
        if (!CanUpgrade(b, p, out _)) return false;
        var info = p.Info;
        int m = ColonyManager.DiscCost(info.upgradeMetal), e = ColonyManager.DiscCost(info.upgradeEnergy);
        if (!GameMode.DevMode && !PlayerEconomy.SpendAt(m, e, SpeciesCosts.KindForTiles(p.TileCount), b, new Vector2Int(p.x, p.y), null)) return false;

        var to = info.upgradesTo.Value;
        p.type = (int)to;
        p.efficiency = EfficiencyAt(b, to, p.x, p.y, p.rotation);
        PowerGrid.Invalidate();   // the new type may generate, draw or relay differently
        SimpleAudio.Instance?.PlayNotify(NotifKind.Discovery);
        NotificationManager.Instance?.Push($"{SurfaceBuildingDatabase.Get(to).name} completed on {b.name}",
            SurfaceBuildingDatabase.Get(to).description, null, NotifKind.Discovery);
        return true;
    }

    // ---- Tech levels ----
    // Upgrading a structure in place: more output, more hit points. Each tier costs more than the last,
    // so a level-3 building is a real investment rather than a formality.
    // ============================================================================================
    // REPAIR — the other half of a structure that can be damaged
    //
    // `health` could only ever go DOWN. A quake knocked a mine to 40% and it stayed at 40% for the rest
    // of the game, producing 40%, with no way to do anything about it but demolish and rebuild — which
    // cost the full price and the tech level with it. That is not a damage system, it is slow attrition
    // with a hidden penalty for having built anywhere interesting.
    //
    // So damage is now a REPAIR BILL rather than a loss. It costs materials proportional to how bad the
    // damage is, it is instant, and it keeps the structure's level — the decision it asks is "is this
    // site worth paying to hold", which is the question a fault line is supposed to be posing.
    //
    // Priced off the structure's own cost, so repairing a capitol is a serious bill and repairing a
    // relay is not, and at a discount to rebuilding: a fully wrecked structure costs 70% of building it
    // fresh, and a lightly scuffed one costs almost nothing. Rebuilding from scratch is still the option
    // for a building you want to move or re-tier.
    public const float FullRepairFraction = 0.70f;

    public static void RepairCost(PlacedBuilding p, out int metal, out int energy)
    {
        metal = energy = 0;
        if (p == null) return;

        float missing = Mathf.Clamp01(1f - Mathf.Clamp01(p.health));
        if (missing <= 0f) return;

        var info = p.Info;
        // Scaled by tier as well as damage: a level-3 structure is a bigger thing to put back together.
        float mult = missing * FullRepairFraction * (0.8f + p.level * 0.2f);
        metal = Mathf.Max(1, Mathf.RoundToInt(ColonyManager.DiscCost(info.costMetal) * mult));
        energy = Mathf.Max(0, Mathf.RoundToInt(ColonyManager.DiscCost(info.costEnergy) * mult));
    }

    public static bool CanRepair(CelestialBody b, PlacedBuilding p, out string why)
    {
        why = null;
        if (p == null) { why = "nothing selected"; return false; }
        if (p.health >= 0.999f) { why = "undamaged"; return false; }
        if (b == null || b.owner != FactionManager.Player) { why = "this world isn't yours"; return false; }
        RepairCost(p, out int m, out int e);
        var kind = SpeciesCosts.KindForTiles(p.TileCount);
        if (!GameMode.DevMode && !PlayerEconomy.CanAfford(m, e, kind)) { why = ShortfallText(m, e, kind) ?? $"need {SpeciesCosts.Words(m, e, kind)}"; return false; }
        return true;
    }

    public static bool Repair(CelestialBody b, PlacedBuilding p)
    {
        if (!CanRepair(b, p, out _)) return false;
        RepairCost(p, out int m, out int e);
        if (!GameMode.DevMode && !PlayerEconomy.SpendAt(m, e, SpeciesCosts.KindForTiles(p.TileCount), b, new Vector2Int(p.x, p.y), null)) return false;

        p.health = 1f;
        // A structure back to full condition is drawing and delivering full power again, and the grid's
        // served fraction is computed from exactly that.
        PowerGrid.Invalidate();
        SimpleAudio.Instance?.PlayNotify(NotifKind.Info);
        return true;
    }

    /// Repair everything damaged on a world, cheapest first, for as long as the treasury holds out.
    /// Returns how many were put right.
    ///
    /// Cheapest first rather than worst first on purpose: after a quake the player wants the colony
    /// WORKING again, and a limited budget restores more output spread across the light damage than
    /// spent on one wreck.
    public static int RepairAll(CelestialBody b)
    {
        if (b?.placedBuildings == null) return 0;

        var damaged = new List<PlacedBuilding>();
        foreach (var p in b.placedBuildings)
            if (p != null && p.health < 0.999f) damaged.Add(p);

        damaged.Sort((x, y) =>
        {
            RepairCost(x, out int mx, out _);
            RepairCost(y, out int my, out _);
            return mx.CompareTo(my);
        });

        int done = 0;
        foreach (var p in damaged) if (Repair(b, p)) done++;
        return done;
    }

    public static void LevelUpCost(PlacedBuilding p, out int metal, out int energy)
    {
        var info = p.Info;
        float mult = 0.8f + p.level * 0.5f;                 // Lv1->2 costs 1.3x base, Lv2->3 costs 1.8x
        metal = Mathf.RoundToInt(ColonyManager.DiscCost(info.costMetal) * mult);
        energy = Mathf.RoundToInt(ColonyManager.DiscCost(info.costEnergy) * mult);
    }

    public static bool CanUpgradeLevel(CelestialBody b, PlacedBuilding p, out string why)
    {
        why = null;
        if (p == null) { why = "nothing selected"; return false; }
        if (!p.CanUpgrade) { why = "already at max tech level"; return false; }
        if (b == null || b.owner != FactionManager.Player) { why = "this world isn't yours"; return false; }
        LevelUpCost(p, out int m, out int e);
        var kind = SpeciesCosts.KindForTiles(p.TileCount);
        if (!GameMode.DevMode && !PlayerEconomy.CanAfford(m, e, kind)) { why = ShortfallText(m, e, kind) ?? $"need {SpeciesCosts.Words(m, e, kind)}"; return false; }
        return true;
    }

    public static bool UpgradeLevel(CelestialBody b, PlacedBuilding p)
    {
        CommandBus.NoteDirect("SurfaceBuildManager.UpgradeLevel");   // co-op: player actions go through PlayerCommands
        if (!CanUpgradeLevel(b, p, out _)) return false;
        LevelUpCost(p, out int m, out int e);
        if (!GameMode.DevMode && !PlayerEconomy.SpendAt(m, e, SpeciesCosts.KindForTiles(p.TileCount), b, new Vector2Int(p.x, p.y), null)) return false;

        p.level = Mathf.Clamp(p.level + 1, 1, PlacedBuilding.MaxLevel);
        p.health = 1f;   // a rebuilt structure comes back in full repair
        // A tier buys a node real REACH (+1 tile of city limits per tier, CapitalRange.RangeOf), so this can join two grids
        // exactly as placing a new node between them would.
        PowerGrid.Invalidate();

        // A shipyard's tier IS the world's shipyard tier, and a campus's is its laboratory tier —
        // upgrading the structure upgrades the facility.
        SyncFacilityTiers(b);

        SimpleAudio.Instance?.PlayNotify(NotifKind.Info);
        return true;
    }

    // ---- Adjacency ----
    // A power plant next to a Power Distribution hub runs better. This is checked LIVE rather than baked
    // into efficiency, so building a hub later rewards the plants already standing around it.
    //
    // Since 2026-10-11 this is EVERY placement synergy, not just the switchyard's: refinery/mine/factory,
    // depots and housing beside industry, labs beside labs. One function, SurfaceSynergy.Bonus, so the
    // tick, the books, the card and the ghost can never disagree. The switchyard rule inside it is
    // unchanged (+30% to touching plants, not stacking).
    public static float AdjacencyBonus(CelestialBody b, PlacedBuilding p) => SurfaceSynergy.Bonus(b, p);

    /// Demolish a structure. A voluntary teardown refunds most of its cost (the materials are still
    /// standing there); a structure LOST — flattened by an earthquake — refunds nothing, so callers that
    /// destroy rather than dismantle pass refund:false.
    public static void Demolish(CelestialBody b, PlacedBuilding p, bool refund = true)
    {
        if (b == null || p == null || b.placedBuildings == null) return;
        if (!b.placedBuildings.Remove(p)) return;

        foreach (var c in SurfaceBuildingDatabase.Footprint(p))
            if (InBounds(b, c.x, c.y)) b.surface.tiles[c.x, c.y].occupied = false;

        // Losing a relay out of the middle of a chain is what splits one grid back into two — but only
        // once the derivation runs again, so it must not be allowed to answer from this frame's cache.
        PowerGrid.Invalidate();

        // Tearing down the world's shipyard takes its build power out of the empire pool with it, and
        // tearing down its campus takes the research capacity. Both fall out of the re-derivation.
        SyncFacilityTiers(b);

        if (refund && !GameMode.DevMode)
        {
            // The same rule as DemolishCells: 85% of what the whole structure cost, rounded up.
            int whole = SurfaceBuildingDatabase.Footprint(p).Count;
            RefundOfCut(p, whole, 0, out int rm, out int re);
            // 2026-12-14: into the nearest city (CityStock), not the empire at large.
            PlayerEconomy.RefundAt(b, new Vector2Int(p.x, p.y), rm, re, SpeciesCosts.StandingRefundKind(p.Type, whole));   // never more metal than paid (SpeciesCosts)
        }
    }

    // ============================================================================================
    // TAKING TILES OFF A BUILDING
    //
    // Demolition used to be all-or-nothing: a building came down whole. Now that a building can be
    // twenty tiles the player drew and extended over an hour, that is far too blunt — the useful verb is
    // "take those four tiles back", not "lose the farm".
    //
    // WHICH MAKES SPLITTING POSSIBLE, and splitting is the interesting case. Remove the waist of an
    // hourglass-shaped farm and what is left is two farms that do not touch. There is no honest way to
    // keep calling that one building: its footprint would be disconnected, which every other rule in
    // this file forbids, and the merge rule that produced it in the first place says two pieces that do
    // not touch are two buildings.
    //
    // So a split really does produce several buildings — and because that is a consequence the player
    // cannot see coming from the tiles they clicked, the UI asks a second time before doing it (see
    // PlanetViewWindow's demolition confirm). This file's job is to make the outcome PREDICTABLE:
    // WouldSplitInto answers the question before the fact, using exactly the same flood fill the
    // demolition itself uses, so the number in the warning is the number of buildings you get.
    // ============================================================================================

    /// The connected pieces `cells` would fall into, moving only edge-to-edge. One piece = no split.
    public static List<List<Vector2Int>> ConnectedPieces(IEnumerable<Vector2Int> cells)
    {
        var remaining = new HashSet<Vector2Int>(cells);
        var pieces = new List<List<Vector2Int>>();

        while (remaining.Count > 0)
        {
            Vector2Int start = default;
            foreach (var c in remaining) { start = c; break; }

            var piece = new List<Vector2Int>();
            var stack = new Stack<Vector2Int>();
            stack.Push(start);
            remaining.Remove(start);

            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                piece.Add(cur);
                TryPop(remaining, stack, cur + Vector2Int.up);
                TryPop(remaining, stack, cur + Vector2Int.down);
                TryPop(remaining, stack, cur + Vector2Int.left);
                TryPop(remaining, stack, cur + Vector2Int.right);
            }
            pieces.Add(piece);
        }
        return pieces;
    }

    static void TryPop(HashSet<Vector2Int> remaining, Stack<Vector2Int> stack, Vector2Int c)
    {
        if (remaining.Remove(c)) stack.Push(c);
    }

    /// How many separate buildings `p` would become if `removing` were taken off it.
    ///
    /// 0 means nothing would be left — the whole structure comes down. 1 is the ordinary case. 2 or more
    /// is the split the player has to be warned about.
    public static int WouldSplitInto(PlacedBuilding p, HashSet<Vector2Int> removing)
    {
        if (p == null) return 0;
        var left = new List<Vector2Int>();
        foreach (var c in SurfaceBuildingDatabase.Footprint(p))
            if (removing == null || !removing.Contains(c)) left.Add(c);
        if (left.Count == 0) return 0;
        return ConnectedPieces(left).Count;
    }

    /// Take `removing` off the buildings it covers, splitting or destroying them as the geometry demands.
    ///
    /// Returns how many tiles actually came down, so the caller can refund and report honestly.
    ///
    /// REFUNDS ARE PER TILE, at the same 85% (rounded up) a whole teardown gives back. A building's price scales
    /// super-linearly with its size (BuildScaling.CostMultiplier), so refunding a fixed fraction of the
    /// authored cost per tile would pay back the cheap first tile's price for a tile that was bought at
    /// the expensive end of the curve. Instead the refund is the DIFFERENCE between what the building
    /// costs at its current size and what it costs at its new one, which is exactly the marginal price
    /// of the tiles being removed and cannot be farmed in either direction.
    public static int DemolishCells(CelestialBody b, HashSet<Vector2Int> removing, bool refund = true)
    {
        if (b?.surface == null || removing == null || removing.Count == 0) return 0;

        // Which buildings are touched, resolved up front: the loop below mutates b.placedBuildings.
        var touched = new List<PlacedBuilding>();
        foreach (var p in On(b))
        {
            foreach (var c in SurfaceBuildingDatabase.Footprint(p))
                if (removing.Contains(c)) { touched.Add(p); break; }
        }
        if (touched.Count == 0) return 0;

        int removed = 0;

        foreach (var p in touched)
        {
            var own = SurfaceBuildingDatabase.Footprint(p);
            var keep = new List<Vector2Int>();
            int lost = 0;
            foreach (var c in own)
                if (removing.Contains(c)) lost++;
                else keep.Add(c);

            if (lost == 0) continue;
            removed += lost;

            var info = p.Info;
            if (refund && !GameMode.DevMode)
            {
                RefundOfCut(p, own.Count, keep.Count, out int rm, out int re);
                // Per building, converted as it was paid (SpeciesCosts — a large building's metal share).
                PlayerEconomy.RefundAt(b, new Vector2Int(p.x, p.y), rm, re, SpeciesCosts.StandingRefundKind(p.Type, own.Count));
            }

            // Free the ground either way.
            foreach (var c in own)
                if (removing.Contains(c) && InBounds(b, c.x, c.y)) b.surface.tiles[c.x, c.y].occupied = false;

            if (keep.Count == 0)
            {
                // Nothing left: the structure is gone. Demolish() rather than a bare Remove, so the
                // facility tiers, the power grid and the shipyard pool all learn about it — but with
                // refund:false, because this method has already accounted for every tile.
                Demolish(b, p, refund: false);
                continue;
            }

            var pieces = ConnectedPieces(keep);

            // The largest surviving piece stays THIS building — same record, so its level, condition,
            // banked charge and its place in every list are preserved. Anything else becomes a new
            // structure of the same class, inheriting the level and condition but starting fresh as its
            // own record, which is what a piece that no longer touches the original actually is.
            pieces.Sort((x, y) => y.Count.CompareTo(x.Count));

            for (int i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];

                // Efficiency is re-read from the ground each piece actually sits on rather than
                // inherited. The old figure was the average over a footprint that no longer exists, and
                // the whole point of splitting is that the pieces are in different places.
                float eff = 1f;
                if (info.index != SurfaceIndexKind.None)
                {
                    float sum = 0f;
                    foreach (var c in piece) sum += SurfaceIndex.Productive(info.index, SurfaceIndex.Get(b, info.index, c.x, c.y));
                    eff = Mathf.Clamp01(sum / piece.Count);
                }

                if (i == 0)
                {
                    p.SetDrawnShape(piece);
                    p.efficiency = eff;
                    float cap = info.powerStorage * p.LevelMult;
                    if (p.stored > cap) p.stored = cap;      // a smaller bank holds less
                }
                else
                {
                    var split = new PlacedBuilding
                    {
                        type = p.type,
                        rotation = 0,
                        efficiency = eff,
                        level = p.level,
                        health = p.health
                    };
                    split.SetDrawnShape(piece);
                    b.placedBuildings.Add(split);
                }
            }
        }

        PowerGrid.Invalidate();
        SurfaceLabor.Invalidate();
        SyncFacilityTiers(b);
        SurfaceSelection.Validate();
        return removed;
    }

    /// What a voluntary teardown of a FULLY BUILT structure gives back, as a fraction of what was paid
    /// (2026-12-09: 85%, rounded UP per resource — was 60%). Anything still under construction is a
    /// queue job, not a standing building, and demolishing one refunds everything that was paid
    /// (SurfaceBuildQueue.Cancel, via BuildDemolition).
    public const float DemolishRefund = 0.85f;

    /// 85% of `paid`, rounded up. The small epsilon keeps float noise (20 x 0.85 = 17.0000001) from
    /// rounding a whole number up by one.
    public static int RefundPart(float paid)
        => paid <= 0f ? 0 : Mathf.CeilToInt(paid * DemolishRefund - 0.001f);

    /// The refund for cutting a standing building from `ownTiles` down to `keepTiles` (0 = all of it).
    ///
    /// A DRAWN building was paid on the BuildScaling curve, so the refund is the marginal price of the
    /// tiles removed (the cost at its old size minus the cost at its new one) — it cannot be farmed by
    /// demolishing piecemeal. A FIXED record (no drawn shape) was paid its list price ONCE
    /// (SurfaceBuildQueue.EnqueueFixed), whatever its cell count, and always comes down whole.
    /// Shared by DemolishCells and DemolishRefundFor so the figure quoted is the figure paid.
    public static void RefundOfCut(PlacedBuilding p, int ownTiles, int keepTiles, out int metal, out int energy)
    {
        metal = energy = 0;
        var info = p?.Info;
        if (info == null || keepTiles >= ownTiles) return;
        float delta;
        if (p.HasDrawnShape)
        {
            float before = BuildScaling.CostMultiplier(ownTiles);
            float after = keepTiles > 0 ? BuildScaling.CostMultiplier(keepTiles) : 0f;
            delta = Mathf.Max(0f, before - after);
        }
        else delta = keepTiles > 0 ? 0f : 1f;
        metal = RefundPart(ColonyManager.DiscCost(info.costMetal) * delta);
        energy = RefundPart(ColonyManager.DiscCost(info.costEnergy) * delta);
    }

    /// What tearing `removing` off this world would refund. Quoted on the confirm panel, and derived by
    /// the same arithmetic DemolishCells uses so the figure shown is the figure paid.
    public static void DemolishRefundFor(CelestialBody b, HashSet<Vector2Int> removing,
                                         out int metal, out int energy)
    {
        metal = energy = 0;
        if (b == null || removing == null || removing.Count == 0 || GameMode.DevMode) return;

        foreach (var p in On(b))
        {
            var own = SurfaceBuildingDatabase.Footprint(p);
            int lost = 0;
            foreach (var c in own) if (removing.Contains(c)) lost++;
            if (lost == 0) continue;

            RefundOfCut(p, own.Count, own.Count - lost, out int rm, out int re);
            metal += rm;
            energy += re;
        }
    }

    static bool InBounds(CelestialBody b, int x, int y)
        => b?.surface != null && x >= 0 && y >= 0 && x < b.surface.width && y < b.surface.height;

    // ---- Economy ----
    // What a world's surface structures contribute per second, each scaled by how well it was sited.
    // Called from ColonyManager's colony tick.
    public static void TickOutput(CelestialBody b, float dt)
    {
        // Power settles FIRST. Each grid spends its generation on its own load, banks or exports the
        // surplus, and records what fraction of demand it actually met — and that fraction is what
        // everything standing on it produces with. Ticking this after the outputs would pay every
        // building on last frame's supply, which is wrong on exactly the frames that matter: the one
        // where you switch a reactor on, and the one where you lose it.
        PowerGrid.Tick(b, dt);

        foreach (var p in On(b))
        {
            var info = p.Info;
            // siting x size x tech level x condition x power x synergy — SurfaceOutput, the one formula.
            // 2026-12-14: output goes into this building's own city (CityStock.LedgerFor), not one pool.
            if (info.metalPerSec > 0f) PlayerEconomy.AddFrom(b, p, ResourceType.Metal, SurfaceOutput.Metal(b, p) * dt);

            // A generator's output belongs to its GRID, and PowerGrid.Tick has already spent it on that
            // grid's load and sent whatever was left to the stockpile. Paying it out again here would
            // double-count it. Only a producer that no grid reaches is paid directly — it has nowhere
            // to put its power but the empire's books. (Every real plant lights its own ground, so in
            // practice this branch is for anything a future edit adds without a powerRange.)
            if (info.energyPerSec > 0f && PowerGrid.NetOf(b, p) == null)
                PlayerEconomy.AddFrom(b, p, ResourceType.Energy, SurfaceOutput.Energy(b, p) * dt);

            if (info.waterPerSec > 0f) PlayerEconomy.AddFrom(b, p, ResourceType.Water, SurfaceOutput.Water(b, p) * dt);
        }

        // Factories eat their metal now, before the build queue ticks on the speed it buys (Industry.cs).
        Industry.Tick(b, dt);
    }

    public static float ResearchPerSec(CelestialBody b)
    {
        float sum = 0f;
        foreach (var p in On(b)) sum += SurfaceOutput.Research(b, p);
        return sum;
    }

    /// "general" for focus-shared research, else the fields it feeds: "80% Physics, 20% Engineering".
    public static string ResearchMixText(SurfaceBuildingInfo info)
    {
        var m = info != null ? info.researchMix : Vector3.zero;
        float w = m.x + m.y + m.z;
        if (w <= 0.0001f) return "general, shared by focus";
        var bits = new List<string>();
        if (m.x > 0f) bits.Add($"{m.x / w * 100f:0}% Physics");
        if (m.y > 0f) bits.Add($"{m.y / w * 100f:0}% Society");
        if (m.z > 0f) bits.Add($"{m.z / w * 100f:0}% Engineering");
        return string.Join(", ", bits);
    }

    /// The same research, split by where it goes (2026-12-09): returns the GENERAL share (shared out by
    /// the empire's focus) and ADDS each field's dedicated share into `perPool` (indexed by
    /// ResearchPool). General + the three always equals ResearchPerSec(b).
    public static float ResearchSplit(CelestialBody b, float[] perPool)
    {
        float general = 0f;
        foreach (var p in On(b))
        {
            float r = SurfaceOutput.Research(b, p);
            if (r <= 0f) continue;
            var mix = p.Info.researchMix;
            float w = mix.x + mix.y + mix.z;
            if (w <= 0.0001f || perPool == null) { general += r; continue; }
            perPool[(int)ResearchPool.Physics] += r * mix.x / w;
            perPool[(int)ResearchPool.Society] += r * mix.y / w;
            perPool[(int)ResearchPool.Engineering] += r * mix.z / w;
        }
        return general;
    }

    public static float PopGrowthPerSec(CelestialBody b)
    {
        float sum = 0f;
        // x synergy (2026-12-09): a farm in an Irrigation Hub's area grows more (SupportBuildings).
        // Only for buildings that grow anything: the synergy lookup is not free, and most add 0.
        foreach (var p in On(b))
        {
            float g = p.Info != null ? p.Info.popGrowthPerSec : 0f;
            // A race's seats may grow more (SpeciesEconomy — the Sylvan Mother Tree / Great Trees).
            g += SpeciesEconomy.GrowthBonus(b, p);
            if (g == 0f) continue;
            sum += g * p.OutputMult * PowerGrid.PowerFactor(b, p) * (1f + SurfaceSynergy.Bonus(b, p));
        }
        return sum;
    }

    /// How densely developed a world is — the fraction of its buildable land under structures.
    public static float Density(CelestialBody b)
    {
        if (b?.surface == null) return 0f;
        int buildable = 0;
        for (int x = 0; x < b.surface.width; x++)
            for (int y = 0; y < b.surface.height; y++)
                if (BuildableGround(b, b.surface.tiles[x, y])) buildable++;   // water counts for an aquatic builder
        if (buildable == 0) return 0f;
        return Mathf.Clamp01(Occupied(b).Count / (float)buildable);
    }

    /// The old score words. 2026-12-14 Index 2.0: readouts of a building's siting use Index2.Label /
    /// Index2.Rich on the multiplier instead; kept for anything still describing a raw 0..1 score.
    public static string EfficiencyLabel(float e)
    {
        if (e >= 0.85f) return "Excellent";
        if (e >= 0.65f) return "Good";
        if (e >= 0.45f) return "Fair";
        if (e >= 0.25f) return "Poor";
        return "Terrible";
    }

    public static Color EfficiencyColor(float e) => Habitability.ScoreColor(e * 100f);
}
