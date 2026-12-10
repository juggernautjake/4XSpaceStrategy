using UnityEngine;

// ============================================================================================
// SHIP GREEBLE KIT — stage 5 surface detail for the v3 hard-surface hull (docs/ship-design-v3.md §1).
// Pure C#. Called from ShipModuleKit.Decorate (hi build, detail 0 only), so it is the first thing the
// budget loop drops.
//
//  · Cell: a bare frame cell (never a module, never over a bevel — pieces sit inside the cell's flat
//    deck, 0.07 in from every bevel) gets one piece, or two side by side, with the civ's
//    greebleDensity as the chance. Six pieces per civ family:
//      Terran / Pyrothian  vent block with slats, antenna mast, access hatch, pipe pair, radiator fins,
//                          sensor nub / exhaust stack (Pyrothian: glowing slots and stack mouths)
//      Cryithn             crystal shards, facet plates, a glowing spike
//      Aquarii             low pods, glow beads
//      Sylvan              veins (a wandering raised tube, one in four glowing), seed nodes
//  · Ribs (Sylvan, shell hulls): a tube following the rounded edge from deck to keel every third cell.
//  · Conduits (Terran / Pyrothian): a gunmetal pipe along every tall port / starboard wall of frame and
//    armour cells, halfway up the straight part of the wall.
//  · KeelRow: every other cell along the centre line gets a ventral blister (gunmetal sensor box /
//    crystal / pod), so the underside reads as engineered, not mirrored.
// Rolls come from ShipBlueprint.CellRng, so a mirrored design gets the same pieces on both sides.
// ============================================================================================
public static class ShipGreebleKit
{
    const int HULL = GenMesh.Hull, ACCENT = GenMesh.Accent, EMIS = GenMesh.Emis, DARK = GenMesh.Dark, RACE = GenMesh.Race;

    static Xf X0(float x, float y, float z) => new Xf(new Vector3(x, y, z));
    static Xf XR(float x, float y, float z, float ex, float ey, float ez) => new Xf(new Vector3(x, y, z), new Vector3(ex, ey, ez));
    static int Glow => GenMesh.Paint(EMIS, RACE);

    /// Pieces on bare frame cell k's flat deck.
    public static void Cell(GenMesh m, ShipBlueprint bp, ShipField F, int civ, float dens, int k)
    {
        var L = F.L;
        int lx = k % bp.W, ly = k / bp.W;
        float x0 = lx + L.tw[k * 4] + 0.07f, x1 = lx + 1f - L.tw[k * 4 + 1] - 0.07f;
        float y0 = ly + L.tw[k * 4 + 2] + 0.07f, y1 = ly + 1f - L.tw[k * 4 + 3] - 0.07f;
        if (x1 - x0 < 0.2f || y1 - y0 < 0.2f) return;
        var rng = bp.CellRng(lx, ly, 0x6ee);
        if (rng.F() >= dens) return;
        float T = L.top[k];
        int n = rng.F() < dens * 0.5f && x1 - x0 > 0.5f ? 2 : 1;
        for (int q = 0; q < n; q++)
        {
            float a0 = x0 + (x1 - x0) * q / n, a1 = x0 + (x1 - x0) * (q + 1) / n;
            float cx = (a0 + a1) * 0.5f, cy = (y0 + y1) * 0.5f;
            Piece(m, civ, rng, cy - bp.H * 0.5f, T, cx - bp.W * 0.5f, y1 - y0, a1 - a0);
        }
    }

