using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// GROUND COMBAT MODELS — weapons, kit overlays, deployables (2026-12-18, G6 direct control)
//
// Jacob: "Please work on the models for the ground units. Like, work on the weapons and controls and all
// of that." and "we need to be able to customize our character".
//
// WEAPONS are drawn with the A2 UnitMeshBuilder in the weapon frame the infantry model holds them in
// (InfantryModels.LastFrames: origin = the trigger hand, +Z along the barrel, +Y up), so a soldier built
// with InfantryWeapon.None holds whichever gun its loadout carries. Each gun is real parts: receiver,
// barrel (with the muzzle device the loadout picked), stock, magazine (curved, straight, drum, box, or a
// glowing power cell), top rail with the optic (iron sights, red dot, holographic, 4x / 8x scopes),
// underbarrel (grip, laser, bipod, launcher), ejection port, trigger guard. Faction-tinted panels use
// UnitPaint.Mark, so the shared GroundUnit material tints them per instance.
//
// OVERLAYS (customisation): helmet variants (crest, antenna, fin, horns), a visor band in the visor colour
// and a shoulder emblem (chevron, star, comet, trident, ring) in the secondary colour, hung on the head and
// left-shoulder frames of the current pose.
//
// DEPLOYABLES: sentry turrets (base + yawing head + pitching guns), shield wall emitter, mines, the sensor
// drone, ammo and med crates, the call-in beacon, the MG nest and AA gun emplacements. All cached.
// ============================================================================================
public sealed class GcWeaponModel
{
    public Mesh mesh;
    public Vector3 muzzle;     // weapon frame
    public Vector3 eject;      // ejection port
    public Vector3 sight;      // the eye point when aimed (on the sight line, at the rear of the optic)
    public float length;
}

public static class GcModels
{
    static readonly Dictionary<string, GcWeaponModel> weapons = new Dictionary<string, GcWeaponModel>();
    static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();

    static Color Gun => UnitPaint.Plain(0.12f, 0.12f, 0.13f);
    static Color Metal => UnitPaint.Plain(0.32f, 0.32f, 0.34f);
    static Color Poly => UnitPaint.Plain(0.21f, 0.22f, 0.2f);
    static Color Tan => UnitPaint.Plain(0.45f, 0.4f, 0.3f);
    static Color Brass => UnitPaint.Plain(0.75f, 0.6f, 0.25f);

    public static void ClearCache()
    {
        foreach (var w in weapons.Values) if (w.mesh != null) Object.Destroy(w.mesh);
        foreach (var m in meshes.Values) if (m != null) Object.Destroy(m);
        weapons.Clear(); meshes.Clear();
    }

    // ---- weapons ------------------------------------------------------------------------------

    public static GcWeaponModel Weapon(WeaponDef w) => Weapon(w.model, w.att, w.attachable);

    public static GcWeaponModel Weapon(GcModel model, GcAttachments a, bool attachable)
    {
        if (!attachable) a = default;
        string key = $"{model}|{a}";
        if (weapons.TryGetValue(key, out var m) && m.mesh != null) return m;
        var b = new UnitMeshBuilder(false);
        m = new GcWeaponModel();
        Build(b, model, a, m);
        m.mesh = b.ToMesh("Weapon_" + key);
        m.length = m.muzzle.z;
        weapons[key] = m;
        return m;
    }

