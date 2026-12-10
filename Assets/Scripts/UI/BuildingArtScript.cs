using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// ============================================================================================
// BUILDING ART SCRIPTS — the drawings that are not PNGs (2026-12-09)
//
// The classes added since tools/make-building-art.mjs last ran, the core-systems buildings that only ever
// had a placeholder block, and the nine species-unique buildings, written in a tiny drawing language so
// that the game (here) and the offline preview (tools/building-preview.py, which reads this file) draw
// exactly the same pixels from one source.
//
// One entry per drawing, `@Type kind` (kind = tile0 / tile1 / site), then one command per line:
//
//   rect x y w h C      frame x y w h C      hl x0 x1 y C      vl x y0 y1 C      line x0 y0 x1 y1 C
//   disc cx cy r C      ring cx cy r C       ell cx cy rx ry C dome cx baseY r C px x y C
//   rep n dx dy <command>   — the command n times, its points moved by (dx, dy) each time
//
// y runs DOWN. Colours are tools/make-building-art.mjs PAL names (w0..w3 hull, s0..s3 steel, g0..g3
// glass, p0..p3 pad, r0 r1 roof, b0..b2 brick, lit lit2 light, ink, y0 y1 hazard, c0..c2 crops, h0..h2
// harvest, d0..d2 soil, o0..o2 ore, v0..v2 solar, e0..e2 heat, q0..q2 plasma, f0 f1 foam, m0 m1 smoke,
// t0 t1 greenery, a0 a1 the LIVERY keys) or #rrggbb. The species remap (BuildingArtSpecies.RemapFor)
// restyles the structural ramps; the background is transparent and an ink outline is added
// automatically, then the sprite is fitted onto the species plinth like every other.
// ============================================================================================
public static partial class BuildingArt
{
    static Dictionary<string, string> scripts;

