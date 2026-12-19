using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// DRIVABLE VEHICLE MODELS — one procedural model per VehicleKind (2026-12-18)
//
// Jacob: "we need fully drivable controlable mechs and tanks and flying vehicles and boats and underwater
// ships and stuff like that."
//
// Kinds that already have an A2 model reuse it through GroundUnitModels (tank, buggy = scout car, APC,
// hover tank, mech = walker, spider, dropship). The rest are drawn here with the same VehicleBuilder /
// UnitMeshBuilder kit, as PARTS the GroundUnitRig and VehicleBase move (PartRole):
//
//   Artillery      Longbow SP gun: 6 wheels, cab, big rear turret, long barrel, four outriggers (Static
//                  parts 0-3, swung down when deployed).
//   Gunship        Hornet: cabin, canopy, stub wings with rocket pods, tail boom, skids, two tilt-rotor
//                  nacelles (Engine, tilt forward with speed) each with a rotor (Fan), chin gun (Turret+Barrel).
//   Jet            Swiftlance: long fuselage, cone nose, bubble canopy, swept wings, twin canted tails,
//                  twin glowing nozzles, wing missiles. Origin at the fuselage centre.
//   Drone          Gnat: X-frame quad, four rotors (Fan), sensor eye, belly gun (Turret+Barrel).
//   PatrolBoat     Marlin: planing hull with a pointed bow, cabin, mast with a spinning radar (Radar),
//                  missile box, bow and stern machine guns (Turret 0 / 1). Origin on the waterline.
//   Hovercraft     Skimcat: black skirt, deck, cabin, two ducted pusher props (Fan, turned to spin about Z),
//                  rudders, roof gun.
//   LandingCraft   Beachmaster: open well deck between high sides, wheelhouse aft, bow RAMP (Ramp part,
//                  closed -90 = up, open +28 = down onto the beach), wheelhouse gun.
//   AttackSub      Barracuda: cigar hull, sail with dive planes, cross tail, screw (Fan), tube glows.
//                  Origin at the hull centre.
//   MiniSub        Remora: bubble canopy, two thruster pods with screws, lamps.
//   Crawler        Hermit: tracked seabed crawler (road wheels + scrolling treads), glass dome, lamps,
//                  claws, harpoon turret.
// Model space: metres, +Z forward, +Y up. LOD1 is the same generator in low mode.
// ============================================================================================

public static class VehicleKindModels
{
    static readonly Dictionary<long, GroundUnitModel> cache = new Dictionary<long, GroundUnitModel>();
    static readonly Quaternion Id = Quaternion.identity;

    /// The A2 model kind reused for a VehicleKind (null: drawn here).
    public static GroundUnitKind? Reused(VehicleKind k)
    {
        switch (k)
        {
            case VehicleKind.Tank: return GroundUnitKind.Tank;
            case VehicleKind.Buggy: return GroundUnitKind.ScoutCar;
            case VehicleKind.Apc: return GroundUnitKind.Apc;
            case VehicleKind.HoverTank: return GroundUnitKind.HoverTank;
            case VehicleKind.Mech: return GroundUnitKind.Walker;
            case VehicleKind.Spider: return GroundUnitKind.Spider;
            case VehicleKind.Dropship: return GroundUnitKind.Dropship;
            default: return null;
        }
    }

    public static GroundUnitModel Get(VehicleKind k, int species = -1)
    {
        var reuse = Reused(k);
        if (reuse.HasValue) return GroundUnitModels.Get(UnitRequest.Vehicle(reuse.Value, species));
        long key = ((long)k << 32) ^ (uint)(species + 1);
        if (cache.TryGetValue(key, out var m) && m != null) return m;
        m = new GroundUnitModel { kind = GroundUnitKind.Tank, label = k.ToString(), key = "Veh|" + k + "|" + species };
        var hi = new VehicleBuilder(m, false);
        Generate(k, hi, species);
        hi.Finish(k.ToString());
        var lo = new VehicleBuilder(m, true);
        Generate(k, lo, species);
        m.lod1 = lo.Finish(k.ToString());
        m.banner = GroundUnitModels.Banner(Icon(k));
        cache[key] = m;
        return m;
    }

    static BannerIcon Icon(VehicleKind k)
    {
        switch (k)
        {
            case VehicleKind.Artillery: return BannerIcon.Artillery;
            case VehicleKind.Crawler: return BannerIcon.Armour;
            case VehicleKind.LandingCraft: case VehicleKind.Hovercraft: return BannerIcon.Transport;
            default: return BannerIcon.Air;
        }
    }