    static void Build(UnitMeshBuilder b, GcModel model, GcAttachments a, GcWeaponModel m)
    {
        float railY = 0.085f;
        switch (model)
        {
            case GcModel.Rifle:
                Receiver(b, -0.06f, 0.3f, 0.085f, 0.055f, 0.03f);
                Handguard(b, 0.3f, 0.56f, 0.04f, 0.06f);
                Barrel(b, 0.56f, 0.2f, 0.012f, 0.03f, a.muzzle, m);
                Stock(b, -0.06f, -0.36f, 0.02f, true);
                Grip(b);
                CurvedMag(b, 0.12f, a.mag, 0.22f);
                Rail(b, -0.04f, 0.5f, railY);
                EjectPort(b, 0.1f, m);
                Optic(b, a.optic, railY, 0.08f, m);
                Under(b, a.under, 0.42f);
                break;
            case GcModel.BattleRifle:
                // Bullpup: the magazine behind the grip, a long body with a carry rail.
                Receiver(b, -0.32f, 0.36f, 0.1f, 0.06f, 0.02f);
                b.Box(new Vector3(0f, 0.02f, -0.24f), new Vector3(0.062f, 0.09f, 0.18f), UnitPaint.Mark(0.55f));
                b.Box(new Vector3(0f, -0.02f, -0.44f), new Vector3(0.05f, 0.13f, 0.06f), Poly);   // butt pad
                Handguard(b, 0.36f, 0.56f, 0.045f, 0.065f);
                Barrel(b, 0.56f, 0.24f, 0.013f, 0.035f, a.muzzle, m);
                Grip(b);
                StraightMag(b, -0.18f, a.mag, 0.2f, 0.035f);
                Rail(b, -0.25f, 0.5f, railY + 0.01f);
                EjectPort(b, -0.12f, m);
                Optic(b, a.optic, railY + 0.01f, 0.0f, m);
                Under(b, a.under, 0.45f);
                break;
            case GcModel.Smg:
                Receiver(b, -0.05f, 0.2f, 0.08f, 0.05f, 0.02f);
                Barrel(b, 0.2f, 0.15f, 0.011f, 0.025f, a.muzzle, m);
                b.Box(new Vector3(0f, 0.035f, 0.27f), new Vector3(0.045f, 0.05f, 0.12f), Poly);
                // Folding wire stock.
                b.Seg(new Vector3(0.02f, 0.05f, -0.05f), new Vector3(0.02f, 0.03f, -0.3f), 0.01f, 0.01f, Metal);
                b.Seg(new Vector3(-0.02f, 0.05f, -0.05f), new Vector3(-0.02f, 0.03f, -0.3f), 0.01f, 0.01f, Metal);
                b.Box(new Vector3(0f, 0.0f, -0.3f), new Vector3(0.05f, 0.09f, 0.015f), Gun);
                Grip(b);
                StraightMag(b, 0.1f, a.mag, 0.24f, 0.03f);
                Rail(b, -0.03f, 0.18f, railY - 0.005f);
                EjectPort(b, 0.06f, m);
                Optic(b, a.optic, railY - 0.005f, 0.02f, m);
                Under(b, a.under, 0.27f);
                break;
            case GcModel.Shotgun:
                Receiver(b, -0.05f, 0.2f, 0.09f, 0.055f, 0.02f);
                Barrel(b, 0.2f, 0.56f, 0.02f, 0.04f, a.muzzle, m);
                b.Cyl(new Vector3(0f, -0.005f, 0.2f), new Vector3(0f, -0.005f, 0.66f), 0.018f, Gun, 8);           // tube magazine
                b.Box(new Vector3(0f, -0.005f, 0.42f), new Vector3(0.06f, 0.05f, 0.16f), Poly);                     // pump
                for (int i = 0; i < 4; i++) b.Box(new Vector3(0f, -0.005f, 0.36f + i * 0.04f), new Vector3(0.064f, 0.054f, 0.012f), Gun);
                Stock(b, -0.05f, -0.36f, 0.0f, false);
                Grip(b);
                b.Box(new Vector3(0.03f, 0.03f, 0.08f), new Vector3(0.01f, 0.035f, 0.12f), Brass);                   // side shell carrier
                Rail(b, -0.02f, 0.18f, railY);
                EjectPort(b, 0.08f, m);
                Optic(b, a.optic, railY, 0.05f, m);
                Under(b, a.under == UnderKind.Launcher ? UnderKind.None : a.under, 0.55f);
                break;
            case GcModel.Dmr:
                Receiver(b, -0.05f, 0.32f, 0.085f, 0.055f, 0.03f);
                Handguard(b, 0.32f, 0.62f, 0.04f, 0.058f);
                Barrel(b, 0.62f, 0.33f, 0.012f, 0.03f, a.muzzle, m);
                Stock(b, -0.05f, -0.4f, 0.03f, true);
                b.Box(new Vector3(0f, 0.08f, -0.25f), new Vector3(0.04f, 0.03f, 0.16f), Poly);   // cheek riser
                Grip(b);
                StraightMag(b, 0.12f, a.mag, 0.14f, 0.032f);
                Rail(b, -0.04f, 0.58f, railY);
                EjectPort(b, 0.1f, m);
                Optic(b, a.optic, railY, 0.06f, m);
                Under(b, a.under, 0.48f);
                break;
            case GcModel.Sniper:
                Receiver(b, -0.08f, 0.3f, 0.09f, 0.06f, 0.02f);
                b.Cyl(new Vector3(0f, 0.05f, 0.3f), new Vector3(0f, 0.05f, 0.62f), 0.032f, Poly, 10);             // free-float tube
                Barrel(b, 0.62f, 0.5f, 0.016f, 0.03f, a.muzzle == MuzzleKind.Standard ? MuzzleKind.Compensator : a.muzzle, m);   // brake by default
                Stock(b, -0.08f, -0.46f, 0.02f, true);
                b.Box(new Vector3(0f, 0.09f, -0.28f), new Vector3(0.045f, 0.035f, 0.2f), UnitPaint.Mark(0.5f));
                b.Seg(new Vector3(0.035f, 0.06f, 0.08f), new Vector3(0.09f, 0.03f, 0.06f), 0.012f, 0.012f, Metal);   // bolt handle
                b.Ball(new Vector3(0.095f, 0.028f, 0.06f), 0.016f, Metal, 6);
                Grip(b);
                StraightMag(b, 0.12f, a.mag, 0.1f, 0.04f);
                Rail(b, -0.06f, 0.5f, railY + 0.01f);
                EjectPort(b, 0.12f, m);
                Optic(b, a.optic, railY + 0.01f, 0.08f, m);
                Under(b, a.under == UnderKind.None ? UnderKind.Bipod : a.under, 0.55f);
                break;
            case GcModel.Lmg:
                Receiver(b, -0.08f, 0.36f, 0.11f, 0.07f, 0.02f);
                b.Cyl(new Vector3(0f, 0.05f, 0.36f), new Vector3(0f, 0.05f, 0.66f), 0.04f, Gun, 10);               // perforated shroud
                for (int i = 0; i < 5; i++) b.Cyl(new Vector3(0f, 0.05f, 0.39f + i * 0.055f), new Vector3(0f, 0.05f, 0.41f + i * 0.055f), 0.043f, Metal, 10);
                Barrel(b, 0.66f, 0.2f, 0.016f, 0.035f, a.muzzle, m);
                Stock(b, -0.08f, -0.4f, 0.02f, false);
                b.Seg(new Vector3(0f, 0.12f, 0.0f), new Vector3(0f, 0.17f, 0.12f), 0.02f, 0.02f, Metal);           // carry handle
                b.Seg(new Vector3(0f, 0.17f, 0.12f), new Vector3(0f, 0.12f, 0.24f), 0.02f, 0.02f, Metal);
                Grip(b);
                // Box magazine on the left, the belt feeding in.
                b.Box(new Vector3(-0.07f, -0.06f, 0.14f), new Vector3(0.09f, 0.14f, 0.16f), UnitPaint.Mark(0.5f));
                b.Box(new Vector3(-0.035f, 0.01f, 0.14f), new Vector3(0.03f, 0.02f, 0.05f), Brass);
                Rail(b, -0.06f, 0.0f, railY + 0.025f);
                EjectPort(b, 0.16f, m);
                Optic(b, a.optic, railY + 0.025f, -0.02f, m);
                Under(b, a.under == UnderKind.None ? UnderKind.Bipod : a.under, 0.6f);
                break;
            case GcModel.Rocket:
            {
                // Shouldered tube; the trigger hand under it.
                float y = 0.13f;
                b.Cyl(new Vector3(0f, y, -0.62f), new Vector3(0f, y, 0.62f), 0.075f, UnitPaint.Plain(0.3f, 0.33f, 0.28f), 12);
                b.Cyl(new Vector3(0f, y, 0.58f), new Vector3(0f, y, 0.72f), 0.078f, Gun, 12, 0.095f);
                b.Cyl(new Vector3(0f, y, -0.62f), new Vector3(0f, y, -0.7f), 0.085f, Gun, 12, 0.1f);
                b.Cyl(new Vector3(0f, y, 0.2f), new Vector3(0f, y, 0.32f), 0.079f, UnitPaint.Mark(0.6f), 12);
                b.Box(new Vector3(0f, 0.04f, 0f), new Vector3(0.03f, 0.1f, 0.045f), Gun);                       // grip
                b.Box(new Vector3(0f, 0.04f, 0.32f), new Vector3(0.03f, 0.09f, 0.04f), Gun);                    // fore grip
                b.Box(new Vector3(-0.1f, y + 0.06f, 0.12f), new Vector3(0.06f, 0.08f, 0.16f), Gun);             // lock-on sight
                b.Box(new Vector3(-0.1f, y + 0.06f, 0.205f), new Vector3(0.045f, 0.05f, 0.01f), UnitPaint.Glow(new Color(1f, 0.3f, 0.2f)));
                m.muzzle = new Vector3(0f, y, 0.72f); m.eject = new Vector3(0f, y, -0.7f); m.sight = new Vector3(-0.1f, y + 0.07f, 0.0f);
                break;
            }
            case GcModel.Thumper:
                Receiver(b, -0.05f, 0.12f, 0.08f, 0.05f, 0.02f);
                b.Cyl(new Vector3(0f, 0.03f, 0.08f), new Vector3(0f, 0.03f, 0.26f), 0.085f, Metal, 6);          // revolving cylinder
                for (int i = 0; i < 6; i++)
                {
                    float an = i * Mathf.PI / 3f;
                    b.Cyl(new Vector3(Mathf.Cos(an) * 0.055f, 0.03f + Mathf.Sin(an) * 0.055f, 0.259f), new Vector3(Mathf.Cos(an) * 0.055f, 0.03f + Mathf.Sin(an) * 0.055f, 0.265f), 0.02f, Brass, 6);
                }
                b.Cyl(new Vector3(0f, 0.06f, 0.26f), new Vector3(0f, 0.06f, 0.52f), 0.03f, Gun, 10);
                m.muzzle = new Vector3(0f, 0.06f, 0.52f);
                Stock(b, -0.05f, -0.34f, 0.0f, true);
                Grip(b);
                b.Box(new Vector3(0f, -0.01f, 0.38f), new Vector3(0.03f, 0.08f, 0.04f), Gun);
                b.Box(new Vector3(0f, 0.12f, 0.15f), new Vector3(0.02f, 0.05f, 0.04f), UnitPaint.Mark(0.6f));   // ladder sight
                m.sight = new Vector3(0f, 0.15f, 0.0f); m.eject = new Vector3(0f, 0.03f, 0.08f);
                break;
            case GcModel.Plasma:
            {
                var glow = UnitPaint.Glow(new Color(0.35f, 0.9f, 1f));
                b.Sphere(new Vector3(0f, 0.04f, 0.14f), new Vector3(0.05f, 0.06f, 0.3f), UnitPaint.Plain(0.75f, 0.77f, 0.8f), 12);   // shell
                b.Sphere(new Vector3(0f, 0.0f, 0.06f), new Vector3(0.055f, 0.045f, 0.18f), UnitPaint.Mark(0.55f), 10);
                for (int i = 0; i < 3; i++) b.Cyl(new Vector3(0f, 0.04f, 0.2f + i * 0.07f), new Vector3(0f, 0.04f, 0.23f + i * 0.07f), 0.058f, glow, 10);   // coils
                for (int s = -1; s <= 1; s += 2) b.Seg(new Vector3(s * 0.035f, 0.05f, 0.38f), new Vector3(s * 0.028f, 0.05f, 0.56f), 0.015f, 0.02f, Metal);   // emitter prongs
                b.Ball(new Vector3(0f, 0.05f, 0.5f), 0.018f, glow, 8);
                b.Box(new Vector3(0f, 0.02f, -0.22f), new Vector3(0.045f, 0.08f, 0.2f), Poly);
                b.Box(new Vector3(0f, 0.08f, -0.05f), new Vector3(0.05f, 0.012f, 0.12f), glow);   // heat strip
                Grip(b);
                Rail(b, 0.0f, 0.2f, 0.105f);
                Optic(b, a.optic, 0.105f, 0.08f, m);
                Under(b, a.under, 0.3f);
                m.muzzle = new Vector3(0f, 0.05f, 0.56f); m.eject = new Vector3(0.05f, 0.06f, 0.0f);   // vents
                break;
            }
            case GcModel.Beam:
            {
                var glow = UnitPaint.Glow(new Color(1f, 0.35f, 0.9f));
                b.Box(new Vector3(0f, 0.05f, 0.08f), new Vector3(0.09f, 0.12f, 0.4f), UnitPaint.Plain(0.28f, 0.27f, 0.32f));
                b.Cyl(new Vector3(0.0f, 0.03f, -0.08f), new Vector3(0.0f, 0.03f, 0.05f), 0.06f, glow, 10);   // power cell
                b.Cyl(new Vector3(0f, 0.06f, 0.28f), new Vector3(0f, 0.06f, 0.62f), 0.022f, Metal, 10);
                for (int i = 0; i < 4; i++) b.Cyl(new Vector3(0f, 0.06f, 0.33f + i * 0.08f), new Vector3(0f, 0.06f, 0.35f + i * 0.08f), 0.045f - i * 0.005f, glow, 12);   // focusing rings
                b.Box(new Vector3(0f, 0.07f, -0.22f), new Vector3(0.05f, 0.08f, 0.2f), UnitPaint.Mark(0.5f));
                Grip(b);
                b.Box(new Vector3(0f, -0.03f, 0.25f), new Vector3(0.03f, 0.1f, 0.04f), Gun);
                Rail(b, -0.05f, 0.2f, 0.115f);
                m.sight = new Vector3(0f, 0.15f, -0.02f); b.Box(new Vector3(0f, 0.135f, 0.15f), new Vector3(0.01f, 0.03f, 0.01f), glow);
                m.muzzle = new Vector3(0f, 0.06f, 0.64f); m.eject = new Vector3(0f, 0.12f, 0f);
                break;
            }
            case GcModel.Pistol:
            case GcModel.MachinePistol:
            {
                bool mp = model == GcModel.MachinePistol;
                b.Box(new Vector3(0f, 0.06f, 0.07f), new Vector3(0.032f, 0.035f, 0.2f), Metal);    // slide
                b.Box(new Vector3(0f, 0.03f, 0.06f), new Vector3(0.03f, 0.03f, 0.17f), Gun);       // frame
                b.Box(new Vector3(0f, -0.04f, -0.01f), new Vector3(0.03f, 0.1f, 0.045f), Quaternion.Euler(-12f, 0, 0), Poly);
                b.Box(new Vector3(0f, 0.08f, 0.165f), new Vector3(0.006f, 0.012f, 0.006f), Gun);
                b.Box(new Vector3(0f, 0.08f, -0.02f), new Vector3(0.02f, 0.012f, 0.006f), Gun);
                b.Box(new Vector3(0.0165f, 0.06f, 0.05f), new Vector3(0.002f, 0.012f, 0.03f), UnitPaint.Mark(0.6f));
                if (mp)
                {
                    b.Box(new Vector3(0f, -0.13f, -0.02f), new Vector3(0.026f, 0.14f, 0.035f), Gun);   // long mag
                    b.Box(new Vector3(0f, 0.0f, 0.15f), new Vector3(0.025f, 0.07f, 0.03f), Poly);      // fore stub
                }
                m.muzzle = new Vector3(0f, 0.06f, 0.18f); m.eject = new Vector3(0.017f, 0.07f, 0.06f); m.sight = new Vector3(0f, 0.085f, -0.03f);
                break;
            }
            case GcModel.Knife:
                b.Box(new Vector3(0f, 0f, -0.02f), new Vector3(0.025f, 0.03f, 0.11f), Poly);
                b.Box(new Vector3(0f, 0f, 0.04f), new Vector3(0.05f, 0.012f, 0.012f), Metal);
                b.Box(new Vector3(0f, 0.005f, 0.14f), new Vector3(0.004f, 0.028f, 0.19f), UnitPaint.Plain(0.7f, 0.72f, 0.75f));
                m.muzzle = new Vector3(0f, 0f, 0.24f); m.sight = new Vector3(0f, 0.05f, 0f);
                break;
            case GcModel.Grenade:
                b.Sphere(Vector3.zero, new Vector3(0.04f, 0.05f, 0.04f), UnitPaint.Plain(0.25f, 0.3f, 0.2f), 8);
                b.Box(new Vector3(0.02f, 0.05f, 0f), new Vector3(0.012f, 0.03f, 0.01f), Metal);
                b.Cyl(new Vector3(0f, 0.045f, 0f), new Vector3(0f, 0.065f, 0f), 0.015f, Metal, 6);
                m.muzzle = Vector3.zero;
                break;
            default:
                b.Box(Vector3.zero, new Vector3(0.03f, 0.03f, 0.1f), Gun);
                break;
        }
        if (m.sight == Vector3.zero) m.sight = new Vector3(0f, railY + 0.03f, 0f);
    }