    static string ScriptFor(SurfaceBuildingType t, string kind)
    {
        if (scripts == null)
        {
            scripts = new Dictionary<string, string>();
            string head = null;
            var body = new System.Text.StringBuilder();
            foreach (var raw in ArtScript.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length > 0 && line[0] == (char)64)   // an entry header (the at-sign)
                {
                    if (head != null) scripts[head] = body.ToString();
                    head = line.Substring(1).Trim();
                    body.Length = 0;
                }
                else if (head != null) body.Append(line).Append('\n');
            }
            if (head != null) scripts[head] = body.ToString();
        }
        return scripts.TryGetValue(t + " " + kind, out var s) ? s : null;
    }

    static readonly Dictionary<string, Color32> scriptColours = new Dictionary<string, Color32>
    {
        { "ink", K(22, 26, 36) },
        { "w0", K(246, 248, 250) }, { "w1", K(218, 224, 232) }, { "w2", K(172, 182, 198) }, { "w3", K(118, 128, 148) },
        { "s0", K(176, 192, 212) }, { "s1", K(126, 144, 170) }, { "s2", K(86, 100, 126) }, { "s3", K(58, 68, 90) },
        { "g0", K(214, 248, 255) }, { "g1", K(128, 212, 244) }, { "g2", K(64, 148, 206) }, { "g3", K(38, 90, 150) },
        { "lit", K(255, 226, 124) }, { "lit2", K(255, 170, 64) },
        { "p0", K(196, 194, 184) }, { "p1", K(164, 162, 154) }, { "p2", K(128, 126, 120) }, { "p3", K(96, 94, 92) },
        { "y0", K(250, 208, 64) }, { "y1", K(196, 146, 36) }, { "r0", K(232, 76, 60) }, { "r1", K(156, 40, 40) },
        { "c0", K(150, 216, 92) }, { "c1", K(96, 170, 64) }, { "c2", K(56, 118, 48) },
        { "h0", K(244, 214, 112) }, { "h1", K(206, 164, 70) }, { "h2", K(150, 112, 46) },
        { "d0", K(128, 94, 64) }, { "d1", K(98, 72, 50) }, { "d2", K(72, 52, 38) },
        { "b0", K(176, 104, 76) }, { "b1", K(134, 76, 56) }, { "b2", K(96, 54, 42) },
        { "o0", K(214, 150, 84) }, { "o1", K(160, 104, 60) }, { "o2", K(110, 74, 50) },
        { "v0", K(126, 176, 246) }, { "v1", K(58, 92, 178) }, { "v2", K(36, 56, 120) },
        { "e0", K(255, 246, 170) }, { "e1", K(255, 168, 60) }, { "e2", K(222, 86, 36) },
        { "q0", K(236, 255, 255) }, { "q1", K(140, 232, 255) }, { "q2", K(70, 170, 240) },
        { "f0", K(236, 246, 255) }, { "f1", K(170, 210, 240) },
        { "m0", K(240, 242, 246) }, { "m1", K(196, 200, 210) },
        { "t0", K(92, 176, 76) }, { "t1", K(52, 122, 52) },
        { "a0", K(64, 196, 170) }, { "a1", K(36, 128, 112) },
    };

    static Color32 ScriptColour(string name)
    {
        if (scriptColours.TryGetValue(name, out var c)) return c;
        if (name.Length == 7 && name[0] == '#'
            && int.TryParse(name.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v))
            return K((v >> 16) & 255, (v >> 8) & 255, v & 255);
        return K(255, 0, 255);
    }

    static void RunScript(Px c, string body)
    {
        foreach (var raw in body.Split('\n'))
        {
            string line = raw;
            int semi = line.IndexOf(';');
            if (semi >= 0) line = line.Substring(0, semi);
            line = line.Trim();
            if (line.Length == 0) continue;
            var tok = line.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
            int start = 0, reps = 1, ddx = 0, ddy = 0;
            if (tok[0] == "rep" && tok.Length > 4)
            {
                reps = ScriptInt(tok[1]); ddx = ScriptInt(tok[2]); ddy = ScriptInt(tok[3]);
                start = 4;
            }
            for (int i = 0; i < reps; i++) ScriptCommand(c, tok, start, i * ddx, i * ddy);
        }
    }

    static int ScriptInt(string s)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    static void ScriptCommand(Px c, string[] tok, int s, int ox, int oy)
    {
        if (tok.Length <= s + 1) return;
        string op = tok[s];
        var col = ScriptColour(tok[tok.Length - 1]);
        int A(int k) => s + k < tok.Length - 1 ? ScriptInt(tok[s + k]) : 0;
        switch (op)
        {
            case "rect": c.Rect(A(1) + ox, A(2) + oy, A(3), A(4), col); break;
            case "frame": c.Frame(A(1) + ox, A(2) + oy, A(3), A(4), col); break;
            case "hl": c.HLine(A(1) + ox, A(2) + ox, A(3) + oy, col); break;
            case "vl": c.VLine(A(1) + ox, A(2) + oy, A(3) + oy, col); break;
            case "line": c.Line(A(1) + ox, A(2) + oy, A(3) + ox, A(4) + oy, col); break;
            case "disc": c.Disc(A(1) + ox, A(2) + oy, A(3), col); break;
            case "ring": c.Ring(A(1) + ox, A(2) + oy, A(3), col); break;
            case "ell": Ell(c, A(1) + ox, A(2) + oy, A(3), A(4), col); break;
            case "dome": Dome(c, A(1) + ox, A(2) + oy, A(3), col); break;
            case "px": c.Set(A(1) + ox, A(2) + oy, col); break;
        }
    }

    /// A filled ellipse; with rx == ry exactly Px.Disc's rule (r*r + r).
    static void Ell(Px c, int cx, int cy, int rx, int ry, Color32 col)
    {
        if (rx < 1 || ry < 1) return;
        long lim = (long)rx * rx * ry * ry + (long)rx * ry * Mathf.Max(rx, ry);
        for (int y = cy - ry; y <= cy + ry; y++)
            for (int x = cx - rx; x <= cx + rx; x++)
            {
                long dx = x - cx, dy = y - cy;
                if (dx * dx * ry * ry + dy * dy * rx * rx <= lim) c.Set(x, y, col);
            }
    }

    // ============================================================================================
    // THE DRAWINGS
    // ============================================================================================
    const string ArtScript = @"
