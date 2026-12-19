using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SPACE BATTLE MODELS — procedural hulls for the space battle sandbox, and the LAYOUT that goes with each:
// gun mounts, subsystems, hull collision spheres, engine nozzles, breach points (2026-12-18)
//
// Jacob: "I want to be able to have space battles and space station takeovers..." — our own designs:
//   Kestrel / Shrike starfighters   split delta wings with wingtip cannons / forward-swept blades and fins
//   Needle / Wisp interceptors      a needle with swept blades / a needle inside a ring wing
//   Anvil / Grudge bombers          a broad flat bomber with twin engine pods and a torpedo bay
//   Warden / Brute gunboats         a slab with gun sponsons, a chin cannon pair and a dorsal ion cannon
//   Breacher pod                    an armoured wedge with a breaching ram
//   Vanguard / Dominus cruisers     420 m: a long hull with a dorsal deck, two shield domes, broadside
//                                   turret rows, a bridge tower, a ventral hangar, three main engines
//   Lantern / Fang frigates, Tallow haulers, the Bastion Kor fortress station (hub, ring, spokes, command
//   spire, hangars), the Deepcut mining rig.
//
// The model and its layout are built in ONE place so they always agree: where a turret head is drawn is
// where its subsystem sphere and gun mount are. Meshes are UnitMeshBuilder vertex-colour meshes drawn with
// the GroundUnit material (alpha 1 = faction colour, 0.5 = glow), cached per hull and team, shared by every
// ship. Capital hulls are two SECTIONS (fore / aft, or hub / ring) so they can break apart when they die.
// Parts (turret heads, shield domes, PD mounts) are separate children "partN": turrets turn, destroyed parts
// are hidden.
// ============================================================================================
public sealed class SbSubDef { public string name; public SbSubKind kind; public Vector3 local; public float radius, hp; public bool exposed; public int viewIndex = -1; }
public sealed class SbGunDef { public SbWeaponSpec spec; public Vector3[] mounts; public Vector3 side; public int sub = -1; }
public sealed class SbPartDef { public Mesh mesh; public Vector3 local; public Quaternion rot = Quaternion.identity; public int section; }

public sealed class SbLayout
{
    public Mesh[] sections;
    public readonly List<SbPartDef> parts = new List<SbPartDef>();
    public readonly List<SbSubDef> subs = new List<SbSubDef>();
    public readonly List<SbGunDef> guns = new List<SbGunDef>();
    public Vector4[] colliders;
    public float boundR;
    public Vector3[] engines;
    public Vector3[] breachPoints;
    public Vector3 hangarMouth;

    public int Sub(string name, SbSubKind k, Vector3 local, float r, float hp, bool exposed = false, Mesh part = null, int section = 0, Quaternion? rot = null)
    {
        var d = new SbSubDef { name = name, kind = k, local = local, radius = r, hp = hp, exposed = exposed };
        if (part != null) { d.viewIndex = parts.Count; parts.Add(new SbPartDef { mesh = part, local = local, section = section, rot = rot ?? Quaternion.identity }); }
        subs.Add(d);
        return subs.Count - 1;
    }

    public void Gun(SbWeaponSpec s, Vector3 side, int sub, params Vector3[] mounts) => guns.Add(new SbGunDef { spec = s, mounts = mounts, side = side, sub = sub });
}

public static class SbModels
{
    static readonly Dictionary<int, SbLayout> cache = new Dictionary<int, SbLayout>();
    public static readonly Color BlueTint = new Color(0.32f, 0.58f, 1f), RedTint = new Color(0.92f, 0.28f, 0.2f);

    public static SbLayout Layout(SbHull h, int team)
    {
        int key = (int)h * 2 + (team == 0 ? 0 : 1);
        if (cache.TryGetValue(key, out var l) && l.sections != null && l.sections[0] != null) return l;
        bool red = team != 0;
        switch (h)
        {
            case SbHull.Bomber: l = Bomber(red); break;
            case SbHull.Interceptor: l = Interceptor(red); break;
            case SbHull.Gunboat: l = Gunboat(red); break;
            case SbHull.BoardingCraft: l = Boarding(); break;
            case SbHull.Capital: l = Cruiser(red); break;
            case SbHull.Frigate: l = Frigate(red); break;
            case SbHull.Freighter: l = Freighter(); break;
            case SbHull.Station: l = Station(); break;
            case SbHull.MiningRig: l = MiningRig(); break;
            default: l = Fighter(red); break;
        }
        cache[key] = l;
        return l;
    }

    public static void Instantiate(SbShip s, SbLayout l, Transform parent)
    {
        var go = new GameObject("Sb " + s.name);
        go.transform.SetParent(parent, false);
        s.go = go; s.tr = go.transform;
        var mat = GroundUnitModels.Material;
        Color tint = s.team == 0 ? BlueTint : RedTint;
        var rends = new List<Renderer>();
        s.sections = new Transform[l.sections.Length];
        for (int i = 0; i < l.sections.Length; i++)
        {
            var sec = new GameObject("section" + i);
            sec.transform.SetParent(go.transform, false);
            s.sections[i] = sec.transform;
            if (l.sections[i] == null) continue;
            rends.Add(AddMesh(sec, l.sections[i], mat, tint, s.Capital));
        }
        for (int i = 0; i < l.parts.Count; i++)
        {
            var p = l.parts[i];
            var g = new GameObject("part" + i);
            g.transform.SetParent(s.sections[Mathf.Clamp(p.section, 0, s.sections.Length - 1)], false);
            g.transform.localPosition = p.local; g.transform.localRotation = p.rot;
            rends.Add(AddMesh(g, p.mesh, mat, tint, false));
        }
        s.rends = rends.ToArray();
    }

    static Renderer AddMesh(GameObject g, Mesh m, Material mat, Color tint, bool shadows)
    {
        g.AddComponent<MeshFilter>().sharedMesh = m;
        var r = g.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = true;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        GroundUnitModels.SetTint(r, tint);
        return r;
    }

