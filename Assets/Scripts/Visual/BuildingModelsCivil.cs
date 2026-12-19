using UnityEngine;
using M = BuildingKit.Mat;

/// PROCEDURAL BUILDINGS: SHARED PARTS AND THE CIVIL GENERATORS (2026-12-18).
///
/// Jacob: "We will need to work on the 3D representations of cities and utilities and stuff."
///
/// Shared parts: Tower (a multi-storey building with window bands, curtain walls, balconies or setbacks
/// and a roof kit), House, Tree, FlagMast, Pylon, Tank, CoolingTower, Dish, Pad, Containers.
///
/// Civil: settlements are a handful of gabled houses in gardens; towns are 2-4 storey streets with shops;
/// city blocks are mid-rise perimeter blocks and slabs; cities are towers with setbacks, curtain walls,
/// rooftop plant, helipads and masts. Every urban model keeps the street grid the battlefield paints
/// (2 m streets at the cell edges, a 2.4 m street through the middle of 2x2-block cells). The seats of
/// government are LANDMARKS: the Planet Capitol a colonnaded hall on a stepped podium under a set-back
/// tower with a spire (round tower and dome on odd variants), the City Center a sloped-top glass tower
/// over a civic atrium, the Planetary Administration a great rotunda with wings and a comms mast.
///
/// Second pass (2026-12-18): the GROWTH LADDER reads by skyline alone — settlement (pitched roofs among
/// trees, under 8 m) -> town (2-4 storeys, red roofs, a clock tower) -> city block (flat-roofed mid-rise
/// round courtyards, 15-30 m) -> city (setback towers; the anchor cell carries a crowned supertall with a
/// lit spire) -> city centre (the glass tower with a sloped crown over a plaza) -> arcology (the stepped
/// ziggurat). Habitat domes and the colony ship got blinking masts and a glowing airlock ring; cooling
/// towers steam (animated); pylons keep both cross-arms on the globe.
public static partial class BuildingModels
{
    // ============================================================================================
    // SHARED PARTS
    // ============================================================================================

    /// Facade styles for Tower.
    public enum Facade { Bands, Curtain, Residential, Setback }

    /// A multi-storey building standing at (x, z) in the current frame: w x d, `floors` storeys. Returns
    /// the roof height.
    static float Tower(BuildingKit k, float x, float z, float w, float d, int floors, M wall, Facade style, M glass, float yaw = 0f, bool roofKit = true, float y0 = 0f)
    {
        floors = Mathf.Max(1, floors);
        float h = floors * Floor;
        if (style == Facade.Setback && floors >= 8)
        {
            int pod = Mathf.Clamp(floors / 5, 2, 4);
            float top = Tower(k, x, z, w, d, pod, wall, Facade.Bands, glass, yaw, false, y0);
            int mid = Mathf.RoundToInt((floors - pod) * 0.65f);
            top = Tower(k, x, z, w * 0.72f, d * 0.72f, mid, wall, k.R() < 0.5f ? Facade.Curtain : Facade.Bands, glass, yaw, false, top);
            int crown = floors - pod - mid;
            return Tower(k, x, z, w * 0.5f, d * 0.5f, Mathf.Max(1, crown), wall, Facade.Curtain, glass, yaw, roofKit, top);
        }

        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        if (k.globe)
        {
            // One glowing block: at that size the windows are a warm speckle anyway.
            var g = style == Facade.Curtain ? glass.Glow(0.6f) : wall.Glow(0.35f);
            return k.Block(x, z, w, d, h, g, y0, yaw, true, true);
        }

        float roof;
        switch (style)
        {
            case Facade.Curtain:
            {
                roof = k.Block(x, z, w, d, h, glass, y0, yaw);
                if (roof < y0 + h - 0.5f) return roof;          // ruined: no trim on a stump
                // Mullions every ~3 m and a slab line every other floor.
                var mull = Metal.Shade(0.8f);
                int nx = Mathf.Max(1, Mathf.RoundToInt(w / 3f)), nz = Mathf.Max(1, Mathf.RoundToInt(d / 3f));
                for (int i = 0; i <= nx; i++)
                {
                    float fx = -w * 0.5f + w * i / nx;
                    k.BoxQ(new Vector3(x, y0 + h * 0.5f, z) + q * new Vector3(fx, 0f, d * 0.5f + 0.06f), new Vector3(0.22f, h, 0.14f), q, mull);
                    k.BoxQ(new Vector3(x, y0 + h * 0.5f, z) + q * new Vector3(fx, 0f, -d * 0.5f - 0.06f), new Vector3(0.22f, h, 0.14f), q, mull);
                }
                for (int i = 0; i <= nz; i++)
                {
                    float fz = -d * 0.5f + d * i / nz;
                    k.BoxQ(new Vector3(x, y0 + h * 0.5f, z) + q * new Vector3(w * 0.5f + 0.06f, 0f, fz), new Vector3(0.14f, h, 0.22f), q, mull);
                    k.BoxQ(new Vector3(x, y0 + h * 0.5f, z) + q * new Vector3(-w * 0.5f - 0.06f, 0f, fz), new Vector3(0.14f, h, 0.22f), q, mull);
                }
                for (int f = 2; f < floors; f += 2)
                    k.BoxQ(new Vector3(x, y0 + f * Floor, z), new Vector3(w + 0.2f, 0.28f, d + 0.2f), q, Concrete);
                break;
            }
            case Facade.Residential:
            {
                roof = k.Block(x, z, w, d, h, wall, y0, yaw);
                if (roof < y0 + h - 0.5f) return roof;
                for (int f = 0; f < floors; f++)
                {
                    float wy = y0 + f * Floor + 1.55f;
                    k.BoxQ(new Vector3(x, wy, z), new Vector3(w + 0.1f, 1.25f, d + 0.1f), q, glass);
                    // balconies on the front, every other bay
                    if (f > 0)
                    {
                        int bays = Mathf.Max(1, Mathf.FloorToInt(w / 4f));
                        for (int b = 0; b < bays; b++)
                        {
                            if (((b + f) & 1) == 1) continue;
                            float bx = -w * 0.5f + (b + 0.5f) * w / bays;
                            k.BoxQ(new Vector3(x, y0 + f * Floor + 0.1f, z) + q * new Vector3(bx, 0f, d * 0.5f + 0.6f), new Vector3(2.6f, 0.2f, 1.2f), q, Concrete);
                            k.BoxQ(new Vector3(x, y0 + f * Floor + 0.65f, z) + q * new Vector3(bx, 0f, d * 0.5f + 1.15f), new Vector3(2.6f, 0.9f, 0.08f), q, Metal);
                        }
                    }
                }
                break;
            }
            default:
            {
                roof = k.Block(x, z, w, d, h, wall, y0, yaw);
                if (roof < y0 + h - 0.5f) return roof;
                for (int f = 0; f < floors; f++)
                    k.BoxQ(new Vector3(x, y0 + f * Floor + 1.7f, z), new Vector3(w + 0.12f, 1.35f, d + 0.12f), q, glass);
                // corner piers break the bands into a frame
                for (int c = 0; c < 4; c++)
                {
                    float sx = (c & 1) == 0 ? -1f : 1f, sz = (c & 2) == 0 ? -1f : 1f;
                    k.BoxQ(new Vector3(x, y0 + h * 0.5f, z) + q * new Vector3(sx * (w * 0.5f - 0.3f), 0f, sz * (d * 0.5f - 0.3f)), new Vector3(0.8f, h, 0.8f), q, wall.Shade(0.92f));
                }
                break;
            }
        }
        if (roofKit) RoofKit(k, x, z, w, d, roof, yaw, floors);
        return roof;
    }

