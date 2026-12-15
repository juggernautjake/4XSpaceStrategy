using System.Collections.Generic;
using UnityEngine;

// ============================================================================================
// RACE-STYLED STANDARD DESIGNS (Ship Design v3, phase R1: docs/ship-design-v3.md §10, square cells)
//
// Every race gets its own standard design set, so a new campaign's starting fleet looks like its people:
//   Terran     modular / industrial: a flat full-width engine block, hammer-headed sponsons, a stepped
//              (chamfered) prow, radiator fins just ahead of the engines.
//   Aquarii    a broad rounded manta: wider and shorter, no neck, every step one tile, a rounded nose, swept
//              manta wings at the forward engine section.
//   Pyrothian  an arrowhead ram: widest just behind the middle, straight flanks to the bow, aft-pointing horns
//              on the engine block, forward-swept blades at the widest point.
//   Cryithn    a crystal diamond: a thin drive stalk, straight facets out to the widest point and in to the
//              bow, tapered shard spikes at the widest point.
//   Sylvan     a seed / leaf: a thin stem at the stern, a broad leaf stepping every column to a pointed tip,
//              leaf lobes (wings) at the stem root.
// HOW: the role's silhouette (the same section Plan as ShipDesignLibrary.ShapedLayout: what the role needs)
// is laid out once plainly — the BASE — and its drive count, armour plates and gun count are the targets.
// The race then reshapes the profile (RaceShape), the body is scaled until it holds about as many tiles as
// the base (same class, same size), and the systems are placed by the shaped layout's own rules, made
// silhouette-proof: the drives are one engine block of the base's count grown from the stern, every battery
// grows from an exposed seed into touching tiles (one connected system that touches space whatever the
// outline), a thin hull with no enclosed core takes its bridge / reactors / shields on any body tile, and
// the plates are trimmed (decoration first) or doubled to the base's count within 5%. So payload, speed and
// defence stay within a few percent across the races (role parity, docs §10.2); the races' own blocks
// (TechContentSpecies) are used where the race has researched them, and carry their documented flavour.
// Each design is checked like the shaped standard ones: the FTL rating, then Problems() (no blocking ones),
// retried with one gun fewer; if no race layout passes, ShipDesignLibrary.Generate (shared look) is used.
// WHERE: EmpireStart.Apply seeds the player's set (SeedStandard) before EnsureDefaults, which then fills
// only what is still missing (a sandbox defaults file still wins for its hulls). ForRival builds a rival's
// design from ITS research and species (not wired into RivalFleets yet: see CODEBASE_GUIDE). Old saves keep
// their saved standard designs; RestyleStandard regenerates the player's standard designs in place.
// Offline JS mirror (scratchpad r1/race.mjs) rendered and checked every race x design.
// ============================================================================================
public static class RaceDesigns
{
    public const int RaceCount = 5;
    static readonly string[] RaceNames = { "Terran", "Aquarii", "Pyrothian", "Cryithn", "Sylvan" };

    /// The standard set: every hull's default role, plus these extra (hull, role) designs.
    static readonly string[][] ExtraStandard = { new[] { "Cruiser", "Carrier", "Carrier (standard)" } };

    /// The player's race (SpeciesManager), or -1 when it has no recipe.
    public static int PlayerRace()
    {
        int sp = SpeciesManager.CurrentIndex;
        return sp >= 0 && sp < RaceCount ? sp : -1;
    }

    /// A rival's race (its FactionAI profile), or -1.
    public static int RaceOf(Faction owner)
    {
        if (ShipComponents.IsPlayer(owner)) return PlayerRace();
        var prof = FactionAI.ProfileFor(owner);
        return prof != null && prof.speciesIndex >= 0 && prof.speciesIndex < RaceCount ? prof.speciesIndex : -1;
    }

    public static string RaceName(int sp) => sp >= 0 && sp < RaceCount ? RaceNames[sp] : "shared";

    /// A race-styled standard design of a hull in a role (null role = DefaultRole) for `owner` (null = the
    /// player), or null if no race layout passes the rules (callers fall back to ShipDesignLibrary.Generate).
    public static ShipDesign Generate(HullBalance h, string role, Faction owner)
    {
        if (h == null) return null;
        int sp = RaceOf(owner);
        if (sp < 0) return null;
        string useRole = role;
        var rb = string.IsNullOrEmpty(useRole) ? null : DesignBalance.Role(useRole);
        if (rb == null || rb.hull != h.id) { useRole = ShipDesignLibrary.DefaultRole(h.id); rb = DesignBalance.Role(useRole); }
        try { return RaceLayout.Make(h, useRole, rb, sp, owner); }
        catch (System.Exception e) { Debug.LogWarning($"[RaceDesigns] {RaceName(sp)} {h.id} / {useRole}: {e.Message}"); return null; }
    }

    /// The player's standard design of a hull in a role: the race layout, else the shared one.
    public static ShipDesign Standard(HullBalance h, string role)
    {
        var d = Generate(h, role, null);
        if (d != null) return d;
        return ShipDesignLibrary.CivilianPayload(h.id, out _, out _) ? ShipDesignLibrary.GenerateCivilian(h) : ShipDesignLibrary.Generate(h, role);
    }

    /// New game (EmpireStart.Apply, before EnsureDefaults): the player's race set — every hull with no design
    /// yet gets its race-styled standard design in its default role, the Cruiser a Carrier too. A hull the
    /// sandbox defaults file covers is left to EnsureDefaults (the saved default wins). Returns how many.
    public static int SeedStandard()
    {
        if (PlayerRace() < 0) return 0;
        var fromFile = DefaultsFileHulls();
        int n = 0;
        foreach (var h in DesignBalance.Current.hulls)
        {
            if (h == null || ShipDesignLibrary.CountFor(h.id) > 0 || fromFile.Contains(h.id)) continue;
            var d = Generate(h, null, null);
            if (d != null && ShipDesignLibrary.Save(d, out _)) n++;
            foreach (var x in ExtraStandard)
            {
                if (x[0] != h.id) continue;
                var r = DesignBalance.Role(x[1]);
                if (r == null || r.hull != h.id) continue;
                var e = Generate(h, x[1], null);
                if (e == null) continue;
                e.name = x[2];
                if (ShipDesignLibrary.Save(e, out _)) n++;
            }
        }
        return n;
    }

    /// Regenerate the player's STANDARD designs (isDefault) in place for its race and current research (race
    /// blocks it has learned since), keeping their names; ships built to the old ones read "out of date".
    /// The player's own designs are left alone. Returns how many changed. (For a designer "Restyle" button.)
    public static int RestyleStandard()
    {
        int n = 0;
        var list = new List<ShipDesign>(ShipDesignLibrary.All);
        foreach (var d in list)
        {
            if (d == null || !d.isDefault || d.Hull == null) continue;
            var fresh = Generate(d.Hull, d.role, null);
            if (fresh == null) continue;
            d.parts.Clear();
            foreach (var p in fresh.parts) d.parts.Add(p);
            d.role = fresh.role; d.size = fresh.size;
            d.Normalize();
            if (ShipDesignLibrary.Save(d, out _)) n++;
        }
        return n;
    }

    // ---- rivals ----
    static readonly Dictionary<string, ShipDesign> rivalCache = new Dictionary<string, ShipDesign>();
    public static void ResetRivalCache() => rivalCache.Clear();

    /// The designer hull a rival's catalogue warship class stands for (its look and payload), or null.
    public static string RivalHullFor(UnitType t)
    {
        switch (t)
        {
            case UnitType.Fighter: return "Corvette";
            case UnitType.Frigate: return "Destroyer";
            case UnitType.Cruiser: return "Cruiser";
            case UnitType.Carrier: return "Battleship";
            case UnitType.Dreadnought: return "Dreadnought";
            default: return null;
        }
    }