@IrrigationHub tile0
rect 0 9 16 4 g2
hl 0 15 10 f1
hl 0 15 12 g3
rect 2 2 7 6 w1
rect 2 2 7 2 w0
hl 2 8 7 w3
rect 4 5 2 2 s3
px 7 4 lit
rect 11 1 4 6 s1
rect 11 1 4 1 s0
vl 14 2 6 s2
ring 13 4 1 a0
disc 3 14 1 t0
disc 12 14 1 t1
px 13 14 c0

@IrrigationHub tile1
rect 6 0 4 16 g2
vl 7 0 15 f1
vl 9 0 15 g3
disc 12 11 3 g2
disc 12 11 1 f0
rect 1 2 4 6 w1
rect 1 2 4 1 w0
rect 2 5 2 2 s3
rect 11 2 4 4 s1
px 12 3 a0
disc 3 12 1 t0
px 2 13 c0

@CityBlock tile0
rect 1 5 6 10 w1
rect 1 5 6 2 w0
vl 6 5 14 w3
rep 3 0 3 hl 2 5 8 g2
rect 8 1 7 14 g1
rect 8 1 7 1 s0
vl 14 1 14 g3
rep 3 2 0 vl 9 3 13 g0
hl 8 14 9 a0
px 3 13 lit
px 11 5 lit

@CityBlock tile1
rect 1 8 5 7 g1
hl 1 5 8 s0
vl 5 8 14 g3
rect 7 2 8 13 w1
rect 7 2 8 2 w0
vl 14 2 14 w3
rep 4 0 3 hl 8 13 5 g2
px 9 8 lit
px 12 11 lit
hl 7 14 4 a0
disc 3 4 2 t0
px 3 6 b1

@Town site
rect 8 10 16 15 p1
frame 8 10 16 15 p2
rect 11 15 10 8 w1
rect 11 13 10 3 r0
hl 11 20 13 r1
hl 11 20 22 w3
rect 14 3 4 11 w0
vl 17 3 13 w2
disc 15 6 1 lit
rect 15 1 2 2 y0
rect 15 19 2 4 s3
rep 2 5 0 rect 12 17 2 2 g2
rect 1 2 6 6 w1
rect 1 1 6 2 r0
rect 3 5 2 3 b2
rect 25 2 6 6 w1
rect 25 1 6 2 r0
rect 27 5 2 3 b2
rect 1 24 6 6 w1
rect 1 23 6 2 r0
rect 24 24 7 6 w1
rect 24 23 7 2 r0
px 4 26 lit
px 27 26 lit
disc 4 17 2 t0
disc 28 16 2 t0
hl 9 22 28 a0

@CityCenter site
rect 2 2 8 14 g1
rect 2 2 8 1 s0
vl 9 2 15 g3
rep 4 0 3 hl 3 8 4 g0
rect 4 17 24 12 w1
rect 4 17 24 2 w0
rep 7 3 0 vl 6 20 27 w2
hl 4 27 28 w3
dome 16 17 6 s1
dome 16 16 4 s0
vl 16 3 9 ink
rect 17 3 4 2 a0
rect 14 23 4 6 s3
rect 22 3 8 10 w1
rect 22 3 8 1 w0
rep 3 0 3 hl 23 28 5 g2
px 25 8 lit

@ParticleAccelerator site
ring 16 17 13 s2
ring 16 17 12 s0
ring 16 17 11 s2
ring 16 17 12 q1
rect 11 1 10 7 w1
rect 11 1 10 2 w0
rect 14 4 4 2 q0
rect 12 13 9 8 p1
frame 12 13 9 8 s2
disc 16 17 2 q1
px 16 17 q0
rect 26 25 5 5 w2
px 28 27 a0

@ProvingGrounds site
ring 16 18 12 p1
ring 16 18 11 p0
rect 2 2 13 10 w2
rect 2 2 13 2 w1
rect 5 6 7 6 s3
hl 5 11 6 y0
disc 20 19 4 d1
disc 20 19 2 e2
px 20 19 e1
rect 23 2 7 7 y0
rep 3 2 0 vl 24 2 8 ink
rect 3 25 5 4 a0
rect 9 26 4 3 s1

