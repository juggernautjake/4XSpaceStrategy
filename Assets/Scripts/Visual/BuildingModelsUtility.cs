using UnityEngine;
using M = BuildingKit.Mat;

/// PROCEDURAL BUILDINGS: FARMS, WATER AND POWER (2026-12-18).
///
/// Jacob: "We will need to work on the 3D representations of cities and utilities and stuff."
///
/// Every utility gets a silhouette you can name from across a battlefield:
///   farm          crop-row fields (green or gold by variant), red barn, domed silos, farmhouse; centre-pivot
///                 irrigation on fields; greenhouses from level 2, a glass vertical-farm tower at level 3
///   water         water tower and reservoir (irrigation hub), pump house and tanks (hydro pump), membrane
///                 halls and round clarifiers with an intake pipe (desalination)
///   fission       containment dome, turbine hall and banded vent stack; hyperboloid cooling towers on the
///                 other cells, steaming
///   steam turbine turbine hall, boiler and a smaller cooling tower
///   combustion    boiler house, tall red-and-white chimneys, coal heaps on a conveyor
///   fusion        a tokamak: a white torus girdled by magnet coils and a blue plasma line round a glass
///                 dome and injector spire; radiator fins and cryo tanks on the other cells
///   geothermal    plant hall, wide steaming stacks, well heads and pipe runs on stilts with expansion loops
///   hydro / tidal a curved concrete dam holding a reservoir, spillway, penstocks and turbine hall / a low
///                 barrage of turbine hubs
///   solar         rows of tilted blue panels on legs (inverter house; a glowing receiver tower at level 3)
///   wind          three-bladed turbines on tapered towers (taller with level)
///   power node    a lattice pylon with insulators and cables strung to the cell edges (they meet the next)
///   distribution  a fenced substation: transformers with fins and bushings, busbar gantries, control hut
///   capacitor     rows of tall banks ringed with cyan light
///
/// Second pass (2026-12-18, "really good and iconic"): motion and readability from the surface camera.
/// Rotors turn (wind), steam billows from cooling towers, geothermal stacks and well heads, smoke from the
/// combustion chimneys, mist at the dam's spillway; fusion plasma, capacitor rings (a charging wave down the
/// rows), the solar receiver and substation bushings pulse; pylons carry a blinking top light and, on the
/// globe, both cross-arms; wind farms put a second, smaller turbine on fill cells; the steam turbine plant got
/// its own look (a long turbine hall with a big exhaust duct and a mechanical-draught cooling block instead
/// of borrowing the reactor's hyperboloid) so it no longer reads as a small fission plant.
public static partial class BuildingModels
{
    /// A round pipe from a to b.
    static void Pipe(BuildingKit k, Vector3 a, Vector3 b, float r, M m)
    {
        Vector3 d = b - a; float len = d.magnitude;
        if (len < 0.01f) return;
        k.Lathe(a, new[] { r, r }, new[] { 0f, len }, 8, m, false, false, Quaternion.FromToRotation(Vector3.up, d / len));
    }

    // ============================================================================================
    // AGRICULTURE
    // ============================================================================================

    static M CropOf(BuildingKit k) => (k.variant & 1) == 0 ? CropGreen : CropGold;

    /// Crop rows along x, the battlefield's painted rows under them (9 per cell).
    static void Fields(BuildingKit k, float z0, float z1, M crop)
    {
        if (k.globe) { k.Block(0f, (z0 + z1) * 0.5f, 30f, z1 - z0, 0.5f, crop, 0f, 0f, false, true); return; }
        for (int r = 0; r < 9; r++)
        {
            float z = -16f + (r + 0.28f) / 9f * 32f;
            if (z < z0 || z > z1) continue;
            k.Block(0f, z, 29f, 1.7f, k.R(0.5f, 1.0f), crop.Shade(k.R(0.85f, 1.05f)), 0f, 0f, false, true);
        }
    }

    static void Silo(BuildingKit k, float x, float z, float r, float h)
    {
        k.Cyl(x, z, r, h, Mk(0.78f, 0.78f, 0.76f, 0.35f), 0f, 16);
        k.Dome(x, z, r, r * 0.8f, Metal, h, 16);
    }

    static void Barn(BuildingKit k, float x, float z, float w, float d, float yaw)
    {
        float h = 5.5f;
        float top = k.Block(x, z, w, d, h, Mk(0.58f, 0.18f, 0.14f), 0f, yaw);
        if (top >= h - 0.2f) k.Gable(x, z, w, d, d * 0.5f, RoofSlate, h, yaw);
        if (k.Full)
        {
            var q = Quaternion.Euler(0f, yaw, 0f);
            k.BoxQ(new Vector3(x, 2f, z) + q * new Vector3(0f, 0f, d * 0.5f + 0.05f), new Vector3(3.2f, 4f, 0.1f), q, PaintWhite.Shade(0.9f));
        }
    }

