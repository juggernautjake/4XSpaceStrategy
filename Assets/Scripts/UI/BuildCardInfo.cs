using System.Collections.Generic;
using UnityEngine;

/// WHAT A BUILD CARD SAYS (2026-12-18, docs/decisions-2026-12-18b.md "Build panel").
///
/// The numbers on a building's card, shared by the classic 2D tray (PlanetViewWindow.BuildStructureCard)
/// and the 3D surface panel (SurfaceToolsUI's Build tab), so the two can never describe a structure
/// differently. Everything is read from the data (SurfaceBuildingInfo, BuildScaling, the tech and species
/// multipliers), never typed in, so a building added, removed or rebalanced shows up correctly on both.
///
///   Makes   what one gives, at its smallest legal size on ideal ground, level 1 (green "+N")
///   Takes   what it costs to run: power draw, a factory's metal, the staff it employs (red "-N")
///   Build   the price, the Labor it ties up while going up, and how long it takes
public static class BuildCardInfo
{
    /// Gains and running costs of one building, as icon + coloured number strings (ResourceIcons).
    /// `footnote` says what the figures assume (per tile / smallest size / per day), or null.
    public static void Flows(SurfaceBuildingInfo info, List<string> gains, List<string> costs, out string footnote)
    {
        footnote = null;
        if (info == null) return;
        bool drawn = info.drawMode != BuildDrawMode.Fixed;
        int tiles = drawn ? Mathf.Max(1, info.minTiles) : 1;
        float outMult = drawn ? BuildScaling.OutputMultiplier(tiles) : 1f;

        if (info.metalPerSec > 0f) gains.Add(ResourceIcons.Gain(ResourceKind.Metal, info.metalPerSec * outMult * TechEffects.OreYieldMult
            * SpeciesEconomy.OutputMult(SpeciesEconomy.Player, info.type)));
        if (info.energyPerSec > 0f) gains.Add(ResourceIcons.Gain(ResourceKind.Energy, info.energyPerSec * outMult));
        if (info.waterPerSec > 0f) gains.Add(ResourceIcons.Gain(ResourceKind.Water, info.waterPerSec * outMult));
        if (info.researchPerSec > 0f) gains.Add(ResourceIcons.Gain(ResourceKind.Research, info.researchPerSec * outMult * TechEffects.ResearchRateMult));
        if (info.type == SurfaceBuildingType.Farm)
            gains.Add(ResourceIcons.Gain(ResourceKind.Food, Carrying.FoodPerFarm * outMult * Carrying.FarmTechMult()
                * SpeciesEconomy.OutputMult(SpeciesEconomy.Player, info.type), "0.#"));
        else if (SpeciesEconomy.Player.buildingFood > 0f && !SpeciesEconomy.Player.noFood.Contains(info.type))   // a race of plants (SpeciesEconomy)
            gains.Add(ResourceIcons.Gain(ResourceKind.Food, (SpeciesEconomy.Player.foodOf.TryGetValue(info.type, out float seatFood) ? seatFood
                : SpeciesEconomy.Player.buildingFood * outMult) * Carrying.FarmTechMult(), "0.#"));
        if (info.type == SurfaceBuildingType.Factory)
            gains.Add(ResourceIcons.Gain(ResourceKind.Industry, Industry.PerFactory * outMult));
        string supportGain = SupportBuildings.TrayGain(info);   // Refinery / Power Distribution / Irrigation Hub
        if (supportGain != null) gains.Add(supportGain);
        if (info.popGrowthPerSec > 0f) gains.Add(ResourceIcons.Gain(ResourceKind.Population, info.popGrowthPerSec));
        float storage = info.type == SurfaceBuildingType.StorageFacility
            ? DesignBalance.Current.storageFacilityStorage : info.storageCapacity;
        if (storage > 0f) gains.Add(ResourceIcons.Gain(ResourceKind.Storage, storage, "0"));
        float labor = LaborProvided(info, tiles);
        if (labor > 0f) gains.Add(ResourceIcons.Gain(ResourceKind.Labor, labor, "0.#"));

        float draw = PowerGrid.DrawFor(info, tiles, drawn);
        if (draw > 0f) costs.Add(ResourceIcons.Cost(ResourceKind.Energy, draw));
        if (info.type == SurfaceBuildingType.Factory)
            costs.Add(ResourceIcons.Cost(ResourceKind.Metal, Industry.PerFactory * outMult * Industry.MetalPerPoint) + " <size=10><color=#7E8B9C>while building</color></size>");

        // 2026-12-18b population: the people it employs once standing (Workforce). Unstaffed it runs automated.
        float jobs = PopulationRules.JobsFor(info, tiles);
        if (jobs > 0f)
            costs.Add($"{ResourceIcons.Tag(ResourceKind.Population)}<color=#FF9A5C>{Population.ShortF(jobs)} staff</color>");

        if (drawn && tiles > 1) footnote = $"per day, at its smallest ({tiles} tiles), ideal ground; bigger builds give more";
        else if (drawn) footnote = "per day, per tile on ideal ground; bigger builds give more";
        else if (info.index != SurfaceIndexKind.None) footnote = "per day, on ideal ground";
        else if (gains.Count > 0 || costs.Count > 0) footnote = "rates per day";
    }

