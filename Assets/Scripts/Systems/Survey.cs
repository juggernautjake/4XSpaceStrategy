using UnityEngine;

// ============================================================================================
// WHAT A WORLD HAS GIVEN UP, AND HOW FAST
//
// Two survey levels, both things you WATCH:
//
//   LEVEL 1 — THE GROUND. The surface map starts veiled and uncovers as the ship works. Finishing it
//             settles the world's habitability. Any ship that can survey at all can do this.
//   LEVEL 2 — WHAT THE GROUND IS WORTH. Every index overlay this world has (SurfaceIndex.Present), the
//             deposits and the hidden sites. SCIENCE SHIPS ONLY.
//
// ---- BAND SURVEYS (2026-12-10) ----------------------------------------------------------------
//
// "Have the ship survey entire rows left to right across the entire map, but only a certain height of
// grids ... a science ship can survey a row across the entire equator at once with two grid rows at
// once. Each pass takes more time depending on how many grids are in that row ... once the ship does
// the middle two rows, it will work on the next highest and next lowest grid rows. Depending on the
// Tech level of the sensors, the science ship can survey more than 2 grid rows at a time. Sensor
// component size determines scanning times."
//
// So both levels now sweep the world in BANDS:
//
//   BAND HEIGHT H  rows per band, from SENSOR TECH (DesignBalance.surveyBandRowsByTier: 2 at Sensors I,
//                  3 at II, 4 at III, 6 at IV or with Phased Sensor Arrays). Empire-wide — BandRows.
//   ORDER          the middle H rows (the equator) first, then the band above, the band below, and
//                  outward alternating to the poles. Row 0 is the south pole, so "above" is +y. The
//                  pole bands may be shorter than H where the world does not divide evenly.
//   SWEEP          each band is swept LEFT -> RIGHT across the full map width by a vertical line; a
//                  tile is revealed once the line has passed its column.
//   TIME           a band costs (width x rows) x tile time, so a wide world takes longer per band. The
//                  tile time is the world's survey time / its cell count, divided by the ship's SPEED:
//                  scan rate (sensor SIZE — ScanRate) x hull survey rate x tech. Never faster than
//                  surveyMinBandSeconds per band, so a small moon is not a strobe.
//
// LEVEL 1 STATE is still one float per grid row (`surveyRows`, the share of that row's columns swept
// from the left) — so the save format did not change, an old save converts row for row, a band is
// just "these H rows advance together", and when the band height changes mid-survey (a Sensors tech
// lands) the rows simply regroup: finished rows stay finished, a band's fill is its least-done row.
// Several ships SPLIT the work: each takes the next unclaimed band (BandForShip), so two ships are two
// sweep lines on two latitudes.
//
// ON A CUBE-SPHERE (2026-12-18) the bands stay LATITUDE bands swept west to east, exactly as on the
// globe's scan effect: a cell is asked about at its place on a virtual lat/long grid of the same W x H
// (SweepCell: its centre's longitude and latitude, SphereGrid.CellUV), so rows, bands, the save format and
// FrontBandOf are unchanged, and the atlas cells light up wherever that band crosses them. The Block
// rectangles (ActiveBlocks / DeepFrontBlocks) are in those virtual rows, not atlas rows, on a cube.
//
// LEVEL 2 is ONE sweep over the world in the same band order, reading every index at once as the line
// passes (it used to be one sweep per index per pass — fifteen full sweeps, which with two-row bands
// would have been a line crossing the map in a third of a second). State is still `deepProgress`
// (0..1 of the world's tiles in band order), so it saves as before. Research ships on the same world
// COMBINE: the one front moves at the sum of their rates.
// ============================================================================================
public static class Survey
{
    /// Kept for the overlay painter's API: the index colour steps an overlay is resolved in. A band
    /// the level-2 sweep has passed is fully resolved now (see RevealOf), so in-progress reveals report
    /// the LAST pass and only `Reached` decides what is drawn.
    public static int Bands => 3;

    /// The highest colour step (0-based, of `steps`) resolved once pass `pass` is complete. -1 before the first.
    public static int ResolvedBand(int pass, int steps) => (pass + 1) * steps / Bands - 1;

    // ============================================================================================
    // HOW LONG
    // ============================================================================================

    /// The world the pacing is quoted against: 200x100, the size most settled worlds come out at.
    const int ReferenceCells = 20_000;

    /// LEVEL 1: seconds (game days) a baseline catalogue scout takes over the whole reference world, and
    /// how that grows with area. 0.55 over 200 s (2026-12-10 owner rule: a band on a WIDER world must take LONGER, so the exponent stays above 0.5; the table below is from the 0.35 trial, see tools/survey-check.mjs for current numbers; was 0.6): at 0.6 the band rework roughly DOUBLED the
    /// biggest worlds against the old block survey, so the exponent was pulled down to land them back
    /// within about 20% of it. Below 0.5 a band on a wider world is a little QUICKER (band time ~
    /// area^(0.35-0.5)); the world as a whole still takes longer. surveyMinBandSeconds went 2 -> 1 so the
    /// research ship is not held up by the floor on the biggest grids.
    ///
    /// At Sensors I (2-row bands), habitability 100, Empire Tech 1, no survey techs (tools/survey-check.mjs):
    ///
    ///   grid      bands   scout: per band / total   before   Research Ship (catalogue): total   before
    ///   10x5          3         11.8s /  30s          8s            10s                          3s
    ///   50x25        13          7.3s / 1.5m        136s            31s                         47s
    ///   100x50       25          5.9s / 2.5m        193s            51s                         67s
    ///   200x100      51          4.8s / 4.0m        273s            83s                         94s
    ///   400x200     101          3.9s / 6.5m        386s           2.2m                        133s
    ///   640x320     161          3.4s / 9.0m        488s           3.1m                        168s
    ///
    /// Mid-size worlds come out a little faster, the biggest within ~11%, the tiniest slower (a whole
    /// world can no longer be swept in a few seconds). Sensors II-IV (3/4/6 rows) do not change the
    /// total, only how many bands it is split into; bigger arrays (scan rate) and survey techs buy it back.
    public const float ReferenceSurveySeconds = 200f;
    const float GroundSizeExponent = 0.55f;