    static void Receiver(UnitMeshBuilder b, float z0, float z1, float h, float w, float y)
    {
        b.Box(new Vector3(0f, y + h * 0.15f, (z0 + z1) * 0.5f), new Vector3(w, h, z1 - z0), Gun);
        b.Box(new Vector3(0f, y + h * 0.65f, (z0 + z1) * 0.5f), new Vector3(w * 0.9f, h * 0.15f, (z1 - z0) * 0.98f), Metal);   // upper
        b.Box(new Vector3(w * 0.5f, y + h * 0.1f, (z0 + z1) * 0.5f + 0.02f), new Vector3(0.004f, h * 0.35f, (z1 - z0) * 0.45f), UnitPaint.Mark(0.6f));   // faction side panel
        b.Box(new Vector3(-w * 0.5f, y + h * 0.1f, (z0 + z1) * 0.5f + 0.02f), new Vector3(0.004f, h * 0.35f, (z1 - z0) * 0.45f), UnitPaint.Mark(0.6f));
        // Trigger guard.
        b.Box(new Vector3(0f, y - h * 0.5f, 0.06f), new Vector3(0.012f, 0.008f, 0.08f), Gun);
        b.Box(new Vector3(0f, y - h * 0.3f, 0.05f), new Vector3(0.006f, 0.03f, 0.008f), Metal);
    }