    /// Parapet, rooftop plant, water tank, helipad or mast with a beacon on a flat roof.
    static void RoofKit(BuildingKit k, float x, float z, float w, float d, float y, float yaw, int floors)
    {
        if (k.globe) return;
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        var par = Concrete.Shade(0.9f);
        k.BoxQ(new Vector3(x, y + 0.45f, z) + q * new Vector3(0f, 0f, d * 0.5f - 0.15f), new Vector3(w, 0.9f, 0.3f), q, par);
        k.BoxQ(new Vector3(x, y + 0.45f, z) + q * new Vector3(0f, 0f, -d * 0.5f + 0.15f), new Vector3(w, 0.9f, 0.3f), q, par);
        k.BoxQ(new Vector3(x, y + 0.45f, z) + q * new Vector3(w * 0.5f - 0.15f, 0f, 0f), new Vector3(0.3f, 0.9f, d), q, par);
        k.BoxQ(new Vector3(x, y + 0.45f, z) + q * new Vector3(-w * 0.5f + 0.15f, 0f, 0f), new Vector3(0.3f, 0.9f, d), q, par);
        int units = Mathf.Clamp(Mathf.RoundToInt(w * d / 40f), 1, 4);
        for (int i = 0; i < units; i++)
        {
            float ux = k.R(-w * 0.3f, w * 0.3f), uz = k.R(-d * 0.3f, d * 0.3f);
            k.BoxQ(new Vector3(x, y + 0.7f, z) + q * new Vector3(ux, 0f, uz), new Vector3(k.R(1.4f, 2.6f), 1.4f, k.R(1.2f, 2f)), q, Metal.Shade(0.85f));
        }
        if (floors >= 4 && floors <= 10 && k.Chance(0.35f))
        {
            // an old-town water tank on legs
            var p = new Vector3(x, 0f, z) + q * new Vector3(w * 0.22f, 0f, -d * 0.2f);
            for (int l = 0; l < 4; l++)
            {
                float a = l * Mathf.PI * 0.5f + 0.785f;
                k.Beam(new Vector3(p.x + Mathf.Cos(a) * 1.1f, y, p.z + Mathf.Sin(a) * 1.1f), new Vector3(p.x + Mathf.Cos(a) * 0.9f, y + 2.2f, p.z + Mathf.Sin(a) * 0.9f), 0.18f, DarkMetal);
            }
            k.Lathe(new Vector3(p.x, y + 2.2f, p.z), new[] { 1.3f, 1.3f, 0.2f }, new[] { 0f, 2.4f, 3.2f }, 10, Bark, true, true);
        }
        if (floors >= 14 && w * d > 70f && k.Chance(0.4f))
        {
            // helipad
            k.Lathe(new Vector3(x, y + 0.9f, z), new[] { Mathf.Min(w, d) * 0.4f, Mathf.Min(w, d) * 0.4f }, new[] { 0f, 0.25f }, 16, Asphalt, true, true);
            k.BoxQ(new Vector3(x, y + 1.2f, z), new Vector3(0.5f, 0.06f, 2.6f), q, PaintWhite);
            k.BoxQ(new Vector3(x, y + 1.2f, z) + q * new Vector3(-0.9f, 0f, 0f), new Vector3(0.4f, 0.06f, 2.6f), q, PaintWhite);
            k.BoxQ(new Vector3(x, y + 1.2f, z) + q * new Vector3(0.9f, 0f, 0f), new Vector3(0.4f, 0.06f, 2.6f), q, PaintWhite);
        }
        else if (floors >= 10)
        {
            float mh = Mathf.Lerp(5f, 14f, Mathf.InverseLerp(10f, 30f, floors));
            var mp = new Vector3(x, y, z) + q * new Vector3(w * 0.25f, 0f, d * 0.25f);
            k.BoxQ(mp + new Vector3(0f, mh * 0.5f, 0f), new Vector3(0.25f, mh, 0.25f), q, Metal, true);
            k.Sphere(mp + new Vector3(0f, mh, 0f), 0.35f, Beacon, 6, true);
        }
    }

    /// A gabled house (walls + roof + door + windows), w x d at (x, z), turned by yaw.
    static void House(BuildingKit k, float x, float z, float w, float d, int floors, float yaw, M wall, M roofMat)
    {
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        float h = floors * 2.9f;
        float top = k.Block(x, z, w, d, h, k.globe ? wall.Glow(0.3f) : wall, 0f, yaw);
        if (top < h - 0.3f) return;
        k.Gable(x, z, w, d, Mathf.Min(w, d) * 0.45f, roofMat, h, yaw);
        if (k.Full)
        {
            for (int f = 0; f < floors; f++)
            {
                float wy = f * 2.9f + 1.5f;
                for (int s = -1; s <= 1; s += 2)
                {
                    k.BoxQ(new Vector3(x, wy, z) + q * new Vector3(w * 0.25f * s, 0f, d * 0.5f + 0.04f), new Vector3(1.0f, 1.1f, 0.1f), q, Glass);
                    k.BoxQ(new Vector3(x, wy, z) + q * new Vector3(w * 0.25f * s, 0f, -d * 0.5f - 0.04f), new Vector3(1.0f, 1.1f, 0.1f), q, Glass);
                }
            }
            k.BoxQ(new Vector3(x, 1.05f, z) + q * new Vector3(0f, 0f, d * 0.5f + 0.05f), new Vector3(0.95f, 2.1f, 0.1f), q, Bark);
            if (k.Chance(0.5f))   // chimney
                k.BoxQ(new Vector3(x, h + Mathf.Min(w, d) * 0.4f, z) + q * new Vector3(w * 0.3f, 0f, d * 0.12f), new Vector3(0.7f, 1.8f, 0.7f), q, Brick);
        }
    }

    static void Tree(BuildingKit k, float x, float z, float s, bool conifer = false)
    {
        if (k.globe && s < 1.2f) return;
        k.Cyl(x, z, 0.18f * s, 2.2f * s, Bark, 0f, 6);
        if (conifer) k.Cone(x, z, 1.7f * s, 0.05f, 5.5f * s, LeafDark, 1.4f * s, 8);
        else k.Sphere(new Vector3(x, 2.0f * s, z), 1.6f * s, k.Chance(0.5f) ? Leaf : LeafDark, 8);
    }

    static void FlagMast(BuildingKit k, float x, float z, float h)
    {
        k.Cyl(x, z, 0.09f, h, Metal, 0f, 6, true);
        k.BoxQ(new Vector3(x + 1.1f, h - 0.8f, z), new Vector3(2.1f, 1.3f, 0.05f), Quaternion.identity, Flag, true);
    }

    /// A lattice transmission pylon: four tapered legs, cross bracing, two cross-arms with insulators.
    static float Pylon(BuildingKit k, float x, float z, float h, float yaw)
    {
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        var steel = Metal.Shade(0.85f);
        float b = h * 0.11f, t = h * 0.035f;
        Vector3 P(float sx, float sz, float y, float half) => new Vector3(x, y, z) + q * new Vector3(sx * half, 0f, sz * half);
        if (k.globe)
        {
            k.Lathe(new Vector3(x, 0f, z), new[] { b, t, 0.01f }, new[] { 0f, h * 0.92f, h }, 4, steel, false, false, null, true);
            k.BoxQ(new Vector3(x, h * 0.72f, z), new Vector3(h * 0.84f, 0.7f, 0.7f), q, steel, true);
            k.BoxQ(new Vector3(x, h * 0.88f, z), new Vector3(h * 0.6f, 0.7f, 0.7f), q, steel, true);
            return h;
        }
        for (int c = 0; c < 4; c++)
        {
            float sx = (c & 1) == 0 ? -1f : 1f, sz = (c & 2) == 0 ? -1f : 1f;
            k.Beam(P(sx, sz, -1f, b), P(sx, sz, h, t), 0.3f, steel, true);
        }
        int bays = 5;
        for (int i = 0; i < bays; i++)
        {
            float y0 = h * i / bays, y1 = h * (i + 1) / bays;
            float h0 = Mathf.Lerp(b, t, y0 / h), h1 = Mathf.Lerp(b, t, y1 / h);
            for (int s = 0; s < 4; s++)
            {
                // X brace on each face
                float ax0 = s == 0 ? -1 : s == 1 ? 1 : s == 2 ? 1 : -1, az0 = s == 0 ? -1 : s == 1 ? -1 : s == 2 ? 1 : 1;
                float ax1 = s == 0 ? 1 : s == 1 ? 1 : s == 2 ? -1 : -1, az1 = s == 0 ? -1 : s == 1 ? 1 : s == 2 ? 1 : -1;
                k.Beam(P(ax0, az0, y0, h0), P(ax1, az1, y1, h1), 0.12f, steel);
                k.Beam(P(ax1, az1, y0, h0), P(ax0, az0, y1, h1), 0.12f, steel);
            }
        }
        for (int arm = 0; arm < 2; arm++)
        {
            float ay = h * (0.72f + arm * 0.16f), span = h * (arm == 0 ? 0.42f : 0.3f);
            k.BoxQ(new Vector3(x, ay, z), new Vector3(span * 2f, 0.45f, 0.45f), q, steel, true);
            for (int s = -1; s <= 1; s += 2)
                k.BoxQ(new Vector3(x, ay - 1.0f, z) + q * new Vector3(s * span * 0.9f, 0f, 0f), new Vector3(0.25f, 1.6f, 0.25f), q, White);
        }
        return h;
    }