    /// LEVEL 2: seconds per cell on the reference world before ship rate, and the area exponent. The
    /// deep survey keeps the curve it was tuned on (see DeepSeconds).
    public const float SecondsPerCell = 0.0013f;
    const float SizeExponent = 0.55f;
    public const float DeepSecondsPerCellScale = 1.6f;

    /// A deep survey used to run 1.75 sweeps per index (passes weighted 1 : 1/2 : 1/4). It is one sweep
    /// now, but it is charged the same, so the long second look is as long as it was.
    const float DeepSweepsPerIndex = 1.75f;

    /// The cell count a deep survey is billed for.
    static float ChargedCells(CelestialBody b)
    {
        float cells = Mathf.Max(1, MapMetrics.SurfW(b) * MapMetrics.SurfH(b));
        return ReferenceCells * Mathf.Pow(cells / ReferenceCells, SizeExponent);
    }

    /// Survey speed from the empire: every tier of Empire Tech past the first, times the survey techs
    /// (TechEffects.SurveySpeedMult — Sensors I-IV, Autonomous Survey Drones). Higher is faster.
    public static float TechSpeedMultiplier
        => (1f + 0.20f * Mathf.Max(0, EmpireTech.Level - 1)) * Mathf.Max(1f, TechEffects.SurveySpeedMult);

    /// A world trying to kill the survey team is slower to map whatever its size.
    static float Hostility(CelestialBody b, float worst)
        => b != null ? Mathf.Lerp(1f, worst, Mathf.Clamp01((100f - b.habitability) / 100f)) : 1f;

    // ---- Scan rate: SENSOR SIZE ------------------------------------------------------------------

    /// How fast this ship's sensors read ground, from the SIZE of its sensor systems. A designed ship:
    /// surveyScanBase + surveyScanPerTile x (sensor / scope tiles) + surveyScanPerSurvey x (their survey
    /// stat), times its role's sensor bonus (Explorer, Surveyor) — so a bigger array or more Survey
    /// Scopes scan faster. The standard Science Ship (2 Survey Scopes + 1 Sensor Suite) comes out at 2.2
    /// and the standard Scout (2 Sensor Suites) at 1.0 — the old class figures. A catalogue ship uses
    /// its class default: surveyScanScience for research hulls, 1 for everything else.
    public static float ScanRate(Unit u)
    {
        if (u == null || u.Info == null) return 1f;
        var bal = DesignBalance.Current;
        var d = u.FromDesign ? u.BuiltDesign : null;
        if (d == null) return u.Info.canResearch ? Mathf.Max(0.1f, bal.surveyScanScience) : 1f;

        if (scanCache.TryGetValue(d, out var cached) && cached.parts == d.parts.Count) return cached.rate;

        SensorSize(d, out int tiles, out float points);
        float scan = bal.surveyScanBase + bal.surveyScanPerTile * tiles + bal.surveyScanPerSurvey * points;
        var role = d.Role;
        if (role != null) scan *= 1f + Mathf.Max(0f, role.sensors);
        scan = Mathf.Clamp(scan, 0.25f, Mathf.Max(0.25f, bal.surveyScanMax));

        if (scanCache.Count > 256) scanCache.Clear();
        scanCache[d] = new ScanEntry { parts = d.parts.Count, rate = scan };
        return scan;
    }

    struct ScanEntry { public int parts; public float rate; }
    static readonly System.Collections.Generic.Dictionary<ShipDesign, ScanEntry> scanCache =
        new System.Collections.Generic.Dictionary<ShipDesign, ScanEntry>();

    /// Sensor tiles on a design (any Sensor-kind block, Survey Scopes and drone bays included, plus any
    /// other block with a survey stat) and the sum of their survey stat.
    public static void SensorSize(ShipDesign d, out int tiles, out float points)
    {
        tiles = 0; points = 0f;
        if (d == null || d.parts == null) return;
        for (int i = 0; i < d.parts.Count; i++)
        {
            var p = d.parts[i];
            if (p == null) continue;
            var c = ShipComponents.Get(p.id);
            if (c == null) continue;
            if (c.kind != ComponentKind.Sensor && c.survey <= 0f) continue;
            tiles++;
            points += c.survey;
        }
    }

    /// The scan rate a ship of this kind would have from the catalogue alone — what deep-survey pacing
    /// is normalised against, so a catalogue research ship reads a world exactly as fast as it did.
    static float ClassScanRate(Unit u)
        => (u?.Info != null && u.Info.canResearch) ? Mathf.Max(0.1f, DesignBalance.Current.surveyScanScience) : 1f;

    /// Everything about the SHIP and the EMPIRE that speeds a level-1 survey: scan rate (sensor size) x
    /// the hull's survey rate on a shallow curve x tech.
    public static float ScanSpeed(Unit u)
    {
        float hull = Mathf.Max(0.05f, u?.Info != null ? u.Info.surveyRate : 1f);
        return Mathf.Max(0.05f, ScanRate(u) * (0.6f + 0.4f * hull) * TechSpeedMultiplier);
    }

    // ---- Level 1 ---------------------------------------------------------------------------------

    /// How long a level-1 survey of THIS WORLD takes a baseline scout, before ship, tech or hostility.
    public static float WorldSurveySeconds(CelestialBody b)
    {
        float cells = Mathf.Max(1, MapMetrics.SurfW(b) * MapMetrics.SurfH(b));
        return ReferenceSurveySeconds * Mathf.Pow(cells / ReferenceCells, GroundSizeExponent);
    }

    /// Seconds this ship spends on ONE TILE of this world at level 1.
    public static float TileSeconds(CelestialBody b, Unit u)
    {
        float cells = Mathf.Max(1, MapMetrics.SurfW(b) * MapMetrics.SurfH(b));
        return WorldSurveySeconds(b) * Hostility(b, 1.6f) / (cells * ScanSpeed(u));
    }

    /// The fastest a full-height band may sweep. Shorter pole bands get a share of it.
    static float MinBandSeconds => Mathf.Max(0f, DesignBalance.Current.surveyMinBandSeconds);