@CulturalInstitute site
rect 4 15 24 14 w1
rect 4 15 24 2 w0
rep 7 3 0 vl 6 18 27 w0
rep 7 3 0 vl 7 18 27 w2
hl 4 27 28 w3
dome 16 15 7 c1
dome 16 14 5 c0
vl 16 2 7 w3
px 16 1 y0
rect 14 23 4 6 b2
rect 6 18 1 6 a0
rect 25 18 1 6 a0
disc 3 4 2 t0
disc 28 4 2 t0
disc 3 9 1 t1
disc 28 9 1 t1

@DesalinationPlant site
rect 0 27 32 4 s2
hl 0 31 27 s0
hl 0 31 30 s3
disc 7 8 5 w2
disc 7 8 4 g2
disc 6 7 1 f0
disc 7 20 4 w2
disc 7 20 3 g2
rect 14 3 16 14 w1
rect 14 3 16 2 w0
rep 5 3 0 vl 16 6 15 s1
hl 14 29 16 w3
rect 15 19 14 6 g2
frame 15 19 14 6 s2
hl 16 27 20 f1
px 12 10 y0
rect 25 5 3 2 a0

@HydroPump site
disc 11 10 4 w2
disc 11 10 3 g2
px 10 9 f0
rect 1 3 7 6 w1
rect 1 2 7 2 r0
rect 3 6 2 3 s3
rect 0 13 7 2 s1
line 6 13 8 12 s1
px 13 14 lit
px 6 4 a0

@LogisticsHub site
rect 2 13 18 15 w1
rect 2 13 18 2 w0
hl 2 19 27 w3
rep 3 6 0 rect 4 20 4 7 s3
rep 3 6 0 hl 4 7 21 y0
rect 22 3 8 24 p1
frame 22 3 8 24 p2
rep 4 0 6 rect 24 5 4 3 s1
rep 4 0 6 px 25 5 y0
vl 21 4 26 y1
rect 3 3 5 4 a0
rect 9 3 5 4 o1
rect 3 7 5 4 o1
rect 9 7 5 4 a1
ring 16 7 2 y0

@DeepCoreMine site
rect 3 22 26 7 p1
frame 3 22 26 7 p2
disc 16 21 6 ink
ring 16 21 6 e2
ring 16 21 4 e1
disc 16 21 1 e0
line 16 1 6 22 s1
line 16 1 26 22 s1
line 16 1 16 14 s2
hl 11 21 8 s1
hl 9 23 14 s1
rect 14 0 5 3 r0
disc 5 26 2 o1
disc 27 26 2 o0
rect 2 2 6 8 w2
rect 2 2 6 2 w1
px 4 6 lit
rect 25 3 5 4 a0

@PlanetaryAdministration site
rect 2 16 28 13 w1
rect 2 16 28 2 w0
rep 9 3 0 vl 4 19 27 w2
hl 2 29 28 w3
rect 11 4 10 13 w0
vl 20 4 16 w2
rep 3 0 4 hl 13 18 7 g1
dome 16 4 4 y0
vl 16 0 1 y1
rect 14 22 4 7 s3
rect 3 18 2 7 a0
rect 27 18 2 7 a0
rect 7 11 3 5 a1
rect 22 11 3 5 a1

@OrbitalFoundry site
rect 2 26 44 18 w2
rect 2 26 44 2 w1
hl 2 45 43 w3
rep 4 11 0 rect 4 31 8 9 s2
rep 4 11 0 hl 4 11 33 e1
rect 6 4 18 20 p1
frame 6 4 18 20 p2
disc 15 14 6 s1
disc 15 14 4 e2
disc 15 14 2 e1
px 15 14 e0
line 26 22 44 3 s1
line 27 22 45 4 s0
rect 41 1 5 5 s2
vl 30 6 24 y0
hl 26 36 6 y0
vl 36 6 10 s3
rect 34 10 4 3 a0
rect 3 2 2 2 r0

@DeepSpaceArray site
ell 15 13 13 10 w1
ell 15 12 11 8 w0
ell 15 12 8 5 w2
ring 15 13 3 s2
line 15 12 8 4 s1
line 15 12 22 4 s1
line 15 12 15 2 s1
disc 15 3 1 q1
rect 12 23 8 4 s2
rect 4 25 8 5 w1
rect 4 25 8 1 w0
px 6 27 lit
rect 22 25 6 5 a0
rect 23 26 4 2 g1

