using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// VEHICLE MODELS (2026-12-18, docs/battle-theatres.md §6 A2; ground-warfare-design.md §9)
//
// "Please keep working on the assets and stuff for the space game. Think through the space battles and
//  ground battles..." [Jacob, 2026-12-18]
//
// battle-theatres §2: "Vehicles by chassis: wheeled, tracked, hover, walker/mech, spider legs. Artillery,
// AA, transports, drop pods, dropships." Each is drawn as PARTS (VehicleBuilder.Part): the hull, and every
// piece that moves on its own pivot, so GroundUnitRig can drive them:
//
//   ScoutCar        4-wheeled buggy, open cab with roll bar, a pintle machine gun (Turret + Barrel).
//   Apc             6-wheeled boxy carrier, sloped nose, small autocannon turret, rear door.
//   Tank            tracked: hull with sponsons and side skirts, 6 road wheels a side (Wheel parts), top
//                   and bottom tread runs (TreadTop / TreadBottom: the rig scrolls them), turret with
//                   cupola and antenna (Turret), long gun with fume extractor and muzzle brake (Barrel).
//   HoverTank       rubber skirt with a glowing under-glow, wedge hull, two ducted lift fans (Fan parts
//                   spin), twin rail-gun turret. Its body is a HoverBody part the rig bobs.
//   Walker          a 7 m two-legged mech: pelvis (Body), torso + cockpit glow (Turret, turns), two arm
//                   gun pods (Barrel, pitch), legs as Hip (thigh) and Knee (shin + foot) parts.
//   Spider          six-legged walker: oval body, each leg a Hip (femur) and Knee (tibia) part, a turret
//                   with twin cannons.
//   Artillery       towed field gun: two big wheels, split trail with spades, gun shield (Turret) and a
//                   long barrel with recoil cylinders (Barrel), elevated.
//   AntiAir         tracked hull, turret with four cannons (Barrel) and a spinning radar dish (Radar).
//   TroopTransport  8-wheeled armoured truck: cab, troop box with faction panels, rear Ramp part.
//   DropPod         a tapered four-petal pod with fins and a glowing retro ring; petals are Petal parts.
//   DropPodOpen     the same, landed, petals folded out to show the seats and the core spire.
//   Dropship        landed on struts: fuselage, cockpit glow, wings, two tilting engine pods (Engine),
//                   tail fin, lowered rear Ramp.
//
// The low-poly LOD1 is the SAME generator run with VehicleBuilder.low: every part drawn in its rest pose
// into one mesh, round things with half the sides and small details skipped.
// Model space: metres, +Z forward, +Y up, wheels / feet on y = 0.
// ============================================================================================

/// Collects a vehicle's parts. In low mode every part goes into one mesh at its rest pose.
public sealed class VehicleBuilder
{
    public readonly bool low;
    public readonly GroundUnitModel model;
    readonly UnitMeshBuilder lowB;
    readonly List<Matrix4x4> partMats = new List<Matrix4x4>();
    readonly List<UnitMeshBuilder> builders = new List<UnitMeshBuilder>();

    public VehicleBuilder(GroundUnitModel model, bool low)
    {
        this.model = model;
        this.low = low;
        if (low) lowB = new UnitMeshBuilder(true);
    }

    /// Start a part hung under `parent` (-1 = root) at pos / rot. Draw it right away with the builder returned
    /// (in low mode all parts share one builder, so never interleave two parts).
    public UnitMeshBuilder Part(out int id, string name, PartRole role, int parent, Vector3 pos, Quaternion rot, int side = 0, int index = 0)
    {
        Matrix4x4 parentM = parent >= 0 ? partMats[parent] : Matrix4x4.identity;
        Matrix4x4 me = parentM * Matrix4x4.TRS(pos, rot, Vector3.one);
        partMats.Add(me);
        id = partMats.Count - 1;
        if (low)
        {
            builders.Add(lowB);
            lowB.Frame = me;
            return lowB;
        }
        var b = new UnitMeshBuilder(false);
        builders.Add(b);
        model.parts.Add(new UnitPart { name = name, role = role, parent = parent, pos = pos, rot = rot, side = side, index = index });
        return b;
    }

    public UnitMeshBuilder Part(string name, PartRole role, int parent, Vector3 pos, Quaternion rot, int side = 0, int index = 0)
        => Part(out _, name, role, parent, pos, rot, side, index);

    /// Bake: high mode fills each part's mesh; low mode returns the one LOD1 mesh.
    public Mesh Finish(string name)
    {
        if (low) return lowB.ToMesh(name + "_L1");
        for (int i = 0; i < model.parts.Count; i++)
            model.parts[i].mesh = builders[i].Empty ? null : builders[i].ToMesh($"{name}_{model.parts[i].name}");
        return null;
    }
}