    /// A rival's race-styled design for a catalogue class, from ITS research and species (cached per faction,
    /// class and kit). Null when the class has no designer hull or no race layout passes. Not in the library.
    public static ShipDesign ForRival(Faction f, UnitType t)
    {
        if (f == null || ShipComponents.IsPlayer(f)) return null;
        string hid = RivalHullFor(t);
        var h = hid != null ? DesignBalance.Hull(hid) : null;
        if (h == null || RaceOf(f) < 0) return null;
        string key = f.id + "|" + RaceOf(f) + "|" + h.id + "|" + RaceLayout.KitKey(h, ShipDesignLibrary.DefaultRole(h.id), RaceOf(f), f);
        if (rivalCache.TryGetValue(key, out var d)) return d;
        d = Generate(h, null, f);
        if (d != null) d.name = $"{f.name} {h.name}";
        rivalCache[key] = d;
        return d;
    }

    /// Hulls a sandbox defaults file (ShipDesignLibrary.DefaultsFile) has a design for.
    static HashSet<string> DefaultsFileHulls()
    {
        var set = new HashSet<string>();
        try
        {
            string path = System.IO.Path.Combine(Application.persistentDataPath, ShipDesignLibrary.DefaultsFile);
            if (!System.IO.File.Exists(path)) return set;
            var dto = JsonUtility.FromJson<ShipDesignListDTO>(System.IO.File.ReadAllText(path));
            if (dto?.designs != null)
                foreach (var x in dto.designs) if (x != null && !string.IsNullOrEmpty(x.hull)) set.Add(ShipDesign.MigrateHull(x.hull, x.role));
        }
        catch (System.Exception e) { Debug.LogWarning($"[RaceDesigns] defaults file unreadable: {e.Message}"); }
        return set;
    }

    // ============================================================================================
    // The layout. Ported 1:1 from the JS mirror (r1/race.mjs); the section Plan, role styles and the shares of
    // guns / point defence / hangars / shields / sensors are ShipDesignLibrary.ShapedLayout's.
    // ============================================================================================
    sealed class RaceLayout
    {
        const int HM = 12, NJ = 2 * HM + 1;
        const int SE = 0, SN = 1, SM = 2, SS = 3, SP = 4;
        const int StLine = 0, StArty = 1, StEscort = 2, StCarrier = 3, StMissile = 4, StRaider = 5, StBulwark = 6, StCivil = 7;
        static readonly int[] DX = { 1, -1, 0, 0 }, DY = { 0, 0, 1, -1 };

        static int Rnd(double v) => (int)System.Math.Floor(v + 0.5);

        static int StyleOf(string role)
        {
            switch (role)
            {
                case "FireSupport": case "Firepower": case "SiegeCommand": return StArty;
                case "LightEscort": case "Screen": case "CruiserEscort": return StEscort;
                case "Carrier": return StCarrier;
                case "Saturation": case "Precision": return StMissile;
                case "ScoutRaider": return StRaider;
                case "Bulwark": return StBulwark;
                case "Explorer": case "Surveyor": case "Constructor": case "Freighter": return StCivil;
                default: return StLine;
            }
        }

        /// The silhouette, stern to bow: {kind, length, half-width at the stern end, at the bow end, keel gap}.
        /// Warships: ShapedLayout.Plan. Squadrons and civilian hulls: small plans of their own.
        static List<int[]> Plan(string hullId, int style)
        {
            var P = new List<int[]>();
            void Add(int k, int n, int a, int b, int g) => P.Add(new[] { k, n, a, b, g });
            switch (hullId)
            {
                case "Fighter": Add(SE, 1, 1, 1, 0); Add(SM, 2, 1, 1, 0); Add(SS, 2, 2, 2, 0); Add(SP, 2, 1, 0, 0); break;
                case "Bomber": Add(SE, 1, 1, 1, 0); Add(SM, 2, 1, 1, 0); Add(SS, 2, 2, 2, 0); Add(SP, 3, 1, 0, 0); break;
                case "Scout": Add(SE, 1, 1, 1, 0); Add(SM, 2, 1, 1, 0); Add(SP, 3, 1, 0, 0); break;
                case "Science": Add(SE, 1, 1, 1, 0); Add(SM, 3, 1, 1, 0); Add(SP, 2, 1, 0, 0); break;
                case "Construction": Add(SE, 1, 1, 1, 0); Add(SM, 3, 2, 2, 0); Add(SP, 2, 1, 0, 0); break;
                case "Cargo": Add(SE, 2, 2, 2, 0); Add(SM, 5, 2, 2, 0); Add(SP, 2, 2, 1, 0); break;
                case "Corvette":
                    if (style == StRaider) { Add(SE, 2, 1, 1, 0); Add(SM, 4, 2, 2, 0); Add(SN, 1, 1, 1, 0); Add(SP, 3, 1, 0, 0); }
                    else { Add(SE, 2, 1, 1, 0); Add(SN, 1, 1, 1, 0); Add(SS, 3, 3, 3, 0); Add(SP, 4, 2, 0, 0); }
                    break;
                case "MissileBoat":
                    Add(SE, 2, 2, 2, 0); Add(SN, 1, 1, 1, 0); Add(SS, 4, 3, 3, 0); Add(SM, 2, 2, 2, 0); Add(SP, 4, 2, 1, 0);
                    break;
                case "Gunship":
                    if (style == StArty) { Add(SE, 2, 2, 2, 0); Add(SN, 2, 1, 1, 0); Add(SS, 3, 3, 3, 0); Add(SM, 2, 2, 2, 0); Add(SP, 6, 2, 1, 0); }
                    else { Add(SE, 2, 3, 2, 0); Add(SN, 1, 1, 1, 0); Add(SS, 4, 4, 4, 0); Add(SM, 2, 2, 2, 0); Add(SP, 4, 2, 0, 0); }
                    break;
                case "Destroyer":
                    Add(SE, 3, 3, 2, 0); Add(SN, 1, 2, 2, 0); Add(SS, 4, 4, 4, 0); Add(SM, 3, 2, 2, 0); Add(SP, 7, 2, 0, 0);
                    break;
                case "Cruiser":
                    if (style == StCarrier) { Add(SE, 3, 3, 3, 0); Add(SN, 1, 2, 2, 0); Add(SS, 7, 5, 5, 0); Add(SM, 3, 3, 3, 0); Add(SP, 8, 3, 0, 0); }
                    else { Add(SE, 3, 4, 3, 0); Add(SN, 2, 2, 2, 0); Add(SS, 4, 5, 5, 0); Add(SM, 2, 3, 3, 0); Add(SS, 3, 4, 4, 0); Add(SP, 9, 3, 0, 0); }
                    break;
                case "Battleship":
                    if (style == StBulwark) { Add(SE, 3, 4, 3, 0); Add(SN, 2, 3, 3, 0); Add(SS, 8, 6, 6, 0); Add(SM, 3, 4, 4, 0); Add(SP, 10, 4, 1, 0); }
                    else { Add(SE, 3, 5, 3, 0); Add(SN, 2, 2, 2, 0); Add(SS, 4, 5, 5, 0); Add(SM, 2, 3, 3, 0); Add(SS, 4, 5, 5, 0); Add(SM, 2, 3, 3, 0); Add(SP, 12, 3, 0, 0); }
                    break;
                case "Dreadnought":
                    Add(SE, 4, 6, 4, 0); Add(SN, 2, 3, 3, 0); Add(SS, 5, 6, 6, 0); Add(SM, 2, 4, 4, 0); Add(SS, 5, 6, 6, 0); Add(SM, 3, 3, 3, 0);
                    Add(SP, 6, 3, 2, 0); Add(SP, 3, 5, 5, 0); Add(SP, 4, 3, 1, 0);
                    break;
                case "Titan":
                    Add(SE, 3, 6, 5, 2); Add(SE, 1, 4, 4, 0); Add(SN, 2, 3, 3, 0); Add(SS, 6, 6, 6, 0); Add(SM, 2, 3, 3, 0); Add(SS, 6, 6, 6, 0);
                    Add(SM, 3, 4, 4, 0); Add(SP, 15, 4, 1, 0);
                    break;
                default:
                    Add(SE, 3, 3, 2, 0); Add(SN, 1, 2, 2, 0); Add(SS, 4, 4, 4, 0); Add(SM, 3, 2, 2, 0); Add(SP, 7, 2, 0, 0);
                    break;
            }
            return P;
        }