    static void Handguard(UnitMeshBuilder b, float z0, float z1, float y, float w)
    {
        b.Box(new Vector3(0f, y, (z0 + z1) * 0.5f), new Vector3(w, w * 1.05f, z1 - z0), Poly);
        for (float z = z0 + 0.03f; z < z1 - 0.02f; z += 0.045f)   // vent slots
        {
            b.Box(new Vector3(w * 0.5f, y, z), new Vector3(0.004f, w * 0.5f, 0.018f), Gun);
            b.Box(new Vector3(-w * 0.5f, y, z), new Vector3(0.004f, w * 0.5f, 0.018f), Gun);
        }
    }

    static void Barrel(UnitMeshBuilder b, float z0, float len, float r, float y, MuzzleKind mk, GcWeaponModel m)
    {
        if (mk == MuzzleKind.LongBarrel) len *= 1.35f;
        float z1 = z0 + len;
        b.Cyl(new Vector3(0f, y, z0 - 0.02f), new Vector3(0f, y, z1), r, Gun, 8);
        b.Box(new Vector3(0f, y + r + 0.012f, z1 - 0.04f), new Vector3(0.008f, 0.025f, 0.012f), Gun);   // front post
        switch (mk)
        {
            case MuzzleKind.Suppressor:
                b.Cyl(new Vector3(0f, y, z1 - 0.02f), new Vector3(0f, y, z1 + 0.17f), r * 2.4f, UnitPaint.Plain(0.17f, 0.17f, 0.16f), 10);
                z1 += 0.17f; break;
            case MuzzleKind.Compensator:
                b.Cyl(new Vector3(0f, y, z1), new Vector3(0f, y, z1 + 0.06f), r * 1.7f, Metal, 8);
                for (int i = 0; i < 2; i++) b.Box(new Vector3(0f, y + r * 1.6f, z1 + 0.015f + i * 0.025f), new Vector3(r * 1.6f, 0.006f, 0.01f), Gun);
                z1 += 0.06f; break;
            default:
                b.Cyl(new Vector3(0f, y, z1), new Vector3(0f, y, z1 + 0.035f), r * 1.35f, Metal, 8);   // flash hider
                z1 += 0.035f; break;
        }
        m.muzzle = new Vector3(0f, y, z1);
    }

    static void Stock(UnitMeshBuilder b, float z0, float z1, float y, bool adjustable)
    {
        float len = z0 - z1;
        if (adjustable)
        {
            b.Cyl(new Vector3(0f, y + 0.03f, z0), new Vector3(0f, y + 0.03f, z0 - len * 0.6f), 0.014f, Gun, 8);   // buffer tube
            b.Taper(new Vector3(0f, y, z1 + len * 0.22f), new Vector3(0.045f, 0.1f, len * 0.45f), 0.85f, Poly);
            b.Box(new Vector3(0f, y, z1 + 0.012f), new Vector3(0.048f, 0.11f, 0.025f), Gun);   // butt pad
            b.Box(new Vector3(0.0235f, y + 0.01f, z1 + len * 0.22f), new Vector3(0.003f, 0.04f, len * 0.25f), UnitPaint.Mark(0.55f));
        }
        else
        {
            b.SegTaper(new Vector3(0f, y + 0.03f, z0), new Vector3(0f, y - 0.01f, z1), 0.042f, 0.07f, 1.4f, Poly, Vector3.right);
            b.Box(new Vector3(0f, y - 0.02f, z1 + 0.012f), new Vector3(0.05f, 0.12f, 0.025f), Gun);
        }
    }

    static void Grip(UnitMeshBuilder b)
        => b.Box(new Vector3(0f, -0.045f, -0.005f), new Vector3(0.03f, 0.09f, 0.04f), Quaternion.Euler(-15f, 0f, 0f), Poly);

    static void CurvedMag(UnitMeshBuilder b, float z, MagKind k, float len)
    {
        if (k == MagKind.Extended)
        {
            // Twin drum.
            b.Box(new Vector3(0f, -0.06f, z), new Vector3(0.03f, 0.06f, 0.05f), Gun);
            for (int s = -1; s <= 1; s += 2) b.Cyl(new Vector3(s * 0.015f, -0.14f, z), new Vector3(s * 0.06f, -0.14f, z), 0.06f, Gun, 10);
            return;
        }
        if (k == MagKind.FastMag)
        {
            b.Seg(new Vector3(0.017f, -0.02f, z), new Vector3(0.017f, -0.02f - len * 0.95f, z + len * 0.3f), 0.03f, 0.055f, Gun, Vector3.right);
            b.Seg(new Vector3(-0.017f, -0.02f, z), new Vector3(-0.017f, -0.02f - len * 0.95f, z + len * 0.3f), 0.03f, 0.055f, Gun, Vector3.right);   // coupled pair
            return;
        }
        Vector3 a = new Vector3(0f, -0.02f, z), m1 = new Vector3(0f, -0.02f - len * 0.5f, z + len * 0.08f), c = new Vector3(0f, -0.02f - len, z + len * 0.32f);
        b.Seg(a, m1, 0.03f, 0.06f, Gun, Vector3.right);
        b.Seg(m1, c, 0.03f, 0.06f, Gun, Vector3.right);
        b.Box(c + new Vector3(0f, -0.005f, 0f), new Vector3(0.034f, 0.012f, 0.065f), UnitPaint.Mark(0.5f));
    }

    static void StraightMag(UnitMeshBuilder b, float z, MagKind k, float len, float w)
    {
        if (k == MagKind.Extended) len *= 1.45f;
        b.Box(new Vector3(0f, -0.02f - len * 0.5f, z), new Vector3(w * 0.9f, len, w * 1.6f), Gun);
        b.Box(new Vector3(0f, -0.025f - len, z), new Vector3(w, 0.015f, w * 1.8f), k == MagKind.FastMag ? UnitPaint.Mark(0.7f) : Metal);   // base plate / pull tab
        if (k == MagKind.FastMag) b.Box(new Vector3(0f, -0.04f - len, z - w), new Vector3(0.01f, 0.02f, 0.02f), UnitPaint.Mark(0.7f));
    }