    /// Seconds for this ship to sweep one level-1 band of `rows` rows: (width x rows) tiles.
    public static float BandSeconds(CelestialBody b, Unit u, int rows)
    {
        int w = Mathf.Max(1, MapMetrics.SurfW(b));
        rows = Mathf.Max(1, rows);
        float floor = MinBandSeconds * rows / Mathf.Max(1, BandRows(b));
        return Mathf.Max(0.05f, Mathf.Max(floor, rows * w * TileSeconds(b, u)));
    }

    /// How long a whole level-1 survey of this world takes THIS ship working alone: the sum of its bands.
    public static float SurveySeconds(CelestialBody b, Unit u)
    {
        if (b == null) return 1f;
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        int H = BandRows(b);
        Layout(h, H, out int c0, out _, out _);
        int up = h - c0 - H, down = c0;
        float full = BandSeconds(b, u, H);
        float t = full * (1 + up / H + down / H);
        if (up % H > 0) t += BandSeconds(b, u, up % H);
        if (down % H > 0) t += BandSeconds(b, u, down % H);
        return Mathf.Max(1f, t);
    }

    // ---- Level 2 ---------------------------------------------------------------------------------

    /// Seconds for one ship to make one deep-survey-weight sweep of this world (the old per-index unit).
    public static float SweepSeconds(CelestialBody b, Unit u, bool deep)
    {
        if (b == null) return 1f;
        float rate = Mathf.Max(0.05f, u?.Info != null ? u.Info.surveyRate : 1f) * TechSpeedMultiplier;
        // Sensor SIZE, relative to the class default: a designed ship with more Survey Scopes or a bigger
        // array reads faster; a catalogue ship is exactly where it was.
        rate *= ScanRate(u) / ClassScanRate(u);
        // A better research suite and crew read the indexes faster, on the tuned shallow curve.
        // A design's crew is its Science Labs (ShipPerformance.ResearchCrew, 16 per survey point); catalogue: its class.
        if (deep && u != null) rate *= 1f + ShipPerformance.ResearchCrew(u) / 24f;
        float per = SecondsPerCell * (deep ? DeepSecondsPerCellScale : 1f);
        return Mathf.Max(0.01f, ChargedCells(b) * per * Hostility(b, 2.2f) / rate);
    }

    /// How long the whole level-2 survey takes this ship alone: its tuned duration, never faster than
    /// the per-band floor over the world's bands.
    public static float DeepSeconds(CelestialBody b, Unit u)
    {
        if (b == null) return 1f;
        float tuned = SweepSeconds(b, u, true) * DeepSweepsPerIndex * PresentCount(b);
        return Mathf.Max(1f, Mathf.Max(tuned, BandCount(b) * MinBandSeconds));
    }

    /// The fraction of a whole level a ship covers in `dt` seconds.
    public static float Fraction(CelestialBody b, Unit u, float dt, bool deep)
    {
        if (b == null) return 0f;
        float total = deep ? DeepSeconds(b, u) : SurveySeconds(b, u);
        return total <= 0f ? 1f : dt / total;
    }

    // ============================================================================================
    // THE BANDS
    // ============================================================================================

    /// Band height in grid rows from the empire's sensor tech, before clamping to a world.
    public static int BandRowsTech()
    {
        var bal = DesignBalance.Current;
        var table = bal.surveyBandRowsByTier;
        int tier = Mathf.Max(0, TechEffects.SensorTier);
        int rows = (table != null && table.Length > 0) ? table[Mathf.Min(tier, table.Length - 1)] : 2;
        if (TechManager.IsResearched("PH_SENS_ARRAY")) rows = Mathf.Max(rows, bal.surveyBandRowsArray);
        return Mathf.Max(1, rows);
    }

    /// Band height on this world (never taller than the world).
    public static int BandRows(CelestialBody b)
        => Mathf.Clamp(BandRowsTech(), 1, Mathf.Max(1, MapMetrics.SurfH(b)));

    /// Centre band top row `c0`, and how many bands lie above (+y) and below it.
    static void Layout(int h, int H, out int c0, out int nUp, out int nDown)
    {
        H = Mathf.Clamp(H, 1, Mathf.Max(1, h));
        c0 = (h - H) / 2;
        int up = h - c0 - H, down = c0;
        nUp = (up + H - 1) / H;
        nDown = (down + H - 1) / H;
    }

    /// How many bands this world is swept in.
    public static int BandCount(CelestialBody b)
    {
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        Layout(h, BandRows(b), out _, out int nu, out int nd);
        return 1 + nu + nd;
    }

    // Scratch band list (y0, rows) in sweep order. Every use is a synchronous fill-then-read inside one
    // method, so one static buffer serves all; it only allocates when a bigger world needs it to grow.
    static int[] bandY0 = new int[64], bandRowsBuf = new int[64];

    /// Fill the scratch list with this grid's bands in sweep order. Returns the band count.
    static int BuildBands(int h, int H)
    {
        H = Mathf.Clamp(H, 1, Mathf.Max(1, h));
        Layout(h, H, out int c0, out int nu, out int nd);
        int n = 1 + nu + nd;
        if (bandY0.Length < n)
        {
            int cap = Mathf.NextPowerOfTwo(n);
            bandY0 = new int[cap]; bandRowsBuf = new int[cap];
        }
        int i = 0;
        bandY0[i] = c0; bandRowsBuf[i] = H; i++;
        int kMax = Mathf.Max(nu, nd);
        for (int k = 1; k <= kMax; k++)
        {
            if (k <= nu)
            {
                int y0 = c0 + H + (k - 1) * H;
                bandY0[i] = y0; bandRowsBuf[i] = Mathf.Min(H, h - y0); i++;
            }
            if (k <= nd)
            {
                int top = c0 - (k - 1) * H;            // exclusive
                int y0 = Mathf.Max(0, top - H);
                bandY0[i] = y0; bandRowsBuf[i] = top - y0; i++;
            }
        }
        return i;
    }

