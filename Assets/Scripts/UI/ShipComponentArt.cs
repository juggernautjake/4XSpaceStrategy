using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// SHIP COMPONENT ART — the ship designer's tile pixel art, drawn in code (2026-12-09)
//
// Every component has TWO 24x24 tiles, the Star Ruler 2 way:
//   PRIMARY — the system's main image: the gun turret, the drive nozzle, the reactor core, the bridge
//             consoles. One per painted system, on its primary tile.
//   FILLER  — a repeatable texture for the rest of the system's tiles: ammunition feeds behind a gun,
//             fuel tanks behind a drive, conduits round a reactor, crates in a bay, plating for armour.
// The primary is drawn ON TOP of the filler, so the main image sits on its own system's texture.
//
// Drawn in code (no PNGs) because there are ~45 components and a new one should get art the moment it
// is added to ShipComponents: the drawing goes by kind and weapon family, with a few per-id touches.
// Colour is per kind (per family for weapons), so a system reads at a glance even at 20 px.
//
// Bow is to the RIGHT of the designer canvas, stern to the left: barrels point right, nozzles left.
// The Hull Frame (ShipDesign.FrameId) is drawn as armour in a duller grey.
// Walls between DIFFERENT systems are not part of the art — the designer draws them, since they depend
// on the neighbours — so a filler tile tiles seamlessly inside one system bar a faint bevel per tile.
// ============================================================================================
public static class ShipComponentArt
{
    public const int Size = 24;
    static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

    // ---- Public API ----------------------------------------------------------------------------

    /// The system's colour: per kind, and per family for weapons.
    public static Color Colour(ComponentDef c)
    {
        if (c == null) return new Color(0.5f, 0.5f, 0.5f);
        if (c.id == ShipDesign.FrameId) return new Color(0.40f, 0.44f, 0.50f);   // bare structure: duller than any plating
        switch (c.kind)
        {
            case ComponentKind.Weapon:
                switch (c.family)
                {
                    case WeaponFamily.Kinetic: return new Color(1.00f, 0.78f, 0.30f);
                    case WeaponFamily.Energy: return new Color(1.00f, 0.42f, 0.82f);
                    case WeaponFamily.Explosive: return new Color(1.00f, 0.42f, 0.35f);
                    case WeaponFamily.Hangar: return new Color(0.45f, 0.88f, 0.76f);
                    case WeaponFamily.PlanetBuster: return new Color(0.92f, 0.22f, 0.40f);
                    case WeaponFamily.Bombard: return new Color(0.95f, 0.60f, 0.25f);
                    default: return new Color(1.00f, 0.45f, 0.38f);
                }
            case ComponentKind.PointDefense: return new Color(1.00f, 0.69f, 0.44f);
            case ComponentKind.Power: return new Color(1.00f, 0.91f, 0.45f);
            case ComponentKind.Thruster: return new Color(1.00f, 0.56f, 0.24f);
            case ComponentKind.Armor: return new Color(0.64f, 0.71f, 0.80f);
            case ComponentKind.Shield: return new Color(0.40f, 0.78f, 1.00f);
            case ComponentKind.Sensor: return new Color(0.45f, 0.95f, 0.70f);
            case ComponentKind.Bay: return new Color(0.78f, 0.60f, 0.40f);
            case ComponentKind.Command: return new Color(0.78f, 0.60f, 1.00f);
            default: return new Color(0.58f, 0.52f, 0.92f);
        }
    }

    public static string Hex(ComponentDef c) => ColorUtility.ToHtmlStringRGB(Colour(c));

    public static Texture2D Primary(ComponentDef c) => Get(c, true);
    public static Texture2D Filler(ComponentDef c) => Get(c, false);

    static Texture2D Get(ComponentDef c, bool primary)
    {
        if (c == null) return null;
        string key = c.id + (primary ? ":p" : ":f");
        if (cache.TryGetValue(key, out var tex) && tex != null) return tex;
        var px = new Pix(Size, Size);
        var col = Colour(c);
        DrawFiller(px, c, col);
        if (primary) DrawPrimary(px, c, col);
        tex = px.Tex("ShipArt_" + key);
        cache[key] = tex;
        return tex;
    }

    // ---- Colour helpers ------------------------------------------------------------------------