        /// The base profile from the plan.
        sealed class Profile { public int L; public int[] hw, gw, kind; }

        static Profile BaseProfile(string hullId, int style)
        {
            var plan = Plan(hullId, style);
            int L = 0;
            foreach (var sec in plan) L += sec[1];
            L = Mathf.Min(L, ShipDesign.CanvasW - 2);
            var B = new Profile { L = L, hw = new int[L], gw = new int[L], kind = new int[L] };
            int px = 0;
            foreach (var sec in plan)
                for (int i = 0; i < sec[1] && px < L; i++, px++)
                {
                    double t = sec[1] <= 1 ? 0.0 : (double)i / (sec[1] - 1);
                    B.hw[px] = Mathf.Clamp(Rnd(sec[2] + (sec[3] - sec[2]) * t), 0, HM);
                    B.kind[px] = sec[0];
                    B.gw[px] = Mathf.Min(sec[4], B.hw[px]);
                }
            return B;
        }

        /// The race's silhouette from the base one: body half-widths `f` (before scaling), length, kinds, keel
        /// gap, minimum widths, and decoration (tiles beyond the body: wings, fins, horns, blades, shards, lobes).
        sealed class Shape { public int L; public int[] kind, gw, deco, minW; public double[] f; }

        static Shape RaceShape(int sp, Profile B, int size)
        {
            int L0 = B.L;
            int W0 = 0; foreach (var v in B.hw) W0 = Mathf.Max(W0, v);
            int L = L0;
            if (sp == 1) L = Mathf.Max(5, Rnd(L0 * 0.88));
            else if (sp == 4) L = Mathf.Min(ShipDesign.CanvasW - 2, Mathf.Max(6, Rnd(L0 * 1.06)));
            var S = new Shape { L = L, kind = new int[L], gw = new int[L], deco = new int[L], minW = new int[L], f = new double[L] };
            var f = S.f; var deco = S.deco;
            int Src(int xi) => Mathf.Min(L0 - 1, xi * L0 / L);
            for (int x = 0; x < L; x++) S.kind[x] = B.kind[Src(x)];
            int eng = 0; while (eng < L && S.kind[eng] == SE) eng++;
            int prow = L; for (int x = 0; x < L; x++) if (S.kind[x] == SP) { prow = x; break; }
            bool big = size >= DesignBalance.BigHullSize;   // 2026-12-14 Master Outline sizes: cruiser and up (was 10)
            switch (sp)
            {
                case 0:
                {   // TERRAN
                    int engW = 0; for (int x = 0; x < eng; x++) engW = Mathf.Max(engW, B.hw[x]);
                    for (int x = 0; x < L; x++) { f[x] = B.hw[x]; S.gw[x] = B.gw[x]; }
                    for (int x = 0; x < eng; x++) f[x] = engW;
                    for (int x = prow; x < L; x++) f[x] = B.hw[Mathf.Min(L - 1, prow + 2 * ((x - prow) / 2))];
                    for (int x = 0; x < L;)
                    {
                        if (S.kind[x] != SS) { x++; continue; }
                        int e = x; while (e < L && S.kind[e] == SS) e++;
                        if (e - x >= 3) { f[x] += 1; f[e - 1] += 1; }
                        x = e;
                    }
                    if (size >= 4 && eng < L) deco[eng] = Mathf.Max(0, engW + (big ? 3 : 2) - Rnd(f[eng]));
                    break;
                }
                case 1:
                {   // AQUARII
                    for (int x = 0; x < L; x++) f[x] = B.hw[Src(x)] * 1.25;
                    var g = (double[])f.Clone();
                    for (int x = 0; x < L; x++) f[x] = (g[Mathf.Max(0, x - 1)] + 2 * g[x] + g[Mathf.Min(L - 1, x + 1)]) / 4.0;
                    for (int x = 0; x < L; x++)
                        if (S.kind[x] == SN) f[x] = System.Math.Max(f[x], System.Math.Min(f[Mathf.Max(0, x - 1)], f[Mathf.Min(L - 1, x + 1)]) - 0.5);
                    double pw = prow < L ? f[Mathf.Max(0, prow - 1)] : 1.0;
                    for (int x = prow; x < L; x++) { double t = (double)(x - prow + 1) / (L - prow); f[x] = pw * System.Math.Sqrt(System.Math.Max(0.0, 1 - t * t)); }
                    for (int pass = 0; pass < 2; pass++)
                        for (int x = 1; x < L; x++)
                        {
                            f[x] = System.Math.Max(f[x], f[x - 1] - 1);
                            f[L - 1 - x] = System.Math.Max(f[L - 1 - x], f[L - x] - 1);
                        }
                    f[L - 1] = 0;
                    int n = Mathf.Max(2, Rnd(L * 0.2)), E = Mathf.Max(2, Rnd(W0 * 0.75));
                    int a = Mathf.Max(0, eng - 1);
                    for (int i = 0; i < n && a + i < L; i++) deco[a + i] = Mathf.Max(0, Rnd((double)E * (n - i) / n));
                    break;
                }
                case 2:
                {   // PYROTHIAN
                    int xm = eng; for (int x = eng; x < prow; x++) if (B.hw[x] >= B.hw[xm]) xm = x;
                    if (xm >= L - 2) xm = Mathf.Max(0, L - 3);
                    int Wm = W0 + 1;
                    for (int x = 0; x < L; x++) { f[x] = B.hw[x]; S.gw[x] = B.gw[x]; }
                    for (int x = eng; x < xm; x++) f[x] = System.Math.Max(B.hw[x], Wm - (xm - x) * 0.5);
                    for (int x = xm; x < L; x++) f[x] = (double)Wm * (L - 1 - x) / (L - 1 - xm);
                    deco[0] = big ? 3 : 2; if (L > 5) deco[1] = big ? 2 : 1; if (big && L > 8) deco[2] = 1;
                    if (size >= 4) { int n = big ? 3 : 2; for (int i = 0; i < n; i++) if (xm - i >= 2) deco[xm - i] = Mathf.Max(deco[xm - i], n - i); }
                    break;
                }
                case 3:
                {   // CRYITHN
                    int xm = Rnd(L * 0.48), s0 = Mathf.Max(1, Rnd(L * 0.1)), ws = Mathf.Max(1, Rnd(W0 * 0.3)), Wd = W0 + 1;
                    for (int x = 0; x < L; x++)
                    {
                        if (x < s0) f[x] = ws;
                        else if (x <= xm) f[x] = ws + (double)(Wd - ws) * (x - s0 + 1) / (xm - s0 + 1);
                        else f[x] = (double)Wd * (L - 1 - x) / (L - 1 - xm);
                        if (x < s0) S.minW[x] = 1;
                    }
                    {
                        int E = Mathf.Max(2, Rnd(W0 * 0.8));
                        deco[xm] = E;
                        if (xm > 0) deco[xm - 1] = Mathf.Max(deco[xm - 1], Mathf.Max(1, Rnd(E * 0.45)));
                        if (xm + 1 < L) deco[xm + 1] = Mathf.Max(deco[xm + 1], Mathf.Max(1, Rnd(E * 0.45)));
                    }
                    if (big)
                    {
                        int xs = Mathf.Max(s0 + 1, xm - Rnd(L * 0.22)); deco[xs] = Mathf.Max(1, Rnd(W0 * 0.35));
                        int xb = Mathf.Min(L - 3, xm + Rnd(L * 0.2)); deco[xb] = Mathf.Max(deco[xb], Mathf.Max(1, Rnd(W0 * 0.3)));
                    }
                    break;
                }
                case 4:
                {   // SYLVAN
                    int st = Mathf.Max(2, Rnd(L * 0.2)), ws = Mathf.Max(1, Rnd(W0 * 0.25)), Wl = W0 + 1;
                    for (int x = 0; x < L; x++)
                    {
                        if (x < st) { f[x] = ws; S.minW[x] = 1; continue; }
                        double t = (double)(x - st + 1) / (L - st);
                        f[x] = System.Math.Max(t < 0.4 ? ws : 0, Wl * System.Math.Pow(System.Math.Sin(System.Math.PI * System.Math.Pow(t, 0.7)), 0.85));
                    }
                    f[L - 1] = 0;
                    int lw = Mathf.Max(1, Rnd(W0 * 0.6));
                    int[] lobe = { Mathf.Max(1, Rnd(lw * 0.6)), lw, Mathf.Max(1, Rnd(lw * 0.6)) };
                    for (int i = 0; i < 3; i++) { int x = st - 3 + i; if (x >= 0) deco[x] = lobe[i]; }
                    break;
                }
                default:
                    for (int x = 0; x < L; x++) { f[x] = B.hw[x]; S.gw[x] = B.gw[x]; }
                    break;
            }
            return S;
        }