    /// The band row `y` falls in, closed form (asked per tile by Reached): its place in the sweep
    /// order, its rows, and how many rows every earlier band holds between them.
    static void BandOfRow(int h, int H, int y, out int rank, out int y0, out int rows, out int rowsBefore)
    {
        H = Mathf.Clamp(H, 1, Mathf.Max(1, h));
        Layout(h, H, out int c0, out int nu, out int nd);
        int up = h - c0 - H, down = c0;
        if (y >= c0 + H)
        {
            int k = (y - c0 - H) / H + 1;
            y0 = c0 + H + (k - 1) * H;
            rows = Mathf.Min(H, h - y0);
            rank = 1 + (k - 1) + Mathf.Min(k - 1, nd);
            rowsBefore = H + Mathf.Min(up, (k - 1) * H) + Mathf.Min(down, (k - 1) * H);
        }
        else if (y < c0)
        {
            int k = (c0 - 1 - y) / H + 1;
            int top = c0 - (k - 1) * H;
            y0 = Mathf.Max(0, top - H);
            rows = top - y0;
            rank = 1 + Mathf.Min(k, nu) + (k - 1);
            rowsBefore = H + Mathf.Min(up, k * H) + Mathf.Min(down, (k - 1) * H);
        }
        else
        {
            rank = 0; y0 = c0; rows = H; rowsBefore = 0;
        }
    }

    // ============================================================================================
    // LEVEL 1 — ROWS, BANDS, SHIPS
    // ============================================================================================

    /// This world's per-row fills (share of the row swept from the left), sized to its grid and seeded
    /// from `explorationProgress` if it has none — which is what carries an older save, and what
    /// survives a sandbox resize.
    public static float[] Rows(CelestialBody b)
    {
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        if (b.surveyRows != null && b.surveyRows.Length == h) return b.surveyRows;

        var rows = new float[h];
        SeedRows(b, rows, h, b.explorationProgress);
        b.surveyRows = rows;
        return rows;
    }

    /// Lay `progress` over the rows in BAND order: the first bands full, one part-swept, the rest
    /// empty — the shape the survey itself would have left, so a converted save looks like a survey
    /// caught mid-sweep.
    static void SeedRows(CelestialBody b, float[] rows, int h, float progress)
    {
        int n = BuildBands(h, BandRows(b));
        float left = Mathf.Clamp01(progress) * h;
        for (int i = 0; i < n; i++)
        {
            int r = Mathf.Max(1, bandRowsBuf[i]);
            float f = Mathf.Clamp01(left / r);
            left = Mathf.Max(0f, left - r);
            for (int y = bandY0[i]; y < bandY0[i] + r && y < rows.Length; y++) if (y >= 0) rows[y] = f;
        }
    }

    /// Keep `explorationProgress` — which everything else reads — equal to the average of the rows.
    public static void SyncAggregate(CelestialBody b)
    {
        var rows = Rows(b);
        float sum = 0f;
        for (int i = 0; i < rows.Length; i++) sum += rows[i];
        b.explorationProgress = Mathf.Clamp01(sum / Mathf.Max(1, rows.Length));
    }

    /// How far a band is swept: its LEAST-swept row, so a band only counts as done once every row is.
    static float BandFill(float[] rows, int y0, int n)
    {
        float f = 1f;
        for (int y = y0; y < y0 + n; y++)
            if (y >= 0 && y < rows.Length) f = Mathf.Min(f, rows[y]);
        return f;
    }

    /// The band this ship is sweeping: the Nth unfinished band in sweep order, where N is the ship's
    /// place (by id, so it is stable frame to frame) among the ships surveying here. Ships SPLIT bands.
    /// Returns the band's place in the order (0-based), or -1 when every band is done / the ship is not
    /// surveying here. More ships than open bands pile onto the last one.
    public static int BandForShip(CelestialBody b, Unit u, out int y0, out int rows)
    {
        y0 = 0; rows = 0;
        if (b?.units == null || u == null) return -1;

        int slot = 0;
        foreach (var other in b.units)
        {
            // Count EVERY lower-id surveyor here, wherever it sits in the list: stopping at `u` gave two
            // ships the same slot (and the same band) whenever the higher id came first in the list.
            if (other == null || other == u || other.status != UnitStatus.Exploring) continue;
            if (other.id < u.id) slot++;
        }

        var fills = Rows(b);
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        int n = BuildBands(h, BandRows(b));
        int seen = 0, last = -1;
        for (int i = 0; i < n; i++)
        {
            if (BandFill(fills, bandY0[i], bandRowsBuf[i]) >= 1f) continue;
            last = i;
            if (seen == slot) break;
            seen++;
        }
        if (last < 0) return -1;
        y0 = bandY0[last]; rows = bandRowsBuf[last];
        return last;
    }

    /// Sweep this ship's band forward. All its rows move together and are only ever raised, so ships
    /// (or a band height that changed with tech) can never un-reveal ground.
    public static void AdvanceGround(CelestialBody b, Unit u, float dt)
    {
        if (b == null || u == null || dt <= 0f) return;
        int band = BandForShip(b, u, out int y0, out int n);
        if (band < 0) return;

        var rows = Rows(b);
        float f = Mathf.Clamp01(BandFill(rows, y0, n) + dt / BandSeconds(b, u, n));
        for (int y = y0; y < y0 + n; y++)
            if (y >= 0 && y < rows.Length) rows[y] = Mathf.Max(rows[y], f);

        SyncAggregate(b);
    }

    // ---- Cube-sphere: where a cell sits in the sweep's lat/long bands ----
    sealed class SweepMap { public PlanetSurface s; public int w, h; public int[] vx, vy; }
    static SweepMap sweepMap;