    /// One piece centred at (X, T, Z) on a flat deck area sx (across, X) × sz (along the bow, Z).
    public static void Piece(GenMesh m, int civ, GenRng rng, float X, float T, float Z, float sx, float sz)
    {
        int kind = Mathf.Min(5, (int)(rng.F() * 6f));
        float w = Mathf.Min(sx, 0.5f), d = Mathf.Min(sz, 0.5f);
        if (civ == 0 || civ == 2)                  // Terran / Pyrothian: machinery
        {
            switch (kind)
            {
                case 0:                            // vent block with slats
                    GenPrim.Box(m, X0(X, T + 0.04f, Z), w * 0.8f, 0.08f, d * 0.7f, HULL);
                    for (int q = -1; q <= 1; q++) GenPrim.Box(m, X0(X + q * 0.25f * w * 0.7f, T + 0.085f, Z), w * 0.1f, 0.012f, d * 0.55f, DARK);
                    break;
                case 1:                            // antenna mast
                    GenPrim.Box(m, X0(X, T + 0.025f, Z), 0.12f, 0.05f, 0.12f, HULL);
                    GenPrim.Cyl(m, XR(X, T + 0.05f, Z, -90f, 0f, 0f), 0.018f, 0.01f, 0.32f, 4, DARK, false, true);
                    GenPrim.Box(m, X0(X, T + 0.3f, Z), 0.12f, 0.012f, 0.012f, DARK);
                    break;
                case 2:                            // access hatch
                    GenPrim.Box(m, X0(X, T + 0.01f, Z), w * 0.6f, 0.02f, d * 0.6f, ACCENT);
                    GenPrim.Box(m, X0(X, T + 0.022f, Z), w * 0.4f, 0.01f, d * 0.4f, DARK);
                    break;
                case 3:                            // pipe pair along the hull
                    for (int q = 0; q < 2; q++) GenPrim.Cyl(m, X0(X + (q == 0 ? -0.07f : 0.07f), T + 0.035f, Z - d * 0.5f), 0.025f, 0.025f, d, 5, DARK, true, true);
                    break;
                case 4:                            // radiator fins (Pyrothian: a glowing slot under them)
                    for (int q = -1; q <= 1; q++) GenPrim.Box(m, X0(X + q * 0.12f, T + 0.06f, Z), 0.025f, 0.12f, d * 0.7f, civ == 0 ? HULL : DARK);
                    if (civ == 2) GenPrim.Box(m, X0(X, T + 0.005f, Z), 0.3f, 0.01f, d * 0.7f, Glow);
                    break;
                default:                           // sensor nub / exhaust stack
                    GenPrim.Box(m, X0(X, T + 0.06f, Z), 0.18f, 0.12f, 0.18f, HULL);
                    GenPrim.Cyl(m, XR(X, T + 0.12f, Z, -90f, 0f, 0f), 0.06f, 0.06f, civ == 0 ? 0.04f : 0.1f, 6, DARK, false, true);
                    if (civ == 2) GenPrim.Disc(m, XR(X, T + 0.225f, Z, -90f, 0f, 0f), 0.045f, 0f, 6, Glow, 1f);
                    break;
            }
        }
        else if (civ == 3)                         // Cryithn: shards and facet plates
        {
            if (kind < 3)
                GenPrim.Prism(m, XR(X, T - 0.02f, Z, rng.Range(-12f, 12f), rng.Range(0f, 60f), rng.Range(-12f, 12f)),
                    rng.Range(0.06f, 0.1f), rng.Range(0.18f, 0.34f), 4, kind == 0 ? ACCENT : HULL);
            else if (kind < 5) GenPrim.Box(m, XR(X, T + 0.02f, Z, 0f, 45f, 0f), w * 0.55f, 0.04f, w * 0.55f, HULL);
            else GenPrim.Prism(m, X0(X, T - 0.02f, Z), 0.05f, 0.2f, 4, Glow);
        }
        else if (civ == 4)                         // Sylvan: veins (a wandering raised tube, some glowing) and seed nodes
        {
            if (kind < 4)
            {
                int paint = kind == 0 ? Glow : ACCENT;
                float px = X - w * 0.45f, pz = Z + rng.Range(-0.4f, 0.4f) * d;
                float ang = rng.Range(-0.6f, 0.6f);
                for (int q = 0; q < 4; q++)
                {
                    float nxp = px + w * 0.3f, nzp = Mathf.Clamp(pz + Mathf.Sin(ang) * w * 0.3f, Z - d * 0.48f, Z + d * 0.48f);
                    GenPrim.Strut(m, new Vector3(px, T + 0.012f, pz), new Vector3(nxp, T + 0.012f, nzp), 0.018f, 4, paint);
                    px = nxp; pz = nzp; ang += rng.Range(-0.9f, 0.9f);
                }
            }
            else GenPrim.Sphere(m, new Xf(new Vector3(X, T - 0.005f, Z), Vector3.zero, new Vector3(1f, 0.6f, 1f)), 0.07f, 6, 4, kind == 5 ? Glow : ACCENT, true);
        }
        else                                       // Aquarii: low pods and glow beads
        {
            float rr = Mathf.Min(w, d) * 0.4f;
            if (kind < 4)
                GenPrim.Sphere(m, new Xf(new Vector3(X, T - 0.01f, Z), Vector3.zero, new Vector3(1f, 0.45f, 1.3f)), rr, 8, 6, HULL, true);
            else GenPrim.Sphere(m, X0(X, T + 0.01f, Z), 0.05f, 6, 4, Glow);
        }
    }