        sealed class Targets { public int drives, armour, guns; }

        // ---- per run ----
        HullBalance hull;
        RoleBalance roleB;
        Faction owner;
        string role;
        int sp, st, L, prowX, midX0, engEnd, budget, perRoom;
        int[] hw, gw, bw, kind;
        int[,] depth;
        string[,] cellId;
        int[,] cellTag;
        int rooms, drivesPlaced;
        private int lastDrives, lastArmour, lastGuns;
        Targets targets;
        private string weapon, reactorId, thrusterId, pdId, shieldId, sensorId, armourId, torpId, hangarId, cicId, spinalId, ftlId;
        private int ftlNeed, wantGuns, wantPd, wantHangar, wantShield, wantSensor, sideDepth, chunk;
        bool big, civil, needsControl;
        float perReactor;
        FtlMethod ftlMethod;
        readonly List<KeyValuePair<string, int>> payload = new List<KeyValuePair<string, int>>();

        /// May this owner field the block (its research and species; the hull's and role's own gating tech
        /// counts, as those designs are hidden until it is researched)? Race blocks only for this race.
        bool Have(string cid)
        {
            var c = ShipComponents.Get(cid);
            if (c == null) return false;
            if (c.species >= 0 && c.species != sp) return false;
            if (ShipComponents.UnlockedFor(c, owner)) return true;
            return !string.IsNullOrEmpty(c.tech) && (c.tech == hull.unlockTech || (roleB != null && c.tech == roleB.unlockTech));
        }

        public static ShipDesign Make(HullBalance h, string role, RoleBalance rb, int sp, Faction owner)
        {
            int style = StyleOf(role);
            var B = BaseProfile(h.id, style);
            if (B.L < 3) return null;
            // The base first: the drive count, plates and guns every race matches.
            var plainLay = new RaceLayout();
            var plainD = plainLay.Run(h, role, rb, -1, owner, B, null);
            Targets t = plainD == null ? null : new Targets { drives = plainLay.lastDrives, armour = plainLay.lastArmour, guns = plainLay.lastGuns };
            var lay = new RaceLayout();
            return lay.Run(h, role, rb, sp, owner, B, t);
        }

        /// What the owner's kit is for a hull and role (cache key for rivals: a new block means a new design).
        public static string KitKey(HullBalance h, string role, int sp, Faction owner)
        {
            var lay = new RaceLayout();
            lay.Setup(h, role, DesignBalance.Role(role), sp, owner);
            return string.Join(",", new[] { lay.weapon, lay.reactorId, lay.thrusterId, lay.pdId, lay.shieldId, lay.sensorId, lay.armourId,
                lay.torpId, lay.hangarId, lay.cicId, lay.spinalId, lay.ftlId, lay.ftlNeed.ToString() });
        }


        bool InHull(int x, int y) { int ay = System.Math.Abs(y); return x >= 0 && x < L && ay <= hw[x] && ay >= gw[x]; }
        bool InBody(int x, int y) => InHull(x, y) && System.Math.Abs(y) <= bw[x];
        bool AftExp(int x, int y) => !InHull(x - 1, y);
        bool FwdExp(int x, int y) => !InHull(x + 1, y);
        bool SideExp(int x, int y) => !InHull(x, y + 1) || !InHull(x, y - 1);
        bool Exposed(int x, int y) => AftExp(x, y) || FwdExp(x, y) || SideExp(x, y);
        bool Free(int x, int y) => InHull(x, y) && cellId[x, y + HM] == null;
        string IdAt(int x, int y) => InHull(x, y) ? cellId[x, y + HM] : null;
        void Put(int x, int y, string cid, int t) { cellId[x, y + HM] = cid; cellTag[x, y + HM] = t; }
        int PutUnit(int x, int y, string cid, int t)
        {
            Put(x, y, cid, t);
            if (y != 0) Put(x, -y, cid, t + (t >= 1000 ? 1 : 0));
            return y == 0 ? 1 : 2;
        }

        static float Power(string cid) { var c = ShipComponents.Get(cid); return c != null ? c.power : 0f; }