    /// The cell's place in the sweep's W x H lat/long grid: itself on lat/long; on a cube-sphere the
    /// column and row its centre's longitude and latitude fall in. Cached per surface (one int pair per
    /// cell, built once), so the per-tile fog test stays allocation- and trig-free.
    public static void SweepCell(CelestialBody b, int x, int y, int w, int h, out int vx, out int vy)
    {
        vx = x; vy = y;
        var s = b?.surface;
        if (s == null || !SphereGrid.IsCube(s) || !SphereGrid.Valid(s, x, y)) return;
        var m = sweepMap;
        if (m == null || !ReferenceEquals(m.s, s) || m.w != w || m.h != h)
        {
            m = new SweepMap { s = s, w = w, h = h, vx = new int[s.width * s.height], vy = new int[s.width * s.height] };
            for (int cy = 0; cy < s.height; cy++)
                for (int cx = 0; cx < s.width; cx++)
                {
                    var uv = SphereGrid.CellUV(s, cx, cy);
                    int i = cy * s.width + cx;
                    m.vx[i] = Mathf.Clamp(Mathf.FloorToInt(uv.x * w), 0, w - 1);
                    m.vy[i] = Mathf.Clamp(Mathf.FloorToInt(uv.y * h), 0, h - 1);
                }
            sweepMap = m;
        }
        int k = y * s.width + x;
        vx = m.vx[k]; vy = m.vy[k];
    }

    /// Has the ground survey uncovered this cell? A column is uncovered once the sweep line has passed
    /// its right edge. No unit walk, no allocation — asked per tile by the fog and the hover readout.
    public static bool ReachedGround(CelestialBody b, int x, int y)
    {
        if (b == null) return false;
        if (GameMode.DevMode || b.Surveyed) return true;
        if (SphereGrid.IsCube(b.surface))
            SweepCell(b, x, y, Mathf.Max(1, MapMetrics.SurfW(b)), Mathf.Max(1, MapMetrics.SurfH(b)), out x, out y);
        var rows = Rows(b);
        if (y < 0 || y >= rows.Length) return false;
        if (rows[y] >= 1f) return true;
        int w = Mathf.Max(1, MapMetrics.SurfW(b));
        return x < Mathf.FloorToInt(rows[y] * w + 1e-4f);
    }

    /// How many columns behind the sweep line newly revealed tiles take to fade fully in (fog painter).
    public static float FadeColumns(CelestialBody b) => Mathf.Max(2f, MapMetrics.SurfW(b) * 0.05f);

    // ============================================================================================
    // WHAT IS BEING SWEPT RIGHT NOW (for the markers, the scan line and the fog fade)
    // ============================================================================================

    /// A band being swept: its cell rectangle (always x0 = 0 and the full width) and `frac`, the sweep
    /// line's position across it, 0 (left edge) .. 1 (right edge).
    public struct Block
    {
        public int x0, y0, w, h;
        public float frac;
    }

    /// The most ships per world whose bands are drawn (scratch arrays are 8 x this).
    public const int MaxHeads = 8;

    /// Every level-1 band being swept on this world right now, one per ship (ships piled on the same
    /// band share one). Returns how many were written into `into`.
    public static int ActiveBlocks(CelestialBody b, Block[] into)
    {
        if (b == null || into == null || b.units == null || b.Surveyed || GameMode.DevMode) return 0;
        int w = Mathf.Max(1, MapMetrics.SurfW(b));
        var rows = Rows(b);
        int n = 0;
        foreach (var u in b.units)
        {
            if (n >= into.Length) break;
            if (u == null || u.status != UnitStatus.Exploring) continue;
            if (BandForShip(b, u, out int y0, out int nr) < 0) continue;
            bool dup = false;
            for (int i = 0; i < n; i++) if (into[i].y0 == y0) { dup = true; break; }
            if (dup) continue;
            float fill = BandFill(rows, y0, nr);
            if (fill >= 1f) continue;
            into[n++] = new Block { x0 = 0, y0 = y0, w = w, h = nr, frac = Mathf.Clamp01(fill) };
        }
        return n;
    }

    // ============================================================================================
    // LEVEL 2 — ONE SWEEP, SAME BANDS
    // ============================================================================================

    /// Has the level-2 sweep reached this cell at `progress` (0..1 of the world's tiles in band order)?
    /// Closed form, per tile: the bands before this one, then this band's columns left to right.
    public static bool Reached(CelestialBody b, int x, int y, float progress)
    {
        if (progress >= 1f) return true;
        if (progress <= 0f) return false;
        int w = Mathf.Max(1, MapMetrics.SurfW(b));
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        SweepCell(b, x, y, w, h, out x, out y);   // a cube-sphere cell's place in the lat/long bands
        BandOfRow(h, BandRows(b), y, out _, out _, out int rows, out int before);
        float done = progress * w * h;
        return done + 1e-3f >= (float)before * w + (float)(x + 1) * rows;
    }

    /// Where the level-2 front is at `progress`: the band (place in order, top row, rows) and the sweep
    /// line's position across it. False when finished or not started.
    public static bool DeepFrontAt(CelestialBody b, float progress, out int rank, out int y0, out int rows, out float sweep01)
    {
        rank = -1; y0 = 0; rows = 0; sweep01 = 0f;
        if (b == null || progress <= 0f || progress >= 1f) return false;
        int w = Mathf.Max(1, MapMetrics.SurfW(b));
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        int n = BuildBands(h, BandRows(b));
        float t = progress * w * h, acc = 0f;
        for (int i = 0; i < n; i++)
        {
            float size = (float)bandRowsBuf[i] * w;
            if (t < acc + size || i == n - 1)
            {
                rank = i; y0 = bandY0[i]; rows = bandRowsBuf[i];
                sweep01 = Mathf.Clamp01((t - acc) / Mathf.Max(1f, size));
                return true;
            }
            acc += size;
        }
        return false;
    }

    /// Is this cell right under the level-2 sweep line — the column(s) just being read? One column per
    /// research ship on station, so two ships draw a wider head.
    public static bool BeingSurveyed(CelestialBody b, int x, int y, float progress, int ships)
    {
        if (b == null || ships <= 0) return false;
        if (!DeepFrontAt(b, progress, out _, out int y0, out int rows, out float s)) return false;
        int w = Mathf.Max(1, MapMetrics.SurfW(b));
        SweepCell(b, x, y, w, Mathf.Max(1, MapMetrics.SurfH(b)), out x, out y);   // cube-sphere: lat/long place
        if (y < y0 || y >= y0 + rows) return false;
        float line = s * w;
        return x < line && x >= line - Mathf.Clamp(ships, 1, MaxHeads);
    }