    static void Greenhouses(BuildingKit k, float z0, float z1, int n)
    {
        float span = (z1 - z0) / n;
        for (int i = 0; i < n; i++)
        {
            float z = z0 + (i + 0.5f) * span;
            // a hoop house: half cylinder along x
            k.Lathe(new Vector3(-13f, 0f, z), new[] { span * 0.42f, span * 0.42f }, new[] { 0f, 26f }, 12, GlassPale, true, false, Quaternion.Euler(0f, 0f, -90f));
            if (k.Full) k.Block(0f, z, 25.5f, span * 0.7f, 0.6f, CropGreen, 0f, 0f, false);
        }
    }

    static void Pivot(BuildingKit k, float yaw)
    {
        if (k.globe) return;
        var q = Quaternion.Euler(0f, yaw, 0f);
        k.Cyl(0f, 0f, 0.6f, 4f, Metal, 0f, 8);
        Vector3 prev = new Vector3(0f, 3.6f, 0f);
        for (int i = 1; i <= 3; i++)
        {
            Vector3 p = q * new Vector3(i * 4.6f, 0f, 0f);
            Vector3 top = p + Vector3.up * 3.2f;
            k.Beam(prev, top, 0.25f, Metal, true);
            k.Beam(p + q * new Vector3(0f, 0f, 1.2f), top, 0.15f, Metal, true);
            k.Beam(p + q * new Vector3(0f, 0f, -1.2f), top, 0.15f, Metal, true);
            prev = top;
        }
    }

    static void Farm(BuildingKit k)
    {
        var crop = CropOf(k);
        int lv = k.level;
        if (k.Anchor)
        {
            Fields(k, -16f, -1f, crop);
            Barn(k, -7f, 8.5f, 11f, 7.5f, 0f);
            Silo(k, 3f, 11f, 2.6f, 10f + lv * 2f);
            Silo(k, 8.6f, 11f, 2.6f, 9f + lv * 2f);
            if (lv >= 2) Silo(k, 13f, 9f, 2f, 8f + lv * 2f);
            House(k, 8f, 3.5f, 7f, 5.5f, 1, 180f, Plaster, RoofRed);
            if (k.Full) { Tree(k, -14f, 13f, 1.1f); Tree(k, 13.5f, 1f, 0.9f); k.Block(-1f, 4.5f, 5f, 3f, 2.2f, Metal); }
            if (lv >= 3)
            {
                // a vertical farm: a glass tower of growing floors
                Tower(k, -12f, 2f, 6f, 6f, 8, Metal, Facade.Curtain, Mk(0.22f, 0.40f, 0.22f, 0.8f, 0.8f), 0f, false);
            }
            return;
        }
        if (k.role == Role.FillB && lv >= 2)
        {
            Greenhouses(k, -14f, 2f, lv >= 3 ? 4 : 3);
            Fields(k, 4f, 16f, crop);
            if (k.Full) Hedge(k, 0f, 3f, 31f, 0.3f, LeafDark, 1.2f);
            return;
        }
        Fields(k, -16f, 16f, crop);
        if (k.role == Role.FillA || k.Single) Pivot(k, k.R(0f, 360f));
        if (k.Single)
        {
            Barn(k, 9f, 9f, 9f, 6.5f, 90f);
            Silo(k, 3f, 12f, 2.2f, 9f + lv * 2f);
        }
        if (k.Full && k.Chance(0.5f)) for (int i = 0; i < 4; i++) Tree(k, -15f + i * 2.2f, 15f, 0.8f);
    }

    static void WaterTower(BuildingKit k, float x, float z, float h, float r)
    {
        for (int l = 0; l < 4; l++)
        {
            float a = l * Mathf.PI * 0.5f + 0.785f;
            k.Beam(new Vector3(x + Mathf.Cos(a) * r * 0.9f, -1f, z + Mathf.Sin(a) * r * 0.9f), new Vector3(x + Mathf.Cos(a) * r * 0.5f, h, z + Mathf.Sin(a) * r * 0.5f), 0.45f, Metal, true);
        }
        k.Cyl(x, z, 0.6f, h, Metal, 0f, 8);
        k.Lathe(new Vector3(x, h, z), new[] { 0.5f, r, r, r * 0.7f, 0.05f }, new[] { 0f, r * 0.6f, r * 1.3f, r * 1.6f, r * 1.75f }, 16, SteelBlue.Tinted(0.4f), false, true);
    }

    static void Reservoir(BuildingKit k, float x, float z, float r)
    {
        k.Lathe(new Vector3(x, 0f, z), new[] { r, r, r - 0.5f }, new[] { 0f, 1.2f, 1.2f }, 24, Concrete, false);
        k.Lathe(new Vector3(x, 0.9f, z), new[] { r - 0.5f, r - 0.5f }, new[] { 0f, 0.05f }, 24, Water, true);
    }

    static void IrrigationHub(BuildingKit k)
    {
        WaterTower(k, -7f, -6f, 14f + k.level * 3f, 3.6f);
        Reservoir(k, 6f, 5f, 8f);
        k.Block(-8f, 9f, 9f, 6f, 4f, Concrete);
        k.Gable(-8f, 9f, 9f, 6f, 2f, RoofSlate, 4f);
        Pipe(k, new Vector3(-3.5f, 1f, 9f), new Vector3(15f, 1f, 9f), 0.5f, Metal);
        Pipe(k, new Vector3(-7f, 1f, -2.5f), new Vector3(-7f, 1f, 6f), 0.5f, Metal);
        if (k.level >= 2) Tank(k, 11f, -10f, 3f, 5f, Metal);
    }