        /// The kit: what this owner's design of this hull and role carries.
        private void Setup(HullBalance h, string role0, RoleBalance rb, int sp0, Faction owner0)
        {
            hull = h; role = role0; roleB = rb; sp = sp0; owner = owner0;
            st = StyleOf(role);
            big = h.size >= DesignBalance.BigHullSize;   // 2026-12-14: cruiser and up (was 10)
            civil = st == StCivil;
            needsControl = ShipDesign.HullNeedsControl(h);
            weapon = StartWeapon();
            if (h.id == "Bomber") weapon = Have("ion") && !Have("torpedo") ? "ion" : "torpedo";
            var wDef = ShipComponents.Get(weapon);
            var fam = wDef != null ? wDef.family : WeaponFamily.Energy;
            if (sp == 0 && fam == WeaponFamily.Kinetic && Have("rail_tr_coil")) weapon = "rail_tr_coil";
            if (sp == 2 && fam == WeaponFamily.Energy && Have("py_resonance")) weapon = "py_resonance";
            if (sp == 3 && weapon == "laser" && Have("laser_cr_ice")) weapon = "laser_cr_ice";
            if (sp == 4 && weapon == "missile" && Have("sy_seedpod")) weapon = "sy_seedpod";
            reactorId = sp == 2 && Have("pwr_py_magma") ? "pwr_py_magma" : sp == 3 && Have("pwr_cr_supercool") ? "pwr_cr_supercool" : "pwr_fission";
            thrusterId = sp == 4 && Have("thr_sy_sail") ? "thr_sy_sail" : "thr_chem";
            perReactor = Mathf.Max(1f, -Power(reactorId));
            pdId = civil || h.squadron ? null : Have("pd_tracking") ? "pd_tracking" : Have("pd_pdc") ? "pd_pdc" : Have("pd_flak") ? "pd_flak" : null;
            shieldId = civil || h.squadron || !Have("shield_gen") ? null : sp == 1 && Have("shield_aq_film") ? "shield_aq_film" : "shield_gen";
            sensorId = !Have("sensor") ? null : sp == 1 && Have("sensor_aq_sonar") ? "sensor_aq_sonar" : sp == 3 && Have("sensor_cr_lens") ? "sensor_cr_lens" : "sensor";
            // composite plating as the shared standard designs use it (a starting tech; the hull is what's gated)
            armourId = ShipComponents.Get("arm_composite") != null ? "arm_composite" : ShipDesign.FrameId;
            if (sp == 0 && Have("arm_tr_modular")) armourId = "arm_tr_modular";
            if (sp == 1 && Have("arm_aq_hydraulic")) armourId = "arm_aq_hydraulic";
            if (sp == 2 && Have("arm_py_slag")) armourId = "arm_py_slag";
            if (sp == 2 && st == StBulwark && Have("arm_py_carapace")) armourId = "arm_py_carapace";
            if (sp == 4 && Have("arm_sy_bark")) armourId = "arm_sy_bark";
            torpId = st == StMissile && Have("torpedo") ? "torpedo" : null;
            hangarId = st == StCarrier && h.hangarAllowed ? (sp == 1 && Have("hangar_aq_brood") ? "hangar_aq_brood" : Have("hangar") ? "hangar" : null) : null;
            cicId = sp == 0 && h.flagship && Have("command_tr_cic") ? "command_tr_cic" : null;
            spinalId = null;
            // 2026-12-14 Master Outline sizes: line ships of Dreadnought size and up (was 24); any hull that may mount one (was 6)
            if ((st == StArty || st == StLine && h.size >= DesignBalance.CapitalHullSize) && h.size >= DesignBalance.SpinalMinSize)
            {
                if (fam == WeaponFamily.Energy && Have("spinal_lance")) spinalId = "spinal_lance";
                else if (fam == WeaponFamily.Kinetic && Have("spinal_rail")) spinalId = "spinal_rail";
            }
            // FTL: the owner's primary drive at its level (player: FtlRules.PrimaryDriveMethod; rival: the first
            // drive method it owns), full rating, when this hull takes one
            ftlId = null; ftlNeed = 0; ftlMethod = FtlMethod.Sublight;
            if (FtlRules.HullTakesDrive(h))
            {
                ftlMethod = DriveMethodOf(owner);
                var drive = FtlRules.NeedsDrive(ftlMethod) ? ShipComponents.Get(FtlRules.DriveIdOf(ftlMethod)) : null;
                if (drive != null && drive.ftlDrive > 0f)
                {
                    int lvl = ShipComponents.IsPlayer(owner) ? FtlRules.PlayerLevel() : FtlRules.LevelOf(owner);
                    float per = drive.ftlDrive * FtlRules.RatingMult(lvl);
                    ftlId = drive.id;
                    ftlNeed = Mathf.Max(1, Mathf.CeilToInt(FtlRules.DriveNeeded(DesignBalance.WeightedSize(h, h.size)) / Mathf.Max(0.1f, per) - 0.001f));
                }
            }
            // civilian payload (ShipDesignLibrary.CivilianPayload / CivilianExtra); a Scout's sensors are the race's
            payload.Clear();
            if (ShipDesignLibrary.CivilianPayload(h.id, out string bay, out int bays) && bay != null && bays > 0)
                payload.Add(new KeyValuePair<string, int>(bay == "sensor" && sensorId != null ? sensorId : bay, bays));
            if (ShipDesignLibrary.CivilianExtra(h.id, out string extra, out int extras) && extra != null && extras > 0)
                payload.Add(new KeyValuePair<string, int>(extra, extras));

            var probe = new ShipDesign { hull = h.id, size = h.size };
            budget = Mathf.Max(4, probe.InteriorBudget);
            perRoom = Mathf.Max(1, DesignBalance.Current.controlPerRoom);
            double gunShare = civil ? 0.0 : st == StEscort && pdId != null ? 0.30 : st == StCarrier ? 0.24 : st == StBulwark ? 0.34 : 0.40;
            double pdShare = pdId == null ? 0.0 : st == StEscort ? 0.12 : st == StBulwark || st == StCarrier ? 0.06 : big ? 0.04 : 0.0;
            wantGuns = civil ? 0 : Mathf.Max(2, Rnd(budget * gunShare));
            wantPd = Rnd(budget * pdShare); if (wantPd % 2 == 1) wantPd++;
            wantHangar = hangarId != null ? Mathf.Max(2, Rnd(budget * 0.25)) : 0;
            // 2026-12-14 Master Outline sizes: destroyer+ (was 6), battleship+ (was 16); 4 unchanged
            wantShield = shieldId == null ? 0 : st == StBulwark || st == StEscort ? (big ? 4 : 2) : big ? 2 : h.size >= DesignBalance.SpinalMinSize ? 1 : 0;
            wantSensor = civil || sensorId == null ? 0 : h.size >= DesignBalance.HeavyHullSize || st == StRaider && h.size >= 4 ? 2 : h.size >= 4 || st == StRaider ? 1 : 0;
            sideDepth = big ? 2 : 1;
            chunk = h.size >= DesignBalance.CapitalHullSize ? 8 : big ? 6 : 4;   // 2026-12-14: dreadnought+ (was 24)
        }

        /// The player's starting weapon; a rival's best researched one in its race's order of preference.
        string StartWeapon()
        {
            if (ShipComponents.IsPlayer(owner))
                return EmpireStart.Weapon == StartingWeapon.Energy ? "laser" : EmpireStart.Weapon == StartingWeapon.Ballistic ? "autocannon" : "missile";
            string[] pref;
            switch (sp)
            {
                case 0: pref = new[] { "autocannon", "laser", "missile" }; break;
                case 1: pref = new[] { "missile", "laser", "autocannon" }; break;
                case 2: pref = new[] { "laser", "autocannon", "missile" }; break;
                case 3: pref = new[] { "laser", "missile", "autocannon" }; break;
                default: pref = new[] { "missile", "autocannon", "laser" }; break;
            }
            foreach (var w in pref) { var c = ShipComponents.Get(w); if (c != null && ShipComponents.UnlockedFor(c, owner)) return w; }
            return pref[0];
        }

        static FtlMethod DriveMethodOf(Faction owner)
        {
            if (ShipComponents.IsPlayer(owner)) return FtlRules.PrimaryDriveMethod();
            if (FtlRules.Owns(owner, FtlMethod.Hyperlane)) return FtlMethod.Hyperlane;
            if (FtlRules.Owns(owner, FtlMethod.Jump)) return FtlMethod.Jump;
            if (FtlRules.Owns(owner, FtlMethod.Warp)) return FtlMethod.Warp;
            return FtlMethod.Sublight;
        }