public static class VehicleModels
{
    struct Pal { public Color hull, hull2, dark, metal, glass, glow, mark, mark2, rubber; }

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
        };
    }

    static readonly Quaternion Id = Quaternion.identity;

    /// Run the generator for `kind` into the builder (high or low).
    public static void Generate(GroundUnitKind kind, VehicleBuilder v, int species)
    {
        var p = PalFor(species);
        switch (kind)
        {
            case GroundUnitKind.ScoutCar: ScoutCar(v, p); break;
            case GroundUnitKind.Apc: Apc(v, p); break;
            case GroundUnitKind.Tank: Tank(v, p); break;
            case GroundUnitKind.HoverTank: HoverTank(v, p); break;
            case GroundUnitKind.Walker: Walker(v, p); break;
            case GroundUnitKind.Spider: Spider(v, p); break;
            case GroundUnitKind.Artillery: Artillery(v, p); break;
            case GroundUnitKind.AntiAir: AntiAir(v, p); break;
            case GroundUnitKind.TroopTransport: Transport(v, p); break;
            case GroundUnitKind.DropPod: DropPod(v, p, false); break;
            case GroundUnitKind.DropPodOpen: DropPod(v, p, true); break;
            case GroundUnitKind.Dropship: Dropship(v, p); break;
        }
    }

    // ---- shared bits ----------------------------------------------------------------------

    static void Wheel(UnitMeshBuilder b, float r, float w, Pal p)
    {
        // Wheel in its own frame: axle along X, centred.
        b.Cyl(new Vector3(-w * 0.5f, 0, 0), new Vector3(w * 0.5f, 0, 0), r, p.rubber, 12);
        b.Cyl(new Vector3(-w * 0.52f, 0, 0), new Vector3(w * 0.52f, 0, 0), r * 0.55f, p.metal, 8);
        if (!b.Low) b.Box(new Vector3(0, 0, 0), new Vector3(w * 1.08f, r * 0.2f, r * 0.9f), p.dark);   // hub spokes (shows the spin)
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

    /// A tracked running gear on both sides: road wheels (Wheel parts) and top / bottom tread runs.
    static void TrackedGear(VehicleBuilder v, int body, float len, float x, float trackW, float topY, Pal p)
    {
        float r = 0.36f;
        int nWheels = v.low ? 4 : 6;
        float pitch = 0.4f;
        v.model.treadPitch = pitch;
        v.model.wheelRadius = r;
        for (int s = -1; s <= 1; s += 2)
        {
            for (int i = 0; i < nWheels; i++)
            {
                float z = Mathf.Lerp(-len * 0.4f, len * 0.4f, i / (float)(nWheels - 1));
                var wb = v.Part($"road_{(s < 0 ? "L" : "R")}{i}", PartRole.Wheel, body, new Vector3(s * x, r + 0.06f, z), Id, s, i);
                Wheel(wb, r, trackW * 0.7f, p);
            }
            // Sprocket and idler (static, on the hull).
            // Tread runs: links spaced `pitch`, top over the wheels and bottom on the ground.
            int links = Mathf.FloorToInt(len * 0.92f / pitch);
            var tb = v.Part($"treadTop_{(s < 0 ? "L" : "R")}", PartRole.TreadTop, body, new Vector3(s * x, topY, 0f), Id, s);
            for (int i = 0; i < links; i++)
                tb.Box(new Vector3(0, 0, -len * 0.46f + (i + 0.5f) * pitch), new Vector3(trackW, 0.07f, pitch * 0.82f), p.rubber);
            var bb = v.Part($"treadBot_{(s < 0 ? "L" : "R")}", PartRole.TreadBottom, body, new Vector3(s * x, 0.035f, 0f), Id, s);
            for (int i = 0; i < links; i++)
                bb.Box(new Vector3(0, 0, -len * 0.44f + (i + 0.5f) * pitch * 0.96f), new Vector3(trackW, 0.07f, pitch * 0.82f), p.rubber);
        }
    }

    /// Track ends, sprockets and skirts drawn on the hull (in the hull's builder).
    static void TrackEnds(UnitMeshBuilder b, float len, float x, float trackW, float topY, Pal p)
    {
        for (int s = -1; s <= 1; s += 2)
            for (int e = -1; e <= 1; e += 2)
            {
                Vector3 c = new Vector3(s * x, topY * 0.5f + 0.03f, e * len * 0.47f);
                b.Cyl(c - Vector3.right * trackW * 0.5f, c + Vector3.right * trackW * 0.5f, topY * 0.5f, p.rubber, 10);
                b.Cyl(c - Vector3.right * trackW * 0.56f, c + Vector3.right * trackW * 0.56f, topY * 0.3f, p.metal, 8);
            }
    }

    static void Barrel(UnitMeshBuilder b, float len, float r, Pal p, bool brake = true, bool extractor = true)
    {
        b.Cyl(Vector3.zero, new Vector3(0, 0, len), r, p.metal, 10);
        b.Box(new Vector3(0, 0, 0.15f), new Vector3(r * 4f, r * 4f, 0.5f), p.hull2);   // mantlet stub
        if (b.Low) return;
        if (extractor) b.Cyl(new Vector3(0, 0, len * 0.55f), new Vector3(0, 0, len * 0.68f), r * 1.5f, p.metal, 10);
        if (brake) b.Box(new Vector3(0, 0, len + 0.12f), new Vector3(r * 3.2f, r * 1.8f, 0.3f), p.dark);
    }

    // ---- wheeled ----------------------------------------------------------------------------

    static void ScoutCar(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Scout car (wheeled)"; m.radius = 2.4f; m.height = 2.3f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 0.9f, 0f), new Vector3(1.9f, 0.5f, 4.2f), 0.92f, p.hull);
        b.Taper(new Vector3(0, 1.2f, 1.45f), new Vector3(1.7f, 0.2f, 1.2f), 0.8f, p.hull2);       // bonnet
        b.Box(new Vector3(0, 1.31f, 1.4f), new Vector3(0.5f, 0.02f, 1.1f), p.mark);                // bonnet stripe
        b.Box(new Vector3(0, 1.45f, 0.55f), new Vector3(1.6f, 0.55f, 0.06f), Quaternion.Euler(-25f, 0, 0), p.glass);   // windscreen
        if (!b.Low)
        {
            // Roll bar, seats, spare wheel, mudguards.
            b.Seg(new Vector3(-0.8f, 1.15f, -0.5f), new Vector3(-0.8f, 2.0f, -0.6f), 0.08f, 0.08f, p.dark);
            b.Seg(new Vector3(0.8f, 1.15f, -0.5f), new Vector3(0.8f, 2.0f, -0.6f), 0.08f, 0.08f, p.dark);
            b.Seg(new Vector3(-0.8f, 2.0f, -0.6f), new Vector3(0.8f, 2.0f, -0.6f), 0.08f, 0.08f, p.dark);
            b.Box(new Vector3(-0.45f, 1.35f, -0.1f), new Vector3(0.5f, 0.45f, 0.5f), p.dark);
            b.Box(new Vector3(0.45f, 1.35f, -0.1f), new Vector3(0.5f, 0.45f, 0.5f), p.dark);
            b.Cyl(new Vector3(0, 1.3f, -2.15f), new Vector3(0, 1.3f, -2.4f), 0.4f, p.rubber, 10);
            for (int s = -1; s <= 1; s += 2)
                for (int e = -1; e <= 1; e += 2)
                    b.Box(new Vector3(s * 1.0f, 1.0f, e * 1.35f), new Vector3(0.42f, 0.08f, 1.0f), p.hull2);
            b.Box(new Vector3(0.95f, 1.0f, 0f), new Vector3(0.04f, 0.18f, 1.2f), p.mark);
            b.Box(new Vector3(-0.95f, 1.0f, 0f), new Vector3(0.04f, 0.18f, 1.2f), p.mark);
        }
        Wheels(v, body, new[] { 1.35f, -1.35f }, 1.0f, 0.45f, 0.35f, p);
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 1.6f, -1.1f), Id);
        tb.Cyl(new Vector3(0, -0.15f, 0), new Vector3(0, 0.05f, 0), 0.4f, p.dark, 10);
        tb.Box(new Vector3(0, 0.3f, 0.25f), new Vector3(0.7f, 0.45f, 0.05f), p.hull);   // gun shield
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.25f, 0.1f), Id);
        gb.Box(new Vector3(0, 0, 0.1f), new Vector3(0.14f, 0.18f, 0.6f), p.dark);
        gb.Cyl(new Vector3(0, 0.02f, 0.4f), new Vector3(0, 0.02f, 1.2f), 0.035f, p.metal, 6);
    }

    static void Apc(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "APC (wheeled)"; m.radius = 3.4f; m.height = 3.0f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 1.55f, -0.3f), new Vector3(2.6f, 1.3f, 5.6f), 0.86f, p.hull);
        b.Box(new Vector3(0, 1.35f, 2.75f), new Vector3(2.5f, 0.8f, 1.3f), Quaternion.Euler(28f, 0, 0), p.hull);   // sloped nose
        b.Box(new Vector3(0, 1.05f, 0f), new Vector3(2.7f, 0.25f, 6.2f), p.hull2);                                 // belly / wheel arches
        for (int s = -1; s <= 1; s += 2)
            b.Box(new Vector3(s * 1.2f, 1.75f, -0.3f), new Vector3(0.05f, 0.35f, 4.6f), Quaternion.Euler(0, 0, s * 8f), p.mark);
        if (!b.Low)
        {
            b.Box(new Vector3(0, 1.45f, -3.12f), new Vector3(1.3f, 1.0f, 0.08f), p.hull2);                         // rear door
            b.Box(new Vector3(-0.7f, 2.27f, 1.4f), new Vector3(0.5f, 0.12f, 0.5f), p.dark);                        // driver hatch
            b.Box(new Vector3(0.8f, 2.0f, 2.2f), new Vector3(0.3f, 0.12f, 0.1f), p.glass);                         // vision block
            b.Box(new Vector3(-0.8f, 2.0f, 2.2f), new Vector3(0.3f, 0.12f, 0.1f), p.glass);
            b.Seg(new Vector3(1.0f, 2.2f, -2.6f), new Vector3(1.0f, 4.0f, -2.75f), 0.025f, 0.025f, p.dark);       // whip antenna
        }
        Wheels(v, body, new[] { 2.1f, 0f, -2.1f }, 1.35f, 0.55f, 0.45f, p);
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 2.2f, 0.5f), Id);
        tb.Taper(new Vector3(0, 0.22f, 0), new Vector3(1.2f, 0.45f, 1.4f), 0.75f, p.hull);
        tb.Box(new Vector3(0, 0.46f, -0.1f), new Vector3(0.9f, 0.03f, 0.9f), p.mark);
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.22f, 0.65f), Id);
        Barrel(gb, 1.9f, 0.055f, p, true, false);
    }

    static void Transport(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Troop transport (8 wheels)"; m.radius = 4.6f; m.height = 3.6f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        b.Taper(new Vector3(0, 1.75f, 3.0f), new Vector3(2.6f, 1.5f, 2.3f), 0.85f, p.hull);                       // cab
        b.Box(new Vector3(0, 2.15f, 4.1f), new Vector3(2.2f, 0.5f, 0.06f), Quaternion.Euler(-30f, 0, 0), p.glass);
        b.Box(new Vector3(0, 1.0f, 0f), new Vector3(2.4f, 0.4f, 8.2f), p.hull2);                                  // chassis
        b.Taper(new Vector3(0, 2.15f, -1.2f), new Vector3(2.8f, 1.9f, 5.4f), 0.95f, p.hull);                      // troop box
        for (int s = -1; s <= 1; s += 2)
            b.Box(new Vector3(s * 1.41f, 2.25f, -1.2f), new Vector3(0.04f, 1.0f, 3.6f), p.mark);
        b.Box(new Vector3(0, 3.12f, -1.2f), new Vector3(1.6f, 0.04f, 3.0f), p.mark2);
        if (!b.Low)
        {
            for (int i = 0; i < 4; i++)
                for (int s = -1; s <= 1; s += 2)
                    b.Box(new Vector3(s * 1.43f, 2.7f, -3.0f + i * 1.0f), new Vector3(0.04f, 0.14f, 0.5f), p.glass);   // firing ports
            b.Box(new Vector3(0, 1.0f, 4.15f), new Vector3(2.4f, 0.3f, 0.2f), p.dark);                            // bumper
        }
        Wheels(v, body, new[] { 3.1f, 1.7f, -1.6f, -3.0f }, 1.3f, 0.55f, 0.42f, p);
        // Rear ramp, hinged at the floor: its plate runs back along -Z; closed = 90° up.
        m.rampClosedDeg = 90f; m.rampOpenDeg = -Mathf.Asin(1.0f / 2.0f) * Mathf.Rad2Deg;
        var rb = v.Part("ramp", PartRole.Ramp, body, new Vector3(0, 1.1f, -3.95f), Quaternion.Euler(m.rampClosedDeg, 0, 0));
        rb.Box(new Vector3(0, 0, -1.0f), new Vector3(2.2f, 0.12f, 2.0f), p.hull2);
        if (!rb.Low) rb.Box(new Vector3(0, -0.07f, -1.0f), new Vector3(1.0f, 0.02f, 1.8f), p.mark2);
    }

    // ---- tracked ----------------------------------------------------------------------------

    static int TrackedHull(VehicleBuilder v, Pal p, float len, float width, float hullH)
    {
        float x = width * 0.5f - 0.36f, trackW = 0.62f, topY = 0.86f;
        var b = v.Part(out int body, "hull", PartRole.Body, -1, Vector3.zero, Id);
        float y0 = 0.55f;
        b.Taper(new Vector3(0, y0 + hullH * 0.5f, -0.1f), new Vector3(width - 1.3f, hullH, len - 0.6f), 0.92f, p.hull);
        b.Box(new Vector3(0, y0 + hullH * 0.45f, len * 0.5f - 0.35f), new Vector3(width - 1.35f, hullH * 0.9f, 0.9f), Quaternion.Euler(35f, 0, 0), p.hull);   // glacis
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * x, topY + 0.14f, 0f), new Vector3(trackW + 0.2f, 0.1f, len + 0.1f), p.hull2);           // track guard
            b.Box(new Vector3(s * (x + trackW * 0.5f + 0.06f), topY - 0.12f, 0.1f), new Vector3(0.06f, 0.42f, len - 0.9f), p.hull);   // side skirt
            b.Box(new Vector3(s * (x + trackW * 0.5f + 0.1f), topY - 0.12f, 0.6f), new Vector3(0.02f, 0.16f, 1.6f), p.mark);
        }
        TrackEnds(b, len, x, trackW, topY, p);
        if (!b.Low)
        {
            b.Box(new Vector3(0, y0 + hullH + 0.01f, -len * 0.36f), new Vector3(width - 1.6f, 0.04f, 1.2f), p.dark);   // engine grille
            b.Cyl(new Vector3(width * 0.25f, y0 + hullH * 0.6f, -len * 0.5f + 0.2f), new Vector3(width * 0.25f, y0 + hullH * 0.6f, -len * 0.5f - 0.05f), 0.12f, p.dark, 8);
            b.Box(new Vector3(-0.6f, y0 + hullH + 0.02f, len * 0.33f), new Vector3(0.5f, 0.08f, 0.5f), p.dark);       // driver hatch
        }
        TrackedGear(v, body, len, x, trackW, topY, p);
        return body;
    }

    static void Tank(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Tank (tracked)"; m.radius = 3.8f; m.height = 2.8f;
        int body = TrackedHull(v, p, 6.8f, 3.4f, 0.75f);
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 1.32f, -0.2f), Id);
        tb.Taper(new Vector3(0, 0.33f, -0.1f), new Vector3(2.1f, 0.66f, 2.9f), 0.78f, p.hull);
        tb.Box(new Vector3(0, 0.34f, -1.55f), new Vector3(1.7f, 0.5f, 0.5f), p.hull2);   // bustle
        tb.Box(new Vector3(0, 0.67f, -0.3f), new Vector3(1.1f, 0.03f, 1.3f), p.mark);    // roof panel (air recognition)
        for (int s = -1; s <= 1; s += 2) tb.Box(new Vector3(s * 0.98f, 0.33f, -0.1f), new Vector3(0.04f, 0.2f, 1.6f), Quaternion.Euler(0, 0, s * 12f), p.mark);
        if (!tb.Low)
        {
            tb.Cyl(new Vector3(0.5f, 0.66f, -0.5f), new Vector3(0.5f, 0.92f, -0.5f), 0.3f, p.hull2, 10);   // commander cupola
            tb.Box(new Vector3(0.5f, 0.85f, -0.26f), new Vector3(0.3f, 0.08f, 0.05f), p.glass);
            tb.Seg(new Vector3(-0.7f, 0.66f, -1.6f), new Vector3(-0.75f, 2.6f, -1.75f), 0.025f, 0.025f, p.dark);   // antenna
            tb.Box(new Vector3(-0.5f, 0.75f, 0.3f), new Vector3(0.3f, 0.2f, 0.35f), p.dark);             // sight
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 3; i++)
                    tb.Cyl(new Vector3(s * 0.95f, 0.45f, 0.6f + i * 0.14f), new Vector3(s * 1.1f, 0.55f, 0.65f + i * 0.14f), 0.05f, p.dark, 6);   // smoke dischargers
        }
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.33f, 1.35f), Id);
        Barrel(gb, 3.8f, 0.1f, p);
    }

    static void AntiAir(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Anti-air (tracked)"; m.radius = 3.6f; m.height = 3.9f;
        int body = TrackedHull(v, p, 6.2f, 3.3f, 0.8f);
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 1.37f, -0.3f), Id);
        tb.Taper(new Vector3(0, 0.45f, 0), new Vector3(1.8f, 0.9f, 2.2f), 0.8f, p.hull);
        tb.Box(new Vector3(0, 0.91f, 0f), new Vector3(1.0f, 0.03f, 1.0f), p.mark);
        // Radar mast on the turret's back.
        tb.Seg(new Vector3(0, 0.9f, -0.8f), new Vector3(0, 1.6f, -0.85f), 0.14f, 0.14f, p.dark);
        var rb = v.Part("radar", PartRole.Radar, tur, new Vector3(0, 1.65f, -0.85f), Id);
        rb.Box(new Vector3(0, 0.3f, 0), new Vector3(1.4f, 0.6f, 0.06f), Quaternion.Euler(-12f, 0, 0), p.metal);
        rb.Box(new Vector3(0, 0.3f, 0.06f), new Vector3(1.2f, 0.45f, 0.02f), Quaternion.Euler(-12f, 0, 0), p.mark2);
        // Gun cradle: two pairs of cannons either side of the turret, pitching together.
        var gb = v.Part("guns", PartRole.Barrel, tur, new Vector3(0, 0.55f, 0.3f), Id);
        for (int s = -1; s <= 1; s += 2)
        {
            gb.Box(new Vector3(s * 1.1f, 0, 0.1f), new Vector3(0.35f, 0.5f, 0.9f), p.hull2);
            for (int k = 0; k < 2; k++)
            {
                float yy = k == 0 ? 0.12f : -0.12f;
                gb.Cyl(new Vector3(s * 1.1f, yy, 0.5f), new Vector3(s * 1.1f, yy, 2.6f), 0.045f, p.metal, 6);
                if (!gb.Low) gb.Cyl(new Vector3(s * 1.1f, yy, 2.4f), new Vector3(s * 1.1f, yy, 2.7f), 0.07f, p.dark, 6);
            }
        }
        gb.Cyl(new Vector3(-1.0f, 0, 0), new Vector3(1.0f, 0, 0), 0.08f, p.dark, 6);   // trunnion
    }

    // ---- hover ----------------------------------------------------------------------------

    static void HoverTank(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Hover tank"; m.radius = 3.6f; m.height = 2.3f; m.hoverHeight = 0.35f;
        var b = v.Part(out int body, "hover", PartRole.HoverBody, -1, new Vector3(0, m.hoverHeight, 0), Id);
        b.Taper(new Vector3(0, 0.2f, 0), new Vector3(3.3f, 0.45f, 6.4f), 1.08f, p.rubber);        // skirt (flares out)
        b.Box(new Vector3(0, -0.04f, 0), new Vector3(3.0f, 0.06f, 6.0f), p.glow);                  // under-glow
        b.Taper(new Vector3(0, 0.72f, -0.2f), new Vector3(2.9f, 0.62f, 5.6f), 0.78f, p.hull);
        b.Box(new Vector3(0, 0.62f, 2.75f), new Vector3(2.6f, 0.4f, 1.4f), Quaternion.Euler(22f, 0, 0), p.hull);   // nose wedge
        b.Box(new Vector3(0, 1.04f, 1.6f), new Vector3(0.6f, 0.03f, 1.8f), p.mark);
        for (int s = -1; s <= 1; s += 2)
        {
            // Ducted lift fan housings at the rear corners.
            Vector3 c = new Vector3(s * 1.05f, 0.95f, -1.9f);
            b.Cyl(c - Vector3.up * 0.18f, c + Vector3.up * 0.12f, 0.72f, p.hull2, 14);
            b.Cyl(c + Vector3.up * 0.12f, c + Vector3.up * 0.14f, 0.6f, p.dark, 14);
            b.Box(new Vector3(s * 1.5f, 0.75f, 0.6f), new Vector3(0.04f, 0.2f, 2.6f), p.mark);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            var fb = v.Part($"fan_{(s < 0 ? "L" : "R")}", PartRole.Fan, body, new Vector3(s * 1.05f, 1.12f, -1.9f), Id, s);
            fb.Cyl(new Vector3(0, -0.02f, 0), new Vector3(0, 0.05f, 0), 0.12f, p.metal, 8);
            for (int k = 0; k < (fb.Low ? 2 : 4); k++)
                fb.Box(new Vector3(0, 0.02f, 0), new Vector3(1.1f, 0.03f, 0.14f), Quaternion.Euler(0, k * 45f, 8f), p.metal);
        }
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 1.05f, 0.2f), Id);
        tb.Taper(new Vector3(0, 0.25f, 0), new Vector3(1.6f, 0.5f, 2.0f), 0.7f, p.hull);
        tb.Box(new Vector3(0, 0.51f, -0.2f), new Vector3(0.7f, 0.03f, 0.9f), p.mark);
        if (!tb.Low) tb.Box(new Vector3(0, 0.42f, 0.75f), new Vector3(0.9f, 0.1f, 0.12f), p.glass);
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.25f, 0.9f), Id);
        for (int s = -1; s <= 1; s += 2)
        {
            gb.Box(new Vector3(s * 0.22f, 0, 1.3f), new Vector3(0.12f, 0.22f, 2.6f), p.metal);      // rails
            gb.Box(new Vector3(s * 0.22f, 0, 1.3f), new Vector3(0.04f, 0.05f, 2.5f), p.glow);
        }
    }

    // ---- walkers ----------------------------------------------------------------------------

    static void Walker(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Walker (mech)"; m.radius = 2.6f; m.height = 6.8f; m.stride = 3.2f;
        // Pelvis at 4.4 m: thigh 1.95 (down-forward), shin 1.95 (down-back), ankle 0.45 above the sole.
        var b = v.Part(out int body, "pelvis", PartRole.Body, -1, new Vector3(0, 4.4f, 0), Id);
        b.Box(new Vector3(0, 0, 0), new Vector3(1.5f, 0.6f, 1.0f), p.hull2);
        b.Cyl(new Vector3(-1.0f, -0.1f, 0), new Vector3(1.0f, -0.1f, 0), 0.25f, p.metal, 8);
        var tb = v.Part(out int torso, "torso", PartRole.Turret, body, new Vector3(0, 0.3f, 0), Id);
        tb.Taper(new Vector3(0, 0.85f, 0), new Vector3(2.2f, 1.5f, 2.0f), 0.85f, p.hull);
        tb.Box(new Vector3(0, 0.85f, 1.05f), new Vector3(1.4f, 0.5f, 0.3f), Quaternion.Euler(-15f, 0, 0), p.glass);   // cockpit
        tb.Box(new Vector3(0, 1.62f, -0.1f), new Vector3(1.2f, 0.04f, 1.2f), p.mark);
        tb.Box(new Vector3(0, 0.95f, -1.15f), new Vector3(1.5f, 1.1f, 0.4f), p.hull2);    // back pack
        if (!tb.Low)
        {
            tb.Cyl(new Vector3(-0.45f, 1.3f, -1.35f), new Vector3(-0.45f, 1.3f, -1.55f), 0.18f, p.glow, 8);
            tb.Cyl(new Vector3(0.45f, 1.3f, -1.35f), new Vector3(0.45f, 1.3f, -1.55f), 0.18f, p.glow, 8);
            tb.Seg(new Vector3(0.7f, 1.6f, -0.9f), new Vector3(0.75f, 3.0f, -1.0f), 0.03f, 0.03f, p.dark);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            var ab = v.Part($"arm_{(s < 0 ? "L" : "R")}", PartRole.Barrel, torso, new Vector3(s * 1.45f, 1.0f, 0f), Id, s);
            ab.Box(new Vector3(0, 0.05f, 0), new Vector3(0.6f, 0.7f, 0.8f), p.hull);              // shoulder
            ab.Box(new Vector3(s * 0.05f, 0.42f, 0), new Vector3(0.62f, 0.05f, 0.7f), p.mark);
            ab.Box(new Vector3(0, -0.35f, 0.6f), new Vector3(0.5f, 0.5f, 1.4f), p.hull2);        // gun pod
            ab.Cyl(new Vector3(0, -0.35f, 1.3f), new Vector3(0, -0.35f, 2.2f), 0.09f, p.metal, 8);
            if (!ab.Low) ab.Cyl(new Vector3(0, -0.12f, 1.2f), new Vector3(0, -0.12f, 1.7f), 0.06f, p.metal, 6);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 knee = new Vector3(0, -1.9f, 0.5f);
            var hb = v.Part(out int hip, $"thigh_{(s < 0 ? "L" : "R")}", PartRole.Hip, body, new Vector3(s * 0.85f, -0.1f, 0), Id, s);
            hb.Box(Vector3.zero, new Vector3(0.55f, 0.55f, 0.55f), p.metal);
            hb.SegTaper(Vector3.zero, knee, 0.55f, 0.7f, 0.8f, p.hull);
            if (!hb.Low) hb.Box(Vector3.Lerp(Vector3.zero, knee, 0.45f) + new Vector3(s * 0.3f, 0, 0), new Vector3(0.05f, 0.7f, 0.4f), p.mark);
            var kb = v.Part($"shin_{(s < 0 ? "L" : "R")}", PartRole.Knee, hip, knee, Id, s);
            Vector3 ankle = new Vector3(0, -1.95f, -0.5f);
            kb.Ball(Vector3.zero, 0.34f, p.metal, 8);
            kb.SegTaper(Vector3.zero, ankle, 0.5f, 0.6f, 0.75f, p.hull2);
            kb.Box(ankle + new Vector3(0, -0.3f, 0.3f), new Vector3(0.9f, 0.3f, 1.6f), p.hull);   // foot
            if (!kb.Low) kb.Box(ankle + new Vector3(0, -0.32f, 1.15f), new Vector3(0.8f, 0.25f, 0.3f), Quaternion.Euler(20f, 0, 0), p.hull2);   // toe
        }
    }

    static void Spider(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Spider walker (6 legs)"; m.radius = 4.0f; m.height = 3.4f; m.stride = 2.4f;
        var b = v.Part(out int body, "body", PartRole.Body, -1, new Vector3(0, 1.7f, 0), Id);
        b.Sphere(Vector3.zero, new Vector3(1.25f, 0.55f, 1.75f), p.hull, 14);
        b.Sphere(new Vector3(0, 0.05f, -1.6f), new Vector3(0.9f, 0.5f, 1.1f), p.hull2, 12);   // abdomen
        b.Box(new Vector3(0, 0.56f, -0.2f), new Vector3(0.5f, 0.04f, 2.2f), p.mark);
        if (!b.Low)
            for (int s = -1; s <= 1; s += 2)
                b.Sphere(new Vector3(s * 0.45f, 0.15f, 1.55f), new Vector3(0.16f, 0.12f, 0.1f), p.glow, 6);   // sensor eyes
        float[] zs = { 1.0f, 0f, -1.0f };
        float[] yaw = { 40f, 90f, 140f };
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 3; i++)
            {
                Quaternion rest = Quaternion.Euler(0, s * yaw[i], 0);
                var hb = v.Part(out int hip, $"femur_{(s < 0 ? "L" : "R")}{i}", PartRole.Hip, body, new Vector3(s * 1.0f, 0f, zs[i]), rest, s, i);
                Vector3 knee = new Vector3(0, 0.9f, 1.4f);
                hb.Ball(Vector3.zero, 0.28f, p.metal, 8);
                hb.SegTaper(Vector3.zero, knee, 0.3f, 0.34f, 0.8f, p.hull, Vector3.up);
                if (!hb.Low) hb.Box(Vector3.Lerp(Vector3.zero, knee, 0.5f) + Vector3.up * 0.19f, new Vector3(0.05f, 0.05f, 0.9f), Quaternion.Euler(-33f, 0, 0), p.mark);
                var kb = v.Part($"tibia_{(s < 0 ? "L" : "R")}{i}", PartRole.Knee, hip, knee, Id, s, i);
                kb.Ball(Vector3.zero, 0.2f, p.metal, 6);
                kb.SegTaper(Vector3.zero, new Vector3(0, -2.55f, 0.9f), 0.24f, 0.24f, 0.35f, p.hull2, Vector3.up);
            }
        var tb = v.Part(out int tur, "turret", PartRole.Turret, body, new Vector3(0, 0.5f, 0.4f), Id);
        tb.Taper(new Vector3(0, 0.2f, 0), new Vector3(1.2f, 0.4f, 1.3f), 0.7f, p.hull);
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.2f, 0.55f), Id);
        for (int s = -1; s <= 1; s += 2) gb.Cyl(new Vector3(s * 0.22f, 0, 0), new Vector3(s * 0.22f, 0, 1.8f), 0.06f, p.metal, 6);
        gb.Box(new Vector3(0, 0, 0.15f), new Vector3(0.7f, 0.3f, 0.4f), p.hull2);
    }

    // ---- artillery --------------------------------------------------------------------------

    static void Artillery(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Artillery (towed gun)"; m.radius = 3.4f; m.height = 2.6f;
        var b = v.Part(out int body, "carriage", PartRole.Body, -1, Vector3.zero, Id);
        b.Cyl(new Vector3(-1.0f, 0.7f, 0), new Vector3(1.0f, 0.7f, 0), 0.09f, p.metal, 8);    // axle
        for (int s = -1; s <= 1; s += 2)
        {
            // Split trail with a spade.
            b.SegTaper(new Vector3(s * 0.25f, 0.75f, -0.2f), new Vector3(s * 1.25f, 0.12f, -3.4f), 0.22f, 0.26f, 0.8f, p.hull, Vector3.up);
            b.Box(new Vector3(s * 1.28f, 0.2f, -3.5f), new Vector3(0.5f, 0.4f, 0.08f), p.dark);
        }
        Wheels(v, body, new[] { 0f }, 1.05f, 0.7f, 0.3f, p);
        var tb = v.Part(out int tur, "cradle", PartRole.Turret, body, new Vector3(0, 0.95f, 0), Id);
        tb.Box(new Vector3(0, 0.15f, 0), new Vector3(0.8f, 0.35f, 1.0f), p.hull2);
        tb.Box(new Vector3(0, 0.55f, 0.6f), new Vector3(2.2f, 1.1f, 0.06f), Quaternion.Euler(-8f, 0, 0), p.hull);   // gun shield
        tb.Box(new Vector3(0, 0.75f, 0.64f), new Vector3(2.0f, 0.12f, 0.02f), Quaternion.Euler(-8f, 0, 0), p.mark);
        var gb = v.Part("barrel", PartRole.Barrel, tur, new Vector3(0, 0.45f, 0.1f), Id);
        gb.Box(new Vector3(0, 0, -0.2f), new Vector3(0.45f, 0.45f, 1.4f), p.hull2);   // breech
        gb.Cyl(new Vector3(0, 0, 0.4f), new Vector3(0, 0, 4.8f), 0.11f, p.metal, 10);
        if (!gb.Low)
        {
            gb.Cyl(new Vector3(0.18f, 0.16f, 0.3f), new Vector3(0.18f, 0.16f, 1.9f), 0.06f, p.dark, 6);   // recoil cylinders
            gb.Cyl(new Vector3(-0.18f, 0.16f, 0.3f), new Vector3(-0.18f, 0.16f, 1.9f), 0.06f, p.dark, 6);
            gb.Box(new Vector3(0, 0, 4.9f), new Vector3(0.36f, 0.22f, 0.3f), p.dark);
        }
        m.restElevation = 22f;
    }

    // ---- air and pods -----------------------------------------------------------------------

    static void DropPod(VehicleBuilder v, Pal p, bool open)
    {
        var m = v.model; m.label = open ? "Drop pod (opened)" : "Drop pod"; m.radius = open ? 3.6f : 1.4f; m.height = 4.4f;
        var b = v.Part(out int body, "core", PartRole.Body, -1, Vector3.zero, Id);
        b.Cyl(new Vector3(0, 0, 0), new Vector3(0, 0.45f, 0), 1.15f, p.dark, 12, 1.05f);          // scorched base / heat shield
        b.Cyl(new Vector3(0, -0.02f, 0), new Vector3(0, 0.06f, 0), 1.0f, p.glow, 12);              // retro thruster ring
        b.Cyl(new Vector3(0, 0.45f, 0), new Vector3(0, 3.3f, 0), 0.42f, p.metal, 8);               // core
        b.Cone(new Vector3(0, 3.3f, 0), new Vector3(0, 4.45f, 0), 0.62f, p.hull2, 8);                 // nose spire
        if (!b.Low)
        {
            // Seats and harness glow round the core (seen when open).
            for (int i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, 45f + i * 90f, 0);
                b.Box(q * new Vector3(0, 1.2f, 0.62f), new Vector3(0.5f, 0.12f, 0.42f), q, p.dark);
                b.Box(q * new Vector3(0, 1.75f, 0.47f), new Vector3(0.5f, 1.0f, 0.1f), q, p.dark);
                b.Box(q * new Vector3(0, 2.3f, 0.5f), new Vector3(0.3f, 0.06f, 0.05f), q, p.glow);
            }
        }
        // Four petals hinged at the base, each a tapered panel with a fin.
        for (int i = 0; i < 4; i++)
        {
            float a = i * 90f;
            Quaternion rot = Quaternion.Euler(0, a, 0) * Quaternion.Euler(open ? 100f : 0f, 0, 0);
            Vector3 hinge = Quaternion.Euler(0, a, 0) * new Vector3(0, 0.45f, 0.82f);
            var pb = v.Part($"petal_{i}", PartRole.Petal, body, hinge, rot, 0, i);
            // Panel leans in toward the nose: a box tilted about its bottom edge.
            Quaternion lean = Quaternion.Euler(-8f, 0, 0);
            pb.Box(lean * new Vector3(0, 1.45f, -0.05f), new Vector3(1.35f, 2.9f, 0.12f), lean, p.hull);
            pb.Box(lean * new Vector3(0, 1.8f, 0.03f), new Vector3(0.18f, 2.0f, 0.04f), lean, p.mark);
            pb.Box(new Vector3(0, 0.45f, 0.28f), new Vector3(0.08f, 0.9f, 0.5f), p.hull2);   // fin
            if (!pb.Low) pb.Box(new Vector3(0, 0.75f, 0.52f), new Vector3(0.09f, 0.3f, 0.06f), p.mark);
        }
    }

    static void Dropship(VehicleBuilder v, Pal p)
    {
        var m = v.model; m.label = "Dropship (landed)"; m.radius = 8f; m.height = 6.5f;
        var b = v.Part(out int body, "fuselage", PartRole.Body, -1, Vector3.zero, Id);
        float y = 3.2f;
        b.Taper(new Vector3(0, y, -0.5f), new Vector3(3.8f, 2.6f, 12.5f), 0.8f, p.hull);
        b.Taper(new Vector3(0, y - 0.1f, 6.6f), new Vector3(3.0f, 2.0f, 2.2f), 0.55f, p.hull);    // nose
        b.Box(new Vector3(0, y + 0.8f, 6.3f), new Vector3(2.0f, 0.5f, 1.6f), Quaternion.Euler(-24f, 0, 0), p.glass);   // canopy
        // Wings and the tail fin.
        b.Taper(new Vector3(0, y + 0.3f, -1.0f), new Vector3(12.5f, 0.3f, 3.4f), 0.9f, p.hull2);
        for (int s = -1; s <= 1; s += 2) b.Box(new Vector3(s * 4.0f, y + 0.47f, -1.0f), new Vector3(2.4f, 0.04f, 1.2f), p.mark);
        b.Box(new Vector3(0, y + 2.4f, -5.2f), new Vector3(0.25f, 2.6f, 2.4f), Quaternion.Euler(-18f, 0, 0), p.hull);
        b.Box(new Vector3(0, y + 2.6f, -5.3f), new Vector3(0.28f, 1.2f, 1.4f), Quaternion.Euler(-18f, 0, 0), p.mark);
        // Landing struts.
        Vector3[] feet = { new Vector3(0, 0, 4.5f), new Vector3(-1.9f, 0, -3.5f), new Vector3(1.9f, 0, -3.5f) };
        foreach (var f in feet)
        {
            b.Seg(f + Vector3.up * (y - 1.0f), f + Vector3.up * 0.3f, 0.25f, 0.25f, p.metal);
            b.Box(f + Vector3.up * 0.1f, new Vector3(0.9f, 0.2f, 0.9f), p.dark);
        }
        if (!b.Low)
        {
            b.Box(new Vector3(1.92f, y + 0.2f, 1.5f), new Vector3(0.04f, 1.4f, 1.6f), p.hull2);   // side door
            for (int s = -1; s <= 1; s += 2) b.Box(new Vector3(s * 1.7f, y + 0.4f, 2.5f), new Vector3(0.5f, 0.1f, 0.1f), Quaternion.Euler(0, 0, s * 30f), p.glow);   // nav lights
        }
        // Engine pods on the wing tips (Engine parts: the rig tilts them; 90 = pointing down for hover).
        m.engineRestTilt = 0f;
        for (int s = -1; s <= 1; s += 2)
        {
            var eb = v.Part($"engine_{(s < 0 ? "L" : "R")}", PartRole.Engine, body, new Vector3(s * 6.4f, y + 0.3f, -1.0f), Id, s);
            eb.Cyl(new Vector3(0, 0, -2.0f), new Vector3(0, 0, 2.0f), 0.85f, p.hull, 12);
            eb.Cyl(new Vector3(0, 0, 2.0f), new Vector3(0, 0, 2.3f), 0.85f, p.dark, 12, 0.6f);
            eb.Cyl(new Vector3(0, 0, -2.0f), new Vector3(0, 0, -2.15f), 0.7f, p.glow, 12);
            eb.Cyl(new Vector3(0, 0, 0.4f), new Vector3(0, 0, 0.9f), 0.88f, p.mark, 12);
        }
        // Rear ramp, hinged at the cargo floor, lowered to the ground.
        m.rampClosedDeg = 90f; m.rampOpenDeg = -Mathf.Asin((y - 1.3f) / 3.2f) * Mathf.Rad2Deg;
        var rb = v.Part("ramp", PartRole.Ramp, body, new Vector3(0, y - 1.3f, -6.6f), Quaternion.Euler(m.rampOpenDeg, 0, 0));
        rb.Box(new Vector3(0, 0, -1.6f), new Vector3(2.6f, 0.15f, 3.2f), p.hull2);
        if (!rb.Low) rb.Box(new Vector3(0, 0.08f, -1.6f), new Vector3(1.2f, 0.02f, 3.0f), p.mark2);
    }
}
