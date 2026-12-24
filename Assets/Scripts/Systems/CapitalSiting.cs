using UnityEngine;

// ============================================================================================
// CAPITAL SITING — "where is a good place to build my capital?" (2026-12-24)
//
// Raptok's #1 new-player pain point: a player looking at a fresh world has no idea whether it even
// HAS the mix of resources their people need, let alone where to drop the capitol. A species needs
// several things at once (the Terrans need food AND water, but a world with only those has no metal or
// energy), and nothing on the choosing/placing screen said so.
//
// This does NOT take the decision away — the capitol is still placed by the player (the opening was
// deliberately built around founding your own capital). It gives GUIDANCE:
//   * Assess(world)        — one plain line: which of the four economic basics (metal, energy, food,
//                            water) this world has, and which are thin, so the player can plan. Shown
//                            in the capitol-placement instruction.
//   * ResourceFacing(world)— a direction toward where those resources cluster, so the placement camera
//                            can land looking at the good ground (SurfaceCamera.Enter's `towards`).
//
// Reads the same SurfaceIndex the yield numbers and the map overlays read, so it can never disagree
// with them. Cheap: Assess is a handful of Best() lookups (cached per world); ResourceFacing is one
// pass over the grid, run once when the placement step opens.
// ============================================================================================
public static class CapitalSiting
{
    // The four pillars a young capital lives on, each mapped to the surface index that supplies it.
    // Energy is whichever of the three generation indices this world does best (a volcanic world burns
    // geothermal, a bright dry one runs on sun), so "energy" is assessed against the best of them.
    static readonly SurfaceIndexKind[] EnergyKinds =
        { SurfaceIndexKind.Geothermal, SurfaceIndexKind.Solar, SurfaceIndexKind.Wind };

    /// 0 = none (below the yield floor), 1 = some, 2 = rich.
    static int Level(CelestialBody b, SurfaceIndexKind k)
    {
        float v = SurfaceIndex.Best(b, k);
        if (v < SurfaceIndex.Floor(k)) return 0;
        return v >= 0.8f ? 2 : 1;
    }

    /// The best energy index this world offers, and its level.
    static int EnergyLevel(CelestialBody b, out SurfaceIndexKind best)
    {
        best = SurfaceIndexKind.Solar;
        int lvl = 0;
        float bestV = -1f;
        foreach (var k in EnergyKinds)
        {
            int l = Level(b, k);
            float v = SurfaceIndex.Best(b, k);
            if (l > lvl || (l == lvl && v > bestV)) { lvl = l; bestV = v; best = k; }
        }
        return lvl;
    }

    static string EnergyWord(SurfaceIndexKind k) => k switch
    {
        SurfaceIndexKind.Geothermal => "geothermal heat",
        SurfaceIndexKind.Wind => "wind",
        _ => "sunlight",
    };

    /// One plain line on what this world offers the capital: what is strong, and what is thin or missing
    /// (the part a new player most needs to hear). "" if there is no surface to read.
    public static string Assess(CelestialBody b)
    {
        if (b == null || b.surface == null) return "";

        int metal = Level(b, SurfaceIndexKind.Mineral);
        int food = Level(b, SurfaceIndexKind.Fertile);
        int water = Level(b, SurfaceIndexKind.Water);
        int energy = EnergyLevel(b, out var energyKind);

        var strong = new System.Collections.Generic.List<string>();
        var thin = new System.Collections.Generic.List<string>();
        void Sort(int lvl, string rich, string word)
        {
            if (lvl >= 2) strong.Add(rich);
            else if (lvl <= 0) thin.Add(word);
        }
        Sort(metal, "metal", "metal");
        Sort(energy, EnergyWord(energyKind), "energy");
        Sort(food, "farmland", "food");
        Sort(water, "water", "water");

        // All four covered, nothing thin: a clean endorsement.
        if (thin.Count == 0 && metal > 0 && energy > 0 && food > 0 && water > 0)
        {
            string lead = strong.Count > 0 ? $"Strong {Join(strong)}; all four basics are here" : "All four basics — metal, energy, food and water — are here";
            return $"<color=#9FEBA6>{lead}.</color> A solid place for a capital — site it central to the resources.";
        }

        var sb = new System.Text.StringBuilder();
        if (strong.Count > 0) sb.Append($"Good {Join(strong)} here. ");
        if (thin.Count > 0)
        {
            sb.Append($"<color=#FFCE6B>Thin on {Join(thin)}</color> — ");
            sb.Append(thin.Count == 1
                ? $"you'll want a colony or trade for {thin[0]}."
                : "plan colonies or trade to cover the gaps.");
        }
        else
        {
            sb.Append("Site the capitol central to the resources so they fall inside its build range.");
        }
        return sb.ToString().TrimEnd();
    }

    static string Join(System.Collections.Generic.List<string> xs)
    {
        if (xs.Count == 0) return "";
        if (xs.Count == 1) return xs[0];
        if (xs.Count == 2) return $"{xs[0]} and {xs[1]}";
        return string.Join(", ", xs.GetRange(0, xs.Count - 1)) + " and " + xs[xs.Count - 1];
    }

    /// A local-space direction toward where the capital's resources cluster, for SurfaceCamera.Enter's
    /// `towards`, so placement lands looking at the good ground. null when nothing stands out.
    ///
    /// Each present pillar contributes its OWN unit centroid (the averaged direction of its best tiles),
    /// and the pillars are summed as unit vectors so one very abundant resource cannot drag the camera
    /// off a spot that balances all four.
    public static Vector3? ResourceFacing(CelestialBody b)
    {
        var s = b?.surface;
        if (s == null || s.width <= 0 || s.height <= 0) return null;

        EnergyLevel(b, out var energyKind);
        var kinds = new[] { SurfaceIndexKind.Mineral, SurfaceIndexKind.Fertile, SurfaceIndexKind.Water, energyKind };

        Vector3 total = Vector3.zero;
        foreach (var k in kinds)
        {
            if (SurfaceIndex.Best(b, k) < SurfaceIndex.Floor(k)) continue;
            float thr = SurfaceIndex.TopFractionThreshold(b, k, 0.25f);
            float floor = SurfaceIndex.Floor(k);
            Vector3 acc = Vector3.zero;
            for (int x = 0; x < s.width; x++)
                for (int y = 0; y < s.height; y++)
                {
                    float v = SurfaceIndex.Get(b, k, x, y);
                    if (v >= thr && v >= floor) acc += SphereGrid.CellDir(s, x, y);
                }
            if (acc.sqrMagnitude > 1e-4f) total += acc.normalized;
        }
        return total.sqrMagnitude > 1e-4f ? total.normalized : (Vector3?)null;
    }
}
