using UnityEngine;
using M = BuildingKit.Mat;

/// PROCEDURAL BUILDINGS: INDUSTRY, SCIENCE, MILITARY, CONSTRUCTION SITES (2026-12-18).
///
/// Jacob: "We will need to work on the 3D representations of cities and utilities and stuff."
///
///   mine            headframe with sheave wheels, winding house, conveyor gallery to an ore bin at the
///                   pit's rim (the battlefield cuts the pit itself; the globe draws terraced rings);
///                   terraced spoil heaps and haul trucks on the other cells
///   deep core mine  a lattice drilling derrick, heat exchangers, a glowing shaft (globe)
///   factory         sawtooth-roofed halls with glazed north lights, chimneys, docks, tanks
///   refinery        fractionating columns with platforms, spherical tanks on legs, a tank farm, a pipe
///                   rack and a flare stack burning at the top
///   magma forge     a dark basalt forge with glowing vents, a crucible and glowing-rimmed chimneys
///   research lab    a lab block with an observatory dome, a mast and a dish
///   research centre a glass campus building, a slotted observatory, a big dish
///   accelerator     a low ring with a violet beam line, a detector hall; beamline berms on other cells
///   deep space arr. big steerable dishes
///   cultural inst.  a domed museum and a stepped amphitheatre
///   proving grounds earth berms, bunkers, an observation tower, target frames, scorched craters
///   resonance spire a twisted glowing crystal spire on a basalt plinth
///   deep archive    a monolith over sunken vault entrances with ice-blue light
///   spaceport       control tower with a lit cab, terminal, pads with markings and a parked shuttle,
///                   barrel-roofed hangars and fuel tanks
///   shipyard        twin lattice gantry towers with a bridge crane over a hull in its cradle
///   orbital foundry a mass-driver rail on trestles ringed with glowing coils, the foundry hall
///   site            (any building under construction) slab, scaffolding, tower crane
///
/// Second pass (2026-12-18): motion. Headframe sheave wheels (now spoked) and the deep-core drill head turn,
/// the factory chimneys smoke, the refinery flare and forge vents flicker, the accelerator ring, the
/// mass-driver coils (a wave running up the rail) and the deep-core shaft pulse, research and deep-space
/// dishes slowly slew, the spaceport tower's radar sweeps and the construction crane's jib swings.
public static partial class BuildingModels
{
    // ============================================================================================
    // INDUSTRY
    // ============================================================================================

    static void Headframe(BuildingKit k, float x, float z, float h, float yaw)
    {
        var q = Quaternion.Euler(0f, yaw, 0f);
        Vector3 P(float lx, float ly, float lz) => new Vector3(x, ly, z) + q * new Vector3(lx, 0f, lz);
        var m = Rust.Tinted(0.25f);
        for (int s = -1; s <= 1; s += 2)
        {
            k.Beam(P(s * 2.2f, -1f, -1.5f), P(s * 1.2f, h, 0f), 0.6f, m, true);
            k.Beam(P(s * 2.2f, -1f, 1.5f), P(s * 1.2f, h, 0f), 0.6f, m, true);
            k.Beam(P(s * 2f, -1f, 9f), P(s * 1.2f, h * 0.95f, 0.5f), 0.55f, m, true);   // back legs toward the winding house
        }
        if (k.Full)
            for (int i = 1; i < 5; i++)
            {
                float y = h * i / 5f, w = Mathf.Lerp(2.2f, 1.2f, y / h);
                k.BoxQ(P(0f, y, -0.6f), new Vector3(w * 2f, 0.25f, 0.25f), q, m);
            }
        k.BoxQ(P(0f, h + 0.5f, 0f), new Vector3(3.2f, 1f, 2.4f), q, DarkMetal, true);
        // sheave wheels, spoked, winding
        for (int w = -1; w <= 1; w += 2)
        {
            Vector3 c = P(w * 0.7f, h + 2.2f, 0f);
            Spin(k, c, q * Vector3.right, w * 1.6f);
            k.Torus(c, 1.6f, 0.2f, DarkMetal, 16, 4, q * Quaternion.Euler(0f, 0f, 90f), true);
            if (k.Full)
                for (int sp = 0; sp < 3; sp++)
                    k.BoxQ(c, new Vector3(0.15f, 3.1f, 0.15f), q * Quaternion.Euler(sp * 60f, 0f, 0f), Metal);
            k.EndAnim();
        }
    }

    static void SpoilHeap(BuildingKit k, float x, float z, float r, float h, M m)
    {
        int terr = 3;
        var rr = new float[terr * 2 + 1]; var yy = new float[terr * 2 + 1];
        for (int i = 0; i < terr; i++)
        {
            float t0 = i / (float)terr, t1 = (i + 1) / (float)terr;
            rr[i * 2] = Mathf.Lerp(r, r * 0.25f, t0); yy[i * 2] = h * t0;
            rr[i * 2 + 1] = Mathf.Lerp(r, r * 0.25f, t1) + r * 0.12f; yy[i * 2 + 1] = h * t1;
        }
        rr[terr * 2] = r * 0.18f; yy[terr * 2] = h;
        k.Lathe(new Vector3(x, 0f, z), rr, yy, 12, m, true);
    }