    /// Terran / Pyrothian: a pipe along each tall port / starboard wall of frame and armour cells.
    public static void Conduits(GenMesh m, ShipBlueprint bp, ShipField F, int civ)
    {
        if (civ != 0 && civ != 2) return;
        var L = F.L;
        int W = bp.W, H = bp.H;
        for (int k = 0; k < W * H; k++)
        {
            if (!bp.filled[k] || (bp.family[k] != ModuleFamily.Frame && bp.family[k] != ModuleFamily.Armour)) continue;
            int lx = k % W, ly = k / W;
            for (int s = 2; s < 4; s++)
            {
                if (L.IsHull(lx, ly + ShipHullLevels.DY[s])) continue;
                float zt = L.WallTop(k, s), zb = L.WallBot(k, s);
                if (zt - zb < 0.3f) continue;
                float X = (ly + (s == 2 ? 0f : 1f)) - H * 0.5f + ShipHullLevels.DY[s] * 0.025f;
                GenPrim.Cyl(m, X0(X, (zt + zb) * 0.5f, lx - W * 0.5f), 0.022f, 0.022f, 1f, 5, DARK, false, false);
            }
        }
    }

    /// Sylvan: ribs wrapping the rounded hull edge (deck → wall → keel), on every third port / starboard
    /// frame or armour cell of a straight side, so the hull reads as grown over a skeleton.
    public static void Ribs(GenMesh m, ShipBlueprint bp, ShipField F, int civ)
    {
        if (civ != 4 || F.shell == null) return;
        int W = bp.W, H = bp.H;
        int paint = GenMesh.Paint(ACCENT, RACE);
        for (int k = 0; k < W * H; k++)
        {
            if (!bp.filled[k] || (bp.family[k] != ModuleFamily.Frame && bp.family[k] != ModuleFamily.Armour)) continue;
            int lx = k % W, ly = k / W;
            if (lx % 3 != 1) continue;
            for (int s = 2; s < 4; s++)
            {
                int dy = ShipHullLevels.DY[s];
                if (F.L.IsHull(lx, ly + dy)) continue;
                if (!F.L.IsHull(lx - 1, ly) || !F.L.IsHull(lx + 1, ly)) continue;
                F.shell.Rib(m, lx + 0.5f, s == 2 ? ly : ly + 1, 0f, dy, 0.022f, paint);
            }
        }
    }

    /// Ventral blisters along the centre line, every other cell (not under an engine block).
    public static void KeelRow(GenMesh m, ShipBlueprint bp, ShipField F, int civ)
    {
        var L = F.L;
        int W = bp.W, H = bp.H, mid = (H - 1) / 2;
        for (int lx = 0; lx < W; lx += 2)
        {
            int k = mid * W + lx;
            if (!bp.filled[k] || bp.family[k] == ModuleFamily.Thruster) continue;
            if (L.bw[k * 4 + 2] > 0.3f || L.bw[k * 4 + 3] > 0.3f) continue;        // a narrow keel: no flat to sit on
            float B = L.bot[k], X = mid + 0.5f - H * 0.5f, Z = lx + 0.5f - W * 0.5f;
            if (civ == 0 || civ == 2) GenPrim.Box(m, X0(X, B - 0.03f, Z), 0.22f, 0.06f, 0.3f, DARK, true);
            else if (civ == 3) GenPrim.Prism(m, XR(X, B + 0.02f, Z, 180f, 0f, 0f), 0.07f, 0.22f, 4, ACCENT);
            else GenPrim.Sphere(m, new Xf(new Vector3(X, B + 0.01f, Z), new Vector3(180f, 0f, 0f), new Vector3(1f, 0.5f, 1f)), 0.13f, 8, 6, HULL, true);
        }
    }
}