    static void HydroPump(BuildingKit k)
    {
        Tower(k, -4f, -5f, 12f, 9f, 2, Concrete, Facade.Bands, Glass, 0f);
        Tank(k, 8f, -8f, 3f, 6f + k.level, Metal);
        Tank(k, 8f, 2f, 3f, 6f + k.level, Metal);
        Pipe(k, new Vector3(2f, 1.2f, -5f), new Vector3(5f, 1.2f, -8f), 0.6f, SteelBlue);
        Pipe(k, new Vector3(-4f, 1.2f, -0.5f), new Vector3(-4f, 1.2f, 15f), 0.7f, SteelBlue);
        if (k.Full) for (int i = 0; i < 3; i++) k.Block(-12f + i * 3f, 9f, 1.4f, 1.4f, 1.8f, SteelBlue);
    }

    static void Desalination(BuildingKit k)
    {
        // Membrane halls and round clarifiers; an intake pipe runs off the cell toward the sea.
        int halls = 1 + (k.level >= 2 ? 1 : 0);
        for (int i = 0; i < halls; i++)
        {
            float z = -10f + i * 8.5f;
            float top = k.Block(-4f, z, 20f, 7f, 6f, White);
            if (top >= 5.8f && k.Full)
                for (int v = 0; v < 5; v++) k.Block(-12f + v * 4f, z, 1.6f, 7.2f, 0.9f, Metal, top, 0f, false);
        }
        Reservoir(k, 9f, 8f, 5.5f);
        Reservoir(k, -6f, 9f, 5f);
        Pipe(k, new Vector3(9f, 1f, -3f), new Vector3(16f, 1f, -3f), 0.9f, SteelBlue);
        Pipe(k, new Vector3(9f, 1f, -3f), new Vector3(9f, 1f, 2.5f), 0.6f, SteelBlue);
    }

    // ============================================================================================
    // ELECTRICAL
    // ============================================================================================

    static void ContainmentDome(BuildingKit k, float x, float z, float r, float h)
    {
        k.Cyl(x, z, r, h, White, 0f, 24);
        k.Dome(x, z, r, r * 0.9f, White, h, 24);
        if (k.Full)
        {
            k.Lathe(new Vector3(x, h * 0.35f, z), new[] { r + 0.05f, r + 0.05f }, new[] { 0f, 0.5f }, 24, Trim, false);
            k.Block(x, z - r, 3f, 2f, 3.5f, Concrete);
        }
    }

    static void TurbineHall(BuildingKit k, float x, float z, float w, float d, float h)
    {
        float top = k.Block(x, z, w, d, h, ConcreteDark.Glow(0.2f));
        if (top < h - 0.3f) return;
        k.Block(x, z, w * 0.98f, d * 0.6f, 1.2f, Metal, top, 0f, false);
        if (k.Full)
        {
            for (int i = 0; i < 5; i++) k.Block(x - w * 0.4f + i * w * 0.2f, z, 1.2f, d * 0.4f, 1.6f, Metal.Shade(0.8f), top + 1.2f, 0f, false);
            k.BoxQ(new Vector3(x, h * 0.75f, z + d * 0.5f + 0.05f), new Vector3(w * 0.85f, 1.4f, 0.1f), Quaternion.identity, Glass);
        }
    }

    static void BandedStack(BuildingKit k, float x, float z, float r, float h, bool smoke = false)
    {
        int bands = 6;
        for (int i = 0; i < bands; i++)
        {
            float y0 = h * i / bands, y1 = h * (i + 1) / bands;
            float r0 = Mathf.Lerp(r, r * 0.7f, y0 / h), r1 = Mathf.Lerp(r, r * 0.7f, y1 / h);
            k.Lathe(new Vector3(x, y0, z), new[] { r0, r1 }, new[] { 0f, y1 - y0 }, 12, (i & 1) == 1 ? HazardRed : PaintWhite, i == bands - 1);
        }
        TopLight(k, new Vector3(x + r * 0.6f, h + 0.3f, z));
        if (smoke) Plume(k, new Vector3(x, h + r * 0.6f, z), r * 1.5f, h * 0.45f, Smoke, 3, 0.11f);
    }

    static void Fission(BuildingKit k)
    {
        int lv = k.level;
        float towerH = 38f + lv * 8f;
        if (k.Single)
        {
            ContainmentDome(k, -7f, -6f, 6f, 8f + lv);
            CoolingTower(k, 6f, 5f, 8.5f, towerH * 0.75f);
            TurbineHall(k, -8f, 8f, 12f, 7f, 8f);
            return;
        }
        if (k.Anchor)
        {
            ContainmentDome(k, -5f, -4f, 8f, 11f + lv * 2f);
            TurbineHall(k, 2f, 9f, 24f, 9f, 11f + lv);
            BandedStack(k, 11f, -9f, 1.3f, 34f + lv * 6f);
            if (k.Full)
            {
                k.Block(10f, -1f, 6f, 6f, 6f, Concrete);
                for (int i = 0; i < 3; i++) k.Block(13.5f, -13f + i * 2.5f, 1.2f, 1.6f, 4f, DarkMetal);
            }
            return;
        }
        if (k.role == Role.FillA) CoolingTower(k, 0f, 0f, 13f, towerH);
        else
        {
            CoolingTower(k, -2f, 2f, 10.5f, towerH * 0.85f);
            k.Block(11f, -11f, 7f, 5f, 4f, Concrete);
            Pipe(k, new Vector3(11f, 1f, -8.5f), new Vector3(11f, 1f, 15f), 0.8f, Metal);
        }
    }