        private ShipDesign Run(HullBalance h, string role0, RoleBalance rb, int sp0, Faction owner0, Profile B, Targets t)
        {
            Setup(h, role0, rb, sp0, owner0);
            targets = t;
            if (sp < 0)
            {
                L = B.L; hw = (int[])B.hw.Clone(); gw = (int[])B.gw.Clone(); kind = (int[])B.kind.Clone(); bw = (int[])B.hw.Clone();
            }
            else
            {
                var S = RaceShape(sp, B, h.size);
                L = S.L; kind = S.kind;
                // area match: scale the body so it holds about as many tiles as the base
                int area0 = 0;
                for (int x = 0; x < B.L; x++) area0 += 2 * B.hw[x] + 1 - (B.gw[x] > 0 ? 2 * B.gw[x] - 1 : 0);
                int[] best = null; int bestErr = int.MaxValue;
                for (int k = 0; k <= 20; k++)
                {
                    double s = 0.6 + 0.05 * k;
                    var hh = new int[L]; int a = 0;
                    for (int x = 0; x < L; x++)
                    {
                        hh[x] = Mathf.Clamp(Rnd(S.f[x] * s), S.minW[x], HM - 3);
                        int g = Mathf.Min(S.gw[x], hh[x]);
                        a += 2 * hh[x] + 1 - (g > 0 ? 2 * g - 1 : 0);
                    }
                    int err = System.Math.Abs(a - area0);
                    if (err < bestErr) { bestErr = err; best = hh; }
                }
                bw = best;
                gw = new int[L]; hw = new int[L];
                for (int x = 0; x < L; x++) { gw[x] = Mathf.Min(S.gw[x], bw[x]); hw[x] = Mathf.Min(HM, bw[x] + S.deco[x]); }
            }
            if (L < 3) return null;
            // depth: steps to the nearest skin tile (1 on the skin)
            depth = new int[L, NJ];
            {
                var q = new List<Vector2Int>();
                for (int x = 0; x < L; x++)
                    for (int y = -hw[x]; y <= hw[x]; y++)
                        if (InHull(x, y) && Exposed(x, y)) { depth[x, y + HM] = 1; q.Add(new Vector2Int(x, y)); }
                for (int qi = 0; qi < q.Count; qi++)
                {
                    var c = q[qi];
                    int dv = depth[c.x, c.y + HM];
                    for (int di = 0; di < 4; di++)
                    {
                        int nx = c.x + DX[di], ny = c.y + DY[di];
                        if (InHull(nx, ny) && depth[nx, ny + HM] == 0) { depth[nx, ny + HM] = dv + 1; q.Add(new Vector2Int(nx, ny)); }
                    }
                }
            }
            prowX = L; midX0 = -1; engEnd = 0;
            for (int x = 0; x < L; x++)
            {
                if (kind[x] == SP && prowX == L) prowX = x;
                if ((kind[x] == SM || kind[x] == SS) && midX0 < 0) midX0 = x;
            }
            if (midX0 < 0) midX0 = L / 3;
            while (engEnd < L && kind[engEnd] == SE) engEnd++;

            if (ShipComponents.Get(weapon) == null || ShipComponents.Get(reactorId) == null || ShipComponents.Get(thrusterId) == null
                || ShipComponents.Get(ShipDesign.ControlRoomId) == null || ShipComponents.Get(ShipDesign.FrameId) == null) return null;

            int gStart = targets != null ? Mathf.Min(wantGuns, targets.guns) : wantGuns;
            for (int g = gStart; g >= (civil ? 0 : 1); g--)
            {
                if (!Build(g)) continue;
                var d = ToDesign();
                if (!Passes(d)) continue;
                lastGuns = g;
                lastDrives = 0; lastArmour = 0;
                foreach (var p in d.parts)
                {
                    var c = ShipComponents.Get(p.id);
                    if (c != null && c.kind == ComponentKind.Thruster) lastDrives++;
                    if (p.id == armourId && armourId != ShipDesign.FrameId) lastArmour++;
                }
                return d;
            }
            return null;
        }

        /// The designer's own rules: the FTL rating (player: topped up like every standard design), then nothing
        /// that blocks saving or building.
        bool Passes(ShipDesign d)
        {
            if (ShipComponents.IsPlayer(owner))
            {
                if (FtlRules.DesignWantsDrive(d)) ShipDesignLibrary.FitFtlDrive(d);
                if (FtlRules.DesignWantsDrive(d)) return false;
            }
            else if (FtlRules.HullTakesDrive(d.Hull) && FtlRules.NeedsDrive(ftlMethod)
                     && !FtlRules.DesignHasDrive(d, ftlMethod, FtlRules.LevelOf(owner))) return false;
            var probs = d.Problems();
            probs.RemoveAll(ShipDesign.IsWarning);
            return probs.Count == 0;
        }

        int CountControl()
        {
            var seen = new bool[L, NJ];
            int total = 0;
            var stack = new List<Vector2Int>();
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                {
                    if (!InHull(x, y) || seen[x, y + HM]) continue;
                    string cid = cellId[x, y + HM];
                    if (cid == null) continue;
                    int t = cellTag[x, y + HM];
                    seen[x, y + HM] = true;
                    stack.Clear(); stack.Add(new Vector2Int(x, y));
                    while (stack.Count > 0)
                    {
                        var c = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1);
                        for (int di = 0; di < 4; di++)
                        {
                            int nx = c.x + DX[di], ny = c.y + DY[di];
                            if (!InHull(nx, ny) || seen[nx, ny + HM]) continue;
                            if (cellId[nx, ny + HM] == cid && cellTag[nx, ny + HM] == t) { seen[nx, ny + HM] = true; stack.Add(new Vector2Int(nx, ny)); }
                        }
                    }
                    total += ShipDesign.ControlCost(ShipComponents.Get(cid));
                }
            return total;
        }

        /// Arm the lists in order until `want` tiles. Every battery grows from an exposed seed into touching free
        /// body tiles (exposed first, then listed ones, then the nearest), up to `size` tiles a side, so it is one
        /// connected system that touches space whatever the silhouette. Keel batteries stay on the keel.
        int Arm(List<List<Vector2Int>> lists, string cid, int want, int tag0, int size)
        {
            int got = 0, seq = 0;
            var listed = new HashSet<int>();
            foreach (var l in lists) foreach (var s in l) listed.Add(s.x * 100 + s.y);
            var cl = new List<Vector2Int>();
            for (int li = 0; li < lists.Count; li++)
                foreach (var s in lists[li])
                {
                    if (got >= want) return got;
                    int sx = s.x, sy = s.y;
                    if (!Free(sx, sy) || !InBody(sx, sy) || !Exposed(sx, sy)) continue;
                    int t = tag0 + li * 100 + (seq++) * 2;
                    got += PutUnit(sx, sy, cid, t);
                    cl.Clear(); cl.Add(new Vector2Int(sx, sy));
                    while (got < want && cl.Count < size)
                    {
                        int bx = 0, by = 0, bs = int.MaxValue;
                        foreach (var c in cl)
                            for (int di = 0; di < 4; di++)
                            {
                                int nx = c.x + DX[di], ny = c.y + DY[di];
                                if (sy == 0 ? ny != 0 : ny < 1) continue;
                                if (!Free(nx, ny) || !InBody(nx, ny)) continue;
                                if (want - got < (ny == 0 ? 1 : 2)) continue;
                                int sc = (Exposed(nx, ny) ? 0 : 20) + (listed.Contains(nx * 100 + ny) ? 0 : 6) + System.Math.Abs(nx - sx) + System.Math.Abs(ny - sy);
                                if (sc < bs) { bs = sc; bx = nx; by = ny; }
                            }
                        if (bs == int.MaxValue) break;
                        got += PutUnit(bx, by, cid, t);
                        cl.Add(new Vector2Int(bx, by));
                    }
                }
            return got;
        }