@Arcology site
rect 3 21 26 9 w2
rect 3 21 26 2 w1
hl 3 28 29 w3
rep 4 6 0 rect 5 24 4 3 g2
rect 9 4 14 18 w1
rect 9 4 14 2 w0
vl 22 4 21 w3
vl 9 4 21 w0
rep 4 3 0 vl 11 6 20 g1
rep 4 3 0 vl 12 6 20 g2
rep 3 0 5 hl 10 21 9 t0
rep 3 0 5 hl 10 21 10 c0
dome 16 4 4 g0
vl 16 0 1 s1
px 16 0 lit
hl 3 28 21 a0
rect 4 19 4 2 t0
rect 24 19 4 2 t0
px 13 13 lit
px 19 17 lit

@TidalGenerator site
rect 0 11 32 11 g2
rep 3 0 3 hl 0 31 13 f1
hl 0 31 21 g3
rect 2 7 28 4 w1
rect 2 7 28 1 w0
hl 2 29 10 w3
hl 3 28 8 a0
rect 1 4 4 20 s1
rect 27 4 4 20 s1
rect 1 4 4 2 s0
rect 27 4 4 2 s0
ell 10 16 3 2 w1
ell 22 16 3 2 w1
line 10 12 10 20 w0
line 6 16 14 16 w0
line 22 12 22 20 w0
line 18 16 26 16 w0
px 10 16 q1
px 22 16 q1
rect 8 24 16 5 p1
frame 8 24 16 5 p2
px 15 26 lit

@SpawningReef tile0
disc 5 10 4 s1
disc 5 9 3 s0
disc 11 6 4 s1
disc 11 5 3 s0
disc 5 9 1 g1
disc 11 5 1 g1
px 4 12 g2
px 12 8 g2
vl 13 10 14 t0
vl 2 3 6 t0
px 1 4 t1
px 14 11 c0
disc 11 12 1 w1

@SpawningReef tile1
disc 8 8 6 s1
disc 7 7 5 s0
disc 7 7 2 g1
px 7 7 g0
disc 3 13 2 s2
disc 13 13 2 s1
px 13 12 g1
vl 13 1 5 t0
px 12 2 t1
vl 2 2 5 t0
px 3 3 c0

@MagmaForge site
rect 3 9 22 17 w2
rect 3 9 22 3 w1
hl 3 24 25 w3
vl 24 9 25 w3
rect 9 15 10 8 ink
rect 10 16 8 6 e2
rect 11 17 6 4 e1
rect 12 18 4 2 e0
rect 5 2 4 8 s2
rect 19 1 4 9 s2
px 6 2 e1
px 7 2 e1
px 20 1 e1
px 21 1 e1
rect 0 27 32 3 e2
hl 0 31 28 e1
rect 26 12 5 12 s1
rect 26 12 5 2 s0
px 28 18 lit
px 2 6 g0
vl 2 7 9 g1
px 29 6 g0
vl 29 7 10 g1
rect 5 13 2 3 a0
rect 21 13 2 3 a0

@ResonanceSpire site
rect 5 12 7 3 w3
hl 5 11 12 w2
line 8 1 5 6 g1
line 8 1 11 6 g2
rect 6 6 5 7 g1
vl 6 6 12 g0
vl 7 2 12 g0
vl 10 6 12 g2
vl 9 3 12 g2
px 8 1 g0
px 3 9 g0
vl 3 10 12 g1
px 13 8 g0
vl 13 9 12 g2
px 8 13 a0

@DeepArchive site
dome 16 24 13 w1
dome 15 23 11 w0
dome 16 24 7 w2
rect 2 24 28 5 w2
hl 2 29 24 w1
hl 2 29 28 w3
rect 13 20 6 9 s3
dome 16 21 3 s3
rep 3 0 3 hl 6 25 13 g1
px 16 22 g1
rect 3 6 3 10 s1
rect 26 4 3 12 s1
px 4 5 g0
px 27 3 g0
px 9 26 a0
px 22 26 a0