    static void Rail(UnitMeshBuilder b, float z0, float z1, float y)
    {
        b.Box(new Vector3(0f, y - 0.004f, (z0 + z1) * 0.5f), new Vector3(0.022f, 0.008f, z1 - z0), Gun);
        for (float z = z0 + 0.01f; z < z1; z += 0.02f) b.Box(new Vector3(0f, y + 0.002f, z), new Vector3(0.026f, 0.005f, 0.008f), Gun);
    }

    static void EjectPort(UnitMeshBuilder b, float z, GcWeaponModel m)
    {
        b.Box(new Vector3(0.029f, 0.06f, z), new Vector3(0.004f, 0.018f, 0.05f), UnitPaint.Plain(0.05f, 0.05f, 0.05f));
        m.eject = new Vector3(0.035f, 0.06f, z);
    }

    static void Optic(UnitMeshBuilder b, OpticKind k, float y, float z, GcWeaponModel m)
    {
        switch (k)
        {
            case OpticKind.Iron:
                b.Box(new Vector3(0f, y + 0.02f, z - 0.05f), new Vector3(0.02f, 0.03f, 0.012f), Gun);
                b.Box(new Vector3(0f, y + 0.028f, z - 0.05f), new Vector3(0.012f, 0.01f, 0.014f), UnitPaint.Plain(0.05f, 0.05f, 0.05f));
                m.sight = new Vector3(0f, y + 0.032f, z - 0.09f);
                break;
            case OpticKind.RedDot:
                b.Box(new Vector3(0f, y + 0.012f, z), new Vector3(0.026f, 0.014f, 0.05f), Gun);
                b.Cyl(new Vector3(0f, y + 0.035f, z - 0.02f), new Vector3(0f, y + 0.035f, z + 0.03f), 0.018f, Gun, 10);
                b.Ball(new Vector3(0f, y + 0.035f, z + 0.02f), 0.003f, UnitPaint.Glow(new Color(1f, 0.15f, 0.1f)), 4);
                m.sight = new Vector3(0f, y + 0.035f, z - 0.06f);
                break;
            case OpticKind.Holo:
                b.Box(new Vector3(0f, y + 0.015f, z), new Vector3(0.032f, 0.02f, 0.07f), Gun);
                b.Box(new Vector3(0f, y + 0.045f, z + 0.025f), new Vector3(0.036f, 0.04f, 0.006f), Gun);
                b.Box(new Vector3(0f, y + 0.045f, z - 0.025f), new Vector3(0.036f, 0.04f, 0.006f), Gun);
                b.Box(new Vector3(0f, y + 0.066f, z), new Vector3(0.036f, 0.006f, 0.056f), Gun);
                b.Box(new Vector3(0f, y + 0.045f, z + 0.02f), new Vector3(0.026f, 0.028f, 0.002f), UnitPaint.Glow(new Color(0.2f, 0.6f, 0.4f) * 0.5f));
                m.sight = new Vector3(0f, y + 0.045f, z - 0.07f);
                break;
            case OpticKind.Scope4x:
            case OpticKind.Scope8x:
            {
                bool big = k == OpticKind.Scope8x;
                float len = big ? 0.32f : 0.22f, r = big ? 0.021f : 0.018f, ry = y + 0.04f;
                b.Cyl(new Vector3(0f, ry, z - len * 0.5f), new Vector3(0f, ry, z + len * 0.5f), r, Gun, 10);
                b.Cyl(new Vector3(0f, ry, z + len * 0.35f), new Vector3(0f, ry, z + len * 0.5f + 0.02f), r, Gun, 10, r * (big ? 1.8f : 1.5f));   // objective bell
                b.Cyl(new Vector3(0f, ry, z - len * 0.5f - 0.03f), new Vector3(0f, ry, z - len * 0.35f), r * 1.4f, Gun, 10, r);
                b.Cyl(new Vector3(0f, ry + r, z), new Vector3(0f, ry + r + 0.02f, z), 0.01f, Metal, 6);   // turrets
                b.Cyl(new Vector3(r, ry, z), new Vector3(r + 0.02f, ry, z), 0.01f, Metal, 6);
                for (int s = -1; s <= 1; s += 2) b.Box(new Vector3(0f, y + 0.015f, z + s * len * 0.25f), new Vector3(0.02f, 0.03f, 0.015f), Gun);   // rings
                b.Cyl(new Vector3(0f, ry, z + len * 0.5f + 0.019f), new Vector3(0f, ry, z + len * 0.5f + 0.021f), r * (big ? 1.7f : 1.4f), UnitPaint.Glow(new Color(0.15f, 0.25f, 0.4f)), 10);   // lens glint
                m.sight = new Vector3(0f, ry, z - len * 0.5f - 0.08f);
                break;
            }
        }
    }

    static void Under(UnitMeshBuilder b, UnderKind k, float z)
    {
        switch (k)
        {
            case UnderKind.Grip:
                b.Box(new Vector3(0f, -0.04f, z), new Vector3(0.028f, 0.08f, 0.03f), Poly);
                break;
            case UnderKind.Laser:
                b.Box(new Vector3(0.035f, 0.02f, z), new Vector3(0.025f, 0.025f, 0.06f), Gun);
                b.Ball(new Vector3(0.035f, 0.02f, z + 0.032f), 0.006f, UnitPaint.Glow(new Color(1f, 0.1f, 0.1f)), 4);
                break;
            case UnderKind.Bipod:
                b.Box(new Vector3(0f, -0.005f, z), new Vector3(0.04f, 0.02f, 0.03f), Gun);
                for (int s = -1; s <= 1; s += 2) b.Seg(new Vector3(s * 0.015f, -0.01f, z), new Vector3(s * 0.05f, -0.03f, z + 0.2f), 0.01f, 0.01f, Metal);   // folded forward
                break;
            case UnderKind.Launcher:
                b.Cyl(new Vector3(0f, -0.035f, z - 0.12f), new Vector3(0f, -0.035f, z + 0.12f), 0.025f, Gun, 10);
                b.Box(new Vector3(0f, -0.075f, z - 0.13f), new Vector3(0.022f, 0.05f, 0.03f), Poly);
                b.Cyl(new Vector3(0f, -0.035f, z + 0.12f), new Vector3(0f, -0.035f, z + 0.125f), 0.026f, UnitPaint.Mark(0.6f), 10);
                break;
        }
    }

    // ---- customisation overlays ---------------------------------------------------------------

    static float HeadR(BodyPlan p)
    {
        switch (p)
        {
            case BodyPlan.Avian: return 0.1f;
            case BodyPlan.Reptilian: return 0.14f;
            case BodyPlan.Aquatic: return 0.13f;
            case BodyPlan.Fallback: return 0.18f;
            case BodyPlan.Insectoid: return 0.13f;
            default: return 0.12f;
        }
    }