    /// A mechanical-draught cooling block: a long low box crowned with a row of fan stacks, each steaming.
    static void CoolingCells(BuildingKit k, float x, float z, float w, float d, int fans)
    {
        float h = 7f;
        float top = k.Block(x, z, w, d, h, Concrete.Shade(0.97f));
        if (top < h - 0.3f) return;
        if (k.Full) for (int i = 0; i < 3; i++) k.Block(x, z - d * 0.5f - 0.05f, w * 0.92f, 0.12f, 1.2f, DarkMetal, 1.2f + i * 1.8f, 0f, false);
        for (int i = 0; i < fans; i++)
        {
            float fx = x - w * 0.5f + (i + 0.5f) * w / fans;
            float r = Mathf.Min(w / fans, d) * 0.38f;
            k.Lathe(new Vector3(fx, h, z), new[] { r, r * 1.08f }, new[] { 0f, 2.6f }, 14, Concrete.Shade(1.05f), false);
            k.Lathe(new Vector3(fx, h + 0.6f, z), new[] { r * 0.95f, r * 0.95f }, new[] { 0f, 1.9f }, 14, ConcreteDark.Shade(0.4f), true);
            if (k.Full)
            {
                // the fan, turning
                Spin(k, new Vector3(fx, h + 2.3f, z), Vector3.up, 3f);
                for (int b = 0; b < 3; b++) k.BoxQ(new Vector3(fx, h + 2.3f, z), new Vector3(r * 1.8f, 0.12f, 0.5f), Quaternion.Euler(0f, b * 60f, 0f), DarkMetal, true);
                k.EndAnim();
            }
            Plume(k, new Vector3(fx, h + 3.4f, z), r * 1.1f, 12f, Steam, 2, 0.12f);
        }
    }

    static void SteamTurbine(BuildingKit k)
    {
        // Pre-space-age steam: a long turbine hall under a raised exhaust duct, a tall boiler house with
        // twin stacks, and a mechanical-draught cooling block (fans, not a hyperboloid: that is fission's).
        int lv = k.level;
        if (k.Anchor)
        {
            TurbineHall(k, -2f, -7f, 26f, 10f, 9f + lv);
            float bh = 18f + lv * 2f;
            float top = k.Block(-8f, 7f, 11f, 10f, bh, Brick.Glow(0.25f));
            if (top > bh - 0.5f)
            {
                k.Block(-8f, 7f, 11.4f, 10.4f, 0.8f, DarkMetal, top - 0.8f, 0f, false);
                for (int c = 0; c < 2; c++)
                {
                    float cx = -11f + c * 6f;
                    k.Lathe(new Vector3(cx, top, 7f), new[] { 1.3f, 1.0f }, new[] { 0f, 12f + lv * 2f }, 10, DarkMetal, true);
                    Plume(k, new Vector3(cx, top + 12.5f + lv * 2f, 7f), 1.8f, 14f, SmokeLight, 2, 0.12f);
                }
            }
            // the exhaust duct from boiler to turbine hall
            k.BoxQ(new Vector3(-2f, 12f + lv, 0f), new Vector3(3f, 2.6f, 9f), Quaternion.identity, Rust, true);
            if (k.Single) CoolingCells(k, 8f, 8f, 13f, 7f, 2);
            else Tank(k, 9f, 8f, 3.5f, 8f, Metal);
            return;
        }
        CoolingCells(k, 0f, -4f, 28f, 10f, 3 + (lv >= 3 ? 1 : 0));
        Pipe(k, new Vector3(-14f, 1.5f, 6f), new Vector3(14f, 1.5f, 6f), 0.9f, Metal);
        Pipe(k, new Vector3(-14f, 1.5f, 8.5f), new Vector3(14f, 1.5f, 8.5f), 0.9f, Rust);
        if (k.Full) Tank(k, 10f, 12f, 2.5f, 5f, White);
    }