    static void HaulTruck(BuildingKit k, float x, float z, float yaw)
    {
        if (k.globe) return;
        var q = Quaternion.Euler(0f, yaw, 0f);
        k.BoxQ(new Vector3(x, 2.4f, z) + q * new Vector3(0f, 0f, -1f), new Vector3(4.5f, 2.2f, 6f), q * Quaternion.Euler(-6f, 0f, 0f), PaintYellow);
        k.BoxQ(new Vector3(x, 2.6f, z) + q * new Vector3(-1.2f, 0f, 3f), new Vector3(2f, 2.4f, 2f), q, PaintYellow.Shade(0.9f));
        for (int w = 0; w < 4; w++)
        {
            var p = new Vector3(x, 1.1f, z) + q * new Vector3((w & 1) == 0 ? -2.2f : 2.2f, 0f, (w & 2) == 0 ? -2.5f : 2.8f);
            k.BoxQ(p, new Vector3(0.9f, 2.2f, 2.2f), q, DarkMetal);
        }
    }

    static void Mine(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            // The battlefield digs the pit (radius ~11.5 m at the middle of this cell); everything stands round it.
            if (k.globe)
                for (int i = 0; i < 3; i++) k.Lathe(new Vector3(0f, 0f, 0f), new[] { 11f - i * 3f, 11f - i * 3f }, new[] { 0f, 0.4f - i * 0.1f }, 16, i == 2 ? Mk(0.12f, 0.11f, 0.10f) : Dirt.Shade(1f - i * 0.15f), true, false, null, true);
            Headframe(k, 11.5f, -10.5f, 18f + lv * 4f, 0f);
            float top = k.Block(12f, 2f, 6f, 9f, 7f, Brick);
            if (top >= 6.8f) k.Gable(12f, 2f, 6f, 9f, 2.5f, RoofSlate, 7f, 90f);
            // conveyor gallery up to an ore bin
            k.Beam(new Vector3(-12f, 1f, 12.5f), new Vector3(3f, 12f, 12.5f), 1.6f, Metal.Shade(0.85f), true);
            k.Block(-12.5f, 12.5f, 5f, 4f, 9f, Rust, 0f);
            if (k.Full) for (int s = 0; s < 3; s++) k.Beam(new Vector3(-6f + s * 4.5f, 0f, 12.5f), new Vector3(-6f + s * 4.5f, 5f + s * 3.2f, 12.5f), 0.4f, Metal);
            if (k.Single) SpoilHeap(k, -11f, -11f, 4.5f, 5f, Gravel);
            return;
        }
        SpoilHeap(k, -3f, -2f, 11f, 8f + lv * 2f, k.role == Role.FillA ? Gravel : Dirt);
        HaulTruck(k, 9f, 9f, k.R(0f, 360f));
        if (k.Full && k.role == Role.FillB) k.Beam(new Vector3(-15f, 6f, 12f), new Vector3(15f, 2f, 12f), 1.4f, Metal.Shade(0.85f), true);
    }

    static void DeepCoreMine(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            if (k.globe)
            {
                k.Lathe(Vector3.zero, new[] { 10f, 10f }, new[] { 0f, 0.4f }, 16, Mk(0.15f, 0.14f, 0.13f), true, false, null, true);
            }
            // the shaft's glowing throat, breathing (the battlefield cuts the pit; on the globe it is a disc)
            Pulse(k, 0.35f);
            k.Torus(new Vector3(0f, 0.5f, 0f), 4f, 0.8f, GlowOrange, 16, 4, null, true);
            k.EndAnim();
            // derrick off to the pit's rim
            float h = 34f + lv * 8f;
            float bx = 11.5f, bz = -10.5f;
            for (int c = 0; c < 4; c++)
            {
                float sx = (c & 1) == 0 ? -1f : 1f, sz = (c & 2) == 0 ? -1f : 1f;
                k.Beam(new Vector3(bx + sx * 3f, -1f, bz + sz * 3f), new Vector3(bx + sx * 0.6f, h, bz + sz * 0.6f), 0.5f, Rust.Tinted(0.3f), true);
            }
            if (k.Full)
                for (int i = 1; i < 7; i++)
                {
                    float y = h * i / 7f, w = Mathf.Lerp(3f, 0.6f, y / h);
                    k.BoxQ(new Vector3(bx, y, bz), new Vector3(w * 2f, 0.3f, w * 2f), Quaternion.identity, Rust);
                }
            k.Block(bx, bz, 2.2f, 2.2f, 4f, DarkMetal, h);
            k.Sphere(new Vector3(bx, h + 4.4f, bz), 0.4f, Beacon, 6, true);
            // the rotary table at the derrick's foot, turning the string
            Spin(k, new Vector3(bx, 1f, bz), Vector3.up, 2.2f);
            k.BoxQ(new Vector3(bx, 1.2f, bz), new Vector3(4.2f, 0.8f, 1.2f), Quaternion.identity, PaintYellow, true);
            k.EndAnim();
            for (int i = 0; i < 3; i++) Tank(k, 12.5f, 1f + i * 4.6f, 1.9f, 8f + lv * 2f, Metal);
            k.Block(-11f, 12f, 8f, 6f, 6f, DarkMetal.Glow(0.3f));
            return;
        }
        SpoilHeap(k, 0f, -3f, 10f, 10f + lv * 2f, Mk(0.25f, 0.22f, 0.20f));
        for (int i = 0; i < 3; i++) k.Block(-10f + i * 10f, 11f, 6f, 4f, 4f, Metal);
    }

    static void SawtoothHall(BuildingKit k, float x, float z, float w, float d, float h, M wall)
    {
        float top = k.Block(x, z, w, d, h, wall);
        if (top < h - 0.3f) return;
        int teeth = Mathf.Max(2, Mathf.RoundToInt(d / 4.5f));
        float t = d / teeth;
        for (int i = 0; i < teeth; i++)
        {
            float zz = z - d * 0.5f + (i + 0.5f) * t;
            // right-triangle prism: vertical glazed face toward +z (north light)
            k.Prism(x, zz, w, new[] { new Vector2(-t * 0.5f, 0f), new Vector2(t * 0.5f, 0f), new Vector2(t * 0.5f, 2.6f) }, RoofSlate.Tinted(0.2f), top, 0f, 1, Glass.Glow(0.7f));
        }
        if (k.Full)
            for (int b = 0; b < 3; b++)
                k.BoxQ(new Vector3(x - w * 0.3f + b * w * 0.3f, 2f, z - d * 0.5f - 0.05f), new Vector3(4f, 4f, 0.12f), Quaternion.identity, PaintYellow.Shade(0.75f));
    }

    static void Factory(BuildingKit k)
    {
        int lv = k.level;
        var wall = k.Chance(0.5f) ? Brick : Mk(0.60f, 0.60f, 0.58f);
        SawtoothHall(k, -2f, -3f, 24f, 18f, 7f + lv, wall);
        float stack = 20f + lv * 5f;
        k.Lathe(new Vector3(12.5f, 0f, -10f), new[] { 1.4f, 1.0f }, new[] { 0f, stack }, 12, Brick, true);
        if (k.Full) k.Lathe(new Vector3(12.5f, stack - 1.5f, -10f), new[] { 1.15f, 1.15f }, new[] { 0f, 1f }, 12, DarkMetal, false);
        if (lv >= 2 || k.Anchor) k.Lathe(new Vector3(12.5f, 0f, -5f), new[] { 1.1f, 0.8f }, new[] { 0f, stack * 0.8f }, 12, Brick, true);
        Tower(k, -8f, 11.5f, 12f, 6f, 2 + (lv >= 3 ? 1 : 0), Concrete, Facade.Bands, Glass, 0f);
        Tank(k, 8f, 11f, 2.6f, 6f, Metal);
        Plume(k, new Vector3(12.5f, stack + 1f, -10f), 2f, 14f, Smoke, 3, 0.12f);
        if (lv >= 2 || k.Anchor) Plume(k, new Vector3(12.5f, stack * 0.8f + 1f, -5f), 1.6f, 11f, SmokeLight, 2, 0.14f);
    }

    static void FracColumn(BuildingKit k, float x, float z, float r, float h)
    {
        k.Lathe(new Vector3(x, 0f, z), new[] { r, r, r * 0.6f, 0.1f }, new[] { 0f, h, h + r * 0.5f, h + r * 0.7f }, 12, Metal, false);
        if (k.Full)
            for (float y = 6f; y < h; y += 6f) k.Lathe(new Vector3(x, y, z), new[] { r + 1.1f, r + 1.1f }, new[] { 0f, 0.2f }, 12, PaintYellow.Shade(0.8f), true, true);
    }

    static void Refinery(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            FracColumn(k, -9f, -8f, 1.8f, 26f + lv * 4f);
            FracColumn(k, -4f, -9f, 1.4f, 32f + lv * 4f);
            FracColumn(k, 1f, -8f, 1.2f, 22f + lv * 4f);
            // spheres on legs
            for (int i = 0; i < 2; i++)
            {
                float x = -8f + i * 10f, z = 7f, r = 4f;
                if (k.Full)
                    for (int l = 0; l < 6; l++)
                    {
                        float a = l * Mathf.PI / 3f;
                        k.Beam(new Vector3(x + Mathf.Cos(a) * r * 0.8f, -1f, z + Mathf.Sin(a) * r * 0.8f), new Vector3(x + Mathf.Cos(a) * r * 0.8f, 4.5f, z + Mathf.Sin(a) * r * 0.8f), 0.4f, Metal, true);
                    }
                else k.Cyl(x, z, r * 0.5f, 4.5f, Metal, 0f, 8);
                k.Sphere(new Vector3(x, 4.5f + r * 0.4f, z), r, White, 16);
            }
            // flare stack
            float fh = 30f + lv * 5f;
            k.Cyl(12f, -12f, 0.6f, fh, HazardRed, 0f, 8);
            Pulse(k, 1.7f);
            k.Cone(12f, -12f, 1.2f, 0.05f, 3.5f, GlowOrange, fh, 8, true);
            k.EndAnim();
            Plume(k, new Vector3(12f, fh + 3.8f, -12f), 1.2f, 8f, Smoke, 2, 0.18f);
            // pipe rack
            for (int p = 0; p < 3; p++) Pipe(k, new Vector3(-14f, 4f + p * 0.9f, -1f), new Vector3(14f, 4f + p * 0.9f, -1f), 0.35f, p == 1 ? Rust : Metal);
            if (k.Full) for (int s = -12; s <= 12; s += 6) { k.Beam(new Vector3(s, -0.5f, -1f), new Vector3(s, 6f, -1f), 0.4f, DarkMetal, true); }
            return;
        }
        // tank farm
        int tanks = k.role == Role.FillA ? 4 : 2 + lv;
        for (int i = 0; i < tanks; i++)
        {
            float x = (i % 2 == 0 ? -7f : 7f), z = (i < 2 ? -7f : 7f);
            if (i >= 4) { x = 0f; z = 0f; }
            Tank(k, x, z, 5.5f, 7f + lv, (i & 1) == 0 ? White : Metal);
            if (k.Full) Hedge(k, x, z, 13f, 13f, Concrete, 1.2f);
        }
    }

    static void MagmaForge(BuildingKit k)
    {
        // Pyrothians: a stepped basalt forge, glowing vents, a crucible, chimneys with glowing rims.
        var basalt = Mk(0.17f, 0.15f, 0.14f, 0.2f);
        k.Lathe(new Vector3(-3f, 0f, -2f), new[] { 13f, 9f, 9f, 6f }, new[] { 0f, 6f, 6f, 10f + k.level * 2f }, 6, basalt, true);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI / 3f + 0.5f;
            Pulse(k, 0.6f, i / 6f);
            k.BoxQ(new Vector3(-3f + Mathf.Cos(a) * 10.8f, 2.5f, -2f + Mathf.Sin(a) * 10.8f), new Vector3(2.2f, 1.6f, 0.4f), Quaternion.Euler(0f, -a * Mathf.Rad2Deg + 90f, 0f), GlowOrange, true);
            k.EndAnim();
        }
        k.Lathe(new Vector3(10f, 0f, 10f), new[] { 2f, 4f, 4f }, new[] { 0f, 3f, 3.3f }, 14, basalt, false);
        k.Lathe(new Vector3(10f, 2.8f, 10f), new[] { 3.6f, 3.6f }, new[] { 0f, 0.1f }, 14, GlowOrange, true, false, null, true);
        for (int c = 0; c < 2; c++)
        {
            float h = 22f + k.level * 5f - c * 4f;
            k.Lathe(new Vector3(-6f + c * 6f, 0f, -2f), new[] { 1.8f, 1.2f }, new[] { 0f, h }, 10, basalt, false);
            k.Lathe(new Vector3(-6f + c * 6f, h - 0.6f, -2f), new[] { 1.21f, 1.21f }, new[] { 0f, 0.6f }, 10, GlowOrange, true, false, null, true);
            Plume(k, new Vector3(-6f + c * 6f, h + 0.5f, -2f), 1.8f, 12f, Smoke, 2, 0.12f);
        }
    }

    // ============================================================================================
    // SCIENCE
    // ============================================================================================

    static void Observatory(BuildingKit k, float x, float z, float r, float h)
    {
        k.Cyl(x, z, r, h, White, 0f, 20);
        k.Dome(x, z, r, r, Metal.Shade(1.1f), h, 20);
        if (k.Full) k.BoxQ(new Vector3(x, h + r * 0.55f, z + r * 0.3f), new Vector3(1.2f, r * 1.0f, r * 1.3f), Quaternion.Euler(-35f, 0f, 0f), DarkMetal);
    }

    static void ResearchLab(BuildingKit k)
    {
        int lv = k.level;
        Tower(k, -4f, -4f, 18f, 11f, 2 + lv, White, Facade.Bands, Glass, 0f);
        Observatory(k, 9f, 7f, 4f + lv * 0.5f, 5f);
        k.Cyl(-12f, 9f, 0.2f, 14f + lv * 3f, Metal, 0f, 6, true);
        k.Sphere(new Vector3(-12f, 14.2f + lv * 3f, 9f), 0.35f, Beacon, 6, true);
        if (lv >= 2) { Rock(k, new Vector3(-4f, 0f, 10f), Vector3.up, 40f, 0.03f); Dish(k, -4f, 10f, 3.5f, 50f, 200f, 3f); k.EndAnim(); }
    }

    static void ResearchCenter(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            Tower(k, -2f, -5f, 24f, 14f, 4 + lv, Concrete, Facade.Curtain, k.Pick(GlassTints), 0f);
            Observatory(k, 9f, 9f, 5f + lv * 0.5f, 6f);
            Rock(k, new Vector3(-9f, 0f, 9f), Vector3.up, 35f, 0.025f);
            Dish(k, -9f, 9f, 5f + lv, 55f, 150f, 4f);
            k.EndAnim();
            TopLight(k, new Vector3(-2f + 10f, (4 + lv) * Floor + 0.5f, -5f - 5f));
            return;
        }
        Tower(k, -6f, -2f, 12f, 22f, 3 + lv, White, Facade.Bands, Glass, 0f);
        Tower(k, 8f, -6f, 10f, 12f, 2 + lv, White, Facade.Curtain, Glass, 0f);
        if (k.Full) { Tree(k, 8f, 8f, 1f); Tree(k, 12f, 11f, 0.8f); Tree(k, 5f, 12f, 0.9f); }
    }

    static void Accelerator(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor)
        {
            float R = 12.5f;
            k.Torus(new Vector3(0f, 0.6f, 0f), R, 1.6f, Concrete, 48, 8);
            Pulse(k, 0.7f);
            k.Torus(new Vector3(0f, 2.15f, 0f), R, 0.25f, GlowViolet, 48, 4, null, true);
            k.EndAnim();
            // detector hall straddling the ring, injector and service blocks
            float top = k.Block(R, 0f, 7f, 9f, 10f + lv * 2f, White);
            if (top > 9f && k.Full) k.Lathe(new Vector3(R, top, 0f), new[] { 2.5f, 2.5f }, new[] { 0f, 1.2f }, 12, SteelBlue, true);
            k.Block(-R, 0f, 5f, 6f, 6f, White);
            k.Block(0f, 0f, 8f, 5f, 4f + lv, Concrete);
            if (k.Full) Pipe(k, new Vector3(-R + 2.5f, 1.5f, 0f), new Vector3(-4f, 1.5f, 0f), 0.5f, GlowViolet.Emit(0.6f));
            return;
        }
        // beamline berm along x, klystron gallery beside it
        k.Prism(0f, 0f, 32f, new[] { new Vector2(-4f, 0f), new Vector2(4f, 0f), new Vector2(2f, 2.5f), new Vector2(-2f, 2.5f) }, Leaf.Shade(0.9f), 0f, 0f);
        Pulse(k, 0.7f, k.R());
        k.Block(0f, 2.4f, 32f, 0.5f, 0.2f, GlowViolet, 2.5f, 0f, false, true);
        k.EndAnim();
        k.Block(0f, -9f, 24f, 5f, 4f + lv, White);
        if (k.Full) for (int i = 0; i < 6; i++) k.Block(-10f + i * 4f, -12.5f, 1.5f, 1.5f, 2f, Metal);
    }

    static void DeepSpaceArray(BuildingKit k)
    {
        float r = k.Anchor ? 11f + k.level : 7.5f + k.level * 0.5f;
        // every dish in the array tracks the same sky: a slow slew to and fro
        k.Anim(BuildingKit.AnimRock, new Vector3(0f, 0f, -1f), Vector3.up * 30f, 0.02f, 0f);
        Dish(k, 0f, -1f, r, 45f + k.variant * 8f, 30f + k.variant * 40f + (int)k.role * 25f, 5f + k.level);
        k.EndAnim();
        k.Block(10f, 12f, 8f, 5f, 3.2f, Concrete);
    }

    static void Cultural(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor || k.Single)
        {
            Colonnade(k, 0f, -6f, 22f, 12f, 9f + lv, 0f, Plaster, false);
            k.Cyl(0f, -6f, 5f, 3f, Plaster, 10.2f + lv, 20);
            k.Dome(0f, -6f, 5f, 5f, Gold.Tinted(0.25f), 13.2f + lv, 20);
            if (k.Full) { Tree(k, -12f, 11f, 1f); Tree(k, 12f, 11f, 1f); }
            if (k.Single) return;
        }
        // amphitheatre: stepped rings round a stage
        float rIn = 4f;
        for (int s = 0; s < 5; s++)
        {
            float r0 = rIn + s * 1.8f;
            k.Lathe(new Vector3(0f, 0f, 3f), new[] { r0 + 1.8f, r0 + 1.8f, r0 }, new[] { 0f, 0.5f + s * 0.55f, 0.5f + s * 0.55f }, 24, Plaster.Shade(0.95f), false);
        }
        k.Cyl(0f, 3f, rIn, 0.3f, Mk(0.5f, 0.36f, 0.24f), 0f, 20);
    }

    static void ProvingGrounds(BuildingKit k)
    {
        var earth = Mk(0.45f, 0.38f, 0.28f);
        // berms
        for (int i = 0; i < 2; i++)
            k.Prism(0f, -10f + i * 16f, 28f, new[] { new Vector2(-3.5f, 0f), new Vector2(3.5f, 0f), new Vector2(1f, 3.5f), new Vector2(-1f, 3.5f) }, earth, 0f, 0f);
        // bunker with firing slit
        float top = k.Block(-8f, -2f, 8f, 6f, 3f, Concrete);
        if (top > 2.8f && k.Full) k.BoxQ(new Vector3(-8f, 2.1f, 1.05f), new Vector3(5f, 0.5f, 0.1f), Quaternion.identity, Glass.Glow(0f));
        // observation tower
        float th = 10f + k.level * 3f;
        for (int c = 0; c < 4; c++)
        {
            float sx = (c & 1) == 0 ? -1f : 1f, sz = (c & 2) == 0 ? -1f : 1f;
            k.Beam(new Vector3(9f + sx * 1.6f, -1f, -2f + sz * 1.6f), new Vector3(9f + sx * 1.1f, th, -2f + sz * 1.1f), 0.3f, DarkMetal, true);
        }
        k.Block(9f, -2f, 3.6f, 3.6f, 2.6f, Concrete.Glow(0.6f), th, 0f, false, true);
        // targets and craters in the lane
        if (k.Full)
            for (int t = 0; t < 3; t++)
            {
                k.BoxQ(new Vector3(-10f + t * 8f, 1.6f, 13f), new Vector3(2.4f, 3.2f, 0.2f), Quaternion.identity, t == 1 ? HazardRed : PaintWhite);
                k.Cyl(-6f + t * 8f, 2f, 1.4f + t * 0.3f, 0.12f, Mk(0.15f, 0.14f, 0.13f), 0f, 10);
            }
    }

    static void ResonanceSpire(BuildingKit k)
    {
        var basalt = Mk(0.20f, 0.12f, 0.10f, 0.2f);
        k.Lathe(Vector3.zero, new[] { 9f, 7f, 4f }, new[] { 0f, 3f, 5f }, 8, basalt, true);
        float h = 36f + k.level * 12f;
        int seg = k.globe ? 4 : 10;
        float y = 5f;
        for (int i = 0; i < seg; i++)
        {
            float t = i / (float)seg;
            float s = Mathf.Lerp(3.2f, 0.5f, t), hh = (h - 5f) / seg;
            k.BoxQ(new Vector3(0f, y + hh * 0.5f, 0f), new Vector3(s, hh * 1.05f, s), Quaternion.Euler(0f, i * 17f, 0f), (i & 1) == 0 ? GlowOrange.Emit(0.9f) : Mk(0.45f, 0.20f, 0.10f, 0.6f, 0f, 0f, 0.4f), true);
            y += hh;
        }
        k.Sphere(new Vector3(0f, y + 0.8f, 0f), 1.2f, GlowOrange, 8, true);
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.PI * 2f / 3f;
            k.Cone(Mathf.Cos(a) * 7f, Mathf.Sin(a) * 7f, 1.5f, 0.05f, 10f + k.level * 2f, GlowOrange.Emit(0.6f), 0f, 5);
        }
    }

    static void DeepArchive(BuildingKit k)
    {
        var stone = Mk(0.30f, 0.32f, 0.36f, 0.3f);
        // a monolith over a sunken court and ramped vault doors
        k.Block(0f, 0f, 4f, 2.5f, 16f + k.level * 4f, stone);
        if (k.Full) k.BoxQ(new Vector3(0f, 8f + k.level * 2f, 1.3f), new Vector3(0.4f, 14f + k.level * 4f, 0.1f), Quaternion.identity, GlowCyan.WithCol(new Color(0.5f, 0.75f, 0.95f)));
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? -9f : 9f;
            k.Prism(x, 6f, 7f, new[] { new Vector2(-4f, 0f), new Vector2(4f, 0f), new Vector2(4f, 3.5f) }, stone.Shade(0.9f), 0f, 90f);
            k.BoxQ(new Vector3(x, 1.4f, 9.8f), new Vector3(4f, 2.6f, 0.15f), Quaternion.identity, GlowCyan.WithCol(new Color(0.5f, 0.75f, 0.95f)), true);
        }
        k.Dome(0f, -9f, 6f, 2.5f, Mk(0.55f, 0.60f, 0.62f), 0f, 16);
    }

    // ============================================================================================
    // MILITARY
    // ============================================================================================

    static void ControlTower(BuildingKit k, float x, float z, float h)
    {
        k.Lathe(new Vector3(x, 0f, z), new[] { 3f, 1.8f, 1.8f }, new[] { 0f, h * 0.3f, h }, 12, Concrete, false);
        k.Lathe(new Vector3(x, h, z), new[] { 2.2f, 3.6f, 3.6f, 3.0f }, new[] { 0f, 1.2f, 4f, 4.4f }, 12, Glass.Glow(1f), true);
        k.Cyl(x, z, 3.3f, 0.6f, White, h + 4.4f, 12);
        k.Cyl(x, z, 0.15f, 6f, Metal, h + 5f, 6, true);
        k.Sphere(new Vector3(x, h + 11f, z), 0.4f, Beacon, 6, true);
        // the sweeping radar on the cab roof
        Spin(k, new Vector3(x, h + 6.2f, z), Vector3.up, 1.6f);
        k.BoxQ(new Vector3(x, h + 6.2f, z) + new Vector3(0f, 0f, 0.5f), new Vector3(5f, 1.1f, 0.3f), Quaternion.Euler(-12f, 0f, 0f), White, true);
        k.EndAnim();
    }

    static void Shuttle(BuildingKit k, float x, float z, float yaw)
    {
        var q = Quaternion.Euler(0f, yaw, 0f);
        k.Lathe(new Vector3(x, 2.5f, z) + q * new Vector3(0f, 0f, -8f), new[] { 1.2f, 2.4f, 2.4f, 1.4f, 0.2f }, new[] { 0f, 1.5f, 10f, 14f, 16f }, 12, White, true, true, q * Quaternion.Euler(90f, 0f, 0f), true);
        k.Prism(x, z, 4f, new[] { new Vector2(-7f, 0f), new Vector2(7f, 0f), new Vector2(0f, 0.6f) }, Trim, 2.2f, yaw + 90f);
        k.BoxQ(new Vector3(x, 5f, z) + q * new Vector3(0f, 0f, -6f), new Vector3(0.3f, 4f, 3f), q, Trim, true);
        for (int l = 0; l < 3; l++) k.Beam(new Vector3(x, 2.5f, z) + q * new Vector3(l == 0 ? 0f : (l == 1 ? -1.5f : 1.5f), 0f, l == 0 ? 5f : -4f), new Vector3(x, 0f, z) + q * new Vector3(l == 0 ? 0f : (l == 1 ? -2f : 2f), 0f, l == 0 ? 5f : -4f), 0.3f, DarkMetal);
    }

    static void Hangar(BuildingKit k, float x, float z, float w, float d, float r)
    {
        k.Block(x, z, w, d, 1f, Concrete);
        k.Lathe(new Vector3(x - w * 0.5f, 1f, z), new[] { r, r }, new[] { 0f, w }, 14, Metal.Shade(0.9f).Tinted(0.2f), true, true, Quaternion.Euler(0f, 0f, -90f));
        if (k.Full) k.BoxQ(new Vector3(x, r * 0.5f, z - d * 0.5f + 0.2f), new Vector3(w * 0.75f, r * 0.9f, 0.15f), Quaternion.identity, PaintYellow.Shade(0.75f));
    }

    static void Spaceport(BuildingKit k)
    {
        int lv = k.level;
        if (k.Single)
        {
            Pad(k, -3f, 3f, 11f);
            ControlTower(k, 11f, -11f, 16f + lv * 4f);
            return;
        }
        if (k.Anchor)
        {
            ControlTower(k, 10f, 9f, 22f + lv * 6f);
            Tower(k, -3f, -8f, 24f, 9f, 2 + lv, Concrete, Facade.Curtain, k.Pick(GlassTints), 0f);
            if (k.Full) { FlagMast(k, -12f, 4f, 9f); FlagMast(k, -8f, 4f, 9f); }
            Hangar(k, -6f, 8f, 14f, 10f, 5f);
            return;
        }
        if (k.role == Role.FillA)
        {
            Pad(k, 0f, 0f, 13f);
            if (k.variant != 3) Shuttle(k, 0f, 0f, 30f + k.variant * 40f);
            return;
        }
        Hangar(k, -3f, -5f, 22f, 14f, 7f + lv);
        for (int i = 0; i < 3; i++) Tank(k, -10f + i * 6f, 10f, 2.4f, 5f, White);
        if (k.Full) k.Sphere(new Vector3(11f, 3f, 10f), 2.8f, White, 12);
    }

    static void Shipyard(BuildingKit k)
    {
        int lv = k.level;
        float h = 30f + lv * 8f;
        var y = PaintYellow.Tinted(0.4f);
        if (k.Anchor || k.Single)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 12.5f;
                for (int c = 0; c < 4; c++)
                {
                    float lx = x + ((c & 1) == 0 ? -1.2f : 1.2f), lz = (c & 2) == 0 ? -10f : 10f;
                    k.Beam(new Vector3(lx, -1f, lz), new Vector3(lx, h, lz), 0.7f, Metal, true);
                }
                if (k.Full) for (float yy = 6f; yy < h; yy += 6f) k.BoxQ(new Vector3(x, yy, 0f), new Vector3(2.6f, 0.4f, 20.5f), Quaternion.identity, Metal);
                k.BoxQ(new Vector3(x, h, 0f), new Vector3(3f, 1.2f, 21f), Quaternion.identity, Metal, true);
            }
            // bridge crane across the towers
            k.BoxQ(new Vector3(0f, h + 1.2f, 2f), new Vector3(27f, 1.6f, 2f), Quaternion.identity, y, true);
            k.BoxQ(new Vector3(-3f, h - 0.5f, 2f), new Vector3(3f, 2f, 3f), Quaternion.identity, DarkMetal, true);
            if (k.Full) k.Beam(new Vector3(-3f, h - 1.5f, 2f), new Vector3(-3f, 13f, 2f), 0.1f, DarkMetal, true);
            // the hull in its cradle
            k.Lathe(new Vector3(0f, 6f, -14f), new[] { 0.6f, 4f, 5f, 5f, 3.5f, 0.6f }, new[] { 0f, 3f, 8f, 22f, 26f, 28f }, 16, SteelBlue.Tinted(0.35f), true, true, Quaternion.Euler(90f, 0f, 0f), true);
            for (int c = -1; c <= 1; c++) k.Block(0f, c * 9f, 8f, 2f, 2.6f, DarkMetal);
            if (k.Full) { StreetLamp(k, -14.5f, 14.5f); StreetLamp(k, 14.5f, -14.5f); }
            return;
        }
        // assembly hall with a big door, and a parts yard
        float top = k.Block(0f, -3f, 26f, 18f, 16f + lv * 3f, Metal.Shade(0.9f).Glow(0.15f));
        if (top > 15f && k.Full) k.BoxQ(new Vector3(0f, 7f, 6.05f), new Vector3(16f, 13f, 0.15f), Quaternion.identity, y.Shade(0.8f));
        Containers(k, 0f, 11.5f, 4, 2, 2, 90f);
    }

    static void OrbitalFoundry(BuildingKit k)
    {
        int lv = k.level;
        if (k.Anchor || k.Single)
        {
            // foundry hall + the foot of the mass driver
            float top = k.Block(-6f, 6f, 16f, 14f, 14f + lv * 3f, DarkMetal.Glow(0.25f));
            for (int c = 0; c < 2; c++)
            {
                float ch = top + 8f + c * 3f;
                k.Lathe(new Vector3(-10f + c * 6f, 0f, 6f), new[] { 1.3f, 1.0f }, new[] { 0f, ch }, 10, DarkMetal, false);
                k.Lathe(new Vector3(-10f + c * 6f, ch - 0.5f, 6f), new[] { 1.01f, 1.01f }, new[] { 0f, 0.5f }, 10, GlowOrange, true, false, null, true);
                Plume(k, new Vector3(-10f + c * 6f, ch + 0.6f, 6f), 1.5f, 10f, Smoke, 2, 0.13f);
            }
        }
        // the mass driver rail: rising along x on trestles, ringed with coils
        float y0 = k.Anchor || k.Single ? 2f : 10f + lv * 2f, y1 = y0 + 12f + lv * 3f;
        Vector3 a = new Vector3(-15f, y0, -8f), b = new Vector3(15f, y1, -8f);
        k.Beam(a, b, 1.6f, Metal, true);
        int coils = 6;
        for (int i = 0; i < coils; i++)
        {
            float t = (i + 0.5f) / coils;
            Vector3 p = Vector3.Lerp(a, b, t);
            var q = Quaternion.FromToRotation(Vector3.up, (b - a).normalized);
            if (i % 2 == 0) Pulse(k, 0.9f, -t);
            k.Torus(p, 2.2f, 0.4f, i % 2 == 0 ? GlowBlue : DarkMetal, 16, 6, q, true);
            k.EndAnim();
            k.Beam(new Vector3(p.x, -1f, p.z - 1.5f), p + new Vector3(0f, -0.8f, -0.8f), 0.5f, Concrete, true);
            k.Beam(new Vector3(p.x, -1f, p.z + 1.5f), p + new Vector3(0f, -0.8f, 0.8f), 0.5f, Concrete, true);
        }
        if (!(k.Anchor || k.Single)) k.Block(0f, 8f, 20f, 10f, 8f, Metal);
    }

    // ============================================================================================
    // CONSTRUCTION SITE (any type, while queued)
    // ============================================================================================

    static void Site(BuildingKit k)
    {
        k.Block(0f, 0f, 26f, 26f, 0.6f, Concrete, 0f, 0f, false, true);
        float h = 9f + k.level * 3f;
        var scaff = PaintYellow.Shade(0.8f);
        if (k.globe) { k.Block(0f, 0f, 18f, 18f, h, Mk(0.75f, 0.70f, 0.55f, 0.1f, 0.2f), 0.6f, 0f, true, true); }
        else
        {
            for (int i = 0; i <= 3; i++)
                for (int j = 0; j <= 3; j++)
                    if (i == 0 || j == 0 || i == 3 || j == 3) k.Beam(new Vector3(-9f + i * 6f, 0.6f, -9f + j * 6f), new Vector3(-9f + i * 6f, h, -9f + j * 6f), 0.2f, scaff, true);
            for (float y = 3f; y <= h; y += 3f)
            {
                k.BoxQ(new Vector3(0f, y, -9f), new Vector3(18f, 0.15f, 0.8f), Quaternion.identity, Bark);
                k.BoxQ(new Vector3(0f, y, 9f), new Vector3(18f, 0.15f, 0.8f), Quaternion.identity, Bark);
                k.BoxQ(new Vector3(-9f, y, 0f), new Vector3(0.8f, 0.15f, 18f), Quaternion.identity, Bark);
                k.BoxQ(new Vector3(9f, y, 0f), new Vector3(0.8f, 0.15f, 18f), Quaternion.identity, Bark);
            }
            k.Block(0f, 0f, 16f, 16f, h * 0.45f, Concrete.Shade(0.9f), 0.6f, 0f);
        }
        // tower crane
        float ch = h + 12f;
        k.Beam(new Vector3(12f, -1f, 12f), new Vector3(12f, ch, 12f), 1.2f, PaintYellow, true);
        // the jib slews to and fro over the site
        Rock(k, new Vector3(12f, ch, 12f), Vector3.up, 50f, 0.04f);
        k.BoxQ(new Vector3(4f, ch + 0.5f, 12f), new Vector3(22f, 0.8f, 0.8f), Quaternion.identity, PaintYellow, true);
        k.Block(15f, 12f, 3f, 2f, 1.6f, ConcreteDark, ch, 0f, false, true);
        if (k.Full) k.Beam(new Vector3(-2f, ch, 12f), new Vector3(-2f, h * 0.6f, 12f), 0.08f, DarkMetal, true);
        k.EndAnim();
        TopLight(k, new Vector3(12f, ch + 1.3f, 12f));
    }
}