    /// The level-2 front as a band rectangle (one, however many ships — they combine). Uses the SWEEP,
    /// not the visibility shortcut, so it works on a world the player owns too.
    public static int DeepFrontBlocks(CelestialBody b, Block[] into)
    {
        if (b == null || into == null || into.Length == 0 || GameMode.DevMode) return 0;
        if (ShipsOn(b, true) <= 0) return 0;
        if (!DeepFrontAt(b, b.deepProgress, out _, out int y0, out int rows, out float s)) return 0;
        into[0] = new Block { x0 = 0, y0 = y0, w = Mathf.Max(1, MapMetrics.SurfW(b)), h = rows, frac = s };
        return 1;
    }

    // ---- The level ------------------------------------------------------------------------------

    /// 0 nothing, 1 the ground is mapped, 2 every index is read.
    public static int LevelOf(CelestialBody b)
    {
        if (b == null) return 0;
        if (GameMode.DevMode) return 2;
        if (b.deepProgress >= 1f) return 2;
        return b.Surveyed ? 1 : 0;
    }

    public static string LevelLabel(CelestialBody b)
    {
        if (b == null) return "Unknown";
        switch (LevelOf(b))
        {
            case 2: return "Level 2 — fully studied";
            case 1: return b.deepProgress > 0f
                ? $"Level 1 — indexes {b.deepProgress * 100f:F0}%"
                : "Level 1 — surface mapped";
            default: return b.explorationProgress > 0f
                ? $"Not surveyed — {b.explorationProgress * 100f:F0}%"
                : "Not surveyed";
        }
    }

    // ---- How far an index has been read ------------------------------------------------------------

    /// Where the level-2 survey has got to on one index.
    ///   started  — is there anything to draw at all
    ///   pass     — colour steps resolved on REACHED cells (Bands - 1 while running: the sweep resolves a
    ///              band fully as it passes; unreached cells show nothing)
    ///   frac     — the sweep's progress, for Reached
    ///   complete — every cell resolved; the overlay is the real thing and its numbers can be read
    public struct Reveal
    {
        public bool started;
        public int pass;
        public float frac;
        public bool complete;
    }

    public static Reveal RevealOf(CelestialBody b, SurfaceIndexKind k)
    {
        var r = new Reveal();
        if (b == null || k == SurfaceIndexKind.None) return r;
        // Dev mode and a world the player owns show everything.
        if (GameMode.DevMode || b.deepProgress >= 1f || b.owner == FactionManager.Player)
            return new Reveal { started = true, pass = Bands - 1, frac = 1f, complete = true };
        return SweepRevealOf(b, k);
    }

    /// The level-2 SWEEP on one index, without the Dev / owned-world shortcut.
    public static Reveal SweepRevealOf(CelestialBody b, SurfaceIndexKind k)
    {
        var r = new Reveal();
        if (b == null || k == SurfaceIndexKind.None) return r;
        if (b.deepProgress >= 1f) return new Reveal { started = true, pass = Bands - 1, frac = 1f, complete = true };
        if (IndexSlot(b, k) < 0) return r;            // nothing of this index on this world
        if (b.deepProgress <= 0f) return r;
        return new Reveal { started = true, pass = Bands - 1, frac = Mathf.Clamp01(b.deepProgress), complete = false };
    }

    /// How many indexes this world has. Never zero.
    public static int PresentCount(CelestialBody b)
    {
        int n = 0;
        foreach (var k in SurfaceIndex.All) if (SurfaceIndex.Present(b, k)) n++;
        return Mathf.Max(1, n);
    }

    /// Position of an index in THIS WORLD's list, or -1 if this world has no use for it.
    public static int IndexSlot(CelestialBody b, SurfaceIndexKind k)
    {
        int i = 0;
        foreach (var kk in SurfaceIndex.All)
        {
            if (!SurfaceIndex.Present(b, kk)) continue;
            if (kk == k) return i;
            i++;
        }
        return -1;
    }

    /// Position in the canonical order, with no world in hand.
    public static int IndexSlot(SurfaceIndexKind k)
    {
        for (int i = 0; i < SurfaceIndex.All.Length; i++) if (SurfaceIndex.All[i] == k) return i;
        return -1;
    }

    /// The index whose colour the level-2 front wears right now, or None when not running. The sweep
    /// reads every index at once; the colour steps through this world's indexes band by band, so the
    /// scan line and the globe ring say which layers are being read.
    public static SurfaceIndexKind CurrentIndex(CelestialBody b)
    {
        if (b == null || b.deepProgress <= 0f || b.deepProgress >= 1f) return SurfaceIndexKind.None;
        int n = PresentCount(b);
        int want = 0;
        if (DeepFrontAt(b, b.deepProgress, out int rank, out _, out _, out _)) want = rank % n;
        int i = 0;
        foreach (var k in SurfaceIndex.All)
        {
            if (!SurfaceIndex.Present(b, k)) continue;
            if (i == want) return k;
            i++;
        }
        return SurfaceIndexKind.None;
    }