    /// Sagging cables between two points (a chain of beams).
    static void Cable(BuildingKit k, Vector3 a, Vector3 b, float sag)
    {
        if (k.globe) return;
        int n = 6;
        Vector3 prev = a;
        for (int i = 1; i <= n; i++)
        {
            float t = i / (float)n;
            Vector3 p = Vector3.Lerp(a, b, t) + Vector3.down * sag * 4f * t * (1f - t);
            k.Beam(prev, p, 0.07f, DarkMetal, true);
            prev = p;
        }
    }

    /// A vertical storage tank with a shallow domed roof.
    static void Tank(BuildingKit k, float x, float z, float r, float h, M m)
    {
        k.Lathe(new Vector3(x, 0f, z), new[] { r, r, r * 0.92f, r * 0.5f, 0.05f }, new[] { 0f, h, h + r * 0.08f, h + r * 0.2f, h + r * 0.24f }, 18, m, false);
        if (k.Full) k.BoxQ(new Vector3(x, h * 0.5f, z + r), new Vector3(0.5f, h, 0.3f), Quaternion.identity, DarkMetal);   // ladder
    }

    /// A hyperboloid cooling tower: wide base, waisted, flared lip.
    static void CoolingTower(BuildingKit k, float x, float z, float r, float h)
    {
        int n = 9;
        var rr = new float[n]; var yy = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)(n - 1);
            yy[i] = t * h;
            float waist = 0.72f;   // where it is narrowest
            float u = (t - waist) / (t < waist ? waist : 1f - waist);
            rr[i] = r * Mathf.Lerp(0.62f, 1f, u * u) * (t < waist ? 1f : 0.82f + 0.18f * u);
        }
        k.Lathe(new Vector3(x, 0f, z), rr, yy, 24, Concrete.Shade(1.04f), false);
        // inner wall + dark interior so the top reads as open
        k.Lathe(new Vector3(x, h - 3f, z), new[] { rr[n - 1] * 0.94f, rr[n - 1] * 0.94f }, new[] { 0f, 2.95f }, 24, ConcreteDark.Shade(0.4f), true);
        if (k.Full)
        {
            // a stripe band near the top, and the support legs at the base
            k.Lathe(new Vector3(x, h * 0.86f, z), new[] { rr[n - 2] * 1.01f + 0.05f, rr[n - 2] * 1.0f + 0.05f }, new[] { 0f, h * 0.05f }, 24, HazardRed.Tinted(0.6f), false);
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI * 2f / 16f;
                Vector3 p0 = new Vector3(x + Mathf.Cos(a) * r * 1.02f, 0f, z + Mathf.Sin(a) * r * 1.02f);
                Vector3 p1 = new Vector3(x + Mathf.Cos(a + 0.2f) * r * 0.97f, 3f, z + Mathf.Sin(a + 0.2f) * r * 0.97f);
                k.Beam(p0, p1, 0.5f, Concrete);
            }
        }
        // a plume of steam on top, billowing (animated in the shader)
        float pr = rr[n - 1];
        Plume(k, new Vector3(x, h + pr * 0.15f, z), pr * 0.85f, pr * 3.6f, Steam, 3, 0.07f);
    }

    /// A parabolic dish on a mount, tilted up by `elev` degrees, facing `yaw`.
    static void Dish(BuildingKit k, float x, float z, float r, float elev, float yaw, float mountH)
    {
        k.Cyl(x, z, r * 0.12f + 0.4f, mountH, Concrete, 0f, 10);
        k.BoxQ(new Vector3(x, mountH + 0.6f, z), new Vector3(r * 0.4f, 1.2f, r * 0.4f), Quaternion.Euler(0f, yaw, 0f), Metal);
        Quaternion q = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(90f - elev, 0f, 0f);
        int n = 6; var rr = new float[n]; var yy = new float[n];
        for (int i = 0; i < n; i++) { float t = i / (float)(n - 1); rr[i] = Mathf.Max(0.01f, t * r); yy[i] = t * t * r * 0.35f; }
        Vector3 c = new Vector3(x, mountH + 1.2f + r * 0.2f, z);
        // A lathe's faces point away from its axis, so the profile as given is the dish's convex BACK;
        // the same profile reversed faces inward: the concave reflector.
        var rrIn = (float[])rr.Clone(); var yyIn = (float[])yy.Clone();
        System.Array.Reverse(rrIn); System.Array.Reverse(yyIn);
        k.Lathe(c, rrIn, yyIn, 20, White, false, false, q, true);
        k.Lathe(c - q * Vector3.up * 0.2f, rr, yy, 20, White.Shade(0.8f), false, false, q, true);
        if (k.Full)
        {
            // feed legs to the receiver
            Vector3 focus = c + q * Vector3.up * (r * 0.75f);
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                Vector3 rim = c + q * new Vector3(Mathf.Cos(a) * r * 0.85f, r * 0.25f, Mathf.Sin(a) * r * 0.85f);
                k.Beam(rim, focus, 0.18f, Metal, true);
            }
            k.Sphere(focus, 0.6f, DarkMetal, 8, true);
        }
    }

    /// A circular landing pad with ring markings and edge lights.
    static void Pad(BuildingKit k, float x, float z, float r)
    {
        k.Lathe(new Vector3(x, 0f, z), new[] { r, r, r * 0.97f }, new[] { 0f, 0.35f, 0.45f }, 28, ConcreteDark, true, false, null, true);
        k.Lathe(new Vector3(x, 0.45f, z), new[] { r * 0.78f, r * 0.78f }, new[] { 0f, 0.05f }, 28, PaintYellow, false, false, null, true);
        k.Lathe(new Vector3(x, 0.44f, z), new[] { r * 0.72f, r * 0.72f }, new[] { 0f, 0.07f }, 28, ConcreteDark, true, false, null, true);
        k.BoxQ(new Vector3(x, 0.5f, z), new Vector3(r * 0.9f, 0.05f, 0.7f), Quaternion.identity, PaintWhite, true);
        k.BoxQ(new Vector3(x, 0.5f, z), new Vector3(0.7f, 0.05f, r * 0.9f), Quaternion.identity, PaintWhite, true);
        if (k.Full)
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI * 2f / 12f;
                k.BoxQ(new Vector3(x + Mathf.Cos(a) * r * 0.95f, 0.55f, z + Mathf.Sin(a) * r * 0.95f), new Vector3(0.3f, 0.2f, 0.3f), Quaternion.identity, LampWarm);
            }
    }

    /// A stack of shipping containers (2.4 x 2.6 x 12 m), rows x cols x up to `tiers`.
    static void Containers(BuildingKit k, float x, float z, int rows, int cols, int tiers, float yaw)
    {
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        if (k.globe)
        {
            k.Block(x, z, rows * 2.6f, cols * 12.4f, tiers * 2.6f, ContainerCols[k.RI(0, ContainerCols.Length)], 0f, yaw, true, true);
            return;
        }
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int t = k.RI(1, tiers + 1);
                for (int i = 0; i < t; i++)
                {
                    var p = new Vector3(x, 1.3f + i * 2.6f, z) + q * new Vector3((r - (rows - 1) * 0.5f) * 2.6f, 0f, (c - (cols - 1) * 0.5f) * 12.4f);
                    k.BoxQ(p, new Vector3(2.45f, 2.55f, 12.1f), q, ContainerCols[k.RI(0, ContainerCols.Length)]);
                }
            }
    }

    /// A low fence/hedge outline round a rectangle.
    static void Hedge(BuildingKit k, float x, float z, float w, float d, M m, float h = 1f)
    {
        if (k.globe) return;
        k.BoxQ(new Vector3(x, h * 0.5f, z + d * 0.5f), new Vector3(w, h, 0.5f), Quaternion.identity, m);
        k.BoxQ(new Vector3(x, h * 0.5f, z - d * 0.5f), new Vector3(w, h, 0.5f), Quaternion.identity, m);
        k.BoxQ(new Vector3(x + w * 0.5f, h * 0.5f, z), new Vector3(0.5f, h, d), Quaternion.identity, m);
        k.BoxQ(new Vector3(x - w * 0.5f, h * 0.5f, z), new Vector3(0.5f, h, d), Quaternion.identity, m);
    }

    static void StreetLamp(BuildingKit k, float x, float z)
    {
        if (k.globe) return;
        k.Cyl(x, z, 0.08f, 5f, DarkMetal, 0f, 5, true);
        k.BoxQ(new Vector3(x, 5f, z), new Vector3(0.5f, 0.2f, 0.3f), Quaternion.identity, LampWarm, true);
    }

    // ============================================================================================
    // URBAN
    // ============================================================================================

    const float Edge = 2.1f;        // street at the cell edges (battlefield paints 0.065 of a cell)
    const float MidStreet = 1.25f;  // half the street through a 2x2-block cell

    static float BlockSpan(bool twoBlocks) => twoBlocks ? (CellMetres - 2f * Edge - 2f * MidStreet) * 0.5f : CellMetres - 2f * Edge;
    static float BlockCentre(int i, bool twoBlocks) => twoBlocks ? (i == 0 ? -1f : 1f) * (MidStreet + BlockSpan(true) * 0.5f) : 0f;

    static void Settlement(BuildingKit k)
    {
        int houses = 3 + k.level * 2 + k.RI(0, 2);
        var placed = new System.Collections.Generic.List<Vector3>();
        for (int i = 0; i < houses * 4 && placed.Count < houses; i++)
        {
            float x = k.R(-11f, 11f), z = k.R(-11f, 11f);
            bool ok = true;
            foreach (var p in placed) if ((new Vector2(p.x - x, p.z - z)).magnitude < 8.5f) { ok = false; break; }
            if (!ok) continue;
            placed.Add(new Vector3(x, 0f, z));
            float yaw = k.Pick(new[] { 0f, 90f, 180f, 270f }) + k.R(-8f, 8f);
            float w = k.R(6f, 9f), d = k.R(5f, 6.5f);
            int floors = k.level >= 3 && k.Chance(0.4f) ? 2 : 1;
            House(k, x, z, w, d, floors, yaw, k.Pick(HouseWalls), k.Chance(0.6f) ? RoofRed : RoofSlate);
            if (k.Full && k.Chance(0.6f))
            {
                // garden plot / shed
                var off = Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0f, -d * 0.5f - 2.6f);
                k.Block(x + off.x, z + off.z, w * 0.8f, 3.5f, 0.25f, k.Chance(0.5f) ? CropGreen : Soil, 0f, yaw, false);
            }
        }
        // trees between the houses
        int trees = 4 + k.RI(0, 5);
        for (int i = 0; i < trees; i++)
        {
            float x = k.R(-14f, 14f), z = k.R(-14f, 14f);
            bool clear = true;
            foreach (var p in placed) if ((new Vector2(p.x - x, p.z - z)).magnitude < 6f) { clear = false; break; }
            if (clear) Tree(k, x, z, k.R(0.8f, 1.3f), k.Chance(0.3f));
        }
        if (k.Full && k.Chance(0.5f)) Tank(k, k.R(-12f, 12f), k.R(-12f, 12f), 1.2f, 3f, Metal);
    }

    static void Town(BuildingKit k)
    {
        // One block, 2 x 2 lots: terraced 2-4 storey buildings, shopfronts with awnings, some pitched roofs.
        float span = BlockSpan(false);
        int lots = 2;
        float lot = span / lots;
        bool clock = k.level >= 2 && k.Anchor;
        for (int lx = 0; lx < lots; lx++)
            for (int lz = 0; lz < lots; lz++)
            {
                float x = -span * 0.5f + (lx + 0.5f) * lot, z = -span * 0.5f + (lz + 0.5f) * lot;
                if (clock && lx == 1 && lz == 1)
                {
                    // the town square: a clock tower among trees
                    float th = 16f + k.level * 3f;
                    float tt = k.Block(x, z, 3.4f, 3.4f, th, Brick);
                    if (tt >= th - 0.3f)
                    {
                        k.Cone(x, z, 2.6f, 0.05f, 5f, RoofSlate.Tinted(0.5f), th, 4);
                        if (k.Full) for (int f = 0; f < 4; f++) { var fq = Quaternion.Euler(0f, f * 90f, 0f); k.BoxQ(new Vector3(x, th - 2.2f, z) + fq * new Vector3(0f, 0f, 1.75f), new Vector3(1.6f, 1.6f, 0.1f), fq, LampWarm); }
                    }
                    Tree(k, x - 3.5f, z - 3.5f, 1f); Tree(k, x + 3.5f, z - 3f, 0.9f); Tree(k, x - 3f, z + 3.5f, 0.9f);
                    continue;
                }
                if (k.Chance(0.12f)) { Tree(k, x, z, 1.1f); Tree(k, x + 3f, z - 2f, 0.9f); continue; }   // a little square
                float w = lot * k.R(0.78f, 0.92f), d = lot * k.R(0.78f, 0.92f);
                int floors = k.RI(2, 4) + (k.level - 1);
                var wall = k.Chance(0.5f) ? k.Pick(HouseWalls) : k.Pick(Facades);
                // face the nearest edge street
                float yaw = Mathf.Abs(x) > Mathf.Abs(z) ? (x > 0 ? 90f : 270f) : (z > 0 ? 0f : 180f);
                bool pitched = floors <= 3 && k.Chance(0.55f);
                float top = Tower(k, x, z, w, d, floors, wall, Facade.Residential, k.Pick(GlassTints), yaw, !pitched);
                if (pitched && top >= floors * Floor - 0.3f) k.Gable(x, z, w, d, Mathf.Min(w, d) * 0.35f, k.Chance(0.6f) ? RoofRed : RoofSlate, top, yaw);
                if (k.Full)
                {
                    // shopfront: an awning in the owner's colour on the street side
                    var q = Quaternion.Euler(0f, yaw, 0f);
                    k.BoxQ(new Vector3(x, 3.0f, z) + q * new Vector3(0f, 0f, d * 0.5f + 0.9f), new Vector3(w * 0.8f, 0.15f, 1.8f), q * Quaternion.Euler(-12f, 0f, 0f), Trim);
                }
            }
        if (k.Full)
        {
            StreetLamp(k, -14.6f, -14.6f); StreetLamp(k, 14.6f, 14.6f);
        }
    }

    static void CityBlock(BuildingKit k)
    {
        // 2 x 2 blocks of mid-rise: perimeter blocks round a courtyard, slabs, the odd point tower.
        for (int bx = 0; bx < 2; bx++)
            for (int bz = 0; bz < 2; bz++)
            {
                float cx = BlockCentre(bx, true), cz = BlockCentre(bz, true), s = BlockSpan(true);
                int floors = k.RI(4, 9) + (k.level - 1) * 3;
                var wall = k.Pick(Facades); var glass = k.Pick(GlassTints);
                float pick = k.R();
                if (pick < 0.4f)
                {
                    // perimeter block: four wings round a green courtyard
                    float t = s * 0.3f;
                    Tower(k, cx, cz + (s - t) * 0.5f, s, t, floors, wall, Facade.Residential, glass, 0f);
                    Tower(k, cx, cz - (s - t) * 0.5f, s, t, floors, wall, Facade.Residential, glass, 180f);
                    Tower(k, cx + (s - t) * 0.5f, cz, t, s - 2f * t, floors - 1, wall, Facade.Bands, glass, 90f);
                    Tower(k, cx - (s - t) * 0.5f, cz, t, s - 2f * t, floors - 1, wall, Facade.Bands, glass, 270f);
                    k.Block(cx, cz, s - 2f * t, s - 2f * t, 0.2f, Leaf, 0f, 0f, false);
                    if (k.Full) Tree(k, cx, cz, 0.8f);
                }
                else if (pick < 0.75f)
                {
                    // two slabs
                    Tower(k, cx, cz - s * 0.24f, s * 0.9f, s * 0.4f, floors, wall, Facade.Bands, glass, 180f);
                    Tower(k, cx, cz + s * 0.24f, s * 0.9f, s * 0.4f, Mathf.Max(3, floors - k.RI(0, 3)), k.Pick(Facades), Facade.Residential, glass, 0f);
                }
                else
                {
                    // a point tower on a low podium
                    k.Block(cx, cz, s * 0.95f, s * 0.95f, Floor, ConcreteDark, 0f);
                    Tower(k, cx, cz, s * 0.6f, s * 0.6f, floors + 4, wall, k.Chance(0.5f) ? Facade.Curtain : Facade.Bands, glass, 0f, true, Floor);
                }
            }
        if (k.Full) { StreetLamp(k, 0f, -14.8f); StreetLamp(k, 0f, 14.8f); StreetLamp(k, -14.8f, 0f); StreetLamp(k, 14.8f, 0f); }
    }

    static void City(BuildingKit k)
    {
        // 2 x 2 blocks of towers: setbacks, curtain walls, rooftop plant; taller toward the anchor.
        float boost = k.Anchor ? 1.25f : 1f;
        for (int bx = 0; bx < 2; bx++)
            for (int bz = 0; bz < 2; bz++)
            {
                float cx = BlockCentre(bx, true), cz = BlockCentre(bz, true), s = BlockSpan(true);
                int floors = Mathf.RoundToInt((k.RI(8, 18) + (k.level - 1) * 7) * boost);
                var wall = k.Pick(Facades); var glass = k.Pick(GlassTints);
                float pick = k.R();
                if ((k.Anchor || k.Single) && bx == 1 && bz == 1)
                {
                    // the city's landmark: a supertall with a lit crown and spire, a head above the rest
                    Supertall(k, cx, cz, s, Mathf.RoundToInt(floors * 1.5f) + 6, glass);
                    continue;
                }
                if (pick < 0.45f)
                    Tower(k, cx, cz, s * 0.92f, s * 0.92f, floors, wall, Facade.Setback, glass, 0f);
                else if (pick < 0.75f)
                {
                    k.Block(cx, cz, s * 0.95f, s * 0.95f, Floor * 2f, ConcreteDark.Glow(0.4f), 0f);
                    Tower(k, cx, cz, s * 0.7f, s * 0.7f, floors, wall, Facade.Curtain, glass, 0f, true, Floor * 2f);
                }
                else
                {
                    // a cluster of two mid towers
                    Tower(k, cx - s * 0.22f, cz, s * 0.48f, s * 0.9f, floors / 2 + 2, wall, Facade.Bands, glass, 0f);
                    Tower(k, cx + s * 0.25f, cz + s * 0.2f, s * 0.44f, s * 0.44f, floors, k.Pick(Facades), Facade.Curtain, k.Pick(GlassTints), 0f);
                }
            }
        if (k.Full) { StreetLamp(k, 0f, -14.8f); StreetLamp(k, 0f, 14.8f); StreetLamp(k, -14.8f, 0f); StreetLamp(k, 14.8f, 0f); }
    }

    /// A supertall on a podium: a glass shaft, a tapering crown ringed with light, a spire with a beacon.
    static void Supertall(BuildingKit k, float x, float z, float s, int floors, M glass)
    {
        k.Block(x, z, s * 0.96f, s * 0.96f, Floor * 2f, ConcreteDark.Glow(0.4f));
        float top = Tower(k, x, z, s * 0.66f, s * 0.66f, floors, Concrete, Facade.Curtain, glass, 0f, false, Floor * 2f);
        if (top < Floor * 2f + floors * Floor - 0.5f) return;
        float cw = s * 0.66f;
        k.Lathe(new Vector3(x, top, z), new[] { cw * 0.62f, cw * 0.5f, cw * 0.3f }, new[] { 0f, 6f, 11f }, 4, GlassPale.Glow(0.8f).Tinted(0.35f), true, false, Quaternion.Euler(0f, 45f, 0f));
        k.Lathe(new Vector3(x, top + 2.5f, z), new[] { cw * 0.6f, cw * 0.6f }, new[] { 0f, 0.5f }, 4, LampWarm, false, false, Quaternion.Euler(0f, 45f, 0f), true);
        k.Cone(x, z, 0.5f, 0.05f, 16f, Metal, top + 11f, 6, true);
        TopLight(k, new Vector3(x, top + 27.2f, z), 0.55f);
    }

    static void Arcology(BuildingKit k)
    {
        // Terran: a stepped glass ziggurat with garden terraces, one per cell (taller on the anchor).
        int tiers = 5 + k.level * 2 + (k.Anchor ? 2 : 0);
        float s = 28f, y = 0f;
        for (int i = 0; i < tiers && s > 6f; i++)
        {
            int fl = 3;
            float top = Tower(k, 0f, 0f, s, s, fl, Concrete, i % 2 == 0 ? Facade.Curtain : Facade.Bands, Glass, 0f, false, y);
            if (top < y + fl * Floor - 0.5f) return;
            y = top;
            float ns = s - 3.2f;
            if (k.Full)
            {
                // terrace gardens round the step
                k.BoxQ(new Vector3(0f, y + 0.4f, (s + ns) * 0.25f), new Vector3(s, 0.8f, (s - ns) * 0.5f), Quaternion.identity, Leaf);
                k.BoxQ(new Vector3(0f, y + 0.4f, -(s + ns) * 0.25f), new Vector3(s, 0.8f, (s - ns) * 0.5f), Quaternion.identity, Leaf);
            }
            s = ns;
        }
        k.Cone(0f, 0f, s * 0.5f, 0.1f, 14f + k.level * 4f, Metal, y, 4);
        k.Sphere(new Vector3(0f, y + 14f + k.level * 4f, 0f), 0.5f, Beacon, 6, true);
    }

    static void Habitat(BuildingKit k)
    {
        // Frontier housing: pressurised domes joined by tubes, a lock and a mast.
        float r1 = 8f + k.level, r2 = 6f + k.level * 0.5f;
        k.Cyl(-5f, -3f, r1, 1.2f, Concrete);
        k.Dome(-5f, -3f, r1 * 0.95f, r1 * 0.7f, GlassPale, 1.2f, 20);
        k.Cyl(7f, 6f, r2, 1.0f, Concrete);
        k.Dome(7f, 6f, r2 * 0.95f, r2 * 0.75f, White.Glow(0.4f), 1.0f, 18);
        k.Beam(new Vector3(-5f, 2.2f, -3f), new Vector3(7f, 2.2f, 6f), 2.2f, White);
        // owner-coloured band round the big dome, and a softly lit ring at its foot
        k.Lathe(new Vector3(-5f, 1.2f, -3f), new[] { r1 * 0.97f, r1 * 0.97f }, new[] { 0f, 0.9f }, 20, Trim, false, false, null, true);
        Pulse(k, 0.2f);
        k.Torus(new Vector3(-5f, 0.6f, -3f), r1 + 0.3f, 0.3f, GlowCyan, 24, 4, null, true);
        k.EndAnim();
        k.Cyl(-12f, 10f, 0.2f, 12f, Metal, 0f, 6, true);
        TopLight(k, new Vector3(-12f, 12.2f, 10f), 0.5f);
        if (k.Full)
        {
            k.Block(8f, -9f, 4f, 3f, 3f, Metal);
            k.Block(-5f, -3f, r1 * 0.5f, r1 * 0.5f, 1f, Leaf, 1.25f, 0f, false);
        }
    }

    // ============================================================================================
    // SEATS OF GOVERNMENT
    // ============================================================================================

    static void Steps(BuildingKit k, float s, int n, float riser, M m)
    {
        for (int i = 0; i < n; i++) k.Block(0f, 0f, s - i * 1.6f, s - i * 1.6f, riser, m, i * riser, 0f, i == 0);
    }

    /// A colonnaded hall: body, a row of columns on its front, entablature and a pediment.
    static float Colonnade(BuildingKit k, float x, float z, float w, float d, float h, float yaw, M body, bool pediment)
    {
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        float y0 = 0f;
        float top = k.Block(x, z, w, d, h, body, y0, yaw);
        if (top < h - 0.5f) return top;
        if (k.Full)
        {
            int cols = Mathf.Max(4, Mathf.RoundToInt(w / 3f));
            for (int i = 0; i < cols; i++)
            {
                var p = new Vector3(x, 0f, z) + q * new Vector3(-w * 0.45f + w * 0.9f * i / (cols - 1), 0f, d * 0.5f + 1.6f);
                k.Cyl(p.x, p.z, 0.55f, h, Marble, 0f, 10);
            }
            k.BoxQ(new Vector3(x, h + 0.6f, z) + q * new Vector3(0f, 0f, 0.9f), new Vector3(w + 0.6f, 1.2f, d + 1.8f + 0.6f), q, Marble);
            // tall windows between the columns
            k.BoxQ(new Vector3(x, h * 0.5f, z) + q * new Vector3(0f, 0f, d * 0.5f + 0.05f), new Vector3(w * 0.8f, h * 0.55f, 0.1f), q, Glass);
            if (pediment)
            {
                // the triangle faces the front: cross-section across the width, extruded front to back
                var pc = new Vector3(x, 0f, z) + q * new Vector3(0f, 0f, 0.9f);
                k.Prism(pc.x, pc.z, d + 2.4f, new[] { new Vector2(-w * 0.5f - 0.3f, 0f), new Vector2(w * 0.5f + 0.3f, 0f), new Vector2(0f, 2.6f) }, Marble, h + 1.2f, yaw + 90f);
            }
        }
        return h + 1.2f;
    }

    static void Capitol(BuildingKit k)
    {
        if (!k.Anchor) { SeatGrounds(k, Marble, true); return; }
        int lv = k.level;
        bool round = (k.variant & 1) == 1;
        Steps(k, 28f, 3, 0.6f, Marble);
        float podium = 1.8f;
        // the hall across the front
        k.At(0f, 6.5f, 0f, podium);
        Colonnade(k, 0f, 0f, 22f, 9f, 9f, 0f, White, true);
        k.Reset();
        // wings
        k.Block(-10f, -5f, 6f, 12f, podium + 7f, White.Glow(0.4f), 0f);
        k.Block(10f, -5f, 6f, 12f, podium + 7f, White.Glow(0.4f), 0f);
        float H = 34f + lv * 14f;
        float baseY = podium;
        if (!round)
        {
            // the set-back tower
            float s = 11f; float y = baseY;
            float[] share = { 0.5f, 0.3f, 0.2f };
            for (int t = 0; t < 3; t++)
            {
                float hh = H * share[t];
                float top = k.Block(0f, -4f, s, s, hh, Marble.Glow(0.25f), y);
                if (top < y + hh - 0.5f) return;
                if (k.Full)
                {
                    // vertical glass slots on each face
                    for (int f = 0; f < 4; f++)
                    {
                        var q = Quaternion.Euler(0f, f * 90f, 0f);
                        for (int sl = -1; sl <= 1; sl++)
                            k.BoxQ(new Vector3(0f, y + hh * 0.5f, -4f) + q * new Vector3(sl * s * 0.28f, 0f, s * 0.5f + 0.05f), new Vector3(1.1f, hh * 0.85f, 0.12f), q, Glass);
                    }
                    k.BoxQ(new Vector3(0f, top + 0.3f, -4f), new Vector3(s + 0.8f, 0.6f, s + 0.8f), Quaternion.identity, Gold);
                }
                y = top + 0.6f;
                s *= 0.74f;
            }
            k.Cone(0f, -4f, s * 0.7f, 0.05f, 10f + lv * 3f, Gold, y, 4);
            k.Sphere(new Vector3(0f, y + 10f + lv * 3f, -4f), 0.45f, Beacon, 6, true);
        }
        else
        {
            // round tower: drum, colonnade ring, dome, lantern
            float r = 6.5f;
            var prof = new[] { r, r, r * 0.86f, r * 0.86f, r * 0.7f, r * 0.7f };
            var ys = new[] { 0f, H * 0.45f, H * 0.45f + 0.01f, H * 0.75f, H * 0.75f + 0.01f, H * 0.9f };
            k.Lathe(new Vector3(0f, baseY, -4f), prof, ys, 24, Marble.Glow(0.25f), true);
            float y = baseY + H * 0.9f;
            if (k.Full)
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.PI * 2f / 12f;
                    k.Cyl(Mathf.Cos(a) * r * 0.8f, -4f + Mathf.Sin(a) * r * 0.8f, 0.35f, H * 0.12f, Marble, baseY + H * 0.45f, 8);
                }
            k.Dome(0f, -4f, r * 0.75f, r * 0.85f, Gold.Tinted(0.3f), y, 20);
            k.Cyl(0f, -4f, 0.8f, 4f, Marble, y + r * 0.8f, 8);
            k.Sphere(new Vector3(0f, y + r * 0.85f + 4.2f, -4f), 0.45f, Beacon, 6, true);
        }
        // crown ring of light round the tower
        if (lv >= 2) { Pulse(k, 0.15f); k.Torus(new Vector3(0f, baseY + H * 0.5f, -4f), 8.5f, 0.3f, LampWarm, 32, 6, null, true); k.EndAnim(); }
        // the seat's banner: a tall owner-coloured drape down the tower's face, readable from orbit
        k.BoxQ(new Vector3(0f, baseY + H * 0.3f, -4f + (round ? 6.6f : 5.6f)), new Vector3(3.2f, H * 0.42f, 0.2f), Quaternion.identity, Flag, true);
        // flags across the front of the plaza
        if (k.Full) for (int i = 0; i < 4; i++) FlagMast(k, -10.5f + i * 7f, 14.5f, 9f + (i == 1 || i == 2 ? 2f : 0f));
    }

    /// Plaza cells round a seat: civic buildings on two edges, a fountain, trees, lamps and flags.
    static void SeatGrounds(BuildingKit k, M civic, bool flags)
    {
        int lv = k.level;
        Colonnade(k, 0f, -11f, 24f, 6f, 8f + lv * 2f + k.R(0f, 3f), 180f, civic, k.Chance(0.5f));
        Tower(k, -11f, 2f, 6f, 16f, 2 + lv, civic, Facade.Bands, Glass, 90f);
        // fountain
        k.Lathe(new Vector3(5f, 0f, 5f), new[] { 4.2f, 4.2f, 3.8f }, new[] { 0f, 0.7f, 0.7f }, 20, Marble, true);
        k.Lathe(new Vector3(5f, 0.6f, 5f), new[] { 3.8f, 3.8f }, new[] { 0f, 0.05f }, 20, Water, true);
        k.Cyl(5f, 5f, 0.5f, 2.2f, Marble, 0.6f, 8);
        if (k.Full)
        {
            for (int i = 0; i < 4; i++) Tree(k, -4f + i * 5f, 13f, 0.9f);
            StreetLamp(k, 13f, -3f); StreetLamp(k, 13f, 12f);
            if (flags) { FlagMast(k, 12f, 5f, 8f); FlagMast(k, -2f, 5f, 8f); }
            // a statue on a plinth
            k.Block(-3f, -3f, 1.6f, 1.6f, 2f, Marble);
            k.Cyl(-3f, -3f, 0.35f, 2.4f, Gold, 2f, 8);
        }
    }

    static void CityCenter(BuildingKit k)
    {
        if (!k.Anchor) { SeatGrounds(k, Plaster, false); Tower(k, 9f, 9f, 9f, 9f, 6 + k.level * 2, k.Pick(Facades), Facade.Curtain, Glass, 0f); return; }
        int lv = k.level;
        // civic hall with a glass atrium
        k.Block(0f, 7f, 24f, 12f, 8f, Plaster.Glow(0.3f));
        if (k.Full)
        {
            k.Prism(0f, 7f, 14f, new[] { new Vector2(-5f, 0f), new Vector2(5f, 0f), new Vector2(0f, 4f) }, GlassPale, 8f, 0f);
            for (int i = 0; i < 6; i++) k.BoxQ(new Vector3(-10f + i * 4f, 4f, 13.05f), new Vector3(2f, 4.5f, 0.12f), Quaternion.identity, Glass);
        }
        // the tower: curtain wall with a sloped crown
        int floors = 12 + lv * 6;
        float top = Tower(k, 0f, -6f, 13f, 13f, floors, Concrete, Facade.Curtain, k.Pick(GlassTints), 0f, false);
        if (top >= floors * Floor - 0.5f)
        {
            k.Prism(0f, -6f, 13.2f, new[] { new Vector2(-6.6f, 0f), new Vector2(6.6f, 0f), new Vector2(6.6f, 7f) }, GlassPale.Glow(0.6f), top, 0f);
            k.Cyl(4f, -10f, 0.18f, 10f, Metal, top + 7f, 6, true);
            k.Sphere(new Vector3(4f, top + 17f, -10f), 0.4f, Beacon, 6, true);
        }
        if (k.Full) { FlagMast(k, -12f, 14.5f, 8f); FlagMast(k, 12f, 14.5f, 8f); }
    }

    static void Administration(BuildingKit k)
    {
        if (!k.Anchor)
        {
            Tower(k, -6f, 0f, 14f, 26f, 5 + k.level * 2, White, Facade.Bands, Glass, 0f);
            Tower(k, 9f, -6f, 10f, 14f, 4 + k.level * 2, Concrete, Facade.Curtain, Glass, 0f);
            if (k.Full) { Tree(k, 9f, 8f, 1f); Tree(k, 12f, 12f, 0.9f); }
            return;
        }
        int lv = k.level;
        Steps(k, 30f, 2, 0.6f, Marble);
        float y = 1.2f;
        // two long wings
        k.Block(-10f, 0f, 8f, 26f, y + 9f + lv, White.Glow(0.4f));
        k.Block(10f, 0f, 8f, 26f, y + 9f + lv, White.Glow(0.4f));
        // the rotunda: drum, column ring, great dome
        float r = 9f, drum = 10f + lv * 3f;
        k.Lathe(new Vector3(0f, y, 0f), new[] { r, r }, new[] { 0f, drum }, 28, Marble.Glow(0.3f), false);
        if (k.Full)
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI * 2f / 16f;
                k.Cyl(Mathf.Cos(a) * (r + 1.2f), Mathf.Sin(a) * (r + 1.2f), 0.5f, drum, Marble, y, 8);
            }
        k.Lathe(new Vector3(0f, y + drum, 0f), new[] { r + 1.8f, r + 1.8f }, new[] { 0f, 1.2f }, 28, Marble, true, true);
        k.Dome(0f, 0f, r, r * 0.95f, SteelBlue.Tinted(0.5f), y + drum + 1.2f, 28);
        // comms mast on the lantern
        float mt = y + drum + 1.2f + r * 0.95f;
        k.Cyl(0f, 0f, 1.2f, 3f, Marble, mt - 0.5f, 10);
        k.Cone(0f, 0f, 0.4f, 0.05f, 12f + lv * 4f, Metal, mt + 2.5f, 6, true);
        k.Sphere(new Vector3(0f, mt + 14.5f + lv * 4f, 0f), 0.45f, Beacon, 6, true);
        if (k.Full) for (int i = 0; i < 3; i++) FlagMast(k, -6f + i * 6f, 14.6f, 9f);
    }

    static void ColonyBase(BuildingKit k)
    {
        if (k.Anchor)
        {
            // the colony ship itself, landed on its legs, with a ramp down
            k.Lathe(new Vector3(-13f, 5f, 0f), new[] { 0.5f, 3.5f, 4.6f, 4.6f, 3.8f, 1.5f }, new[] { 0f, 2.5f, 6f, 20f, 24f, 26f }, 18, White, true, true, Quaternion.Euler(0f, 0f, -90f), true);
            for (int i = -1; i <= 1; i += 2)
                for (int j = 0; j < 2; j++)
                {
                    float lx = -6f + j * 12f, lz = i * 3.8f;
                    k.Beam(new Vector3(lx, 4.5f, lz * 0.7f), new Vector3(lx + 1f, 0f, lz * 1.4f), 0.5f, Metal, true);
                    k.Block(lx + 1f, lz * 1.4f, 1.6f, 1.6f, 0.3f, DarkMetal, 0f, 0f, false, true);
                }
            // fins (owner colour) and engine bells
            k.BoxQ(new Vector3(10f, 9.5f, 0f), new Vector3(5f, 4f, 0.4f), Quaternion.Euler(0f, 0f, -20f), Trim, true);
            k.BoxQ(new Vector3(10f, 5f, 4.8f), new Vector3(5f, 0.4f, 3f), Quaternion.Euler(20f, 0f, 0f), Trim, true);
            k.BoxQ(new Vector3(10f, 5f, -4.8f), new Vector3(5f, 0.4f, 3f), Quaternion.Euler(-20f, 0f, 0f), Trim, true);
            if (k.Full)
            {
                k.Beam(new Vector3(0f, 2.5f, 4f), new Vector3(0f, 0f, 9f), 2.2f, Metal);
                for (int w = 0; w < 6; w++) k.BoxQ(new Vector3(-8f + w * 3f, 6.5f, 4.45f), new Vector3(1.2f, 0.6f, 0.3f), Quaternion.Euler(-15f, 0f, 0f), Glass);
                k.Sphere(new Vector3(-13f, 5f, 0f), 0.4f, Beacon, 6, true);
            }
            // engines idling: a pulsing glow in the bells at the stern
            Pulse(k, 0.3f);
            k.Lathe(new Vector3(13.2f, 5f, 0f), new[] { 1.6f, 1.6f }, new[] { 0f, 0.4f }, 12, GlowOrange, true, false, Quaternion.Euler(0f, 0f, -90f), true);
            k.EndAnim();
        }
        else
        {
            // prefab modules and a greenhouse dome
            for (int i = 0; i < 3; i++) k.Block(-9f + i * 7f, -8f, 5.5f, 9f, 3.2f, i == 1 ? White.Glow(0.5f) : White.Glow(0.3f), 0f, 0f);
            k.Cyl(6f, 7f, 6f, 1f, Concrete);
            k.Dome(6f, 7f, 5.7f, 4.5f, GlassPale, 1f, 18);
            k.Block(6f, 7f, 7f, 7f, 0.3f, Leaf, 1.05f, 0f, false);
            Tank(k, -9f, 8f, 2f, 5f, Metal);
            k.Cyl(-12f, 0f, 0.15f, 10f, Metal, 0f, 6, true);
            TopLight(k, new Vector3(-12f, 10.3f, 0f), 0.5f);
            // a little radar on the mast, turning
            Spin(k, new Vector3(-12f, 8.5f, 0f), Vector3.up, 1.2f);
            k.BoxQ(new Vector3(-12f, 8.5f, 0f), new Vector3(3.2f, 0.7f, 0.25f), Quaternion.identity, White, true);
            k.EndAnim();
        }
    }

    // ============================================================================================
    // STORAGE, LOGISTICS, ROADS
    // ============================================================================================

    static void Storage(BuildingKit k)
    {
        // Warehouses with barrel roofs, loading docks and a container yard.
        int halls = k.level >= 2 ? 2 : 1;
        for (int i = 0; i < halls; i++)
        {
            float z = halls == 1 ? -3f : (i == 0 ? -7.5f : 6.5f);
            float w = 26f, d = halls == 1 ? 14f : 11f, h = 6f + k.level;
            var wall = k.Chance(0.5f) ? Metal.Shade(0.95f) : Mk(0.62f, 0.56f, 0.46f);
            float top = k.Block(0f, z, w, d, h, wall);
            if (top >= h - 0.3f)
            {
                // barrel roof: a half cylinder along x
                k.Lathe(new Vector3(-w * 0.5f, top, z), new[] { d * 0.5f, d * 0.5f }, new[] { 0f, w }, 16, RoofSlate, true, true, Quaternion.Euler(0f, 0f, -90f));
            }
            if (k.Full)
                for (int b = 0; b < 4; b++)
                    k.BoxQ(new Vector3(-9f + b * 6f, 2f, z - d * 0.5f - 0.05f), new Vector3(3.6f, 3.8f, 0.12f), Quaternion.identity, PaintYellow.Shade(0.8f));
        }
        if (halls == 1) Containers(k, 0f, 10.5f, 5, 2, 1 + k.level, 90f);
        if (k.Full && k.level >= 3) { k.Cyl(13f, -13f, 0.15f, 12f, Metal, 0f, 6, true); }
    }

    static void Logistics(BuildingKit k)
    {
        // A container terminal: stacks, a gantry crane over them, a truck bay and a control office.
        Containers(k, -3f, 0f, 6, 2, 2 + k.level, 0f);
        float ch = 18f + k.level * 4f;
        // gantry crane straddling the stacks
        var yl = PaintYellow.Tinted(0.4f);
        for (int s = -1; s <= 1; s += 2)
        {
            k.Beam(new Vector3(-13f, 0f, s * 9f), new Vector3(-13f, ch, s * 9f), 0.9f, yl, true);
            k.Beam(new Vector3(8f, 0f, s * 9f), new Vector3(8f, ch, s * 9f), 0.9f, yl, true);
        }
        k.BoxQ(new Vector3(-2.5f, ch, 9f), new Vector3(22f, 1.2f, 1.2f), Quaternion.identity, yl, true);
        k.BoxQ(new Vector3(-2.5f, ch, -9f), new Vector3(22f, 1.2f, 1.2f), Quaternion.identity, yl, true);
        k.BoxQ(new Vector3(-2.5f, ch + 0.4f, 0f), new Vector3(3f, 1.6f, 19f), Quaternion.identity, yl, true);
        k.BoxQ(new Vector3(-2.5f, ch - 1.2f, 3f), new Vector3(2.4f, 2f, 2.4f), Quaternion.identity, DarkMetal, true);
        if (k.Full) k.Beam(new Vector3(-2.5f, ch - 2.2f, 3f), new Vector3(-2.5f, 8f, 3f), 0.08f, DarkMetal, true);
        // office and truck bay
        Tower(k, 12.5f, -10f, 5f, 8f, 2 + k.level, Concrete, Facade.Bands, Glass, 0f);
        k.Block(12.5f, 7f, 5f, 14f, 4.5f, Metal);
        if (k.Full)
            for (int t = 0; t < 3; t++)
            {
                k.BoxQ(new Vector3(9f, 1.6f, 1f + t * 4.5f), new Vector3(2.4f, 2.6f, 9f), Quaternion.identity, k.Pick(ContainerCols));
                k.BoxQ(new Vector3(9f, 1.4f, -4.2f + t * 4.5f), new Vector3(2.4f, 2.4f, 2.2f), Quaternion.identity, White);
            }
    }

    static void Road(BuildingKit k)
    {
        // Globe only (the battlefield paints its roads): a strip of asphalt with a centre line.
        k.Block(0f, 0f, CellMetres, 7f, 0.25f, Asphalt, 0f, 0f, false, true);
        k.Block(0f, 0f, 7f, CellMetres, 0.25f, Asphalt, 0f, 0f, false, true);
        if (k.Full) k.Block(0f, 0f, CellMetres * 0.9f, 0.25f, 0.3f, PaintYellow, 0f, 0f, false);
    }

    static void Interstate(BuildingKit k)
    {
        k.Block(0f, 0f, CellMetres, 14f, 0.35f, Asphalt, 0f, 0f, false, true);
        k.Block(0f, 0f, 14f, CellMetres, 0.35f, Asphalt, 0f, 0f, false, true);
        k.Block(0f, 0f, CellMetres, 0.6f, 0.8f, Concrete, 0f, 0f, false, true);
    }

    // ============================================================================================
    // SPECIES ARCHITECTURE (civil)
    // ============================================================================================

    static void SpawningReef(BuildingKit k)
    {
        // Aquarii: coral spires and pools round a pale, glowing dome.
        var coral = Mk(0.85f, 0.45f, 0.42f, 0.3f);
        var coral2 = Mk(0.95f, 0.72f, 0.48f, 0.3f);
        k.Lathe(new Vector3(0f, 0f, 0f), new[] { 13f, 12.5f }, new[] { 0f, 0.5f }, 24, Mk(0.40f, 0.62f, 0.66f, 0.4f), true);
        k.Lathe(new Vector3(0f, 0.45f, 0f), new[] { 12f, 12f }, new[] { 0f, 0.1f }, 24, Water, true);
        k.Dome(0f, 0f, 6f, 5f + k.level, Mk(0.55f, 0.85f, 0.85f, 0.7f, 0.5f), 0.4f, 18);
        int spires = 5 + k.level * 2;
        for (int i = 0; i < spires; i++)
        {
            float a = i * Mathf.PI * 2f / spires + k.R(-0.2f, 0.2f), r = k.R(8f, 12f);
            float h = k.R(4f, 9f) + k.level * 2f;
            var m = k.Chance(0.5f) ? coral : coral2;
            k.Lathe(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), new[] { 1.0f, 0.6f, 0.9f, 0.4f, 0.05f }, new[] { 0f, h * 0.3f, h * 0.55f, h * 0.85f, h }, 8, m, false);
            if (k.Full) k.Sphere(new Vector3(Mathf.Cos(a) * r, h, Mathf.Sin(a) * r), 0.35f, GlowCyan, 6);
        }
    }

    static void CryoVault(BuildingKit k)
    {
        // Cryithn: frosted domes over a vault entrance, tall cryo tanks venting cold.
        var frost = Mk(0.82f, 0.90f, 0.96f, 0.5f, 0.25f);
        k.Dome(-4f, -2f, 9f, 6f + k.level, frost, 0f, 20);
        k.Dome(8f, 6f, 5f, 4f, frost, 0f, 16);
        for (int i = 0; i < 2 + k.level; i++) Tank(k, -12f + i * 4.2f, 11f, 1.6f, 9f + k.level * 2f, Mk(0.75f, 0.82f, 0.88f, 0.4f));
        k.Block(6f, -10f, 8f, 5f, 3f, SteelBlue);
        if (k.Full) k.BoxQ(new Vector3(6f, 1.5f, -7.45f), new Vector3(4f, 2.6f, 0.15f), Quaternion.identity, GlowCyan);
    }

    static void MotherTree(BuildingKit k)
    {
        // Sylvans: a vast tree on buttress roots, its crown in tiers, lamps hanging in the boughs.
        float H = 30f + k.level * 10f;
        if (!k.Anchor && !k.Single)
        {
            for (int i = 0; i < 6; i++) Tree(k, k.R(-12f, 12f), k.R(-12f, 12f), k.R(1.2f, 1.8f));
            for (int i = 0; i < 3; i++) k.Beam(new Vector3(k.R(-14f, 14f), 0f, k.R(-14f, 14f)), new Vector3(0f, 1.5f, 0f), 1.2f, Bark);
            return;
        }
        k.Lathe(Vector3.zero, new[] { 5.5f, 3.2f, 2.6f, 2.0f, 1.2f }, new[] { 0f, 4f, H * 0.4f, H * 0.75f, H }, 14, Bark, true);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI / 3f;
            k.Beam(new Vector3(Mathf.Cos(a) * 3f, 3f, Mathf.Sin(a) * 3f), new Vector3(Mathf.Cos(a) * 10f, -0.5f, Mathf.Sin(a) * 10f), 1.4f, Bark, true);
        }
        float[] tiers = { 0.5f, 0.7f, 0.88f };
        for (int t = 0; t < 3; t++)
        {
            float y = H * tiers[t], r = (14f - t * 3f) * (0.85f + k.level * 0.08f);
            k.Lathe(new Vector3(0f, y, 0f), new[] { r * 0.4f, r, r * 0.85f, r * 0.3f, 0.05f }, new[] { 0f, r * 0.25f, r * 0.45f, r * 0.6f, r * 0.65f }, 16, t == 1 ? LeafDark : Leaf, false, true);
            if (k.Full)
                for (int l = 0; l < 6; l++)
                {
                    float a = l * Mathf.PI / 3f + t;
                    k.Sphere(new Vector3(Mathf.Cos(a) * r * 0.8f, y - 0.6f, Mathf.Sin(a) * r * 0.8f), 0.35f, GlowCyan.WithCol(new Color(0.7f, 1f, 0.5f)), 6);
                }
        }
    }
}