@CryoVault tile0
rect 1 4 14 11 w2
rect 1 4 14 3 w0
hl 1 14 14 w3
disc 8 10 3 s2
ring 8 10 3 g1
px 8 10 g0
hl 2 13 7 w1
px 3 11 a0

@CryoVault tile1
rect 1 3 14 12 w2
rect 1 3 14 3 w0
hl 1 14 14 w3
disc 5 10 2 s2
ring 5 10 2 g1
disc 11 10 2 s2
ring 11 10 2 g1
hl 2 13 6 w1
px 8 12 a0

@SunGrove tile0
rect 7 9 3 6 b1
vl 7 9 14 b0
ell 8 6 6 5 t1
ell 7 5 5 4 t0
px 5 3 c0
px 9 4 c0
px 6 6 g0
px 10 7 g0
px 3 6 h0
hl 5 11 14 d1

@SunGrove tile1
rect 3 9 2 6 b1
rect 11 8 2 7 b1
disc 4 6 3 t1
disc 4 5 2 t0
disc 12 5 4 t1
disc 11 4 3 t0
px 3 4 g0
px 12 3 g0
px 10 6 c0
px 6 7 h0

@MotherTree site
rect 12 15 8 14 b1
vl 12 15 28 b0
vl 19 15 28 b2
line 12 28 5 31 b1
line 19 28 26 31 b1
line 13 29 9 31 b2
ell 16 11 14 10 t1
ell 15 10 12 8 t0
ell 13 8 7 5 c0
px 7 7 g0
px 22 9 g0
px 17 4 g0
px 10 14 h0
px 24 13 h0
px 15 3 h0
rect 15 20 2 3 lit
px 14 25 lit
px 18 24 lit
rect 14 17 4 1 a0

; ---- SYLVAN VARIANTS (2026-12-10, SylvanWays) — kind.sylvan entries replace the shared drawing on a
; Sylvan world (BuildingArt.BaseArt(t, kind, sp)). Grown, not built: living wood, canopy, roots, glow.

@PlanetCapitol site.sylvan
line 13 26 2 31 b1
line 18 26 29 31 b1
line 14 27 7 31 b2
line 17 27 24 31 b2
line 15 28 13 31 b2
rect 12 13 8 16 b1
vl 12 13 28 b0
vl 13 15 27 b0
vl 19 13 28 b2
vl 16 16 25 b2
ell 16 8 15 8 t1
ell 15 7 13 6 t0
ell 6 10 5 4 t1
ell 26 10 5 4 t1
ell 11 5 6 3 c0
ell 22 4 5 3 c0
hl 11 21 12 c1
rect 14 20 4 6 lit2
rect 15 21 2 5 lit
px 16 19 lit
px 5 9 h0
px 9 4 h0
px 20 3 h0
px 27 8 h0
px 14 11 g0
px 23 12 g0
px 8 13 g0
px 26 13 g0
px 3 30 a0
px 28 30 a0

@CityCenter site.sylvan
line 14 27 5 31 b1
line 18 27 27 31 b1
line 15 28 10 31 b2
rect 13 14 6 15 b1
vl 13 14 28 b0
vl 18 14 28 b2
ell 16 9 12 7 t1
ell 15 8 10 5 t0
ell 9 11 4 3 t1
ell 23 11 4 3 t1
ell 13 6 5 3 c0
rect 15 21 2 5 lit
px 16 20 lit2
px 10 6 h0
px 21 5 h0
px 25 10 h0
px 7 12 g0
px 19 11 g0
px 16 3 #f096c8
px 8 9 #f096c8
px 24 8 #f096c8

@Town site.sylvan
ell 16 27 9 3 d1
ell 16 26 7 2 d0
ell 12 25 4 3 h1
ell 20 25 4 3 h2
rect 15 12 3 14 b1
vl 15 12 25 b0
vl 17 12 25 b2
ell 16 9 8 6 t1
ell 15 8 6 4 t0
ell 9 15 4 2 t1
ell 23 13 4 2 t1
px 16 4 c0
px 12 7 c0
px 20 7 c0
px 16 20 lit
px 16 22 lit2
px 8 15 g0
px 24 13 g0
px 6 28 a0
px 26 28 a0