    /// Give a world-pane overlay a stable 0..1 per cell, mixed with the world's seed.
    public static float Hash01(CelestialBody b, int x, int y)
    {
        unchecked
        {
            int seed = b != null ? (b.id * 73856093) ^ Mathf.RoundToInt(b.terrainSeed * 131f) : 0;
            uint n = (uint)(seed ^ (x * 374761393) ^ (y * 668265263));
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xFFFFFF) / (float)0x1000000;
        }
    }

    // ---- Packing, for the save ------------------------------------------------------------------

    /// The row fills as a compact string: one quantised byte each, run-length encoded. The band index
    /// and sweep position are DERIVED from these (the first unfinished band in order, its least-swept
    /// row), so nothing else needs saving; a pre-band save's rows load as the same per-row progress.
    public static string PackRows(CelestialBody b)
    {
        if (b?.surveyRows == null || b.surveyRows.Length == 0) return "";
        var bytes = new byte[b.surveyRows.Length];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(b.surveyRows[i] * 255f), 0, 255);
        return GridCodec.Encode(bytes);
    }

    /// Restore packed rows. Refuses a string that is not this world's height (re-seeded instead).
    public static void UnpackRows(CelestialBody b, string packed)
    {
        if (b == null) return;
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        var bytes = GridCodec.Decode(packed, h);
        if (bytes == null) { b.surveyRows = null; return; }   // Rows() will re-seed from the aggregate

        var rows = new float[h];
        for (int i = 0; i < h; i++) rows[i] = bytes[i] / 255f;
        b.surveyRows = rows;
    }

    // ---- The read-only questions the UI asks ----------------------------------------------------

    /// Is a ship on station and actively mapping this world's ground right now?
    public static bool InProgress(CelestialBody b)
    {
        if (b?.units == null) return false;
        foreach (var u in b.units)
            if (u != null && u.status == UnitStatus.Exploring) return true;
        return false;
    }

    /// Is a research ship reading this world's indexes right now?
    public static bool ResearchInProgress(CelestialBody b)
    {
        if (b?.units == null) return false;
        foreach (var u in b.units)
            if (u != null && u.status == UnitStatus.Researching) return true;
        return false;
    }

    /// How many ships are working this world right now, at the given level.
    public static int ShipsOn(CelestialBody b, bool deep)
    {
        if (b?.units == null) return 0;
        var want = deep ? UnitStatus.Researching : UnitStatus.Exploring;
        int n = 0;
        foreach (var u in b.units) if (u != null && u.status == want) n++;
        return n;
    }

    /// Which surface sites a world will admit to at the level it has been read to. Level 1 is a MAP
    /// (ruins, settlements); anomalies and exceptional seams are readings, and need level 2.
    public static bool SiteRevealed(CelestialBody b, POIType type)
    {
        if (b == null) return false;
        if (GameMode.DevMode || b.owner == FactionManager.Player) return true;
        if (!b.Surveyed) return false;
        if (type == POIType.Mystery || type == POIType.SpecialResource) return LevelOf(b) >= 2;
        return true;
    }

    /// May the player open this world's Surface View at all? From the moment a ship STARTS work.
    public static bool MapUnlocked(CelestialBody b)
    {
        if (b == null) return false;
        if (GameMode.DevMode) return true;
        if (b.owner == FactionManager.Player || b.settled || b.Surveyed) return true;
        return b.explorationProgress > 0f || InProgress(b);
    }

    // ============================================================================================
    // WHO MAY SURVEY WHAT, AND HOW THE JOB IS GOING (2026-10-11)
    //
    //   LEVEL 1 (Survey)       any hull with canExplore, AT the world. Progress lives on the WORLD, so a
    //                          ship that leaves pauses it and another resumes it.
    //   LEVEL 2 (Deep Survey)  research hulls only (canResearch). A research hull maps an unmapped world
    //                          first rather than refusing.
    // ============================================================================================

    /// Is this ship working a survey of either level right now?
    public static bool IsWorking(Unit u)
        => u != null && (u.status == UnitStatus.Exploring || u.status == UnitStatus.Researching);

    /// Can this ship (or any capable ship, when `u` is null) take a level-1 survey of this world?
    public static bool CanSurvey(CelestialBody b, Unit u, out string why)
    {
        why = null;
        if (b == null) { why = "travel to a world first"; return false; }
        if (u != null && (u.Info == null || !u.Info.canExplore)) { why = "this class can't survey"; return false; }
        if (b.Surveyed) { why = $"{b.name} is already surveyed"; return false; }
        return true;
    }

    /// Can this ship (or any research hull, when `u` is null) take a deep survey of this world?
    public static bool CanDeepSurvey(CelestialBody b, Unit u, out string why)
    {
        why = null;
        if (b == null) { why = "travel to a world first"; return false; }
        if (u != null && (u.Info == null || !u.Info.canResearch)) { why = "needs a research ship"; return false; }
        if (b.deepProgress >= 1f) { why = $"{b.name} is fully studied"; return false; }
        if (!b.Surveyed && u != null && !u.Info.canExplore) { why = "survey this world first"; return false; }
        return true;
    }

    /// 0..1 through the given level on this world.
    public static float Progress(CelestialBody b, bool deep)
        => b == null ? 0f : Mathf.Clamp01(deep ? b.deepProgress : b.explorationProgress);

    /// Is anything working this world, and at which level? Deep wins when both are running.
    public static bool Active(CelestialBody b, out bool deep)
    {
        deep = false;
        if (b?.units == null) return false;
        bool any = false;
        foreach (var u in b.units)
        {
            if (u == null) continue;
            if (u.status == UnitStatus.Researching) { deep = true; return true; }
            if (u.status == UnitStatus.Exploring) any = true;
        }
        return any;
    }

    /// Fraction of the level ONE ship covers per second of game time on this world, working alone.
    public static float ShipRatePerSecond(CelestialBody b, Unit u, bool deep)
    {
        if (b == null || u == null) return 0f;
        return 1f / Mathf.Max(0.01f, deep ? DeepSeconds(b, u) : SurveySeconds(b, u));
    }

    /// Fraction of the level covered per second by every ship working it now. Level 2 combines exactly;
    /// level 1 splits bands, so this is a close estimate there.
    public static float RatePerSecond(CelestialBody b, bool deep)
    {
        if (b?.units == null) return 0f;
        var want = deep ? UnitStatus.Researching : UnitStatus.Exploring;
        float r = 0f;
        foreach (var u in b.units)
            if (u != null && u.status == want) r += ShipRatePerSecond(b, u, deep);
        return r;
    }

    /// Seconds of game time until the level completes at the current pace, or -1 when nothing works it.
    public static float EtaSeconds(CelestialBody b, bool deep)
    {
        float rate = RatePerSecond(b, deep);
        if (rate <= 0f) return -1f;
        return Mathf.Max(0f, (1f - Progress(b, deep)) / rate);
    }

    /// The first ship working this level here, or null.
    public static Unit LeadShip(CelestialBody b, bool deep)
    {
        if (b?.units == null) return null;
        var want = deep ? UnitStatus.Researching : UnitStatus.Exploring;
        foreach (var u in b.units) if (u != null && u.status == want) return u;
        return null;
    }

    /// "Survey" / "Deep Survey". The readouts' title for a running job.
    public static string JobName(CelestialBody b, bool deep) => deep ? "Deep Survey" : "Survey";

    /// The band the readouts describe: the lead ship's at level 1, the single front at level 2.
    /// `bandNo` is 1-based; rows are 1-based grid rows counted from the bottom; sweep is 0..1.
    public static bool BandStatus(CelestialBody b, bool deep, out int bandNo, out int bandCount,
                                  out int rowFrom, out int rowTo, out float sweep)
    {
        bandNo = 0; bandCount = 0; rowFrom = 0; rowTo = 0; sweep = 0f;
        if (b == null) return false;
        int rank, y0, rows;
        if (deep)
        {
            if (!DeepFrontAt(b, b.deepProgress, out rank, out y0, out rows, out sweep)) return false;
        }
        else
        {
            var lead = LeadShip(b, false);
            if (lead == null) return false;
            rank = BandForShip(b, lead, out y0, out rows);
            if (rank < 0) return false;
            sweep = Mathf.Clamp01(BandFill(Rows(b), y0, rows));
        }
        bandNo = rank + 1;
        bandCount = BandCount(b);
        rowFrom = y0 + 1;
        rowTo = y0 + Mathf.Max(1, rows);
        return true;
    }

    /// "Band 3 of 9 — rows 12–13 — 42%", or "" when nothing is sweeping. Allocates: call at text rate.
    public static string BandLine(CelestialBody b, bool deep)
    {
        if (!BandStatus(b, deep, out int no, out int count, out int r0, out int r1, out float s)) return "";
        string rows = r0 == r1 ? $"row {r0}" : $"rows {r0}–{r1}";
        return $"Band {no} of {count} — {rows} — {Mathf.FloorToInt(s * 100f)}%";
    }

    /// The tooltip that explains the two numbers a band survey is paced by.
    public static string PacingTip(CelestialBody b, bool deep)
    {
        var u = LeadShip(b, deep);
        int H = BandRowsTech();
        string tier = TechEffects.SensorTier > 0 ? $"Sensors {TechEffects.SensorTier}" : "no Sensors tech";
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>Band survey</b>\nThe world is swept in bands from the equator outward, each band left to right across the whole map.\n");
        sb.Append($"<b>Band height: {H} rows</b> — from sensor tech ({tier}");
        if (TechManager.IsResearched("PH_SENS_ARRAY")) sb.Append(", Phased Sensor Arrays");
        sb.Append("). Sensors II, III and IV (or Phased Sensor Arrays) widen the band.\n");
        if (u != null)
        {
            float scan = ScanRate(u);
            string src = u.FromDesign ? "from the size of its sensor and Survey Scope systems" : "its class default";
            sb.Append($"<b>Scan rate ×{scan:0.00}</b> — {u.name}, {src}. Bigger arrays sweep each band faster.\n");
            if (!deep && b != null)
            {
                int rows = BandRows(b);
                sb.Append($"One {rows}-row band here: ~{GameCalendar.Duration(BandSeconds(b, u, rows))}. ");
            }
            sb.Append($"Survey tech ×{TechSpeedMultiplier:0.00}.");
        }
        else sb.Append("Scan rate comes from a ship's sensor size: more Survey Scopes or a bigger array sweep faster.");
        if (deep) sb.Append("\nResearch ships on the same world combine on one front.");
        else sb.Append("\nSeveral ships split the work: each takes the next unswept band.");
        return sb.ToString();
    }

    // ---- Granted surveys -------------------------------------------------------------------------

    /// Give a world a survey without a ship: the home system's catalogue (level 1), the chosen starting
    /// world and the cradle's moons (level 2). Silent. Charts every site at level 2, so granted sites
    /// can be commissioned. `discoverOres` enters the world's ores in the Codex, as a real deep survey does.
    public static void Grant(CelestialBody b, int level, bool discoverOres)
    {
        if (b == null || level <= 0) return;
        b.visited = true;
        if (b.explorationProgress < 1f || b.surveyRows == null)
        {
            b.surveyRows = null;          // re-seeded from the progress below, so nothing reads stale rows
            b.explorationProgress = 1f;
        }
        if (level < 2) return;

        b.deepProgress = 1f;
        b.researchProgress = 1f;
        b.researchLevel = CelestialBody.MaxResearchLevel;
        if (b.pointsOfInterest != null)
            foreach (var poi in b.pointsOfInterest) if (poi != null) poi.surveyed = true;
        if (discoverOres)
            foreach (var ore in OreGenerator.OresOnBody(b)) ResearchManager.Discover(ore);
    }

    // ---- Where the front is, for the 3D scan effect ----------------------------------------------

    /// The band a ship is working, as fractions of the grid height (`lo01` its bottom edge, `hi01` its
    /// top; 0 = south pole), and `along01` how far across the map the sweep line is. The globe's
    /// latitude rings and beam aim at this, so the 3D effect and the Planet View describe one place.
    public static bool FrontBandOf(CelestialBody b, Unit u, out float lo01, out float hi01, out float along01)
    {
        lo01 = 0.45f; hi01 = 0.55f; along01 = 0f;
        if (b == null || u == null) return false;
        int h = Mathf.Max(1, MapMetrics.SurfH(b));
        int y0, rows;
        if (u.status == UnitStatus.Exploring)
        {
            if (BandForShip(b, u, out y0, out rows) < 0) return false;
            along01 = Mathf.Clamp01(BandFill(Rows(b), y0, rows));
        }
        else if (u.status == UnitStatus.Researching)
        {
            if (!DeepFrontAt(b, b.deepProgress, out _, out y0, out rows, out along01)) return false;
        }
        else return false;
        lo01 = Mathf.Clamp01(y0 / (float)h);
        hi01 = Mathf.Clamp01((y0 + rows) / (float)h);
        return true;
    }

    /// The middle of the working band (`row01`) and the sweep position (`along01`).
    public static bool FrontOf(CelestialBody b, Unit u, out float row01, out float along01)
    {
        bool ok = FrontBandOf(b, u, out float lo, out float hi, out along01);
        row01 = (lo + hi) * 0.5f;
        return ok;
    }
}