    /// The Labor one finished building of this class adds (SurfaceLabor.BaseMax's table, at full condition).
    /// Kept case-for-case with BaseMax.
    public static float LaborProvided(SurfaceBuildingInfo info, int tiles)
    {
        switch (info.type)
        {
            case SurfaceBuildingType.PlanetCapitol: return SurfaceLabor.CapitolBase;
            case SurfaceBuildingType.ColonyShipBase: return SurfaceLabor.CapitolBase;
            case SurfaceBuildingType.Settlement:
            case SurfaceBuildingType.Town:
            case SurfaceBuildingType.City:
            case SurfaceBuildingType.Habitat:
            case SurfaceBuildingType.CityBlock:
            case SurfaceBuildingType.Arcology:
            case SurfaceBuildingType.SpawningReef:
            case SurfaceBuildingType.MotherTree: return SurfaceLabor.HousingEach;
            case SurfaceBuildingType.CityCenter: return SurfaceLabor.CapitolBase * 0.85f;
            case SurfaceBuildingType.StorageFacility: return DesignBalance.Current.storageFacilityLabor;
            case SurfaceBuildingType.LogisticsHub: return 1f;
            case SurfaceBuildingType.StorageDepot: return SurfaceLabor.DepotPerTile * Mathf.Max(1, tiles);
            default: return 0f;
        }
    }

    /// Tiles in the smallest legal building of this class (what the card's figures are quoted for).
    public static int SmallestTiles(SurfaceBuildingInfo info)
        => info == null ? 1 : info.drawMode == BuildDrawMode.Fixed ? Mathf.Max(1, info.Cells) : Mathf.Max(1, info.minTiles);

    /// The Labor the smallest legal building ties up while it is being built — what SurfaceBuildQueue puts
    /// on the job: one structure's worth for a fixed footprint, per tile for a drawn one.
    public static float BuildLabor(SurfaceBuildingInfo info)
    {
        if (info == null) return 0f;
        return info.drawMode == BuildDrawMode.Fixed
            ? BuildScaling.LaborPerTile(info.type)
            : BuildScaling.LaborFor(info.type, Mathf.Max(1, info.minTiles));
    }

    /// Game seconds (= days, GameCalendar) the smallest legal building takes with a full workforce.
    public static float BuildSeconds(SurfaceBuildingInfo info)
    {
        if (info == null) return 0f;
        float mult = info.drawMode == BuildDrawMode.Fixed ? 1f : BuildScaling.CostMultiplier(Mathf.Max(1, info.minTiles));
        return Mathf.Max(0.5f, info.buildTime * mult * TechEffects.BuildTimeMult);
    }

    /// "[metal]-60 [energy]-30" — the price of the smallest legal building, in what the player's species
    /// actually pays (SpeciesCosts), as red costs. `afford` = the empire can pay it now.
    public static string Price(SurfaceBuildingInfo info, out bool afford)
    {
        afford = true;
        if (info == null) return "";
        SurfaceBuildManager.MinimumCost(info, out int m, out int e);
        var kind = SpeciesCosts.KindFor(info);
        afford = GameMode.DevMode || PlayerEconomy.CanAfford(m, e, kind);
        var c = SpeciesCosts.ForPlayer(m, e, kind);
        var parts = new List<string>(3);
        if (c.metal > 0) parts.Add(ResourceIcons.Cost(ResourceKind.Metal, c.metal, "0"));
        if (c.energy > 0) parts.Add(ResourceIcons.Cost(ResourceKind.Energy, c.energy, "0"));
        if (c.food > 0) parts.Add(ResourceIcons.Cost(ResourceKind.Food, c.food, "0"));
        return parts.Count > 0 ? string.Join(" ", parts) : "<color=#4DFF6E>free</color>";
    }

    /// One short line on what the structure is: the description's first sentence, trimmed to fit a card.
    public static string WhatItIs(SurfaceBuildingInfo info, int max = 90)
    {
        string d = info?.description;
        if (string.IsNullOrEmpty(d)) return "";
        int end = -1;
        for (int i = 0; i < d.Length - 1; i++)
            if ((d[i] == '.' || d[i] == '!' || d[i] == '?') && d[i + 1] == ' ') { end = i + 1; break; }
        string s = end > 0 ? d.Substring(0, end) : d;
        // A trailing full stop reads as noise on a one-liner.
        s = s.Trim();
        if (s.EndsWith(".")) s = s.Substring(0, s.Length - 1);
        if (s.Length > max) s = s.Substring(0, max - 3).TrimEnd() + "...";
        return s;
    }
}