    /// The helmet variant and visor, in the head frame (origin = head centre, +Z forward).
    public static Mesh Helmet(BodyPlan plan, InfantryKit kit, int variant, Color secondary, Color visor)
    {
        string key = $"Helm|{plan}|{kit}|{variant}|{ColorUtility.ToHtmlStringRGB(secondary)}|{ColorUtility.ToHtmlStringRGB(visor)}";
        if (meshes.TryGetValue(key, out var mesh) && mesh != null) return mesh;
        var b = new UnitMeshBuilder(false);
        float r = HeadR(plan) * (kit == InfantryKit.Powered ? 1.25f : kit == InfantryKit.Heavy ? 1.12f : 1.05f);
        var sec = UnitPaint.Plain(secondary);
        var vis = UnitPaint.Glow(visor);
        // Visor band across the eyes.
        b.Box(new Vector3(0f, r * 0.05f, r * 0.93f), new Vector3(r * 1.3f, r * 0.32f, r * 0.12f), vis);
        b.Box(new Vector3(0f, r * 0.25f, r * 0.9f), new Vector3(r * 1.4f, r * 0.08f, r * 0.14f), sec);
        switch (variant)
        {
            case 1: // crest: a ridge front to back
                b.Seg(new Vector3(0f, r * 0.95f, r * 0.6f), new Vector3(0f, r * 1.05f, -r * 0.7f), r * 0.14f, r * 0.45f, sec, Vector3.right);
                break;
            case 2: // antenna with a glowing tip
                b.Seg(new Vector3(r * 0.55f, r * 0.6f, -r * 0.4f), new Vector3(r * 0.75f, r * 3.2f, -r * 0.9f), 0.008f, 0.008f, UnitPaint.Plain(0.2f, 0.2f, 0.2f));
                b.Ball(new Vector3(r * 0.75f, r * 3.2f, -r * 0.9f), 0.014f, vis, 6);
                b.Box(new Vector3(r * 0.85f, r * 0.2f, 0f), new Vector3(r * 0.25f, r * 0.5f, r * 0.6f), sec);   // ear unit
                break;
            case 3: // swept fin
                b.Card(new Vector3(0f, r * 0.9f, r * 0.4f), new Vector3(0f, r * 1.6f, -r * 1.3f), new Vector3(0f, r * 0.7f, -r * 1.2f), new Vector3(0f, r * 0.7f, r * 0.2f), sec);
                break;
            case 4: // horns
                for (int s = -1; s <= 1; s += 2)
                    b.Cone(new Vector3(s * r * 0.7f, r * 0.55f, r * 0.1f), new Vector3(s * r * 1.5f, r * 1.4f, -r * 0.3f), r * 0.22f, sec, 6);
                break;
        }
        mesh = b.ToMesh(key);
        meshes[key] = mesh;
        return mesh;
    }

    /// A shoulder emblem plate, in the left-shoulder frame.
    public static Mesh Emblem(int emblem, InfantryKit kit, Color secondary, Color primary)
    {
        string key = $"Emb|{emblem}|{kit}|{ColorUtility.ToHtmlStringRGB(secondary)}|{ColorUtility.ToHtmlStringRGB(primary)}";
        if (meshes.TryGetValue(key, out var mesh) && mesh != null) return mesh;
        var b = new UnitMeshBuilder(false);
        float k = kit == InfantryKit.Powered ? 1.6f : kit == InfantryKit.Heavy ? 1.25f : 1f;
        float x = -0.09f * k, s = 0.07f * k;
        var ink = UnitPaint.Plain(secondary);
        var bg = UnitPaint.Plain(primary * 0.6f);
        if (emblem > 0)
        {
            b.Box(new Vector3(x, -0.06f * k, 0f), new Vector3(0.008f, s * 1.3f, s * 1.3f), bg);
            float px = x - 0.006f;
            Vector3 c = new Vector3(px, -0.06f * k, 0f);
            void Bar(Vector3 a, Vector3 bb, float w) => b.Seg(c + a, c + bb, 0.004f, w, ink, Vector3.right);
            switch (emblem)
            {
                case 1: // chevron
                    Bar(new Vector3(0, s * 0.3f, -s * 0.4f), new Vector3(0, -s * 0.2f, 0), s * 0.18f);
                    Bar(new Vector3(0, -s * 0.2f, 0), new Vector3(0, s * 0.3f, s * 0.4f), s * 0.18f);
                    break;
                case 2: // star: three crossed bars
                    for (int i = 0; i < 3; i++)
                    {
                        float a = i * Mathf.PI / 3f;
                        Vector3 d = new Vector3(0, Mathf.Sin(a), Mathf.Cos(a)) * s * 0.5f;
                        Bar(-d, d, s * 0.14f);
                    }
                    break;
                case 3: // comet: a ball and a tail
                    b.Ball(c + new Vector3(0, s * 0.2f, s * 0.2f), s * 0.18f, ink, 6);
                    Bar(new Vector3(0, s * 0.1f, s * 0.05f), new Vector3(0, -s * 0.45f, -s * 0.45f), s * 0.12f);
                    break;
                case 4: // trident
                    Bar(new Vector3(0, -s * 0.5f, 0), new Vector3(0, s * 0.5f, 0), s * 0.1f);
                    Bar(new Vector3(0, s * 0.1f, -s * 0.3f), new Vector3(0, s * 0.1f, s * 0.3f), s * 0.1f);
                    Bar(new Vector3(0, s * 0.1f, -s * 0.3f), new Vector3(0, s * 0.45f, -s * 0.3f), s * 0.1f);
                    Bar(new Vector3(0, s * 0.1f, s * 0.3f), new Vector3(0, s * 0.45f, s * 0.3f), s * 0.1f);
                    break;
                default: // ring
                    for (int i = 0; i < 8; i++)
                    {
                        float a0 = i * Mathf.PI / 4f, a1 = (i + 1) * Mathf.PI / 4f;
                        Bar(new Vector3(0, Mathf.Sin(a0), Mathf.Cos(a0)) * s * 0.42f, new Vector3(0, Mathf.Sin(a1), Mathf.Cos(a1)) * s * 0.42f, s * 0.1f);
                    }
                    break;
            }
        }
        else b.Box(new Vector3(x, -0.06f * k, 0f), new Vector3(0.001f, 0.001f, 0.001f), bg);
        mesh = b.ToMesh(key);
        meshes[key] = mesh;
        return mesh;
    }

    // ---- deployables and props ----------------------------------------------------------------

    static Mesh Cached(string key, System.Action<UnitMeshBuilder> draw)
    {
        if (meshes.TryGetValue(key, out var mesh) && mesh != null) return mesh;
        var b = new UnitMeshBuilder(false);
        draw(b);
        mesh = b.ToMesh(key);
        meshes[key] = mesh;
        return mesh;
    }