        bool Build(int guns)
        {
            cellId = new string[L, NJ];
            cellTag = new int[L, NJ];
            // 1. drives
            drivesPlaced = 0;
            if (targets == null)
            {
                for (int x = 0; x < Mathf.Max(1, engEnd); x++)
                    for (int y = 0; y <= hw[x]; y++)
                        if (InHull(x, y) && AftExp(x, y) && Free(x, y))
                        {
                            drivesPlaced += PutUnit(x, y, thrusterId, 10);
                            if (big && y * 2 <= hw[x] && x + 1 < engEnd && Free(x + 1, y) && !Exposed(x + 1, y)) drivesPlaced += PutUnit(x + 1, y, thrusterId, 10);
                        }
            }
            else
            {
                // one engine block of the base's drive count, grown from the stern: the stern-most free body
                // tile that faces aft (the first) or touches the block, keel first
                int want = targets.drives;
                while (drivesPlaced < want)
                {
                    int bx = -1, by = 0, bs = int.MaxValue;
                    for (int x = 0; x < L; x++)
                        for (int y = 0; y <= bw[x]; y++)
                        {
                            if (!Free(x, y) || !InBody(x, y)) continue;
                            bool touch = false;
                            for (int di = 0; di < 4; di++) if (IdAt(x + DX[di], y + DY[di]) == thrusterId) touch = true;
                            if (!(touch || (drivesPlaced == 0 && AftExp(x, y)))) continue;
                            if (y != 0 && want - drivesPlaced < 2) continue;
                            int sc = x * 32 + y;
                            if (sc < bs) { bs = sc; bx = x; by = y; }
                        }
                    if (bx < 0) break;
                    drivesPlaced += PutUnit(bx, by, thrusterId, 10);
                }
            }
            // 2. FTL drive: one compact block on the keel just ahead of the drives (an exposed tile if it must)
            if (ftlId != null)
            {
                int got = 0;
                for (int pass = 0; pass < 2 && got < ftlNeed; pass++)
                {
                    var cand = new List<Vector2Int>();
                    for (int x = 0; x < L; x++) for (int y = 0; y <= bw[x]; y++) if (InBody(x, y) && (pass == 1 || !Exposed(x, y))) cand.Add(new Vector2Int(x, y));
                    cand.Sort((a, b) => { int c0 = (a.y * 3 + a.x) - (b.y * 3 + b.x); return c0 != 0 ? c0 : a.x - b.x; });
                    foreach (var c in cand) { if (got >= ftlNeed) break; if (Free(c.x, c.y)) got += PutUnit(c.x, c.y, ftlId, 20); }
                }
                if (got < ftlNeed) return false;
            }
            // 3. a spinal mount on the bow tip
            bool tipUsed = false;
            if (spinalId != null && Free(L - 1, 0)) { PutUnit(L - 1, 0, spinalId, 30); tipUsed = true; }
            // 4. battery seeds, y >= 0 (mirrored when placed)
            var keel = new List<Vector2Int>(); var prow = new List<Vector2Int>(); var side = new List<Vector2Int>();
            var shoulder = new List<Vector2Int>(); var aftFace = new List<Vector2Int>(); var flank = new List<Vector2Int>(); var rest = new List<Vector2Int>();
            if (!tipUsed) keel.Add(new Vector2Int(L - 1, 0));
            if (st == StArty && !tipUsed) { int deck = Mathf.Min(L - prowX, big ? 6 : 3); for (int i = 1; i < deck; i++) keel.Add(new Vector2Int(L - 1 - i, 0)); }
            for (int x = L - 1; x >= prowX; x--) for (int y = bw[x]; y >= 1; y--) if (InBody(x, y) && (SideExp(x, y) || FwdExp(x, y))) prow.Add(new Vector2Int(x, y));
            for (int x = L - 1; x >= 0; x--)
                for (int dd = 0; dd < sideDepth; dd++) { if (kind[x] != SS) continue; int y = bw[x] - dd; if (y >= 1) side.Add(new Vector2Int(x, y)); }
            for (int x = 0; x < L; x++)
                for (int y = 1; y <= bw[x]; y++)
                {
                    if (kind[x] == SE || kind[x] == SP || !InBody(x, y)) continue;
                    if (FwdExp(x, y) && !SideExp(x, y)) shoulder.Add(new Vector2Int(x, y));
                    if (AftExp(x, y) && !SideExp(x, y)) aftFace.Add(new Vector2Int(x, y));
                }
            for (int x = prowX - 1; x >= engEnd; x--) if (kind[x] != SS && bw[x] >= 1) flank.Add(new Vector2Int(x, bw[x]));
            // every exposed body tile, bow first, so an unusual silhouette still finds room
            for (int x = L - 1; x >= 0; x--) for (int y = bw[x]; y >= 1; y--) if (InBody(x, y) && Exposed(x, y)) rest.Add(new Vector2Int(x, y));
            var gunLists = new List<List<Vector2Int>>(); var pdLists = new List<List<Vector2Int>>(); var hangarLists = new List<List<Vector2Int>>();
            switch (st)
            {
                case StArty: gunLists.AddRange(new[] { keel, side, prow, shoulder, flank }); pdLists.AddRange(new[] { aftFace, flank }); break;
                case StEscort: gunLists.AddRange(new[] { keel, prow, side, shoulder }); pdLists.AddRange(new[] { shoulder, aftFace, flank, side }); break;
                case StCarrier: hangarLists.AddRange(new[] { side, flank }); gunLists.AddRange(new[] { keel, prow, shoulder, flank, side }); pdLists.AddRange(new[] { aftFace, flank }); break;
                case StMissile: gunLists.AddRange(new[] { keel, prow, side, shoulder, flank }); pdLists.Add(aftFace); break;
                case StRaider: gunLists.AddRange(new[] { keel, prow, shoulder, flank, side }); break;
                case StBulwark: gunLists.AddRange(new[] { keel, side, prow, shoulder }); pdLists.AddRange(new[] { shoulder, aftFace, flank }); break;
                default: gunLists.AddRange(new[] { keel, side, prow, shoulder, flank }); pdLists.AddRange(new[] { aftFace, flank }); break;
            }
            gunLists.Add(rest); pdLists.Add(rest); if (hangarLists.Count > 0) hangarLists.Add(rest);
            int sizeSide = chunk, sizeKeel = st == StArty ? (big ? 6 : 3) : 1;
            if (hangarId != null) Arm(hangarLists, hangarId, wantHangar, 1000, sizeSide);
            int gunsNow = tipUsed ? 1 : 0;
            if (torpId != null) gunsNow += Arm(new List<List<Vector2Int>> { keel, prow, rest }, torpId, Mathf.Max(2, Rnd(guns * 0.35)), 2000, sizeSide);
            if (guns > 0)
            {
                gunsNow += Arm(new List<List<Vector2Int>> { keel }, weapon, Mathf.Min(guns - gunsNow, sizeKeel), 3000, sizeKeel);
                Arm(gunLists.GetRange(1, gunLists.Count - 1), weapon, guns - gunsNow, 3100, sizeSide);
            }
            if (pdId != null) Arm(pdLists, pdId, wantPd, 4000, sizeSide);
            // 5. civilian payload into the body (enclosed first), then sensors at the prow root
            foreach (var pl in payload)
            {
                int n = pl.Value, got = 0;
                for (int pass = 0; pass < 2 && got < n; pass++)
                {
                    var cand = new List<Vector2Int>();
                    for (int x = 0; x < L; x++) for (int y = 0; y <= bw[x]; y++) if (InBody(x, y) && (pass == 1 || !Exposed(x, y))) cand.Add(new Vector2Int(x, y));
                    int pc0 = Rnd((engEnd + prowX) / 2.0);
                    cand.Sort((a, b) =>
                    {
                        int c0 = (System.Math.Abs(a.x - pc0) + a.y * 2) - (System.Math.Abs(b.x - pc0) + b.y * 2);
                        return c0 != 0 ? c0 : a.x - b.x;
                    });
                    foreach (var c in cand) { if (got >= n) break; if (Free(c.x, c.y) && (c.y == 0 || n - got >= 2)) got += PutUnit(c.x, c.y, pl.Key, 40); }
                    foreach (var c in cand)
                    {
                        if (got >= n) break;
                        if (!Free(c.x, c.y)) continue;
                        if (n - got >= 2 || c.y == 0) got += PutUnit(c.x, c.y, pl.Key, 40);
                        else { Put(c.x, c.y, pl.Key, 40); got++; }   // an odd last one off the keel: unmirrored, within budget
                    }
                }
                if (got < n) return false;
            }
            {
                int got = 0;
                for (int x = Mathf.Min(L - 2, prowX); x >= midX0 && got < wantSensor; x--)
                    if (Free(x, 0) && !Exposed(x, 0)) { PutUnit(x, 0, sensorId, 50); got++; }
                for (int x = L - 2; x >= 0 && got < wantSensor; x--)
                    if (Free(x, 0)) { PutUnit(x, 0, sensorId, 50); got++; }
            }
            // 6. shields in the protected core (a thin hull with no enclosed core: any body tile, nearest the middle)
            int cx0 = Rnd((midX0 + prowX) / 2.0 - 1.0);
            var core = new List<Vector2Int>();
            for (int x = engEnd; x < prowX; x++) for (int y = 0; y <= bw[x]; y++) if (InBody(x, y) && !Exposed(x, y)) core.Add(new Vector2Int(x, y));
            for (int x = 0; x < L; x++) for (int y = 0; y <= bw[x]; y++) if (InBody(x, y) && (Exposed(x, y) || x < engEnd || x >= prowX)) core.Add(new Vector2Int(x, y));
            int Outer(Vector2Int k) => Exposed(k.x, k.y) || k.x < engEnd || k.x >= prowX ? 1 : 0;
            int CoreKey(Vector2Int k) => Mathf.Max(System.Math.Abs(k.x - cx0), k.y * 2) * 16 + System.Math.Abs(k.x - cx0) + k.y;
            core.Sort((a, b) =>
            {
                int e0 = Outer(a) - Outer(b);
                if (e0 != 0) return e0;
                int c0 = CoreKey(a) - CoreKey(b);
                if (c0 != 0) return c0;
                return a.x != b.x ? a.x - b.x : a.y - b.y;
            });
            if (shieldId != null)
            {
                int got = 0;
                foreach (var c in core) { if (got >= wantShield) break; if (Free(c.x, c.y)) got += PutUnit(c.x, c.y, shieldId, 70); }
            }
            // 7. the bridge: Control Rooms for every system (a Terran CIC counts two), a block on the keel set back from the middle
            rooms = 0;
            if (needsControl)
            {
                int bridgeX = Mathf.Max(engEnd, midX0 + Mathf.Max(0, (prowX - midX0) * 3 / 10) - 1);
                rooms = Mathf.Max(1, (CountControl() + perRoom - 1) / perRoom);
                int cicLeft = cicId != null ? 1 : 0;
                if (cicLeft > 0) rooms = Mathf.Max(1, rooms - 1);
                var cand = new List<Vector2Int>();
                for (int x = engEnd; x < prowX; x++) for (int y = 0; y <= bw[x]; y++) if (InBody(x, y) && !Exposed(x, y)) cand.Add(new Vector2Int(x, y));
                cand.Sort((a, b) =>
                {
                    int c0 = (System.Math.Abs(a.x - bridgeX) + a.y * 2) - (System.Math.Abs(b.x - bridgeX) + b.y * 2);
                    return c0 != 0 ? c0 : b.x - a.x;
                });
                foreach (var c in core) if (!cand.Contains(c)) cand.Add(c);
                int got = 0;
                for (int pass = 0; pass < 2; pass++)
                    foreach (var c in cand)
                    {
                        if (got >= rooms) break;
                        if (Free(c.x, c.y) && (pass == 1 || c.y == 0 || rooms - got >= 2))
                        {
                            string rid = cicLeft > 0 && c.y == 0 ? cicId : ShipDesign.ControlRoomId;
                            if (rid == cicId) cicLeft = 0;
                            got += PutUnit(c.x, c.y, rid, 60);
                        }
                    }
                if (got < rooms) return false;
                rooms = got + (cicId != null && cicLeft == 0 ? 1 : 0);   // capacity, in rooms
            }
            // 8. reactors for every draw: on big hulls half as packs right inboard of the broadside guns, the rest the core
            float draw = 0f;
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                {
                    string cid = IdAt(x, y);
                    if (cid != null) draw += Mathf.Max(0f, Power(cid));
                }
            int R = draw <= 0.001f ? 0 : Mathf.Max(1, Mathf.CeilToInt(draw / perReactor - 0.001f));
            {
                int got = 0;
                if (big)
                    for (int x = L - 1; x >= 0 && got < R / 2; x--)
                    {
                        if (kind[x] != SS) continue;
                        for (int y = bw[x]; y >= 1; y--)
                        {
                            if (!InBody(x, y)) break;
                            if (cellId[x, y + HM] != null) continue;
                            if (y < bw[x] && cellId[x, y + 1 + HM] == weapon && got + 2 <= R) got += PutUnit(x, y, reactorId, 80);
                            break;
                        }
                    }
                for (int pass = 0; pass < 2; pass++)
                    foreach (var c in core)
                    {
                        if (got >= R) break;
                        if (Free(c.x, c.y) && (pass == 1 || c.y == 0 || R - got >= 2)) got += PutUnit(c.x, c.y, reactorId, 90);
                    }
                if (got < R) return false;
            }
            // 9. armour on every exposed face left, bare frame inside; a Bulwark doubles its belt
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                    if (Free(x, y)) Put(x, y, Exposed(x, y) ? armourId : ShipDesign.FrameId, 0);
            if (st == StBulwark)
                for (int x = engEnd; x < L; x++)
                    for (int y = -hw[x]; y <= hw[x]; y++)
                        if (InHull(x, y) && cellId[x, y + HM] == ShipDesign.FrameId && depth[x, y + HM] == 2) Put(x, y, armourId, 0);
            // a race carries as many plates as the base (within 5%): decoration goes bare first, else a second belt
            if (targets != null && armourId != ShipDesign.FrameId) MatchArmour();
            int used = 0;
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                    if (InHull(x, y) && !ShipDesign.IsArmour(ShipComponents.Get(cellId[x, y + HM]))) used++;
            if (used > budget) return false;
            return !needsControl || CountControl() <= rooms * perRoom;
        }

