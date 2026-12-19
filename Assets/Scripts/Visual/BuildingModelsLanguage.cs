using UnityEngine;
using M = BuildingKit.Mat;

/// PROCEDURAL BUILDINGS: THE VISUAL LANGUAGE (2026-12-18, second pass).
///
/// Jacob: "continue work on making the models/assets for the utilities and city stuff all really good and
/// iconic."
///
/// The surface camera sees buildings from above at an angle and small, so a model has to say what it is in
/// three ways, strongest first:
///
///   1. GROUND (Apron, globe surface only): every cell stands on a pad edged in its build-menu category
///      colour, the same colours the build tabs and the old placeholder blocks used:
///        power      dark gravel, hazard-YELLOW edge
///        industry   brown yard, ORANGE edge
///        science    pale plaza, VIOLET edge that glows faintly at night
///        military   dark concrete, RED edge
///        civil      asphalt streets, an edge in the OWNER'S colour whose street lights come on at night
///        farms, water, settlements and species buildings stand on their own ground (fields, water, grass)
///      Wind turbines and pylons get a small round pad instead of a square (they are points on the map).
///   2. SILHOUETTE: one landmark shape per building, never shared: hyperboloid cooling towers (fission),
///      a white torus with a blue plasma line (fusion), turning three-bladed rotors (wind), tilted blue panel
///      rows (solar), a curved dam (hydro), wide steaming stacks (geothermal), red-and-white chimneys
///      (combustion), lattice pylons (power node), transformer yards under gantries (distribution), glowing
///      cylinder banks (capacitor); headframes, spoil terraces, sawtooth halls, fractionating columns and a
///      flare, domes and dishes; houses -> streets -> perimeter blocks -> towers -> the glass tower and
///      plaza -> the ziggurat; the capitol's gold spire or dome.
///   3. MOTION (cheap, in the vertex shader; BuildingKit.Anim): rotors and radars turn, steam and smoke
///      billow from every stack and tower, plasma, capacitor rings, coils and flares pulse, beacons blink.
///      A ruin never moves.
public static partial class BuildingModels
{
    static readonly M Smoke = Mk(0.34f, 0.33f, 0.32f, 0.05f);
    static readonly M SmokeLight = Mk(0.58f, 0.57f, 0.56f, 0.05f);

    // ============================================================================================
    // 1. GROUND
    // ============================================================================================

    static void Apron(BuildingKit k)
    {
        var t = k.type;
        switch (t)
        {
            case SurfaceBuildingType.Road: case SurfaceBuildingType.Interstate:
            case SurfaceBuildingType.Settlement: case SurfaceBuildingType.HydroPlant: case SurfaceBuildingType.TidalGenerator:
            case SurfaceBuildingType.SpawningReef: case SurfaceBuildingType.MotherTree: case SurfaceBuildingType.SunGrove:
            case SurfaceBuildingType.Habitat: case SurfaceBuildingType.ColonyShipBase:
                return;
        }
        var info = SurfaceBuildingDatabase.Get(t);
        if (info == null) return;
        M pad, edge;
        switch (info.category)
        {
            case SurfaceBuildingCategory.Electrical:
                pad = Mk(0.33f, 0.33f, 0.32f); edge = Mk(0.95f, 0.80f, 0.16f, 0.25f); break;
            case SurfaceBuildingCategory.Industry:
                pad = Mk(0.40f, 0.34f, 0.27f); edge = Mk(0.93f, 0.50f, 0.16f, 0.25f); break;
            case SurfaceBuildingCategory.Science:
                pad = Mk(0.70f, 0.71f, 0.74f, 0.15f); edge = Mk(0.62f, 0.42f, 0.96f, 0.3f, 0f, 0f, 0.3f); break;
            case SurfaceBuildingCategory.Military:
                pad = Mk(0.29f, 0.30f, 0.29f); edge = Mk(0.82f, 0.18f, 0.14f, 0.25f); break;
            case SurfaceBuildingCategory.Civil:
                pad = Mk(0.22f, 0.22f, 0.23f, 0.08f); edge = Mk(0.80f, 0.80f, 0.78f, 0.2f, 0.9f, 1f); break;
            default:
                return;   // agriculture: the fields are the ground
        }
        if (t == SurfaceBuildingType.WindFarm || t == SurfaceBuildingType.PowerNode)
        {
            k.Lathe(Vector3.zero, new[] { 6.5f, 6.5f }, new[] { 0f, 0.2f }, 16, pad, true, false, null, true);
            k.Lathe(Vector3.zero, new[] { 7.3f, 7.3f, 6.5f }, new[] { 0f, 0.3f, 0.3f }, 16, edge, false, false, null, true);
            return;
        }
        const float S = 30.6f, W = 1.0f;
        k.Block(0f, 0f, S, S, 0.1f, pad, 0f, 0f, false, true);   // low: models with their own slabs (0.2+) sit clear of it
        float o = S * 0.5f - W * 0.5f;
        k.Block(0f, o, S, W, 0.3f, edge, 0f, 0f, false, true);
        k.Block(0f, -o, S, W, 0.3f, edge, 0f, 0f, false, true);
        k.Block(o, 0f, W, S - 2f * W, 0.3f, edge, 0f, 0f, false, true);
        k.Block(-o, 0f, W, S - 2f * W, 0.3f, edge, 0f, 0f, false, true);
    }

    // ============================================================================================
    // 3. MOTION
    // ============================================================================================

    /// A plume: `puffs` spheres of radius r born at `vent`, each swelling as it rises `rise` metres (with a
    /// little drift downwind) and thinning away, staggered so the column is continuous. Ruins are cold.
    static void Plume(BuildingKit k, Vector3 vent, float r, float rise, M m, int puffs = 3, float speed = 0.1f)
    {
        if (k.ruin > 0) return;
        float ph0 = k.R();
        Vector3 drift = new Vector3(rise * 0.28f, 0f, rise * 0.12f);
        for (int i = 0; i < puffs; i++)
        {
            k.Anim(BuildingKit.AnimBillow, vent, Vector3.up * rise + drift, speed, ph0 + i / (float)puffs);
            k.Sphere(vent, r, m, k.globe ? 8 : 10, true);
            k.EndAnim();
        }
    }

    /// Following parts glow in and out (emission parts only): speed in cycles/s, phase 0..1.
    static void Pulse(BuildingKit k, float speed, float phase = 0f)
        => k.Anim(BuildingKit.AnimPulse, Vector3.zero, Vector3.zero, speed, phase);

    /// Following parts turn about `axis` through `pivot` at `radPerSec`.
    static void Spin(BuildingKit k, Vector3 pivot, Vector3 axis, float radPerSec)
        => k.Anim(BuildingKit.AnimSpin, pivot, axis, radPerSec, k.R());

    /// Following parts swing to and fro about `axis` through `pivot` by `degrees` either way.
    static void Rock(BuildingKit k, Vector3 pivot, Vector3 axis, float degrees, float cyclesPerSec)
        => k.Anim(BuildingKit.AnimRock, pivot, axis.normalized * Mathf.Max(0.5f, degrees), cyclesPerSec, k.R());

    /// A red aviation light (blinks) on top of something tall.
    static void TopLight(BuildingKit k, Vector3 at, float r = 0.4f) => k.Sphere(at, r, Beacon, 6, true);
}