    public static Mesh SentryBase() => Cached("SentryBase", b =>
    {
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.PI * 2f / 3f;
            b.Seg(new Vector3(0, 0.6f, 0), new Vector3(Mathf.Sin(a) * 0.65f, 0.02f, Mathf.Cos(a) * 0.65f), 0.05f, 0.05f, Metal);
            b.Box(new Vector3(Mathf.Sin(a) * 0.65f, 0.02f, Mathf.Cos(a) * 0.65f), new Vector3(0.12f, 0.04f, 0.12f), Gun);
        }
        b.Cyl(new Vector3(0, 0.5f, 0), new Vector3(0, 0.75f, 0), 0.14f, Gun, 10);
        b.Cyl(new Vector3(0, 0.62f, 0), new Vector3(0, 0.66f, 0), 0.16f, UnitPaint.Mark(0.6f), 10);
    });

    /// The sentry head (yaw pivot at its origin; guns along +Z). variant 0 MG, 1 rocket, 2 flak.
    public static Mesh SentryHead(int variant) => Cached("SentryHead" + variant, b =>
    {
        b.Box(new Vector3(0, 0.12f, -0.05f), new Vector3(0.36f, 0.26f, 0.44f), UnitPaint.Mark(0.55f));
        b.Box(new Vector3(0, 0.2f, 0.18f), new Vector3(0.2f, 0.08f, 0.06f), Gun);
        b.Box(new Vector3(0, 0.2f, 0.215f), new Vector3(0.14f, 0.04f, 0.01f), UnitPaint.Glow(new Color(1f, 0.25f, 0.15f)));   // sensor eye
        b.Box(new Vector3(0.2f, 0.1f, -0.15f), new Vector3(0.05f, 0.14f, 0.2f), Gun);
        if (variant == 0)
        {
            b.Cyl(new Vector3(0.06f, 0.08f, 0.15f), new Vector3(0.06f, 0.08f, 0.85f), 0.022f, Gun, 8);
            b.Cyl(new Vector3(0.06f, 0.08f, 0.15f), new Vector3(0.06f, 0.08f, 0.5f), 0.04f, Metal, 8);
            b.Box(new Vector3(-0.22f, 0.05f, 0f), new Vector3(0.1f, 0.18f, 0.22f), Gun);   // ammo can
        }
        else if (variant == 1)
        {
            for (int x = -1; x <= 1; x += 2)
                for (int y = 0; y < 2; y++)
                    b.Cyl(new Vector3(x * 0.26f, 0.06f + y * 0.13f, -0.2f), new Vector3(x * 0.26f, 0.06f + y * 0.13f, 0.45f), 0.06f, UnitPaint.Plain(0.3f, 0.33f, 0.28f), 8);
        }
        else
        {
            for (int x = -1; x <= 1; x += 2)
            {
                b.Cyl(new Vector3(x * 0.1f, 0.12f, 0.15f), new Vector3(x * 0.1f, 0.12f, 1.05f), 0.03f, Gun, 8);
                b.Cyl(new Vector3(x * 0.1f, 0.12f, 0.9f), new Vector3(x * 0.1f, 0.12f, 1.05f), 0.045f, Metal, 8);
            }
            b.Cyl(new Vector3(0, 0.3f, -0.2f), new Vector3(0, 0.36f, -0.2f), 0.15f, Metal, 10);   // radar dish
        }
    });

    public static Mesh ShieldEmitter() => Cached("ShieldEmitter", b =>
    {
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(s * 3f, 0.6f, 0f), new Vector3(0.18f, 1.2f, 0.18f), Gun);
            b.Box(new Vector3(s * 3f, 1.25f, 0f), new Vector3(0.24f, 0.1f, 0.24f), UnitPaint.Mark(0.6f));
            b.Box(new Vector3(s * 3f, 0.6f, 0.095f), new Vector3(0.08f, 0.9f, 0.01f), UnitPaint.Glow(new Color(0.3f, 0.7f, 1f)));
        }
        b.Box(new Vector3(0f, 0.05f, 0f), new Vector3(6.2f, 0.1f, 0.25f), Metal);
    });

    /// The shield's field: a curved translucent-looking sheet (glow colour, drawn bright).
    public static Mesh ShieldSheet() => Cached("ShieldSheet", b =>
    {
        var g = UnitPaint.Glow(new Color(0.15f, 0.45f, 0.8f));
        for (int i = 0; i < 6; i++)
        {
            float x0 = -3f + i, x1 = x0 + 1f;
            float z0 = 0.25f * Mathf.Cos(x0 / 3f * 1.3f), z1 = 0.25f * Mathf.Cos(x1 / 3f * 1.3f);
            b.Card(new Vector3(x0, 0.1f, z0), new Vector3(x0, 2.6f, z0), new Vector3(x1, 2.6f, z1), new Vector3(x1, 0.1f, z1), g);
        }
    });

    public static Mesh MineMesh(bool antiVehicle) => Cached("Mine" + antiVehicle, b =>
    {
        float r = antiVehicle ? 0.3f : 0.16f;
        b.Cyl(Vector3.zero, new Vector3(0, antiVehicle ? 0.1f : 0.06f, 0), r, UnitPaint.Plain(0.22f, 0.26f, 0.2f), 10, r * 0.85f);
        b.Cyl(new Vector3(0, antiVehicle ? 0.1f : 0.06f, 0), new Vector3(0, antiVehicle ? 0.13f : 0.08f, 0), r * 0.3f, Metal, 8);
        b.Ball(new Vector3(r * 0.6f, 0.07f, 0), 0.015f, UnitPaint.Glow(new Color(1f, 0.15f, 0.1f)), 4);
    });

    public static Mesh DroneMesh() => Cached("Drone", b =>
    {
        b.Sphere(Vector3.zero, new Vector3(0.22f, 0.1f, 0.3f), UnitPaint.Mark(0.55f), 10);
        b.Ball(new Vector3(0, -0.05f, 0.22f), 0.06f, UnitPaint.Glow(new Color(0.3f, 1f, 0.5f)), 8);
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.PI * 0.25f + i * Mathf.PI * 0.5f;
            Vector3 p = new Vector3(Mathf.Sin(a) * 0.42f, 0.04f, Mathf.Cos(a) * 0.42f);
            b.Seg(Vector3.zero, p, 0.03f, 0.03f, Gun);
            b.Cyl(p, p + Vector3.up * 0.03f, 0.16f, UnitPaint.Plain(0.3f, 0.3f, 0.32f), 10);
        }
    });

    public static Mesh CrateMesh(bool medical) => Cached("Crate" + medical, b =>
    {
        var body = medical ? UnitPaint.Plain(0.85f, 0.85f, 0.82f) : UnitPaint.Plain(0.28f, 0.33f, 0.24f);
        b.Box(new Vector3(0, 0.3f, 0), new Vector3(0.9f, 0.6f, 0.55f), body);
        b.Box(new Vector3(0, 0.61f, 0), new Vector3(0.94f, 0.04f, 0.59f), Gun);
        for (int s = -1; s <= 1; s += 2) b.Box(new Vector3(s * 0.46f, 0.42f, 0), new Vector3(0.04f, 0.06f, 0.25f), Metal);   // handles
        var mark = medical ? UnitPaint.Plain(0.85f, 0.12f, 0.1f) : UnitPaint.Plain(0.9f, 0.75f, 0.2f);
        if (medical)
        {
            b.Box(new Vector3(0, 0.35f, 0.28f), new Vector3(0.3f, 0.09f, 0.01f), mark);
            b.Box(new Vector3(0, 0.35f, 0.28f), new Vector3(0.09f, 0.3f, 0.01f), mark);
        }
        else
            for (int i = 0; i < 3; i++) b.Box(new Vector3(-0.2f + i * 0.2f, 0.35f, 0.28f), new Vector3(0.06f, 0.2f, 0.01f), mark);
        b.Box(new Vector3(0, 0.65f, 0), new Vector3(0.12f, 0.06f, 0.12f), UnitPaint.Glow(medical ? new Color(1f, 0.3f, 0.3f) : new Color(1f, 0.8f, 0.3f)));
    });

    public static Mesh BeaconMesh() => Cached("Beacon", b =>
    {
        b.Cyl(Vector3.zero, new Vector3(0, 0.28f, 0), 0.05f, Gun, 8);
        b.Cyl(new Vector3(0, 0.1f, 0), new Vector3(0, 0.16f, 0), 0.055f, UnitPaint.Mark(0.7f), 8);
        b.Ball(new Vector3(0, 0.3f, 0), 0.04f, UnitPaint.Glow(new Color(1f, 0.25f, 0.2f)), 6);
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.PI * 2f / 3f;
            b.Seg(new Vector3(0, 0.05f, 0), new Vector3(Mathf.Sin(a) * 0.12f, -0.03f, Mathf.Cos(a) * 0.12f), 0.015f, 0.015f, Metal);
        }
    });

    public static Mesh ProjectileMesh(GcModel kind, bool energy) => Cached($"Proj{kind}{energy}", b =>
    {
        if (energy) { b.Sphere(Vector3.zero, new Vector3(0.06f, 0.06f, 0.18f), UnitPaint.Glow(new Color(0.4f, 1f, 1.4f)), 8); return; }
        switch (kind)
        {
            case GcModel.Rocket:
                b.Cyl(new Vector3(0, 0, -0.35f), new Vector3(0, 0, 0.25f), 0.05f, UnitPaint.Plain(0.4f, 0.42f, 0.38f), 8);
                b.Cone(new Vector3(0, 0, 0.25f), new Vector3(0, 0, 0.42f), 0.05f, UnitPaint.Mark(0.6f), 8);
                for (int i = 0; i < 4; i++) b.Box(new Vector3(0, 0, -0.3f), new Vector3(0.2f, 0.01f, 0.1f), Quaternion.Euler(0, 0, i * 45f), Gun);
                b.Ball(new Vector3(0, 0, -0.38f), 0.05f, UnitPaint.Glow(new Color(1f, 0.6f, 0.2f)), 6);
                break;
            case GcModel.Thumper:
                b.Cyl(new Vector3(0, 0, -0.05f), new Vector3(0, 0, 0.05f), 0.02f, Brass, 8);
                b.Sphere(new Vector3(0, 0, 0.05f), new Vector3(0.02f, 0.02f, 0.03f), UnitPaint.Plain(0.3f, 0.35f, 0.25f), 6);
                break;
            default:
                b.Cyl(new Vector3(0, 0, -0.6f), new Vector3(0, 0, 0.6f), 0.16f, Metal, 8);
                b.Cone(new Vector3(0, 0, 0.6f), new Vector3(0, 0, 1.1f), 0.16f, Gun, 8);
                break;
        }
    });

    /// MG nest: a ring of sandbags (static part) for the static turret.
    public static Mesh SandbagRing(float radius, float arcDeg) => Cached($"Sandbags{radius}{arcDeg}", b =>
    {
        var bag = UnitPaint.Plain(0.55f, 0.5f, 0.36f);
        int n = Mathf.CeilToInt(radius * arcDeg * Mathf.Deg2Rad / 0.55f);
        for (int row = 0; row < 3; row++)
            for (int i = 0; i < n; i++)
            {
                float a = (-arcDeg * 0.5f + (i + (row % 2) * 0.5f) * arcDeg / n) * Mathf.Deg2Rad;
                Vector3 p = new Vector3(Mathf.Sin(a) * radius, 0.14f + row * 0.24f, Mathf.Cos(a) * radius);
                b.Sphere(p, new Vector3(0.3f, 0.13f, 0.2f), UnitPaint.Dark(bag, 0.85f + 0.15f * ((i + row) % 3) / 2f), 6, Quaternion.Euler(0, a * Mathf.Rad2Deg, 0));
            }
    });

    /// A heavy MG on a pintle: yaw part (origin = pivot) and the gun along +Z.
    public static Mesh HeavyMg() => Cached("HeavyMg", b =>
    {
        b.Cyl(new Vector3(0, -0.9f, 0), new Vector3(0, 0f, 0), 0.05f, Metal, 8);
        b.Box(new Vector3(0, 0.05f, 0.1f), new Vector3(0.16f, 0.16f, 0.7f), Gun);
        b.Cyl(new Vector3(0, 0.07f, 0.45f), new Vector3(0, 0.07f, 1.35f), 0.028f, Gun, 8);
        b.Cyl(new Vector3(0, 0.07f, 0.45f), new Vector3(0, 0.07f, 0.95f), 0.05f, Metal, 8);
        b.Box(new Vector3(-0.16f, 0.02f, 0.05f), new Vector3(0.14f, 0.18f, 0.24f), UnitPaint.Mark(0.5f));
        b.Box(new Vector3(0, 0.25f, -0.05f), new Vector3(0.5f, 0.35f, 0.03f), Quaternion.Euler(-8f, 0, 0), UnitPaint.Plain(0.3f, 0.32f, 0.28f));   // gun shield
        for (int s = -1; s <= 1; s += 2) b.Seg(new Vector3(s * 0.08f, 0f, -0.25f), new Vector3(s * 0.14f, -0.05f, -0.45f), 0.03f, 0.03f, Gun);   // spade grips
    });

    public static Mesh FlakGun() => Cached("FlakGun", b =>
    {
        b.Box(new Vector3(0, 0.25f, 0), new Vector3(1.2f, 0.5f, 1.0f), UnitPaint.Mark(0.5f));
        b.Box(new Vector3(-0.75f, 0.35f, -0.2f), new Vector3(0.3f, 0.5f, 0.5f), Gun);   // gunner seat box
        for (int s = -1; s <= 1; s += 2)
        {
            b.Cyl(new Vector3(s * 0.32f, 0.45f, 0.2f), new Vector3(s * 0.32f, 0.45f, 2.6f), 0.06f, Gun, 8);
            b.Cyl(new Vector3(s * 0.32f, 0.45f, 2.4f), new Vector3(s * 0.32f, 0.45f, 2.7f), 0.085f, Metal, 8);
            b.Box(new Vector3(s * 0.32f, 0.75f, -0.1f), new Vector3(0.2f, 0.3f, 0.4f), Metal);   // ammo racks
        }
    });

    public static Mesh FlakBase() => Cached("FlakBase", b =>
    {
        b.Cyl(Vector3.zero, new Vector3(0, 0.5f, 0), 1.4f, UnitPaint.Plain(0.4f, 0.4f, 0.38f), 12, 1.2f);
        b.Cyl(new Vector3(0, 0.5f, 0), new Vector3(0, 0.8f, 0), 0.5f, Gun, 10);
    });

}