        void MatchArmour()
        {
            int a = 0;
            for (int x = 0; x < L; x++) for (int y = -hw[x]; y <= hw[x]; y++) if (IdAt(x, y) == armourId) a++;
            int lo = Mathf.FloorToInt(targets.armour * 0.95f), hi = Mathf.CeilToInt(targets.armour * 1.05f);
            var cand = new List<Vector3Int>();
            if (a > hi)
            {
                for (int x = 0; x < L; x++)
                    for (int y = 0; y <= hw[x]; y++)
                        if (IdAt(x, y) == armourId)
                        {
                            bool decoTile = y > bw[x];
                            cand.Add(new Vector3Int(x, y, (decoTile ? 0 : 1000) - y * 10 + (decoTile ? 0 : x)));
                        }
                cand.Sort((p, q) => p.z - q.z);
                foreach (var c in cand)
                {
                    if (a <= hi) break;
                    if (a - (c.y == 0 ? 1 : 2) < lo && (c.y != 0 || a - 1 < lo)) continue;
                    Put(c.x, c.y, ShipDesign.FrameId, 0); if (c.y != 0) Put(c.x, -c.y, ShipDesign.FrameId, 0);
                    a -= c.y == 0 ? 1 : 2;
                }
            }
            else if (a < lo)
            {
                for (int x = 0; x < L; x++)
                    for (int y = 0; y <= hw[x]; y++)
                        if (IdAt(x, y) == ShipDesign.FrameId) cand.Add(new Vector3Int(x, y, depth[x, y + HM] * 100 - y));
                cand.Sort((p, q) => p.z - q.z);
                foreach (var c in cand)
                {
                    if (a >= lo) break;
                    Put(c.x, c.y, armourId, 0); if (c.y != 0) Put(c.x, -c.y, armourId, 0);
                    a += c.y == 0 ? 1 : 2;
                }
            }
        }

        /// The grid as a design: centred on the canvas, the keel on its middle row; one system per (component,
        /// tag), and Normalize splits any that are not one connected run and picks primaries.
        ShipDesign ToDesign()
        {
            var d = new ShipDesign { hull = hull.id, size = hull.size, isDefault = true, name = hull.name + " (standard)", role = role };
            int ox = (ShipDesign.CanvasW - L) / 2, oy = ShipDesign.CanvasH / 2;
            var groups = new Dictionary<string, int>();
            for (int x = 0; x < L; x++)
                for (int y = -hw[x]; y <= hw[x]; y++)
                {
                    if (!InHull(x, y)) continue;
                    string cid = cellId[x, y + HM];
                    if (cid == null) continue;
                    string key = cid + "#" + cellTag[x, y + HM];
                    if (!groups.TryGetValue(key, out int g)) { g = groups.Count + 1; groups[key] = g; }
                    d.parts.Add(new ShipDesignPart { x = ox + x, y = oy + y, id = cid, group = g });
                }
            d.Normalize();
            return d;
        }
    }
}