    static void Combustion(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            float top = k.Block(-4f, -3f, 16f, 14f, 20f + lv * 2f, Rust.Shade(0.95f).Glow(0.15f));
            if (top > 18f && k.Full) k.Block(-4f, -3f, 16.2f, 3f, 1.5f, DarkMetal, top - 6f, 0f, false);
            BandedStack(k, 8f, -9f, 1.8f, 44f + lv * 6f, true);
            if (!k.Single) BandedStack(k, 8f, -2f, 1.8f, 40f + lv * 6f, true);
            TurbineHall(k, -4f, 10f, 18f, 6f, 9f);
            if (k.Single)
                k.Lathe(new Vector3(9f, 0f, 9f), new[] { 5.5f, 2f, 0.3f }, new[] { 0f, 3.5f, 4.2f }, 10, Mk(0.12f, 0.12f, 0.13f), true);
            return;
        }
        // coal yard: heaps on a conveyor, a train of hoppers
        for (int i = 0; i < 2; i++)
            k.Lathe(new Vector3(-6f + i * 11f, 0f, -4f), new[] { 6.5f, 2.5f, 0.3f }, new[] { 0f, 4.5f + lv, 5.4f + lv }, 10, Mk(0.12f, 0.12f, 0.13f), true);
        k.Beam(new Vector3(-14f, 1f, 4f), new Vector3(14f, 6f, 4f), 1.2f, Metal.Shade(0.8f), true);
        if (k.Full)
            for (int c = 0; c < 4; c++) k.Block(-12f + c * 7f, 11f, 5.5f, 2.8f, 3f, Rust);
    }

    static void Fusion(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            float R = k.Single ? 8f : 10f, rt = k.Single ? 2.2f : 2.8f;
            k.Cyl(0f, 0f, R + rt + 1.5f, 1.4f, Concrete, 0f, 28);
            float cy = 1.4f + rt + 0.4f;
            k.Torus(new Vector3(0f, cy, 0f), R, rt, White, 40, 12);
            // magnet coils girdling the torus
            if (k.Full)
            {
                int coils = 16;
                for (int i = 0; i < coils; i++)
                {
                    float a = i * 360f / coils;
                    var q = Quaternion.Euler(0f, -a, 0f);
                    var p = q * new Vector3(R, 0f, 0f) + new Vector3(0f, cy, 0f);
                    k.Torus(p, rt + 0.25f, 0.35f, DarkMetal, 12, 4, q * Quaternion.Euler(90f, 0f, 0f));
                }
            }
            // the plasma line, breathing
            Pulse(k, 0.45f);
            k.Torus(new Vector3(0f, cy + rt * 0.75f, 0f), R, 0.32f, GlowBlue, 40, 6, null, true);
            k.Torus(new Vector3(0f, cy, 0f), R + rt * 0.92f, 0.25f, GlowBlue, 40, 6, null, true);
            k.EndAnim();
            // central glass dome and injector spire
            float dr = R - rt - 0.4f;
            k.Dome(0f, 0f, dr, dr * 1.1f + lv, GlassPale.Glow(0.6f), 1.4f, 20);
            k.Cone(0f, 0f, 0.9f, 0.1f, 18f + lv * 5f, White, 1.4f + dr, 8);
            Pulse(k, 1.1f);
            k.Sphere(new Vector3(0f, 1.4f + dr + 18f + lv * 5f, 0f), 0.7f, GlowBlue, 6, true);
            k.EndAnim();
            // the outer ring of four field coil pylons, glowing at the top: a crown that reads from orbit
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f, pr = R + rt + 2.6f;
                float px = Mathf.Cos(a) * pr, pz = Mathf.Sin(a) * pr;
                k.Lathe(new Vector3(px, 0f, pz), new[] { 1.1f, 0.7f }, new[] { 0f, 9f + lv * 2f }, 8, White, true);
                Pulse(k, 0.45f, i * 0.25f);
                k.Sphere(new Vector3(px, 9.6f + lv * 2f, pz), 0.75f, GlowBlue, 6, true);
                k.EndAnim();
            }
            return;
        }
        // radiators and cryo tanks
        int fins = 6 + lv;
        for (int i = 0; i < fins; i++) k.Block(-12f + i * (24f / (fins - 1)), -6f, 0.5f, 12f, 8f + lv, Metal, 0f, 0f, true);
        for (int i = 0; i < 3; i++) Tank(k, -9f + i * 9f, 9f, 2.8f, 7f + lv * 2f, White);
        if (k.Full) Pipe(k, new Vector3(-14f, 1.5f, 3f), new Vector3(14f, 1.5f, 3f), 0.6f, GlowBlue.WithCol(new Color(0.5f, 0.7f, 0.9f)).Emit(0.4f));
    }

    static void Geothermal(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            TurbineHall(k, -5f, -4f, 16f, 12f, 9f + lv);
            for (int i = 0; i < (k.Single ? 1 : 2); i++)
            {
                float x = 8f, z = -9f + i * 9f;
                k.Lathe(new Vector3(x, 0f, z), new[] { 3.6f, 3.2f, 3.4f }, new[] { 0f, 10f + lv * 2f, 12f + lv * 2f }, 16, Concrete, false);
                k.Lathe(new Vector3(x, 9f + lv * 2f, z), new[] { 3.1f, 3.1f }, new[] { 0f, 2.9f }, 16, ConcreteDark.Shade(0.4f), true);
                Plume(k, new Vector3(x, 12f + lv * 2f, z), 3.2f, 18f, Steam, 3, 0.09f);
            }
            Pipe(k, new Vector3(-14f, 2.5f, 9f), new Vector3(14f, 2.5f, 9f), 0.7f, Metal);
            return;
        }
        // well field: wellheads joined by pipes on stilts with expansion loops
        for (int i = 0; i < 3; i++)
        {
            float x = -10f + i * 10f, z = -8f;
            k.Block(x, z, 2.5f, 2.5f, 2.2f, Rust);
            if (k.Full) k.Cyl(x, z, 0.3f, 4f, Metal, 2.2f, 6);
            Pipe(k, new Vector3(x, 2.5f, z + 1.2f), new Vector3(x, 2.5f, 6f), 0.45f, Metal);
        }
        Pipe(k, new Vector3(-15f, 2.5f, 6f), new Vector3(-3f, 2.5f, 6f), 0.55f, Metal);
        // expansion loop: up and over
        Pipe(k, new Vector3(-3f, 2.5f, 6f), new Vector3(-3f, 7f, 6f), 0.55f, Metal);
        Pipe(k, new Vector3(-3f, 7f, 6f), new Vector3(3f, 7f, 6f), 0.55f, Metal);
        Pipe(k, new Vector3(3f, 7f, 6f), new Vector3(3f, 2.5f, 6f), 0.55f, Metal);
        Pipe(k, new Vector3(3f, 2.5f, 6f), new Vector3(15f, 2.5f, 6f), 0.55f, Metal);
        if (k.Full) for (int s = -12; s <= 12; s += 4) k.Beam(new Vector3(s, 0f, 6f), new Vector3(s, 2f, 6f), 0.3f, Concrete, true);
        // a fumarole in the well field: a hot turquoise pool, steaming
        k.Lathe(new Vector3(0f, 0f, -8f), new[] { 3.6f, 3.2f, 2.8f }, new[] { 0f, 0.35f, 0.35f }, 14, Mk(0.78f, 0.74f, 0.62f), false);
        k.Lathe(new Vector3(0f, 0.3f, -8f), new[] { 2.8f, 2.8f }, new[] { 0f, 0.04f }, 14, Mk(0.22f, 0.66f, 0.70f, 0.9f), true);
        Plume(k, new Vector3(0f, 1.5f, -8f), 1.8f, 9f, Steam, 3, 0.13f);
    }

    static void Hydro(BuildingKit k)
    {
        int lv = k.level;
        float h = 16f + lv * 5f;
        // reservoir on +z, the dam across the middle (gently curved), turbine hall at its foot on -z
        k.Block(0f, 8.5f, 32f, 15f, h - 2f, Water, 0f, 0f, false, true);
        int segs = 6;
        for (int i = 0; i < segs; i++)
        {
            float x = -16f + (i + 0.5f) * 32f / segs;
            float bow = 1.5f * (1f - Mathf.Pow(x / 16f, 2f));
            k.Block(x, bow, 32f / segs + 0.3f, 3.5f, h, Concrete, 0f, -x * 0.25f);
            k.Block(x, bow - 2.5f, 32f / segs + 0.3f, 2f, h * 0.55f, Concrete.Shade(0.95f), 0f, -x * 0.25f);
        }
        // spillway (white water) and road on the crest
        k.Prism(0f, -4f, 6f, new[] { new Vector2(2.5f, h - 1f), new Vector2(2.5f, h - 1.2f), new Vector2(-9f, 0.2f), new Vector2(-9f, 0.6f) }, Steam.WithCol(new Color(0.86f, 0.92f, 0.96f)), 0f, 0f);
        TurbineHall(k, 8f, -9f, 12f, 7f, 7f);
        Pipe(k, new Vector3(5f, h * 0.6f, 0f), new Vector3(5f, 2f, -6f), 0.9f, Metal);
        Pipe(k, new Vector3(11f, h * 0.6f, 0f), new Vector3(11f, 2f, -6f), 0.9f, Metal);
        if (k.Full) { StreetLamp(k, -12f, 1.5f); k.Block(-12f, -9f, 5f, 5f, 4f, Concrete); }
        // tailrace water below the dam and mist where the spillway lands
        k.Block(-2f, -13.5f, 20f, 5f, 0.3f, Water, 0f, 0f, false, true);
        Plume(k, new Vector3(0f, 1f, -12.5f), 2.6f, 6f, Steam.WithCol(new Color(0.9f, 0.94f, 0.97f)), 3, 0.2f);
    }

    static void Tidal(BuildingKit k)
    {
        k.Block(0f, 0f, 32f, 5f, 6f, Concrete);
        k.Block(0f, 6f, 32f, 7f, 3.5f, Water, 0f, 0f, false, true);
        k.Block(0f, -6f, 32f, 7f, 2.5f, Water, 0f, 0f, false, true);
        int hubs = 3 + k.level;
        for (int i = 0; i < hubs; i++)
        {
            float x = -13f + i * 26f / (hubs - 1);
            k.Lathe(new Vector3(x, 3f, -3f), new[] { 1.3f, 1.6f, 1.3f, 0.2f }, new[] { 0f, 1.5f, 5f, 6.5f }, 12, Mk(0.30f, 0.50f, 0.60f, 0.4f), true, true, Quaternion.Euler(90f, 0f, 0f));
            if (k.Full) k.Block(x, 0f, 2.6f, 5.2f, 1.2f, Metal, 6f, 0f, false);
        }
    }

    static void Solar(BuildingKit k)
    {
        int rows = 6;
        float tilt = 25f + k.variant * 3f;
        for (int r = 0; r < rows; r++)
        {
            float z = -16f + (r + 0.5f) * 32f / rows;
            if (k.Anchor && k.level >= 2 && r >= 4 && !k.Single) continue;   // room for the inverter / tower
            float len = k.globe ? 29f : 28.5f;
            k.BoxQ(new Vector3(0f, 1.7f, z), new Vector3(len, 0.14f, 3.6f), Quaternion.Euler(-tilt, 0f, 0f), SolarPanel, true);
            if (k.Full)
            {
                // module seams and the legs
                for (int s = -3; s <= 3; s++) k.BoxQ(new Vector3(s * 4f, 1.75f, z), new Vector3(0.06f, 0.16f, 3.62f), Quaternion.Euler(-tilt, 0f, 0f), Metal);
                for (int s = -2; s <= 2; s++)
                {
                    k.Beam(new Vector3(s * 6.5f, -0.5f, z - 1f), new Vector3(s * 6.5f, 1.2f, z - 1f), 0.15f, Metal, true);
                    k.Beam(new Vector3(s * 6.5f, -0.5f, z + 1f), new Vector3(s * 6.5f, 2.3f, z + 1f), 0.15f, Metal, true);
                }
            }
        }
        if (k.Anchor && k.level >= 2 && !k.Single)
        {
            k.Block(-9f, 11f, 6f, 4f, 3f, White);
            if (k.level >= 3)
            {
                // a solar power tower: a receiver glowing at the top
                k.Lathe(new Vector3(6f, 0f, 11f), new[] { 2.2f, 1.4f }, new[] { 0f, 38f }, 12, Concrete, true);
                Pulse(k, 0.25f);
                k.Cyl(6f, 11f, 2.2f, 4f, GlowOrange.WithCol(new Color(1f, 0.85f, 0.5f)), 38f, 12, true);
                k.EndAnim();
                TopLight(k, new Vector3(6f, 42.5f, 11f));
            }
        }
    }

    static void Turbine(BuildingKit k, float x, float z, float h, float yaw, float spin)
    {
        k.Lathe(new Vector3(x, 0f, z), new[] { 1.5f, 1.2f, 0.75f }, new[] { 0f, h * 0.4f, h }, 12, White, true, false, null, true);
        var q = Quaternion.Euler(0f, yaw, 0f);
        Vector3 top = new Vector3(x, h, z);
        k.BoxQ(top + q * new Vector3(0f, 1.1f, -1.2f), new Vector3(2.2f, 2.4f, 6f), q, White, true);
        Vector3 hub = top + q * new Vector3(0f, 1.1f, 2.2f);
        // the rotor turns about the nacelle's axis (real ones ~15 rpm)
        Spin(k, hub, q * Vector3.forward, 1.3f);
        k.Sphere(hub, 1.1f, White, 8, true);
        float L = h * 0.48f;
        for (int b = 0; b < 3; b++)
        {
            var bq = q * Quaternion.Euler(0f, 0f, spin + b * 120f);
            // tapered blade: root, mid, tip
            k.BoxQ(hub + bq * new Vector3(0f, L * 0.25f, 0.2f), new Vector3(1.6f, L * 0.5f, 0.35f), bq, White, true);
            k.BoxQ(hub + bq * new Vector3(0f, L * 0.75f, 0.2f), new Vector3(0.9f, L * 0.5f, 0.25f), bq, White, true);
            // a red tip band, so the turning reads even when the blade is a sliver
            if (k.Full) k.BoxQ(hub + bq * new Vector3(0f, L * 0.95f, 0.2f), new Vector3(0.92f, L * 0.1f, 0.27f), bq, HazardRed, true);
        }
        k.EndAnim();
        if (k.Full) { k.Block(x + 3f, z + 2f, 2.4f, 2f, 2.5f, Metal); k.Sphere(top + new Vector3(0f, 2.4f, 0f), 0.25f, Beacon, 6, true); }
    }

    static void Wind(BuildingKit k)
    {
        // Every rotor on a world faces the same prevailing wind (variant only nudges it).
        float h = 40f + k.level * 12f;
        float yaw = 30f + k.variant * 4f;
        if (k.Anchor || k.Single) Turbine(k, 0f, 0f, h, yaw, k.R(0f, 120f));
        else
        {
            // fill cells: two smaller turbines on the diagonal, so a farm reads as a FIELD of rotors
            Turbine(k, -7f, -7f, h * 0.72f, yaw, k.R(0f, 120f));
            Turbine(k, 7f, 7f, h * 0.72f, yaw, k.R(0f, 120f));
        }
        if (k.Full) Hedge(k, 6f, -10f, 10f, 0.01f, Gravel, 0.1f);
    }

    static void PowerNode(BuildingKit k)
    {
        float h = 22f + k.level * 4f;
        Pylon(k, 0f, 0f, h, 0f);
        TopLight(k, new Vector3(0f, h + 0.4f, 0f), 0.5f);
        if (k.Full)
        {
            // cables to the cell edges, where the next pylon's meet them
            for (int arm = 0; arm < 2; arm++)
            {
                float ay = h * (0.72f + arm * 0.16f) - 1.8f, span = h * (arm == 0 ? 0.42f : 0.3f) * 0.9f;
                for (int s = -1; s <= 1; s += 2)
                {
                    Cable(k, new Vector3(s * span, ay, 0f), new Vector3(s * span, ay - 1.2f, 16f), 1.2f);
                    Cable(k, new Vector3(s * span, ay, 0f), new Vector3(s * span, ay - 1.2f, -16f), 1.2f);
                }
            }
            k.Block(0f, 0f, 6f, 6f, 0.2f, Gravel, 0f, 0f, false);
        }
    }

    static void Transformer(BuildingKit k, float x, float z)
    {
        k.Block(x, z, 4f, 3f, 3.6f, Mk(0.42f, 0.48f, 0.44f, 0.3f));
        if (k.Full)
        {
            for (int f = -3; f <= 3; f++) k.BoxQ(new Vector3(x + f * 0.55f, 1.8f, z + 1.75f), new Vector3(0.12f, 2.8f, 0.5f), Quaternion.identity, Metal.Shade(0.7f));
            for (int b = -1; b <= 1; b++) k.Lathe(new Vector3(x + b * 1.2f, 3.6f, z), new[] { 0.25f, 0.18f, 0.06f }, new[] { 0f, 1.8f, 2f }, 8, White, true, false, null, true);
        }
    }

    static void Substation(BuildingKit k)
    {
        int n = 2 + k.level;
        for (int i = 0; i < n; i++) Transformer(k, -11f + i * (22f / Mathf.Max(1, n - 1)), -6f);
        // busbar gantries
        for (int g = -1; g <= 1; g += 2)
        {
            k.Beam(new Vector3(g * 12f, 0f, 4f), new Vector3(g * 12f, 11f, 4f), 0.6f, Metal, true);
            k.Beam(new Vector3(g * 12f, 0f, 9f), new Vector3(g * 12f, 11f, 9f), 0.6f, Metal, true);
        }
        k.BoxQ(new Vector3(0f, 11f, 4f), new Vector3(24.5f, 0.6f, 0.6f), Quaternion.identity, Metal, true);
        k.BoxQ(new Vector3(0f, 11f, 9f), new Vector3(24.5f, 0.6f, 0.6f), Quaternion.identity, Metal, true);
        if (k.Full) for (int l = -1; l <= 1; l++) k.BoxQ(new Vector3(l * 5f, 9.8f, 6.5f), new Vector3(0.15f, 0.15f, 5f), Quaternion.identity, DarkMetal);
        Tower(k, 10f, 13f, 7f, 4f, 1, Concrete, Facade.Bands, Glass, 0f);
        // live busbars: a faint electric-blue hum along the gantry
        Pulse(k, 0.8f);
        k.BoxQ(new Vector3(0f, 10.4f, 6.5f), new Vector3(24f, 0.22f, 0.22f), Quaternion.identity, GlowBlue.Emit(0.7f), true);
        k.EndAnim();
        if (k.Full)
        {
            // fence
            Hedge(k, 0f, 0f, 30f, 30f, Metal.Shade(0.6f), 2.2f);
        }
    }

    static void Capacitor(BuildingKit k)
    {
        k.Block(0f, 0f, 30f, 30f, 0.5f, ConcreteDark, 0f, 0f, false);
        int rows = 3, cols = 2 + k.level;
        float h = 7f + k.level * 2f;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                float x = -11f + c * 22f / Mathf.Max(1, cols - 1), z = -9f + r * 7.5f;
                k.Lathe(new Vector3(x, 0.5f, z), new[] { 1.6f, 1.6f, 1.3f }, new[] { 0f, h, h + 0.6f }, 14, SteelBlue, true);
                // a charging wave runs down the rows
                Pulse(k, 0.5f, c / (float)cols * 0.6f + r * 0.13f);
                k.Torus(new Vector3(x, 0.5f + h * 0.7f, z), 1.65f, 0.16f, GlowCyan, 16, 4, null, true);
                k.Torus(new Vector3(x, 0.5f + h * 0.4f, z), 1.65f, 0.16f, GlowCyan, 16, 4, null, true);
                k.Cyl(x, z, 0.9f, 0.3f, GlowCyan, 1.1f + h, 10, true);
                k.EndAnim();
            }
        k.Block(0f, 12.5f, 14f, 4f, 3.5f, Metal);
        if (k.Full) for (int f = 0; f < 4; f++) k.Cyl(-5f + f * 3.4f, 12.5f, 1.2f, 0.4f, DarkMetal, 3.5f, 10);
    }

    static void SunGrove(BuildingKit k)
    {
        // Sylvans: a ring of tall trees round glowing light-gathering crystals.
        int n = 7 + k.level;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            float r = 11f;
            Tree(k, Mathf.Cos(a) * r, Mathf.Sin(a) * r, k.R(1.6f, 2.2f));
        }
        for (int c = 0; c < 3 + k.level; c++)
        {
            float a = c * 2.1f, r = c == 0 ? 0f : 4.5f;
            float h = 6f + k.level * 2f + k.R(0f, 3f);
            k.Lathe(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), new[] { 0.9f, 1.1f, 0.05f }, new[] { 0f, h * 0.7f, h }, 6, GlowCyan.WithCol(new Color(0.85f, 1f, 0.55f)).Emit(0.8f), false);
        }
    }
}