    /// The colour at brightness k (0 black .. 1 itself).
    static Color32 K(Color c, float k) => new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), 1f);
    /// The colour lifted toward white by t (glows, highlights).
    static Color32 Lit(Color c, float t) => Color.Lerp(c, Color.white, t);
    static readonly Color32 Ink = new Color32(14, 18, 24, 255);
    static readonly Color32 Screen = new Color32(10, 26, 36, 255);
    static readonly Color32 Hazard = new Color32(240, 200, 60, 255);

    // ---- Filler: the system's sub-grid texture -------------------------------------------------

    static void DrawFiller(Pix p, ComponentDef c, Color col)
    {
        p.Fill(K(col, 0.40f));
        switch (c.kind)
        {
            case ComponentKind.Weapon:
                // Ammunition feed / gun deck: two rails with rounds between them.
                p.Rect(1, 6, 22, 2, K(col, 0.25f)); p.Rect(1, 16, 22, 2, K(col, 0.25f));
                for (int x = 3; x < 22; x += 5) { p.Rect(x, 9, 3, 6, K(col, 0.80f)); p.Rect(x, 9, 3, 1, Lit(col, 0.4f)); }
                break;
            case ComponentKind.PointDefense:
                for (int y = 4; y < 22; y += 6) for (int x = 4; x < 22; x += 6) { p.Rect(x, y, 3, 3, K(col, 0.75f)); p.Set(x, y, Lit(col, 0.5f)); }
                break;
            case ComponentKind.Power:
                // Power conduits with glowing couplings.
                p.Rect(1, 6, 22, 3, K(col, 0.22f)); p.Rect(1, 15, 22, 3, K(col, 0.22f)); p.Rect(10, 1, 3, 22, K(col, 0.22f));
                p.HLine(1, 22, 7, K(col, 0.70f)); p.HLine(1, 22, 16, K(col, 0.70f)); p.VLine(11, 1, 22, K(col, 0.70f));
                p.Rect(10, 6, 3, 3, Lit(col, 0.6f)); p.Rect(10, 15, 3, 3, Lit(col, 0.6f));
                break;
            case ComponentKind.Thruster:
                // Propellant tanks, banded.
                for (int t = 0; t < 2; t++)
                {
                    int x0 = 3 + t * 10;
                    p.Rect(x0, 3, 8, 18, K(col, 0.62f));
                    p.VLine(x0 + 1, 4, 19, K(col, 0.90f));
                    p.VLine(x0 + 7, 4, 19, K(col, 0.35f));
                    p.HLine(x0, x0 + 7, 8, K(col, 0.30f)); p.HLine(x0, x0 + 7, 15, K(col, 0.30f));
                }
                break;
            case ComponentKind.Armor:
                // Plating: two plates on a seam, riveted.
                p.Rect(2, 2, 20, 20, K(col, 0.58f));
                p.HLine(2, 21, 11, K(col, 0.28f)); p.HLine(2, 21, 12, K(col, 0.75f));
                foreach (var r in new[] { new Vector2Int(4, 4), new Vector2Int(19, 4), new Vector2Int(4, 9), new Vector2Int(19, 9),
                                          new Vector2Int(4, 14), new Vector2Int(19, 14), new Vector2Int(4, 19), new Vector2Int(19, 19) })
                    p.Set(r.x, r.y, K(col, 1.0f));
                break;
            case ComponentKind.Shield:
                // Emitter lattice.
                for (int k = -24; k < 24; k += 6) { p.Line(k, 0, k + 23, 23, K(col, 0.62f)); p.Line(k + 23, 0, k, 23, K(col, 0.62f)); }
                break;
            case ComponentKind.Sensor:
                // Circuit traces between nodes.
                p.HLine(2, 10, 5, K(col, 0.75f)); p.VLine(10, 5, 14, K(col, 0.75f)); p.HLine(10, 21, 14, K(col, 0.75f));
                p.VLine(16, 14, 21, K(col, 0.75f)); p.HLine(3, 7, 19, K(col, 0.75f)); p.VLine(7, 9, 19, K(col, 0.75f));
                p.Rect(9, 4, 3, 3, Lit(col, 0.5f)); p.Rect(15, 19, 3, 3, Lit(col, 0.5f)); p.Rect(6, 8, 3, 3, Lit(col, 0.5f));
                break;
            case ComponentKind.Bay:
                // Supply crates, cross-braced.
                foreach (var o in new[] { new Vector2Int(2, 2), new Vector2Int(13, 2), new Vector2Int(2, 13), new Vector2Int(13, 13) })
                {
                    p.Rect(o.x, o.y, 9, 9, K(col, 0.78f));
                    p.Frame(o.x, o.y, 9, 9, K(col, 0.32f));
                    p.Line(o.x, o.y, o.x + 8, o.y + 8, K(col, 0.45f));
                    p.Line(o.x + 8, o.y, o.x, o.y + 8, K(col, 0.45f));
                }
                break;
            case ComponentKind.Command:
                // Wall of small monitors over a control strip.
                for (int i = 0; i < 2; i++)
                {
                    int x0 = 3 + i * 10;
                    p.Rect(x0, 3, 8, 7, K(col, 0.75f)); p.Rect(x0 + 1, 4, 6, 5, Screen);
                    p.HLine(x0 + 2, x0 + 5, 5, Lit(col, 0.3f)); p.HLine(x0 + 2, x0 + 4, 7, new Color32(90, 230, 140, 255));
                }
                p.Rect(2, 14, 20, 6, K(col, 0.60f)); p.HLine(2, 21, 14, Lit(col, 0.3f));
                for (int x = 4; x < 21; x += 3) p.Set(x, 17, x % 2 == 0 ? new Color32(240, 90, 80, 255) : new Color32(90, 230, 140, 255));
                break;
            default:
                p.Fill(K(col, 0.22f));
                foreach (var s in new[] { new Vector2Int(5, 6), new Vector2Int(16, 4), new Vector2Int(11, 13), new Vector2Int(19, 18), new Vector2Int(4, 19) })
                    p.Set(s.x, s.y, Lit(col, 0.6f));
                break;
        }
        // A faint bevel per tile: the metal frame look, much weaker than the walls between systems.
        p.HLine(0, Size - 1, 0, K(col, 0.62f)); p.VLine(0, 0, Size - 1, K(col, 0.62f));
        p.HLine(0, Size - 1, Size - 1, K(col, 0.22f)); p.VLine(Size - 1, 0, Size - 1, K(col, 0.22f));
    }

    // ---- Primary: the system's main image ------------------------------------------------------

    static void DrawPrimary(Pix p, ComponentDef c, Color col)
    {
        switch (c.kind)
        {
            case ComponentKind.Weapon: Weapon(p, c, col); break;
            case ComponentKind.PointDefense:
                p.Disc(11, 13, 5, K(col, 0.75f)); p.Ring(11, 13, 5, Ink);
                p.Line(13, 10, 20, 3, Lit(col, 0.3f)); p.Line(14, 11, 21, 4, Lit(col, 0.3f));
                p.Line(13, 11, 20, 4, K(col, 0.5f));
                p.Disc(11, 13, 2, Lit(col, 0.5f));
                break;
            case ComponentKind.Power:
                // Reactor core: shielded rings round a white-hot heart, conduits out to the sides.
                p.Rect(0, 11, 4, 3, Lit(col, 0.3f)); p.Rect(20, 11, 4, 3, Lit(col, 0.3f));
                p.Rect(11, 0, 3, 4, Lit(col, 0.3f)); p.Rect(11, 20, 3, 4, Lit(col, 0.3f));
                p.Disc(12, 12, 9, K(col, 0.30f)); p.Disc(12, 12, 8, K(col, 0.55f));
                p.Ring(12, 12, 6, K(col, 0.90f)); p.Disc(12, 12, 4, Lit(col, 0.5f));
                p.Disc(12, 12, 2, new Color32(255, 255, 240, 255));
                break;
            case ComponentKind.Thruster: Nozzle(p, c, col); break;
            case ComponentKind.Armor:
                // A heavy plate with a chevron.
                p.Rect(2, 2, 20, 20, K(col, 0.72f)); p.Frame(2, 2, 20, 20, K(col, 0.30f));
                p.Line(6, 8, 11, 13, Lit(col, 0.4f)); p.Line(12, 13, 17, 8, Lit(col, 0.4f));
                p.Line(6, 12, 11, 17, Lit(col, 0.4f)); p.Line(12, 17, 17, 12, Lit(col, 0.4f));
                p.Set(4, 4, Ink); p.Set(19, 4, Ink); p.Set(4, 19, Ink); p.Set(19, 19, Ink);
                break;
            case ComponentKind.Shield:
                // Emitter dome with its field rings.
                p.Rect(5, 19, 14, 3, K(col, 0.45f));
                p.Ring(12, 13, 10, K(col, 0.55f)); p.Ring(12, 13, 7, K(col, 0.80f));
                p.Disc(12, 13, 4, Lit(col, 0.45f)); p.Disc(11, 12, 1, new Color32(240, 250, 255, 255));
                break;
            case ComponentKind.Sensor:
                // A dish on its feed arm.
                bool deep = c.sensor >= 50f;
                int r = deep ? 8 : 6;
                p.Disc(10, 14, r, K(col, 0.78f)); p.Ring(10, 14, r, K(col, 0.32f)); p.Disc(10, 14, r - 3, K(col, 0.55f));
                p.Line(10, 14, 19, 5, Lit(col, 0.4f)); p.Disc(19, 5, 2, Lit(col, 0.7f));
                if (deep) p.Ring(10, 14, r - 5, K(col, 0.9f));
                break;
            case ComponentKind.Bay: Bay(p, c, col); break;
            case ComponentKind.Command:
                // The bridge: three monitors over a console desk, and the captain's chair.
                p.Rect(1, 1, 22, 10, K(col, 0.30f));
                p.Rect(1, 2, 7, 7, K(col, 0.85f)); p.Rect(2, 3, 5, 5, Screen);
                p.Rect(8, 1, 8, 9, K(col, 0.85f)); p.Rect(9, 2, 6, 7, Screen);
                p.Rect(16, 2, 7, 7, K(col, 0.85f)); p.Rect(17, 3, 5, 5, Screen);
                p.HLine(3, 5, 4, new Color32(90, 230, 140, 255)); p.HLine(3, 4, 6, new Color32(90, 230, 140, 255));
                p.Ring(12, 5, 2, Lit(col, 0.4f)); p.Set(12, 5, new Color32(240, 90, 80, 255));
                p.Line(18, 7, 21, 4, new Color32(255, 200, 90, 255));
                p.Rect(1, 12, 22, 5, K(col, 0.62f)); p.HLine(1, 22, 12, Lit(col, 0.35f));
                for (int x = 3; x < 22; x += 3) p.Set(x, 14, x % 2 == 0 ? new Color32(240, 90, 80, 255) : new Color32(90, 230, 140, 255));
                p.Disc(12, 20, 3, K(col, 0.30f)); p.Disc(12, 20, 1, K(col, 0.60f));
                break;
            default:
                // A phase lens.
                p.Disc(12, 12, 8, Ink); p.Ring(12, 12, 8, K(col, 0.85f)); p.Ring(12, 12, 5, K(col, 0.55f));
                p.Set(9, 9, Lit(col, 0.8f)); p.Set(15, 14, Lit(col, 0.6f)); p.Set(12, 12, Lit(col, 0.9f));
                break;
        }
    }

    static void Weapon(Pix p, ComponentDef c, Color col)
    {
        var barrel = K(col, 0.85f);
        var hi = Lit(col, 0.35f);
        if (c.spinal)
        {
            // The keel gun: a breech block and a barrel running out through the bow.
            p.Rect(1, 5, 9, 14, K(col, 0.55f)); p.Frame(1, 5, 9, 14, Ink);
            p.Rect(8, 9, 16, 6, barrel); p.HLine(8, 23, 10, hi); p.HLine(8, 23, 14, K(col, 0.45f));
            p.Rect(20, 8, 4, 8, K(col, 0.95f));
            if (c.family == WeaponFamily.Energy || c.family == WeaponFamily.PlanetBuster) p.Rect(22, 10, 2, 4, new Color32(255, 250, 240, 255));
            return;
        }
        switch (c.family)
        {
            case WeaponFamily.Hangar:
                // A launch door with hazard stripes and a launch arrow.
                p.Rect(3, 3, 18, 18, Ink); p.Frame(3, 3, 18, 18, hi);
                for (int x = 4; x < 20; x += 4) { p.Rect(x, 4, 2, 2, Hazard); p.Rect(x, 18, 2, 2, Hazard); }
                p.Line(8, 8, 15, 12, hi); p.Line(15, 12, 8, 16, hi);
                return;
            case WeaponFamily.Bombard:
                p.Disc(9, 12, 7, K(col, 0.65f)); p.Ring(9, 12, 7, Ink);
                p.Rect(13, 7, 9, 10, barrel); p.Frame(13, 7, 9, 10, Ink); p.Rect(21, 9, 2, 6, Ink);
                p.Disc(9, 12, 2, hi);
                return;
            case WeaponFamily.Explosive:
                if (c.id == "torpedo")
                {
                    p.Rect(2, 6, 7, 12, K(col, 0.55f)); p.Frame(2, 6, 7, 12, Ink);
                    p.Rect(6, 8, 17, 8, barrel); p.HLine(6, 22, 9, hi);
                    p.Disc(20, 12, 3, Ink);
                }
                else
                {
                    // A missile pod: four tubes, warheads showing.
                    p.Rect(3, 3, 18, 18, K(col, 0.68f)); p.Frame(3, 3, 18, 18, Ink);
                    foreach (var t in new[] { new Vector2Int(8, 8), new Vector2Int(16, 8), new Vector2Int(8, 16), new Vector2Int(16, 16) })
                    { p.Disc(t.x, t.y, 3, Ink); p.Disc(t.x, t.y, 1, hi); }
                }
                return;
        }
        // Gun turrets (kinetic, energy, planet weapons that aren't spinal): a round mount and barrels.
        p.Disc(9, 12, 7, K(col, 0.70f)); p.Ring(9, 12, 7, Ink); p.Disc(9, 12, 3, K(col, 0.90f));
        if (c.family == WeaponFamily.Energy)
        {
            p.Rect(14, 10, 8, 4, barrel); p.HLine(14, 21, 10, hi);
            if (c.vsShields > 1f) { p.VLine(16, 9, 14, Ink); p.VLine(19, 9, 14, Ink); }   // ion coils
            p.Rect(21, 9, 3, 6, new Color32(255, 245, 255, 255));
            p.Disc(9, 12, 1, new Color32(255, 245, 255, 255));
        }
        else if (c.family == WeaponFamily.PlanetBuster)
        {
            p.Rect(14, 9, 10, 6, barrel); p.Disc(9, 12, 2, new Color32(255, 230, 230, 255));
        }
        else if (c.id == "railgun")
        {
            p.Rect(13, 8, 11, 2, barrel); p.Rect(13, 14, 11, 2, barrel);
            p.HLine(13, 23, 11, Lit(col, 0.7f)); p.HLine(13, 23, 12, Lit(col, 0.7f));
        }
        else
        {
            // Autocannon: twin short barrels with muzzle brakes.
            p.Rect(14, 9, 8, 2, barrel); p.Rect(14, 13, 8, 2, barrel);
            p.Rect(21, 8, 2, 4, K(col, 0.45f)); p.Rect(21, 12, 2, 4, K(col, 0.45f));
        }
    }

    static void Nozzle(Pix p, ComponentDef c, Color col)
    {
        // A drive bell opening toward the stern (left), the chamber behind it, exhaust glow at the mouth.
        bool blue = c.id == "thr_ion" || c.id == "thr_plasma" || c.id == "thr_grav" || c.id == "thr_elec";
        Color32 glow = blue ? new Color32(150, 210, 255, 255) : new Color32(255, 200, 110, 255);
        p.Rect(14, 6, 9, 12, K(col, 0.70f)); p.Frame(14, 6, 9, 12, Ink); p.HLine(15, 21, 7, Lit(col, 0.3f));
        for (int x = 2; x <= 14; x++)
        {
            int hh = 3 + (14 - x) / 2;
            p.VLine(x, 12 - hh, 11 + hh, K(col, 0.45f + 0.03f * x));
            p.Set(x, 12 - hh, Ink); p.Set(x, 11 + hh, Ink);
        }
        p.VLine(3, 5, 18, K(col, 0.20f));
        p.VLine(0, 7, 16, glow); p.VLine(1, 5, 18, glow);
        p.Rect(17, 10, 3, 4, Lit(col, 0.5f));
    }

    static void Bay(Pix p, ComponentDef c, Color col)
    {
        if (c.mining > 0f && c.labor <= 0f)
        {
            // A mining drill pointing out.
            p.Rect(2, 7, 7, 10, K(col, 0.60f)); p.Frame(2, 7, 7, 10, Ink);
            for (int x = 8; x <= 21; x++) { int hh = Mathf.Max(0, (21 - x) / 2); p.VLine(x, 12 - hh, 11 + hh, K(col, 0.85f)); }
            for (int x = 10; x <= 19; x += 3) p.Line(x, 8, x + 2, 15, K(col, 0.40f));
            return;
        }
        if (c.mining > 0f && c.labor > 0f)
        {
            // A factory: one big gear.
            p.Rect(10, 1, 4, 22, K(col, 0.70f)); p.Rect(1, 10, 22, 4, K(col, 0.70f));
            p.Disc(12, 12, 8, K(col, 0.78f)); p.Ring(12, 12, 8, Ink); p.Disc(12, 12, 3, Ink);
            return;
        }
        if (c.survey > 0f || c.anomaly > 0f)
        {
            // A science lab: a flask with something glowing in it.
            p.Rect(10, 3, 4, 7, K(col, 0.85f)); p.Rect(9, 3, 6, 1, Ink);
            p.Disc(12, 15, 6, K(col, 0.85f)); p.Ring(12, 15, 6, Ink);
            p.Rect(7, 15, 11, 5, new Color32(110, 255, 160, 255)); p.Ring(12, 15, 6, Ink);
            return;
        }
        // A construction hatch, hazard-striped, a crate waiting on it.
        p.Rect(2, 2, 20, 20, Ink);
        for (int k = -20; k < 24; k += 6) { p.Line(k, 2, k + 4, 6, Hazard); p.Line(k + 16, 17, k + 20, 21, Hazard); }
        p.Rect(2, 8, 20, 8, K(col, 0.55f));
        p.Rect(7, 7, 10, 10, K(col, 0.85f)); p.Frame(7, 7, 10, 10, K(col, 0.35f));
        p.Line(7, 7, 16, 16, K(col, 0.45f)); p.Line(16, 7, 7, 16, K(col, 0.45f));
    }

    // ---- The canvas --------------------------------------------------------------------------

    /// A small pixel canvas, rows running DOWN from the top (the house convention, as BuildingArt's).
    sealed class Pix
    {
        public readonly int W, H;
        readonly Color32[] buf;
        public Pix(int w, int h) { W = w; H = h; buf = new Color32[w * h]; }

        public void Set(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < W && y < H) buf[(H - 1 - y) * W + x] = c; }
        public void Fill(Color32 c) { for (int i = 0; i < buf.Length; i++) buf[i] = c; }
        public void Rect(int x, int y, int w, int h, Color32 c) { for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) Set(i, j, c); }
        public void Frame(int x, int y, int w, int h, Color32 c) { HLine(x, x + w - 1, y, c); HLine(x, x + w - 1, y + h - 1, c); VLine(x, y, y + h - 1, c); VLine(x + w - 1, y, y + h - 1, c); }
        public void HLine(int x0, int x1, int y, Color32 c) { for (int x = Mathf.Min(x0, x1); x <= Mathf.Max(x0, x1); x++) Set(x, y, c); }
        public void VLine(int x, int y0, int y1, Color32 c) { for (int y = Mathf.Min(y0, y1); y <= Mathf.Max(y0, y1); y++) Set(x, y, c); }

        public void Line(int x0, int y0, int x1, int y1, Color32 c)
        {
            int dx = Mathf.Abs(x1 - x0), dy = -Mathf.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
            for (int guard = 0; guard < 512; guard++)
            {
                Set(x0, y0, c);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        public void Disc(int cx, int cy, int r, Color32 c)
        {
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r + r) Set(x, y, c);
        }

        public void Ring(int cx, int cy, int r, Color32 c)
        {
            int outer = r * r + r, inner = (r - 1) * (r - 1) + (r - 1);
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                {
                    int d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (d <= outer && d > inner) Set(x, y, c);
                }
        }

        public Texture2D Tex(string name)
        {
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = name };
            t.SetPixels32(buf);
            t.Apply(false, true);
            return t;
        }
    }
}