    struct Pal { public Color hull, hull2, dark, metal, glass, glow, mark, mark2, rubber, light; }

    static Pal PalFor(int species)
    {
        var rc = RacePalette.For(species);
        var baseHull = species < 0 ? new Color(0.40f, 0.42f, 0.37f) : Color.Lerp(rc.hull, new Color(0.40f, 0.42f, 0.37f), 0.45f);
        return new Pal
        {
            hull = UnitPaint.Plain(baseHull),
            hull2 = UnitPaint.Plain(baseHull * 0.78f),
            dark = UnitPaint.Plain(0.12f, 0.12f, 0.13f),
            metal = UnitPaint.Plain(0.30f, 0.31f, 0.33f),
            glass = UnitPaint.Glow(new Color(0.16f, 0.32f, 0.40f)),
            glow = UnitPaint.Glow(rc.emissive),
            mark = UnitPaint.Mark(0.66f),
            mark2 = UnitPaint.Mark(0.45f),
            rubber = UnitPaint.Plain(0.09f, 0.09f, 0.09f),
            light = UnitPaint.Plain(0.78f, 0.79f, 0.77f),
        };
    }

    static void Generate(VehicleKind k, VehicleBuilder v, int species)
    {
        var p = PalFor(species);
        switch (k)
        {
            case VehicleKind.Artillery: Artillery(v, p); break;
            case VehicleKind.Gunship: Gunship(v, p); break;
            case VehicleKind.Jet: Jet(v, p); break;
            case VehicleKind.Drone: Drone(v, p); break;
            case VehicleKind.PatrolBoat: PatrolBoat(v, p); break;
            case VehicleKind.Hovercraft: Hovercraft(v, p); break;
            case VehicleKind.LandingCraft: LandingCraft(v, p); break;
            case VehicleKind.AttackSub: AttackSub(v, p); break;
            case VehicleKind.MiniSub: MiniSub(v, p); break;
            case VehicleKind.Crawler: Crawler(v, p); break;
        }
    }

    // ---- shared bits ----------------------------------------------------------------------------

    static void Wheel(UnitMeshBuilder b, float r, float w, Pal p)
    {
        b.Cyl(new Vector3(-w * 0.5f, 0, 0), new Vector3(w * 0.5f, 0, 0), r, p.rubber, 12);
        b.Cyl(new Vector3(-w * 0.52f, 0, 0), new Vector3(w * 0.52f, 0, 0), r * 0.55f, p.metal, 8);
        if (!b.Low) b.Box(Vector3.zero, new Vector3(w * 1.08f, r * 0.2f, r * 0.9f), p.dark);
    }

    static void Wheels(VehicleBuilder v, int body, float[] zs, float x, float r, float w, Pal p)
    {
        int n = 0;
        foreach (float z in zs)
            for (int s = -1; s <= 1; s += 2)
            {
                var b = v.Part($"wheel_{(s < 0 ? "L" : "R")}{n}", PartRole.Wheel, body, new Vector3(s * x, r, z), Id, s, n);
                Wheel(b, r, w, p);
                n++;
            }
        v.model.wheelRadius = r;
    }

    static void Tracks(VehicleBuilder v, int body, float len, float x, float trackW, float topY, Pal p)
    {
        float r = 0.38f, pitch = 0.42f;
        int nWheels = v.low ? 4 : 6;
        v.model.treadPitch = pitch; v.model.wheelRadius = r;
        for (int s = -1; s <= 1; s += 2)
        {
            for (int i = 0; i < nWheels; i++)
            {
                float z = Mathf.Lerp(-len * 0.4f, len * 0.4f, i / (float)(nWheels - 1));
                Wheel(v.Part($"road_{(s < 0 ? "L" : "R")}{i}", PartRole.Wheel, body, new Vector3(s * x, r + 0.06f, z), Id, s, i), r, trackW * 0.7f, p);
            }
            int links = Mathf.FloorToInt(len * 0.92f / pitch);
            var tb = v.Part($"treadTop_{(s < 0 ? "L" : "R")}", PartRole.TreadTop, body, new Vector3(s * x, topY, 0f), Id, s);
            for (int i = 0; i < links; i++) tb.Box(new Vector3(0, 0, -len * 0.46f + (i + 0.5f) * pitch), new Vector3(trackW, 0.08f, pitch * 0.82f), p.rubber);
            var bb = v.Part($"treadBot_{(s < 0 ? "L" : "R")}", PartRole.TreadBottom, body, new Vector3(s * x, 0.04f, 0f), Id, s);
            for (int i = 0; i < links; i++) bb.Box(new Vector3(0, 0, -len * 0.44f + (i + 0.5f) * pitch * 0.96f), new Vector3(trackW, 0.08f, pitch * 0.82f), p.rubber);
        }
    }