    // ---- palette ---------------------------------------------------------------------------------
    static Color Hull(float k = 1f) => UnitPaint.Plain(0.62f * k, 0.63f * k, 0.66f * k);
    static Color Dark(float k = 1f) => UnitPaint.Plain(0.3f * k, 0.31f * k, 0.35f * k);
    static Color Mark(float k = 0.8f) => UnitPaint.Mark(k);
    static Color Canopy => UnitPaint.Glow(new Color(0.15f, 0.45f, 0.6f));
    // Nozzle faces: the GroundUnit shader multiplies glow by 2.2, so these stay well under 0.5 or they
    // clip to flat white discs (2026-12-18 Editor pass); the soft additive plume comes from SbFx.
    static Color EngineGlowBlue => UnitPaint.Glow(new Color(0.1f, 0.22f, 0.42f));
    static Color EngineGlowRed => UnitPaint.Glow(new Color(0.42f, 0.16f, 0.07f));
    static Color Windows => UnitPaint.Glow(new Color(1f, 0.85f, 0.55f));

    static Vector4 S(float x, float y, float z, float r) => new Vector4(x, y, z, r);

    // =========================================================================================
    // small craft
    // =========================================================================================

    static SbLayout Fighter(bool red)
    {
        var b = new UnitMeshBuilder();
        Color glow = red ? EngineGlowRed : EngineGlowBlue;
        b.SegTaper(new Vector3(0f, 0f, -4.5f), new Vector3(0f, 0f, 5.5f), 1.7f, 1.3f, 0.3f, Hull());
        b.Sphere(new Vector3(0f, 0.65f, 1.4f), new Vector3(0.6f, 0.45f, 1.3f), Canopy, 8);
        b.Box(new Vector3(0f, 0.75f, -1.6f), new Vector3(0.9f, 0.4f, 2.6f), Mark());
        if (!red)
        {
            // Split delta: two wing pairs, slightly opened.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(new Vector3(s * 2.6f, 0.25f, -1.2f), new Vector3(4.4f, 0.18f, 3.4f), Quaternion.Euler(0f, 0f, s * 8f), Hull(0.95f));
                b.Box(new Vector3(s * 2.6f, -0.25f, -1.2f), new Vector3(4.4f, 0.18f, 3.0f), Quaternion.Euler(0f, 0f, -s * 8f), Hull(0.85f));
                b.Box(new Vector3(s * 3f, 0.36f, -1.4f), new Vector3(1.6f, 0.05f, 2.2f), Quaternion.Euler(0f, 0f, s * 8f), Mark(0.9f));
                b.Cyl(new Vector3(s * 4.6f, 0f, -2f), new Vector3(s * 4.6f, 0f, 3.2f), 0.22f, Dark(), 6);
            }
        }
        else
        {
            // Forward-swept blades with two dorsal fins.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(new Vector3(s * 2.7f, 0f, -0.4f), new Vector3(4.8f, 0.2f, 2.2f), Quaternion.Euler(0f, s * -18f, 0f), Hull(0.9f));
                b.Box(new Vector3(s * 3.4f, 0.12f, -0.1f), new Vector3(1.8f, 0.05f, 1.6f), Quaternion.Euler(0f, s * -18f, 0f), Mark(0.85f));
                b.Box(new Vector3(s * 0.7f, 1f, -3.2f), new Vector3(0.15f, 1.6f, 2f), Quaternion.Euler(0f, 0f, s * 12f), Hull(0.8f));
                b.Cyl(new Vector3(s * 4.6f, 0f, -0.4f), new Vector3(s * 4.6f, 0f, 3.4f), 0.22f, Dark(), 6);
            }
        }
        for (int s = -1; s <= 1; s += 2)
        {
            b.Cyl(new Vector3(s * 0.85f, 0f, -4.8f), new Vector3(s * 0.85f, 0f, -2.4f), 0.55f, Dark(), 8);
            b.Cyl(new Vector3(s * 0.85f, 0f, -4.95f), new Vector3(s * 0.85f, 0f, -4.8f), 0.42f, glow, 8);
        }
        var l = new SbLayout { sections = new[] { b.ToMesh(red ? "Shrike" : "Kestrel") }, boundR = 7f };
        l.Gun(SbSpecs.Laser, Vector3.zero, -1, new Vector3(-4.6f, 0f, 3.4f), new Vector3(4.6f, 0f, 3.4f));
        l.Gun(SbSpecs.Missile, Vector3.zero, -1, new Vector3(0f, -0.7f, 1f));
        l.engines = new[] { new Vector3(-0.85f, 0f, -5f), new Vector3(0.85f, 0f, -5f) };
        return l;
    }

    static SbLayout Interceptor(bool red)
    {
        var b = new UnitMeshBuilder();
        Color glow = red ? EngineGlowRed : EngineGlowBlue;
        b.SegTaper(new Vector3(0f, 0f, -3.5f), new Vector3(0f, 0f, 4.5f), 1.1f, 1f, 0.15f, Hull());
        b.Sphere(new Vector3(0f, 0.45f, 0.6f), new Vector3(0.45f, 0.38f, 0.9f), Canopy, 8);
        if (!red)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(new Vector3(s * 1.9f, 0f, -1.8f), new Vector3(3.2f, 0.12f, 1.6f), Quaternion.Euler(0f, s * 28f, s * -6f), Hull(0.9f));
                b.Box(new Vector3(s * 2.2f, 0.07f, -2f), new Vector3(1.4f, 0.04f, 0.8f), Quaternion.Euler(0f, s * 28f, s * -6f), Mark());
                b.Cyl(new Vector3(s * 1.2f, 0f, -0.5f), new Vector3(s * 1.2f, 0f, 2.4f), 0.15f, Dark(), 6);
            }
        }
        else
        {
            // Ring wing round the needle.
            const int n = 12;
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
                Vector3 p0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0), 0f) * 2.6f, p1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1), 0f) * 2.6f;
                b.Seg(p0 + Vector3.back * 1.5f, p1 + Vector3.back * 1.5f, 0.2f, 1.4f, i % 3 == 0 ? Mark() : Hull(0.85f), Vector3.forward);
            }
            for (int i = 0; i < 4; i++) { float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f; b.Seg(Vector3.back * 1.5f, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 2.6f + Vector3.back * 1.5f, 0.12f, 0.6f, Hull(0.8f)); }
            b.Cyl(new Vector3(-0.5f, -0.4f, 0f), new Vector3(-0.5f, -0.4f, 3f), 0.13f, Dark(), 6);
            b.Cyl(new Vector3(0.5f, -0.4f, 0f), new Vector3(0.5f, -0.4f, 3f), 0.13f, Dark(), 6);
        }
        b.Cyl(new Vector3(0f, 0f, -3.9f), new Vector3(0f, 0f, -3.4f), 0.5f, Dark(), 8);
        b.Cyl(new Vector3(0f, 0f, -4f), new Vector3(0f, 0f, -3.9f), 0.4f, glow, 8);
        var l = new SbLayout { sections = new[] { b.ToMesh(red ? "Wisp" : "Needle") }, boundR = 5f };
        if (red) l.Gun(SbSpecs.RapidLaser, Vector3.zero, -1, new Vector3(-0.5f, -0.4f, 3.1f), new Vector3(0.5f, -0.4f, 3.1f));
        else l.Gun(SbSpecs.RapidLaser, Vector3.zero, -1, new Vector3(-1.2f, 0f, 2.5f), new Vector3(1.2f, 0f, 2.5f));
        l.Gun(SbSpecs.Missile, Vector3.zero, -1, new Vector3(0f, -0.5f, 1f));
        l.engines = new[] { new Vector3(0f, 0f, -4.1f) };
        return l;
    }

    static SbLayout Bomber(bool red)
    {
        var b = new UnitMeshBuilder();
        Color glow = red ? EngineGlowRed : EngineGlowBlue;
        b.Taper(new Vector3(0f, 0f, 0f), new Vector3(4.2f, 1.6f, 13f), 0.7f, Hull());
        b.SegTaper(new Vector3(0f, 0.1f, 6f), new Vector3(0f, 0.1f, 8.8f), 2.6f, 1.2f, 0.4f, Hull(0.95f));
        b.Sphere(new Vector3(0f, 0.9f, 5.6f), new Vector3(0.8f, 0.5f, 1.4f), Canopy, 8);
        b.Box(new Vector3(0f, -0.85f, 0.5f), new Vector3(2f, 0.2f, 6f), UnitPaint.Glow(new Color(0.6f, 0.2f, 0.5f)));
        b.Box(new Vector3(0f, 0.85f, -1.5f), new Vector3(2.6f, 0.15f, 6f), Mark());
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 4.2f, 0f, -1f), new Vector3(4.6f, 0.3f, 5f), Quaternion.Euler(0f, s * 10f, 0f), Hull(0.88f));
            b.Cyl(new Vector3(s * 3.1f, 0f, -7.5f), new Vector3(s * 3.1f, 0f, 2.5f), 1.05f, Hull(0.8f), 10);
            b.Cyl(new Vector3(s * 3.1f, 0f, -7.7f), new Vector3(s * 3.1f, 0f, -7.5f), 0.85f, glow, 10);
            b.Box(new Vector3(s * 3.1f, 1.1f, -3f), new Vector3(0.4f, 0.3f, 4f), Mark(0.75f));
            if (red) b.Box(new Vector3(s * 0.4f, 1.6f, -4f), new Vector3(0.2f, 2.2f, 3.6f), Quaternion.Euler(0f, 0f, s * 6f), Hull(0.75f));
        }
        var l = new SbLayout { sections = new[] { b.ToMesh(red ? "Grudge" : "Anvil") }, boundR = 10f };
        l.Gun(SbSpecs.Laser, Vector3.zero, -1, new Vector3(-0.9f, -0.2f, 8.8f), new Vector3(0.9f, -0.2f, 8.8f));
        l.Gun(SbSpecs.Torpedo, Vector3.zero, -1, new Vector3(0f, -1.2f, 2f));
        l.engines = new[] { new Vector3(-3.1f, 0f, -7.8f), new Vector3(3.1f, 0f, -7.8f) };
        return l;
    }

    static SbLayout Gunboat(bool red)
    {
        var b = new UnitMeshBuilder();
        Color glow = red ? EngineGlowRed : EngineGlowBlue;
        b.Taper(new Vector3(0f, 0f, 0f), new Vector3(7f, 3.4f, 20f), 0.75f, Hull());
        b.SegTaper(new Vector3(0f, 0.4f, 9f), new Vector3(0f, 0.4f, 12f), 5f, 2.6f, 0.6f, Hull(0.92f));
        b.Box(new Vector3(0f, 2.1f, 4f), new Vector3(2.4f, 1f, 4f), Hull(0.85f));
        b.Box(new Vector3(0f, 2.62f, 4.4f), new Vector3(1.8f, 0.1f, 1.2f), Windows);
        b.Box(new Vector3(0f, 1.8f, -3f), new Vector3(4f, 0.2f, 8f), Mark());
        b.Cyl(new Vector3(0f, 2.2f, 5f), new Vector3(0f, 2.2f, 10.5f), 0.45f, Dark(), 8);   // ion cannon
        b.Ball(new Vector3(0f, 2.2f, 10.6f), 0.6f, UnitPaint.Glow(new Color(0.4f, 0.8f, 1.2f)), 8);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 4.6f, -0.2f, 1f), new Vector3(2.4f, 2.4f, 10f), Hull(0.82f));
            b.Box(new Vector3(s * 4.6f, -0.2f, 5f), new Vector3(1.6f, 1.6f, 2f), Dark());   // rocket pod face
            b.Cyl(new Vector3(s * 2.4f, -1.2f, 8f), new Vector3(s * 2.4f, -1.2f, 13f), 0.38f, Dark(), 8);
            b.Cyl(new Vector3(s * 2.6f, 0f, -10.6f), new Vector3(s * 2.6f, 0f, -9f), 1.3f, Dark(), 10);
            b.Cyl(new Vector3(s * 2.6f, 0f, -10.8f), new Vector3(s * 2.6f, 0f, -10.6f), 1.05f, glow, 10);
            if (red) b.Box(new Vector3(s * 4.6f, 1.4f, -2f), new Vector3(0.3f, 1.6f, 5f), Hull(0.7f));
        }
        var l = new SbLayout { sections = new[] { b.ToMesh(red ? "Brute" : "Warden") }, boundR = 14f };
        l.Gun(SbSpecs.HeavyLaser, Vector3.zero, -1, new Vector3(-2.4f, -1.2f, 13f), new Vector3(2.4f, -1.2f, 13f));
        l.Gun(SbSpecs.Ion, Vector3.zero, -1, new Vector3(0f, 2.2f, 11f));
        l.Gun(SbSpecs.Rockets, Vector3.zero, -1, new Vector3(-4.6f, -0.2f, 6.2f), new Vector3(4.6f, -0.2f, 6.2f));
        l.engines = new[] { new Vector3(-2.6f, 0f, -11f), new Vector3(2.6f, 0f, -11f) };
        return l;
    }

    static SbLayout Boarding()
    {
        var b = new UnitMeshBuilder();
        b.Taper(new Vector3(0f, 0f, -1f), new Vector3(6f, 4f, 11f), 0.6f, Hull(0.9f));
        b.Box(new Vector3(0f, 0f, -1f), new Vector3(6.3f, 1f, 9f), Mark(0.75f));
        b.Cone(new Vector3(0f, 0f, 4.5f), new Vector3(0f, 0f, 8f), 2f, Dark(1.4f), 10);   // breaching ram
        b.Cyl(new Vector3(0f, 0f, 4.2f), new Vector3(0f, 0f, 4.8f), 2.3f, UnitPaint.Glow(new Color(1f, 0.55f, 0.2f)), 10);
        b.Box(new Vector3(0f, 1.9f, 1f), new Vector3(1.8f, 0.6f, 2f), Canopy);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Cyl(new Vector3(s * 2.4f, -0.8f, -7f), new Vector3(s * 2.4f, -0.8f, -5f), 0.9f, Dark(), 8);
            b.Cyl(new Vector3(s * 2.4f, -0.8f, -7.15f), new Vector3(s * 2.4f, -0.8f, -7f), 0.7f, EngineGlowBlue, 8);
            b.Box(new Vector3(s * 3.3f, 0f, -1f), new Vector3(0.6f, 2.6f, 6f), Hull(0.7f));
        }
        var l = new SbLayout { sections = new[] { b.ToMesh("Breacher") }, boundR = 9f };
        l.Gun(SbSpecs.RapidLaser, Vector3.zero, -1, new Vector3(-1.2f, 1.6f, 3f), new Vector3(1.2f, 1.6f, 3f));
        l.engines = new[] { new Vector3(-2.4f, -0.8f, -7.2f), new Vector3(2.4f, -0.8f, -7.2f) };
        return l;
    }

    // =========================================================================================
    // capital parts
    // =========================================================================================

    static Mesh turretMesh, pdMesh, domeMesh, flakMesh;

    static Mesh TurretHead()
    {
        if (turretMesh != null) return turretMesh;
        var b = new UnitMeshBuilder();
        b.Cyl(new Vector3(0f, -1f, 0f), new Vector3(0f, 1.5f, 0f), 5.5f, Dark(1.3f), 10);
        b.Taper(new Vector3(0f, 3.2f, 0f), new Vector3(9f, 3.6f, 10f), 0.75f, Hull(0.9f));
        b.Box(new Vector3(0f, 5.05f, -1f), new Vector3(5f, 0.2f, 5f), Mark());
        b.Cyl(new Vector3(-1.6f, 3.2f, 3f), new Vector3(-1.6f, 3.2f, 13f), 0.7f, Dark(), 8);
        b.Cyl(new Vector3(1.6f, 3.2f, 3f), new Vector3(1.6f, 3.2f, 13f), 0.7f, Dark(), 8);
        turretMesh = b.ToMesh("SbTurret");
        return turretMesh;
    }

    static Mesh FlakHead()
    {
        if (flakMesh != null) return flakMesh;
        var b = new UnitMeshBuilder();
        b.Cyl(new Vector3(0f, -0.5f, 0f), new Vector3(0f, 1f, 0f), 3f, Dark(1.3f), 8);
        b.Ball(new Vector3(0f, 2f, 0f), 2.6f, Hull(0.85f), 8);
        for (int i = 0; i < 4; i++) b.Cyl(new Vector3((i % 2 - 0.5f) * 1.4f, 2f + (i / 2 - 0.5f) * 1.2f, 1.5f), new Vector3((i % 2 - 0.5f) * 1.4f, 2f + (i / 2 - 0.5f) * 1.2f, 6.5f), 0.3f, Dark(), 6);
        flakMesh = b.ToMesh("SbFlak");
        return flakMesh;
    }

    static Mesh PdMount()
    {
        if (pdMesh != null) return pdMesh;
        var b = new UnitMeshBuilder();
        b.Cyl(new Vector3(0f, -0.5f, 0f), new Vector3(0f, 1f, 0f), 2.2f, Dark(1.2f), 8);
        b.Ball(new Vector3(0f, 1.6f, 0f), 1.4f, Hull(0.8f), 6);
        b.Cyl(new Vector3(0f, 1.6f, 0.5f), new Vector3(0f, 1.6f, 4.5f), 0.25f, Dark(), 6);
        pdMesh = b.ToMesh("SbPd");
        return pdMesh;
    }

    static Mesh ShieldDome()
    {
        if (domeMesh != null) return domeMesh;
        var b = new UnitMeshBuilder();
        b.Cyl(new Vector3(0f, -2f, 0f), new Vector3(0f, 2f, 0f), 7f, Dark(1.2f), 12);
        b.Sphere(new Vector3(0f, 2f, 0f), new Vector3(7.5f, 7.5f, 7.5f), UnitPaint.Glow(new Color(0.35f, 0.75f, 1.1f)), 12, Quaternion.identity, 0f);
        b.Cyl(new Vector3(0f, 2f, 0f), new Vector3(0f, 2.6f, 0f), 7.9f, Mark(), 12);
        domeMesh = b.ToMesh("SbShieldDome");
        return domeMesh;
    }

    static void TurretRow(SbLayout l, string label, float x, float y, float[] zs, int section, SbWeaponSpec spec, float hp)
    {
        Vector3 side = new Vector3(Mathf.Sign(x), 0f, 0f);
        for (int i = 0; i < zs.Length; i++)
        {
            Vector3 at = new Vector3(x, y, zs[i]);
            int sec = section >= 0 ? section : (zs[i] >= 0f ? 0 : 1);
            int sub = l.Sub($"{label} {i + 1}", SbSubKind.Turret, at, spec == SbSpecs.Flak ? 6f : 9f, hp, false, spec == SbSpecs.Flak ? FlakHead() : TurretHead(), sec, Quaternion.LookRotation(side));
            l.Gun(spec, side, sub, at + new Vector3(0f, 3.2f, 0f) + side * 8f);
        }
    }

    static void Pd(SbLayout l, Vector3 at, Vector3 side, int section)
    {
        int sub = l.Sub("Point defence", SbSubKind.PointDefence, at, 4.5f, 260f, false, PdMount(), section, Quaternion.LookRotation(side, Mathf.Abs(side.y) > 0.9f ? Vector3.forward : Vector3.up));
        l.Gun(SbSpecs.PointDefence, side, sub, at + Vector3.up * 1.6f);
    }

    // =========================================================================================
    // capital ships
    // =========================================================================================

    static SbLayout Cruiser(bool red)
    {
        var fore = new UnitMeshBuilder(); var aft = new UnitMeshBuilder();
        Color glow = red ? EngineGlowRed : EngineGlowBlue;
        // Fore (z > 0): the tapering bow with the spinal lance emitter.
        fore.SegTaper(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 205f), 66f, 42f, red ? 0.25f : 0.38f, Hull());
        fore.Box(new Vector3(0f, 22f, 50f), new Vector3(44f, 6f, 90f), Hull(0.85f));
        fore.Box(new Vector3(0f, 25.2f, 50f), new Vector3(30f, 0.5f, 70f), Mark());
        fore.Cyl(new Vector3(0f, 0f, 190f), new Vector3(0f, 0f, 214f), 6f, Dark(), 10);
        fore.Cyl(new Vector3(0f, 0f, 214f), new Vector3(0f, 0f, 216f), 5f, UnitPaint.Glow(new Color(0.5f, 0.8f, 1.4f)), 10);
        fore.Box(new Vector3(0f, -21.5f, 40f), new Vector3(30f, 2f, 60f), Dark(0.5f));   // hangar recess
        fore.Box(new Vector3(0f, -22.6f, 40f), new Vector3(32f, 0.5f, 2f), UnitPaint.Glow(new Color(1f, 0.7f, 0.3f)));
        fore.Box(new Vector3(0f, -22.6f, 70f), new Vector3(32f, 0.5f, 2f), UnitPaint.Glow(new Color(1f, 0.7f, 0.3f)));
        for (int s = -1; s <= 1; s += 2) fore.Box(new Vector3(s * 31f, 4f, 60f), new Vector3(2f, 3f, 120f), Windows);
        // Aft (z < 0): the main hull, the dorsal deck, the bridge tower, the engine block.
        aft.Box(new Vector3(0f, 0f, -105f), new Vector3(76f, 48f, 210f), Hull(0.97f));
        aft.Box(new Vector3(0f, 28f, -70f), new Vector3(46f, 10f, 140f), Hull(0.88f));
        aft.Box(new Vector3(0f, 33.2f, -70f), new Vector3(10f, 0.5f, 130f), Mark());
        aft.Box(new Vector3(0f, 44f, -125f), new Vector3(22f, 22f, 32f), Hull(0.9f));
        aft.Box(new Vector3(0f, 50f, -110f), new Vector3(20f, 3f, 1f), Windows);
        aft.Box(new Vector3(0f, -26f, -120f), new Vector3(40f, 6f, 90f), Hull(0.8f));
        for (int s = -1; s <= 1; s += 2)
        {
            aft.Box(new Vector3(s * 38.5f, 0f, -100f), new Vector3(1.5f, 30f, 150f), Mark(0.7f));
            aft.Box(new Vector3(s * 38.8f, 14f, -100f), new Vector3(1f, 1.5f, 160f), Windows);
            aft.Cyl(new Vector3(s * 24f, 0f, -228f), new Vector3(s * 24f, 0f, -205f), 13f, Dark(), 12);
            aft.Cyl(new Vector3(s * 24f, 0f, -230f), new Vector3(s * 24f, 0f, -228f), 10.5f, glow, 12);
        }
        aft.Cyl(new Vector3(0f, 0f, -226f), new Vector3(0f, 0f, -205f), 15f, Dark(), 12);
        aft.Cyl(new Vector3(0f, 0f, -228f), new Vector3(0f, 0f, -226f), 12f, glow, 12);
        var l = new SbLayout { sections = new[] { fore.ToMesh(red ? "DominusFore" : "VanguardFore"), aft.ToMesh(red ? "DominusAft" : "VanguardAft") }, boundR = 235f };
        l.Sub("Shield generator port", SbSubKind.ShieldGen, new Vector3(-24f, 30f, 25f), 11f, 1000f, true, ShieldDome(), 0);
        l.Sub("Shield generator starboard", SbSubKind.ShieldGen, new Vector3(24f, 30f, 25f), 11f, 1000f, true, ShieldDome(), 0);
        l.Sub("Bridge", SbSubKind.Bridge, new Vector3(0f, 50f, -125f), 15f, 1800f);
        l.Sub("Engine port", SbSubKind.Engine, new Vector3(-24f, 0f, -212f), 16f, 1400f);
        l.Sub("Engine starboard", SbSubKind.Engine, new Vector3(24f, 0f, -212f), 16f, 1400f);
        l.Sub("Hangar", SbSubKind.Hangar, new Vector3(0f, -24f, 40f), 20f, 1600f);
        l.Sub("Reactor", SbSubKind.Reactor, new Vector3(0f, -12f, -150f), 18f, 2600f);
        TurretRow(l, "Port battery", -34f, 18f, new[] { -150f, -60f, 30f }, -1, SbSpecs.Battery, 650f);
        TurretRow(l, "Starboard battery", 34f, 18f, new[] { -150f, -60f, 30f }, -1, SbSpecs.Battery, 650f);
        Pd(l, new Vector3(-26f, 34f, -170f), Vector3.left, 1);
        Pd(l, new Vector3(26f, 34f, -170f), Vector3.right, 1);
        Pd(l, new Vector3(-22f, -22f, 110f), Vector3.left, 0);
        Pd(l, new Vector3(22f, -22f, 110f), Vector3.right, 0);
        Pd(l, new Vector3(0f, 26f, 120f), Vector3.up, 0);
        var cols = new List<Vector4>();
        for (float z = -190f; z <= -10f; z += 45f) cols.Add(S(0f, 0f, z, 34f));
        cols.Add(S(0f, 0f, 35f, 30f)); cols.Add(S(0f, 0f, 85f, 26f)); cols.Add(S(0f, 0f, 130f, 20f)); cols.Add(S(0f, 0f, 168f, 14f)); cols.Add(S(0f, 0f, 198f, 9f));
        cols.Add(S(0f, 44f, -125f, 16f));
        l.colliders = cols.ToArray();
        l.engines = new[] { new Vector3(-24f, 0f, -231f), new Vector3(24f, 0f, -231f), new Vector3(0f, 0f, -229f) };
        l.hangarMouth = new Vector3(0f, -30f, 40f);
        l.breachPoints = new[] { new Vector3(-39f, 0f, -60f), new Vector3(39f, 0f, -60f), new Vector3(0f, -30f, 40f) };
        return l;
    }

    static SbLayout Frigate(bool red)
    {
        var fore = new UnitMeshBuilder(); var aft = new UnitMeshBuilder();
        Color glow = red ? EngineGlowRed : EngineGlowBlue;
        fore.SegTaper(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 90f), 30f, 22f, 0.3f, Hull());
        fore.Box(new Vector3(0f, 12f, 25f), new Vector3(18f, 4f, 40f), Mark(0.75f));
        aft.Box(new Vector3(0f, 0f, -45f), new Vector3(34f, 26f, 90f), Hull(0.95f));
        aft.Box(new Vector3(0f, 18f, -55f), new Vector3(14f, 10f, 18f), Hull(0.85f));
        aft.Box(new Vector3(0f, 21f, -46f), new Vector3(12f, 2f, 0.6f), Windows);
        for (int s = -1; s <= 1; s += 2) aft.Box(new Vector3(s * 17.4f, 3f, -45f), new Vector3(0.6f, 1.2f, 80f), Windows);
        aft.Cyl(new Vector3(0f, 0f, -100f), new Vector3(0f, 0f, -90f), 11f, Dark(), 12);
        aft.Cyl(new Vector3(0f, 0f, -101f), new Vector3(0f, 0f, -100f), 9f, glow, 12);
        var l = new SbLayout { sections = new[] { fore.ToMesh(red ? "FangFore" : "LanternFore"), aft.ToMesh(red ? "FangAft" : "LanternAft") }, boundR = 105f };
        l.Sub("Shield generator", SbSubKind.ShieldGen, new Vector3(0f, 16f, -20f), 10f, 700f, true, ShieldDome(), 1);
        l.Sub("Bridge", SbSubKind.Bridge, new Vector3(0f, 20f, -55f), 9f, 800f);
        l.Sub("Engine", SbSubKind.Engine, new Vector3(0f, 0f, -95f), 12f, 900f);
        l.Sub("Reactor", SbSubKind.Reactor, new Vector3(0f, -6f, -60f), 11f, 1300f);
        TurretRow(l, "Flak port", -16f, 8f, new[] { 15f }, 0, SbSpecs.Flak, 400f);
        TurretRow(l, "Flak starboard", 16f, 8f, new[] { 15f }, 0, SbSpecs.Flak, 400f);
        TurretRow(l, "Battery port", -18f, 10f, new[] { -35f }, 1, SbSpecs.Battery, 450f);
        TurretRow(l, "Battery starboard", 18f, 10f, new[] { -35f }, 1, SbSpecs.Battery, 450f);
        Pd(l, new Vector3(-12f, 14f, -80f), Vector3.left, 1);
        Pd(l, new Vector3(12f, 14f, -80f), Vector3.right, 1);
        l.colliders = new[] { S(0f, 0f, -75f, 19f), S(0f, 0f, -45f, 19f), S(0f, 0f, -15f, 18f), S(0f, 0f, 20f, 14f), S(0f, 0f, 50f, 10f), S(0f, 0f, 78f, 6f) };
        l.engines = new[] { new Vector3(0f, 0f, -102f) };
        l.breachPoints = new[] { new Vector3(-17f, 0f, -45f) };
        return l;
    }

    static SbLayout Freighter()
    {
        var a = new UnitMeshBuilder(); var f = new UnitMeshBuilder();
        f.Box(new Vector3(0f, 0f, 38f), new Vector3(14f, 12f, 16f), Hull());
        f.Box(new Vector3(0f, 3f, 46.2f), new Vector3(10f, 2f, 0.5f), Windows);
        a.Seg(new Vector3(0f, 0f, -45f), new Vector3(0f, 0f, 30f), 4f, 4f, Dark());
        for (int i = 0; i < 6; i++)
            for (int s = -1; s <= 1; s += 2)
                a.Box(new Vector3(s * 7f, (i % 2) * 2f - 1f, -36f + i * 12f), new Vector3(9f, 9f, 10.5f), i % 2 == 0 ? Mark(0.6f) : UnitPaint.Plain(0.55f, 0.45f, 0.3f));
        a.Cyl(new Vector3(0f, 0f, -52f), new Vector3(0f, 0f, -44f), 6f, Dark(), 10);
        a.Cyl(new Vector3(0f, 0f, -53f), new Vector3(0f, 0f, -52f), 5f, EngineGlowBlue, 10);
        var l = new SbLayout { sections = new[] { f.ToMesh("TallowFore"), a.ToMesh("TallowAft") }, boundR = 60f };
        l.Sub("Engine", SbSubKind.Engine, new Vector3(0f, 0f, -48f), 8f, 700f);
        Pd(l, new Vector3(0f, 7f, 38f), Vector3.up, 0);
        l.colliders = new[] { S(0f, 0f, -38f, 14f), S(0f, 0f, -14f, 14f), S(0f, 0f, 10f, 14f), S(0f, 0f, 36f, 11f) };
        l.engines = new[] { new Vector3(0f, 0f, -54f) };
        return l;
    }

    // =========================================================================================
    // stations
    // =========================================================================================

    const float RingR = 300f, RingTube = 32f;

    static SbLayout Station()
    {
        var hub = new UnitMeshBuilder(); var ring = new UnitMeshBuilder();
        hub.Sphere(Vector3.zero, new Vector3(110f, 95f, 110f), Hull(0.95f), 16);
        hub.Cyl(new Vector3(0f, -40f, 0f), new Vector3(0f, 40f, 0f), 114f, Mark(0.65f), 16);
        hub.Cyl(new Vector3(0f, 60f, 0f), new Vector3(0f, 210f, 0f), 18f, Hull(0.85f), 10);
        hub.Cyl(new Vector3(0f, 210f, 0f), new Vector3(0f, 232f, 0f), 32f, Hull(0.9f), 12);
        hub.Cyl(new Vector3(0f, 219f, 0f), new Vector3(0f, 223f, 0f), 32.5f, Windows, 12);
        hub.Cyl(new Vector3(0f, -150f, 0f), new Vector3(0f, -60f, 0f), 14f, Dark(), 8);
        hub.Ball(new Vector3(0f, -155f, 0f), 10f, UnitPaint.Glow(new Color(0.9f, 0.4f, 0.3f)), 8);
        for (int s = -1; s <= 1; s += 2)
        {
            // Hangar mouths: a glowing frame round a dark bay.
            hub.Box(new Vector3(s * 104f, 0f, 0f), new Vector3(20f, 46f, 70f), Dark(0.4f));
            hub.Box(new Vector3(s * 114.5f, 24f, 0f), new Vector3(1f, 2f, 74f), UnitPaint.Glow(new Color(1f, 0.7f, 0.3f)));
            hub.Box(new Vector3(s * 114.5f, -24f, 0f), new Vector3(1f, 2f, 74f), UnitPaint.Glow(new Color(1f, 0.7f, 0.3f)));
        }
        const int segs = 24;
        for (int i = 0; i < segs; i++)
        {
            float a0 = i * Mathf.PI * 2f / segs, a1 = (i + 1) * Mathf.PI * 2f / segs;
            Vector3 p0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * RingR, p1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * RingR;
            ring.Seg(p0, p1, RingTube * 2f, RingTube * 1.6f, i % 2 == 0 ? Hull(0.92f) : Hull(0.85f), Vector3.up);
            Vector3 mid = (p0 + p1) * 0.5f, outward = mid.normalized;
            ring.Box(mid + outward * (RingTube + 0.5f), new Vector3(2f, 4f, 50f), Quaternion.LookRotation(Vector3.Cross(outward, Vector3.up)), Windows);
            if (i % 6 == 0) ring.Seg(outward * 100f, outward * (RingR - RingTube * 0.8f), 14f, 10f, Hull(0.8f));   // spokes
            if (i % 6 == 3) ring.Box(mid + Vector3.up * (RingTube * 0.8f + 1f), new Vector3(30f, 2f, 30f), Quaternion.LookRotation(outward), Mark(0.7f));
        }
        var l = new SbLayout { sections = new[] { hub.ToMesh("BastionHub"), ring.ToMesh("BastionRing") }, boundR = 345f };
        for (int k = 0; k < 3; k++)
        {
            float a = (k * 120f + 60f) * Mathf.Deg2Rad;
            Vector3 p = new Vector3(Mathf.Cos(a) * RingR, RingTube * 0.8f + 4f, Mathf.Sin(a) * RingR);
            l.Sub($"Shield generator {k + 1}", SbSubKind.ShieldGen, p, 14f, 1500f, true, ShieldDome(), 1);
        }
        for (int k = 0; k < 6; k++)
        {
            float a = (k * 60f) * Mathf.Deg2Rad;
            Vector3 outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Vector3 p = outward * (RingR + RingTube * 0.6f) + Vector3.up * (RingTube * 0.75f);
            int sub = l.Sub($"Battery {k + 1}", SbSubKind.Turret, p, 10f, 900f, false, TurretHead(), 1, Quaternion.LookRotation(outward));
            l.Gun(SbSpecs.Battery, outward, sub, p + Vector3.up * 3.2f + outward * 8f);
        }
        for (int k = 0; k < 4; k++)
        {
            float a = (k * 90f + 45f) * Mathf.Deg2Rad;
            Vector3 outward = new Vector3(Mathf.Cos(a), 0.3f, Mathf.Sin(a)).normalized;
            int sub = l.Sub($"Flak {k + 1}", SbSubKind.Turret, outward * 112f, 6f, 500f, false, FlakHead(), 0, Quaternion.LookRotation(outward));
            l.Gun(SbSpecs.Flak, outward, sub, outward * 118f);
        }
        Pd(l, new Vector3(0f, 96f, 0f), Vector3.up, 0);
        Pd(l, new Vector3(70f, 70f, 40f), Vector3.right, 0);
        Pd(l, new Vector3(-70f, 70f, -40f), Vector3.left, 0);
        Pd(l, new Vector3(0f, -94f, 0f), Vector3.down, 0);
        l.Sub("Hangar east", SbSubKind.Hangar, new Vector3(110f, 0f, 0f), 30f, 2600f);
        l.Sub("Hangar west", SbSubKind.Hangar, new Vector3(-110f, 0f, 0f), 30f, 2600f);
        l.Sub("Command spire", SbSubKind.Bridge, new Vector3(0f, 221f, 0f), 30f, 3000f);
        l.Sub("Reactor", SbSubKind.Reactor, new Vector3(0f, -150f, 0f), 18f, 4000f);
        var cols = new List<Vector4> { S(0f, 0f, 0f, 108f), S(0f, 130f, 0f, 20f), S(0f, 175f, 0f, 20f), S(0f, 221f, 0f, 32f), S(0f, -110f, 0f, 16f), S(0f, -150f, 0f, 14f) };
        for (int i = 0; i < 24; i++) { float a = (i + 0.5f) * Mathf.PI * 2f / 24f; cols.Add(S(Mathf.Cos(a) * RingR, 0f, Mathf.Sin(a) * RingR, RingTube * 1.15f)); }
        l.colliders = cols.ToArray();
        l.engines = new Vector3[0];
        l.hangarMouth = new Vector3(124f, 0f, 0f);
        l.breachPoints = new[] { new Vector3(124f, 0f, 0f), new Vector3(-124f, 0f, 0f), new Vector3(0f, -RingTube - 4f, RingR), new Vector3(0f, -RingTube - 4f, -RingR) };
        return l;
    }

    static SbLayout MiningRig()
    {
        var hub = new UnitMeshBuilder(); var arms = new UnitMeshBuilder();
        hub.Cyl(new Vector3(0f, -40f, 0f), new Vector3(0f, 40f, 0f), 50f, Hull(0.85f), 12);
        hub.Box(new Vector3(0f, 52f, 0f), new Vector3(60f, 24f, 60f), Hull(0.9f));
        hub.Box(new Vector3(0f, 60f, 30.5f), new Vector3(40f, 3f, 1f), Windows);
        hub.Cyl(new Vector3(0f, 0f, 0f), new Vector3(0f, 6f, 0f), 51f, UnitPaint.Plain(0.75f, 0.55f, 0.2f), 12);
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f + 0.4f;
            Vector3 o = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            hub.Cyl(o * 62f + Vector3.down * 30f, o * 62f + Vector3.up * 30f, 12f, UnitPaint.Plain(0.55f, 0.48f, 0.38f), 10);   // ore silos
        }
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 dir = new Vector3(s, -0.35f, 0f).normalized;
            arms.Seg(dir * 40f, dir * 180f, 14f, 14f, Hull(0.8f));
            arms.Cone(dir * 180f, dir * 230f, 16f, Dark(1.3f), 10);
            arms.Cyl(dir * 175f, dir * 182f, 17f, UnitPaint.Glow(new Color(1f, 0.6f, 0.2f)), 10);
        }
        var l = new SbLayout { sections = new[] { hub.ToMesh("DeepcutHub"), arms.ToMesh("DeepcutArms") }, boundR = 240f };
        l.Sub("Shield generator north", SbSubKind.ShieldGen, new Vector3(0f, 66f, 22f), 10f, 1100f, true, ShieldDome(), 0);
        l.Sub("Shield generator south", SbSubKind.ShieldGen, new Vector3(0f, 66f, -22f), 10f, 1100f, true, ShieldDome(), 0);
        TurretRow(l, "Rig battery", 31f, 52f, new[] { 0f }, 0, SbSpecs.Battery, 700f);
        TurretRow(l, "Rig battery", -31f, 52f, new[] { 0f }, 0, SbSpecs.Battery, 700f);
        TurretRow(l, "Rig flak", 52f, 20f, new[] { 20f }, 0, SbSpecs.Flak, 450f);
        TurretRow(l, "Rig flak", -52f, 20f, new[] { -20f }, 0, SbSpecs.Flak, 450f);
        Pd(l, new Vector3(0f, 42f, 50f), Vector3.forward, 0);
        Pd(l, new Vector3(0f, 42f, -50f), Vector3.back, 0);
        l.Sub("Hangar", SbSubKind.Hangar, new Vector3(0f, -40f, 0f), 18f, 1500f);
        l.Sub("Reactor", SbSubKind.Reactor, new Vector3(0f, 10f, 44f), 14f, 2400f);
        l.colliders = new[] { S(0f, 0f, 0f, 55f), S(0f, 52f, 0f, 36f), S(-80f, -28f, 0f, 14f), S(80f, -28f, 0f, 14f), S(-140f, -50f, 0f, 14f), S(140f, -50f, 0f, 14f), S(-200f, -72f, 0f, 16f), S(200f, -72f, 0f, 16f) };
        l.engines = new Vector3[0];
        l.hangarMouth = new Vector3(0f, -46f, 0f);
        l.breachPoints = new[] { new Vector3(0f, -46f, 0f) };
        return l;
    }
}