@ColonyShipBase site.sylvan
ell 16 29 12 2 d1
ell 16 21 13 7 h2
ell 16 20 12 6 h1
ell 14 18 9 3 h0
hl 5 27 21 b2
rect 14 19 4 3 lit
px 15 22 lit2
vl 22 6 14 b1
ell 19 7 4 2 t0
ell 25 9 4 2 t1
px 22 5 c0
px 8 20 g0
px 24 20 g0

@City tile0.sylvan
rect 6 8 4 7 b1
vl 6 8 14 b0
ell 8 6 7 5 t1
ell 7 5 5 3 t0
px 7 11 lit
px 8 13 lit
px 4 4 h0
px 11 6 g0
hl 3 12 15 d1

@City tile1.sylvan
rect 3 9 3 6 b1
rect 10 8 3 7 b1
disc 4 6 3 t1
disc 11 5 4 t1
disc 10 4 3 t0
px 4 11 lit
px 11 11 lit
px 12 2 h0
px 3 4 g0

@Settlement tile0.sylvan
dome 6 13 4 t1
dome 6 13 2 t0
px 6 12 lit
rect 11 8 1 6 b1
ell 11 7 3 2 t0
px 10 6 c0
hl 2 13 14 d1

@Settlement tile1.sylvan
dome 10 12 4 t1
px 10 11 lit
rect 4 7 1 7 b1
ell 4 6 2 2 t0
px 5 5 c0
hl 2 13 14 d1

@Habitat tile0.sylvan
rect 3 6 10 8 b1
vl 3 6 13 b0
vl 12 6 13 b2
ell 8 4 7 3 t1
ell 7 3 5 2 t0
rect 7 9 2 4 lit2
px 7 10 lit
px 5 8 lit
px 10 8 lit
hl 2 13 14 d1

@Habitat tile1.sylvan
rect 2 7 5 7 b1
rect 9 6 5 8 b1
ell 4 5 3 2 t1
ell 11 4 4 2 t1
px 4 10 lit
px 11 9 lit
px 11 11 lit2
hl 1 14 14 d1

@CityBlock tile0.sylvan
rect 7 2 2 12 b1
line 8 6 3 4 b1
line 8 8 13 6 b1
ell 4 4 3 2 t1
ell 12 6 3 2 t1
ell 8 2 3 2 t0
disc 4 9 2 h1
disc 12 11 2 h1
px 4 9 lit
px 12 11 lit
px 8 12 lit2
hl 3 12 14 d1

@CityBlock tile1.sylvan
rect 4 3 2 11 b1
rect 10 4 2 10 b1
ell 5 3 3 2 t0
ell 11 4 3 2 t1
disc 5 8 2 h1
disc 11 10 2 h1
px 5 8 lit
px 11 10 lit
hl 2 13 14 d1

@Mine tile0.sylvan
ell 8 12 6 3 d1
ell 8 12 4 2 d2
rect 7 3 2 9 b1
line 8 9 3 13 b1
line 8 9 13 13 b1
line 8 10 6 14 b2
ell 8 3 4 2 t1
px 4 12 o0
px 11 13 o0
px 9 14 o1
px 8 6 g0

@Mine tile1.sylvan
ell 8 11 6 3 d1
rect 4 5 2 7 b1
rect 10 4 2 8 b1
line 5 10 2 14 b2
line 11 10 14 14 b2
ell 5 4 2 2 t0
ell 11 3 2 2 t1
px 7 12 o0
px 8 13 o1
px 6 9 g0

@Factory tile0.sylvan
rect 3 13 11 2 b1
disc 5 9 4 g2
disc 5 8 3 g1
disc 11 10 3 g2
disc 11 9 2 g1
px 4 7 g0
px 10 8 g0
line 5 4 11 6 t1
vl 5 3 5 t0
px 5 10 lit
px 11 11 lit

@Factory tile1.sylvan
rect 2 13 12 2 b1
disc 8 8 5 g2
disc 8 7 4 g1
px 6 5 g0
px 8 9 lit
px 9 10 lit2
line 3 3 8 3 t1
line 8 3 13 5 t1
";
}