    /// A pintle machine gun on a ring: Turret (ring + shield) and Barrel (receiver + barrel to z 1.2).
    static void PintleGun(VehicleBuilder v, int parent, Vector3 at, Quaternion rest, Pal p)
    {
        var tb = v.Part(out int tur, "gun_ring", PartRole.Turret, parent, at, rest);
        tb.Cyl(new Vector3(0, -0.1f, 0), new Vector3(0, 0.12f, 0), 0.38f, p.dark, 10);
        tb.Box(new Vector3(0, 0.45f, 0.28f), new Vector3(0.7f, 0.42f, 0.05f), p.hull);
        if (!tb.Low) tb.Box(new Vector3(0, 0.67f, 0.28f), new Vector3(0.5f, 0.03f, 0.06f), p.mark);
        var gb = v.Part("gun", PartRole.Barrel, tur, new Vector3(0, 0.42f, 0.05f), Id);
        gb.Box(new Vector3(0, 0, 0.1f), new Vector3(0.14f, 0.18f, 0.6f), p.dark);
        gb.Cyl(new Vector3(0, 0.02f, 0.4f), new Vector3(0, 0.02f, 1.2f), 0.035f, p.metal, 6);
    }

    // ---- land -----------------------------------------------------------------------------------

    static void Artillery(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Longbow SP gun"; m.radius = 4f; m.height = 3.4f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 1.3f, 0.2f), new Vector3(2.6f, 1.0f, 7.2f), 0.9f, p.hull);
        b.Taper(new Vector3(0, 2.15f, 2.85f), new Vector3(2.4f, 1.0f, 1.7f), 0.8f, p.hull);                       // cab
        b.Box(new Vector3(0, 2.25f, 3.72f), new Vector3(2.0f, 0.45f, 0.06f), Quaternion.Euler(-20f, 0, 0), p.glass);
        b.Box(new Vector3(0, 0.95f, 0.2f), new Vector3(2.7f, 0.25f, 7.4f), p.hull2);
        for (int s = -1; s <= 1; s += 2) b.Box(new Vector3(s * 1.31f, 1.4f, 0.2f), new Vector3(0.03f, 0.3f, 5.0f), p.mark);
        if (!b.Low)
        {
            b.Box(new Vector3(0, 1.85f, -3.4f), new Vector3(1.8f, 0.4f, 0.4f), p.dark);                            // ammo hatch
            b.Seg(new Vector3(0.9f, 2.6f, 2.4f), new Vector3(0.95f, 4.0f, 2.3f), 0.025f, 0.025f, p.dark);          // antenna
        }
        Wheels(v, body, new[] { 2.5f, 0.4f, -1.7f }, 1.28f, 0.55f, 0.45f, p);
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 1.85f, -1.3f), Id);
        tb.Taper(new Vector3(0, 0.6f, 0), new Vector3(2.4f, 1.2f, 3.0f), 0.85f, p.hull);
        tb.Box(new Vector3(0, 1.21f, -0.2f), new Vector3(1.4f, 0.03f, 1.6f), p.mark);
        if (!tb.Low) tb.Box(new Vector3(0.7f, 1.3f, 0.6f), new Vector3(0.4f, 0.25f, 0.4f), p.dark);
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.7f, 1.3f), Id);
        gb.Box(new Vector3(0, 0, 0.1f), new Vector3(0.6f, 0.6f, 0.6f), p.hull2);
        gb.Cyl(Vector3.zero, new Vector3(0, 0, 6.0f), 0.14f, p.metal, 10);
        if (!gb.Low) { gb.Cyl(new Vector3(0, 0, 3.0f), new Vector3(0, 0, 3.6f), 0.22f, p.metal, 10); gb.Box(new Vector3(0, 0, 6.1f), new Vector3(0.5f, 0.3f, 0.4f), p.dark); }
        // Outriggers (Static 0-3): stowed swung up; VehicleBase lowers them when deployed.
        int n = 0;
        for (int e = -1; e <= 1; e += 2)
            for (int s = -1; s <= 1; s += 2)
            {
                var ob = v.Part(out _, $"outrigger_{n}", PartRole.Static, body, new Vector3(s * 1.3f, 0.95f, e * 2.6f - 0.4f), Quaternion.Euler(0, 0, s * 60f), s, n);
                ob.Seg(Vector3.zero, new Vector3(s * 0.9f, -0.82f, 0), 0.18f, 0.18f, p.metal);
                ob.Box(new Vector3(s * 0.95f, -0.88f, 0), new Vector3(0.55f, 0.1f, 0.55f), p.dark);
                n++;
            }
    }

    static void Crawler(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Hermit seabed crawler"; m.radius = 3.4f; m.height = 3.2f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 1.3f, 0), new Vector3(2.6f, 1.1f, 5.4f), 0.88f, p.hull);
        b.Sphere(new Vector3(0, 1.9f, 0.7f), new Vector3(1.0f, 0.85f, 1.2f), p.glass, 12);                  // dome
        b.Box(new Vector3(0, 1.87f, -1.1f), new Vector3(1.6f, 0.04f, 1.6f), p.mark);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 1.45f, 1.05f, 0f), new Vector3(0.7f, 0.12f, 5.8f), p.hull2);                  // track guards
            b.Ball(new Vector3(s * 0.85f, 1.55f, 2.75f), 0.17f, p.glow, 8);                                       // lamps
            b.Seg(new Vector3(s * 0.8f, 1.0f, 2.6f), new Vector3(s * 0.55f, 0.6f, 3.6f), 0.2f, 0.2f, p.metal);   // claws
            if (!b.Low) b.Box(new Vector3(s * 0.45f, 0.55f, 3.75f), new Vector3(0.18f, 0.35f, 0.4f), Quaternion.Euler(0, s * -20f, 0), p.dark);
        }
        Tracks(v, body, 5.6f, 1.45f, 0.7f, 0.95f, p);
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 2.25f, -1.0f), Id);
        tb.Taper(new Vector3(0, 0.25f, 0), new Vector3(1.3f, 0.5f, 1.5f), 0.75f, p.hull);
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.28f, 0.55f), Id);
        gb.Cyl(Vector3.zero, new Vector3(0, 0, 2.2f), 0.11f, p.metal, 8);
        gb.Cone(new Vector3(0, 0, 2.2f), new Vector3(0, 0, 2.6f), 0.16f, p.mark2, 6);
        if (!gb.Low) gb.Box(new Vector3(0, 0.14f, 0.6f), new Vector3(0.12f, 0.12f, 1.0f), p.dark);
    }

    // ---- air ------------------------------------------------------------------------------------

    static void Gunship(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Hornet gunship"; m.radius = 5.5f; m.height = 3.6f;
        var b = v.Part(out int body, "fuselage", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 1.75f, 0f), new Vector3(2.0f, 1.6f, 6.0f), 0.75f, p.hull);
        b.Taper(new Vector3(0, 1.55f, 3.6f), new Vector3(1.5f, 1.2f, 1.8f), 0.6f, p.hull);
        b.Box(new Vector3(0, 2.05f, 3.3f), new Vector3(1.3f, 0.6f, 1.3f), Quaternion.Euler(-22f, 0, 0), p.glass);
        b.Seg(new Vector3(0, 1.95f, -2.8f), new Vector3(0, 2.25f, -7.4f), 0.7f, 0.55f, p.hull2);                // tail boom
        b.Box(new Vector3(0, 3.0f, -7.1f), new Vector3(0.15f, 1.7f, 1.2f), Quaternion.Euler(-18f, 0, 0), p.hull);
        b.Box(new Vector3(0, 2.3f, -6.9f), new Vector3(2.6f, 0.1f, 0.8f), p.hull2);
        b.Box(new Vector3(0, 3.35f, -7.2f), new Vector3(0.17f, 0.5f, 0.8f), Quaternion.Euler(-18f, 0, 0), p.mark);
        b.Box(new Vector3(0, 1.6f, 0.6f), new Vector3(4.8f, 0.18f, 1.4f), p.hull2);                             // stub wings
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 1.7f, 1.7f, 0.6f), new Vector3(0.8f, 0.02f, 0.9f), p.mark);
            b.Cyl(new Vector3(s * 2.3f, 1.35f, -0.2f), new Vector3(s * 2.3f, 1.35f, 1.4f), 0.3f, p.dark, 8);     // rocket pod
            b.Box(new Vector3(s * 2.3f, 1.02f, 0.4f), new Vector3(0.18f, 0.18f, 1.6f), p.light);                 // missile
            b.Seg(new Vector3(s * 0.9f, 0.05f, -1.7f), new Vector3(s * 0.9f, 0.05f, 1.7f), 0.12f, 0.12f, p.dark);  // skids
            b.Seg(new Vector3(s * 0.9f, 0.05f, -1.0f), new Vector3(s * 0.7f, 1.0f, -0.8f), 0.08f, 0.08f, p.dark);
            b.Seg(new Vector3(s * 0.9f, 0.05f, 1.0f), new Vector3(s * 0.7f, 1.0f, 0.9f), 0.08f, 0.08f, p.dark);
            b.Box(new Vector3(s * 1.01f, 1.8f, 0f), new Vector3(0.02f, 0.3f, 3.0f), p.mark);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            var eb = v.Part(out int eng, $"nacelle_{(s < 0 ? "L" : "R")}", PartRole.Engine, body, new Vector3(s * 1.55f, 2.65f, -0.5f), Id, s);
            eb.Cyl(new Vector3(0, 0, -1.0f), new Vector3(0, 0, 1.0f), 0.42f, p.hull, 10);
            eb.Cyl(new Vector3(0, 0, -1.05f), new Vector3(0, 0, -1.15f), 0.34f, p.glow, 10);
            eb.Cyl(new Vector3(0, 0, 0f), new Vector3(0, 0.5f, 0f), 0.12f, p.metal, 6);
            var rb = v.Part($"rotor_{(s < 0 ? "L" : "R")}", PartRole.Fan, eng, new Vector3(0, 0.55f, 0f), Id, s);
            rb.Cyl(new Vector3(0, -0.05f, 0), new Vector3(0, 0.08f, 0), 0.16f, p.dark, 8);
            for (int k = 0; k < (rb.Low ? 2 : 3); k++) rb.Box(Vector3.zero, new Vector3(3.2f, 0.03f, 0.22f), Quaternion.Euler(0, k * 60f, 4f), p.metal);
        }
        var tb = v.Part(out int tur, "chin_turret", PartRole.Turret, body, new Vector3(0, 0.95f, 3.5f), Id);
        tb.Ball(Vector3.zero, 0.38f, p.dark, 10);
        var gb = v.Part("chin_gun", PartRole.Barrel, tur, new Vector3(0, -0.08f, 0.2f), Id);
        gb.Box(new Vector3(0, 0, 0.15f), new Vector3(0.24f, 0.22f, 0.5f), p.hull2);
        gb.Cyl(Vector3.zero, new Vector3(0, 0, 1.4f), 0.06f, p.metal, 6);
    }

    static void Jet(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Swiftlance fighter"; m.radius = 7f; m.height = 3f;
        var b = v.Part(out int body, "fuselage", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 0, -0.5f), new Vector3(1.6f, 1.3f, 9.0f), 0.7f, p.hull);
        b.Cone(new Vector3(0, -0.05f, 4.0f), new Vector3(0, -0.1f, 7.4f), 0.72f, p.hull2, 10);
        b.Sphere(new Vector3(0, 0.62f, 2.6f), new Vector3(0.5f, 0.45f, 1.5f), p.glass, 10);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 0.95f, -0.15f, 1.0f), new Vector3(0.55f, 0.85f, 2.6f), p.hull2);                       // intakes
            b.Box(new Vector3(s * 2.6f, -0.15f, -1.4f), new Vector3(4.0f, 0.12f, 3.4f), Quaternion.Euler(0, s * -20f, 0), p.hull);   // wings
            b.Box(new Vector3(s * 3.9f, -0.07f, -2.3f), new Vector3(0.9f, 0.02f, 1.1f), Quaternion.Euler(0, s * -20f, 0), p.mark);
            b.Box(new Vector3(s * 0.95f, 1.1f, -4.0f), new Vector3(0.12f, 1.8f, 1.8f), Quaternion.Euler(-25f, 0, s * -14f), p.hull);   // tails
            b.Box(new Vector3(s * 1.0f, 1.45f, -4.25f), new Vector3(0.14f, 0.5f, 1.0f), Quaternion.Euler(-25f, 0, s * -14f), p.mark);
            b.Box(new Vector3(s * 1.8f, -0.05f, -4.3f), new Vector3(2.0f, 0.1f, 1.2f), p.hull2);                         // h-stabs
            b.Cyl(new Vector3(s * 0.5f, -0.05f, -4.5f), new Vector3(s * 0.5f, -0.05f, -5.3f), 0.42f, p.dark, 10);          // nozzles
            b.Cyl(new Vector3(s * 0.5f, -0.05f, -5.3f), new Vector3(s * 0.5f, -0.05f, -5.36f), 0.36f, p.glow, 10);
            b.Cyl(new Vector3(s * 2.6f, -0.55f, -0.6f), new Vector3(s * 2.6f, -0.55f, 1.4f), 0.12f, p.light, 6);           // missiles
            if (!b.Low) b.Cyl(new Vector3(s * 3.5f, -0.5f, -1.2f), new Vector3(s * 3.5f, -0.5f, 0.6f), 0.11f, p.light, 6);
        }
        b.Box(new Vector3(0, 0.66f, -1.5f), new Vector3(0.4f, 0.02f, 3.0f), p.mark);
        if (!b.Low) b.Box(new Vector3(0.45f, -0.1f, 6.4f), new Vector3(0.1f, 0.1f, 1.2f), p.dark);   // cannon port
    }

    static void Drone(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Gnat attack drone"; m.radius = 1.2f; m.height = 0.7f;
        var b = v.Part(out int body, "frame", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 0.35f, 0), new Vector3(0.7f, 0.35f, 1.1f), 0.8f, p.hull);
        b.Sphere(new Vector3(0, 0.36f, 0.56f), new Vector3(0.16f, 0.1f, 0.08f), p.glow, 6);
        b.Box(new Vector3(0, 0.53f, -0.1f), new Vector3(0.4f, 0.02f, 0.5f), p.mark);
        int n = 0;
        for (int sz = -1; sz <= 1; sz += 2)
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 hub = new Vector3(s * 0.78f, 0.45f, sz * 0.78f);
                b.Seg(new Vector3(0, 0.4f, 0), hub, 0.1f, 0.06f, p.hull2);
                b.Cyl(hub - Vector3.up * 0.05f, hub + Vector3.up * 0.1f, 0.12f, p.dark, 8);
                var rb = v.Part($"rotor_{n}", PartRole.Fan, body, hub + Vector3.up * 0.13f, Id, (n % 2 == 0) ? 1 : -1, n);
                rb.Box(Vector3.zero, new Vector3(0.95f, 0.02f, 0.08f), p.metal);
                rb.Box(Vector3.zero, new Vector3(0.95f, 0.02f, 0.08f), Quaternion.Euler(0, 90f, 0), p.metal);
                n++;
            }
        var tb = v.Part(out int tur, "gun_mount", PartRole.Turret, body, new Vector3(0, 0.16f, 0.3f), Id);
        tb.Ball(Vector3.zero, 0.12f, p.dark, 8);
        var gb = v.Part("gun", PartRole.Barrel, tur, new Vector3(0, 0f, 0.05f), Id);
        gb.Cyl(Vector3.zero, new Vector3(0, 0, 0.6f), 0.03f, p.metal, 6);
    }

    // ---- sea ------------------------------------------------------------------------------------

    static void PatrolBoat(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Marlin patrol boat"; m.radius = 6.2f; m.height = 4.6f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 0.1f, -0.9f), new Vector3(3.2f, 1.6f, 9.0f), 1.12f, p.hull);
        b.Cone(new Vector3(0, 0.15f, 3.5f), new Vector3(0, 0.45f, 6.2f), 1.75f, p.hull, 4);                         // bow (diamond pyramid)
        b.Box(new Vector3(0, 0.95f, -0.6f), new Vector3(3.3f, 0.1f, 9.2f), p.hull2);                                 // deck
        b.Box(new Vector3(0, -0.45f, -0.6f), new Vector3(2.9f, 0.08f, 9.4f), p.mark2);                               // boot stripe
        b.Taper(new Vector3(0, 1.75f, 0.2f), new Vector3(2.2f, 1.5f, 3.2f), 0.85f, p.hull);                          // cabin
        b.Box(new Vector3(0, 2.05f, 1.83f), new Vector3(1.9f, 0.45f, 0.06f), Quaternion.Euler(-15f, 0, 0), p.glass);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 1.11f, 1.6f, 0.2f), new Vector3(0.02f, 0.38f, 2.4f), p.mark);
            if (!b.Low) b.Box(new Vector3(s * 1.05f, 2.05f, 0.6f), new Vector3(0.04f, 0.3f, 1.2f), p.glass);
            b.Box(new Vector3(s * 0.8f, -0.3f, -5.6f), new Vector3(0.4f, 1.0f, 0.5f), p.dark);                        // outboards
        }
        b.Box(new Vector3(0, 0.25f, -5.4f), new Vector3(3.0f, 1.2f, 0.15f), p.hull2);                                // transom
        b.Seg(new Vector3(0, 2.5f, -0.6f), new Vector3(0, 4.4f, -0.8f), 0.12f, 0.12f, p.dark);                       // mast
        b.Box(new Vector3(0, 2.75f, -1.25f), new Vector3(1.4f, 0.5f, 1.4f), p.hull2);                                // missile box
        if (!b.Low) for (int s = -1; s <= 1; s += 2) b.Box(new Vector3(s * 0.35f, 2.75f, -0.54f), new Vector3(0.45f, 0.35f, 0.04f), p.glow);
        var rb = v.Part("radar", PartRole.Radar, body, new Vector3(0, 4.4f, -0.8f), Id);
        rb.Box(new Vector3(0, 0.1f, 0), new Vector3(1.4f, 0.12f, 0.2f), p.metal);
        PintleGun(v, body, new Vector3(0, 1.0f, 3.6f), Id, p);
        PintleGun(v, body, new Vector3(0, 1.0f, -4.2f), Quaternion.Euler(0, 180f, 0), p);
    }

    static void Hovercraft(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Skimcat hovercraft"; m.radius = 5.2f; m.height = 3.6f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 0.45f, 0), new Vector3(5.0f, 0.9f, 9.0f), 1.04f, p.rubber);                          // skirt
        b.Box(new Vector3(0, 0.96f, 0), new Vector3(4.6f, 0.14f, 8.4f), p.hull2);                                    // deck
        b.Taper(new Vector3(0, 1.65f, 1.6f), new Vector3(3.2f, 1.3f, 3.2f), 0.85f, p.hull);                          // cabin
        b.Box(new Vector3(0, 1.9f, 3.22f), new Vector3(2.8f, 0.45f, 0.06f), Quaternion.Euler(-18f, 0, 0), p.glass);
        b.Box(new Vector3(0, 2.31f, 1.4f), new Vector3(2.0f, 0.03f, 2.0f), p.mark);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 2.32f, 1.05f, -0.5f), new Vector3(0.04f, 0.2f, 6.0f), p.mark);
            Vector3 c = new Vector3(s * 1.2f, 2.0f, -3.6f);
            b.Cyl(c - Vector3.forward * 0.25f, c + Vector3.forward * 0.25f, 1.2f, p.hull, 14);                       // duct
            b.Cyl(c - Vector3.forward * 0.27f, c + Vector3.forward * 0.27f, 1.0f, p.dark, 14);
            b.Box(new Vector3(s * 1.2f, 2.0f, -4.3f), new Vector3(0.08f, 2.0f, 0.6f), p.hull2);                     // rudder
            b.Seg(new Vector3(s * 1.2f, 1.0f, -3.6f), new Vector3(s * 1.2f, 0.85f + 0.2f, -3.6f), 0.3f, 0.3f, p.metal);
            var fb = v.Part($"prop_{(s < 0 ? "L" : "R")}", PartRole.Fan, body, new Vector3(s * 1.2f, 2.0f, -3.95f), Quaternion.Euler(90f, 0, 0), s);
            fb.Cyl(new Vector3(0, -0.05f, 0), new Vector3(0, 0.1f, 0), 0.15f, p.metal, 8);
            for (int k = 0; k < (fb.Low ? 2 : 3); k++) fb.Box(Vector3.zero, new Vector3(1.9f, 0.04f, 0.22f), Quaternion.Euler(0, k * 60f, 10f), p.metal);
        }
        PintleGun(v, body, new Vector3(0, 2.4f, 1.0f), Id, p);
    }

    static void LandingCraft(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Beachmaster landing craft"; m.radius = 6.8f; m.height = 4.6f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, -0.15f, 0), new Vector3(5.0f, 0.9f, 12.4f), 1.08f, p.hull2);
        b.Box(new Vector3(0, 0.35f, 0.4f), new Vector3(4.6f, 0.2f, 11.0f), p.dark);                                 // well floor
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 2.4f, 1.2f, 0.2f), new Vector3(0.22f, 2.0f, 12.0f), p.hull);                       // high sides
            b.Box(new Vector3(s * 2.52f, 1.6f, 1.2f), new Vector3(0.02f, 0.5f, 6f), p.mark);
        }
        b.Taper(new Vector3(0, 2.6f, -4.9f), new Vector3(3.0f, 2.2f, 2.4f), 0.85f, p.hull);                          // wheelhouse
        b.Box(new Vector3(0, 3.1f, -3.68f), new Vector3(2.4f, 0.5f, 0.06f), Quaternion.Euler(-12f, 0, 0), p.glass);
        b.Box(new Vector3(0, 1.2f, -5.9f), new Vector3(4.6f, 2.0f, 0.2f), p.hull);                                   // stern wall
        m.rampClosedDeg = -90f; m.rampOpenDeg = 28f;
        var rb = v.Part("ramp", PartRole.Ramp, body, new Vector3(0, 0.35f, 6.1f), Quaternion.Euler(m.rampClosedDeg, 0, 0));
        rb.Box(new Vector3(0, 0, 1.35f), new Vector3(4.4f, 0.18f, 2.7f), p.hull);
        if (!rb.Low) rb.Box(new Vector3(0, 0.1f, 1.35f), new Vector3(2.0f, 0.02f, 2.4f), p.mark2);
        PintleGun(v, body, new Vector3(0, 3.75f, -4.9f), Id, p);
    }

    // ---- under water ----------------------------------------------------------------------------

    static void Screw(VehicleBuilder v, int parent, Vector3 at, float r, int side, Pal p, string name)
    {
        var fb = v.Part(name, PartRole.Fan, parent, at, Quaternion.Euler(90f, 0, 0), side == 0 ? 1 : side);
        fb.Ball(Vector3.zero, r * 0.22f, p.metal, 8);
        for (int k = 0; k < (fb.Low ? 2 : 5); k++) fb.Box(Vector3.zero, new Vector3(r * 2f, 0.05f, r * 0.32f), Quaternion.Euler(0, k * (fb.Low ? 90f : 36f), 18f), p.metal);
    }

    static void AttackSub(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Barracuda attack sub"; m.radius = 11.5f; m.height = 5.6f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Cyl(new Vector3(0, 0, -7f), new Vector3(0, 0, 6f), 1.8f, p.hull, 14);
        b.Sphere(new Vector3(0, 0, 6f), new Vector3(1.8f, 1.8f, 4.6f), p.hull, 14);
        b.Cone(new Vector3(0, 0, -7f), new Vector3(0, 0, -11f), 1.8f, p.hull, 14);
        b.Taper(new Vector3(0, 2.6f, 2.5f), new Vector3(1.0f, 2.0f, 3.6f), 0.85f, p.hull2);                         // sail
        b.Box(new Vector3(0, 3.0f, 2.9f), new Vector3(3.6f, 0.1f, 0.8f), p.hull2);                                   // sail planes
        b.Box(new Vector3(0, 3.35f, 2.5f), new Vector3(0.9f, 0.3f, 2.4f), p.mark);
        b.Box(new Vector3(0, 0, -10f), new Vector3(5.0f, 0.12f, 1.4f), p.hull2);                                     // tail cross
        b.Box(new Vector3(0, 0, -10f), new Vector3(0.12f, 4.4f, 1.4f), p.hull2);
        b.Box(new Vector3(0, 1.82f, -2.5f), new Vector3(0.8f, 0.02f, 6.0f), p.mark);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Cyl(new Vector3(s * 0.8f, -0.4f, 10.4f), new Vector3(s * 0.8f, -0.4f, 10.65f), 0.24f, p.glow, 8);     // tube doors
            b.Box(new Vector3(s * 1.9f, -0.3f, 7.5f), new Vector3(1.2f, 0.08f, 0.7f), p.hull2);                      // bow planes
            if (!b.Low) for (int k = 0; k < 2; k++) b.Box(new Vector3(s * 0.45f, 1.8f, -0.4f - k * 0.9f), new Vector3(0.5f, 0.05f, 0.5f), p.dark);   // missile hatches
        }
        Screw(v, body, new Vector3(0, 0, -11.3f), 1.4f, 1, p, "screw");
    }

    static void MiniSub(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Remora mini-sub"; m.radius = 2.4f; m.height = 1.8f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Sphere(Vector3.zero, new Vector3(1.0f, 0.85f, 2.0f), p.hull, 12);
        b.Sphere(new Vector3(0, 0.35f, 0.95f), new Vector3(0.7f, 0.55f, 0.9f), p.glass, 10);
        b.Box(new Vector3(0, 0.7f, -1.5f), new Vector3(0.08f, 0.8f, 0.8f), p.hull2);
        b.Box(new Vector3(0, 0.82f, -0.5f), new Vector3(0.5f, 0.02f, 1.2f), p.mark);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Cyl(new Vector3(s * 1.15f, -0.2f, -1.0f), new Vector3(s * 1.15f, -0.2f, 1.2f), 0.32f, p.hull2, 10);
            b.Box(new Vector3(s * 0.65f, -0.2f, 0f), new Vector3(0.5f, 0.12f, 0.6f), p.hull2);
            b.Ball(new Vector3(s * 0.5f, -0.4f, 1.8f), 0.12f, p.glow, 6);
            b.Cyl(new Vector3(s * 1.15f, -0.58f, 0.2f), new Vector3(s * 1.15f, -0.58f, 1.5f), 0.1f, p.light, 6);   // torpedo
            Screw(v, body, new Vector3(s * 1.15f, -0.2f, -1.15f), 0.35f, s, p, $"screw_{(s < 0 ? "L" : "R")}");
        }
    }
}
