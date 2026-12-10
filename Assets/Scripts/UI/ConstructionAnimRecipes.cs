using UnityEngine;

// ============================================================================================
// CONSTRUCTION RECIPES — what each kind of site does, in each race's hand (2026-12-10)
//
// The drawing half of ConstructionAnim. Line-for-line with tools/construction-anim-preview.mjs (the
// contact sheets are rendered from that mirror): change a number here, change it there.
//
//   RACE PRIMITIVES  Girder, Column, Crane, Worker, Stake, Sparks, Dust, Light — one call, five looks:
//     Terran     steel members with dark flanges; a lattice tower crane with a yellow-and-black jib, a
//                trolley and a hook; hard-hatted workers; white-blue weld flashes and yellow streak sparks.
//     Aquarii    pearl members bowed in smooth arcs with teal ball joints; a two-segment hydraulic arm with
//                a piston, swaying on sines, its nozzle spraying a water jet; bobbing drones; bubbles.
//     Pyrothian  basalt members with a glowing seam that pulses; columns CAST — the freshly poured top
//                still molten; a boom carrying a ladle of magma that drips; ember sparks rising.
//     Cryithn    a lattice of growing crystals along a violet core line, each facet glinting in turn; no
//                crane — a levitating crystal holds the load in a beam of light; frost glints; slow.
//     Sylvan     members are vines (wobbling, with leaves); the crane is a tendril curling over the
//                site with a seed pod; beetle workers; spores drift and leaves fall.
//
//   CATEGORY RECIPES (see ConstructionFx for which building is which)
//     Mine       pits dug, spoil piling up, drill rigs raised with spinning bits, a hauler on the run.
//     Farm       plots tilled row by row along a serpentine, sprouts following; the machine is the race's.
//     Power      thermal: slab, lattice, cooling towers rising and steaming, a core that glows on;
//                geothermal: bores, then vents breathing steam faster and faster; solar: racks, then
//                panels laid one by one; wind: masts rise, rotors fitted and spun up; grid: a pylon,
//                cables strung, an arc when it is energised.
//     Factory    girders level by level (columns rise, then beams slide in), welding at the top level,
//                a crane swinging, a stack topping out and its first smoke.
//     Housing    floors stacking inside scaffolding, workers on the boards, windows lighting one by one.
//     Lab        a round pad, the dome closing segment by segment (each carried in), it lights inside.
//     Spaceport  the pad poured outward from the middle, markings painted, a gantry rising, its arm swung,
//                landing lights chasing.
//     Storage    racks, then crates delivered by a hauler from outside the plot and stacked.
//     Water      a trench, pipes laid along it, the intake housing, then water filling with ripples.
//     Road       a paver line sweeping along the painted run: gravel ahead, surface behind.
//     Civic      a stepped plinth, a colonnade rising, a pediment, a flag run up, spotlights.
//     Defence    a berm, walls built round in turn, a turret ring set, the gun swung in, a searchlight.
//
//   Everything structural is clipped above the CLADDING line (ConstructionFx.CladFraction) — the real
//   building art rises behind the overlay and swallows the frame. Machines, cranes and particles are free.
// ============================================================================================
public partial class ConstructionAnim
{
    const int Solid = ConstructionAnimGraphic.Solid, SoftDot = ConstructionAnimGraphic.SoftDot, Ring = ConstructionAnimGraphic.Ring,
              Disc = ConstructionAnimGraphic.Disc, Tri = ConstructionAnimGraphic.Tri, Diamond = ConstructionAnimGraphic.Diamond,
              Leaf = ConstructionAnimGraphic.Leaf, Streak = ConstructionAnimGraphic.Streak;
    const int TERRAN = 0, AQUARII = 1, PYRO = 2, CRYITHN = 3, SYLVAN = 4;
    const float PI = Mathf.PI;
    static readonly Color WHITE = Color.white, BLACK = Color.black;

    static float Sin(float x) => Mathf.Sin(x);
    static float Cos(float x) => Mathf.Cos(x);
    static float Lerp(float a, float b, float t) => Mathf.Lerp(a, b, t);
    static float Clamp01(float v) => Mathf.Clamp01(v);
    static float Repeat(float t, float l) => Mathf.Repeat(t, l);
    static float PingPong(float t, float l) => Mathf.PingPong(t, l);
    static float Floor(float v) => Mathf.Floor(v);
    static float Rand(float a, float b) => Random.Range(a, b);
    static Color C(float r, float g, float b, float a = 1f) => new Color(r, g, b, a);

    // ---- The draw context: the site being drawn and this frame's values ----------------------------------

    Site S;
    ConstructionRace R;
    int sp;
    float T, P, clip, ft, fin, DT, seed;
    bool motion, emit;
    float[] timers;
    // the box being drawn (a site's, or an event's)
    float bx0, by0, bx1, by1, bw, bh;

    /// An emitter's countdown: true when it fires (and re-arms, jittered). The period is site-clock seconds.
    bool Due(int slot, float period)
    {
        if (!emit) return false;
        timers[slot] -= DT * R.pace;
        if (timers[slot] > 0f) return false;
        timers[slot] = period * Rand(0.7f, 1.3f);
        return true;
    }

    // ---- Geometry helpers (clipped to the cladding line unless free) -------------------------------------

    void Rect(float x0, float y0, float x1, float y1, Color col, bool free = false)
    {
        if (!free) { if (y1 <= clip) return; y0 = Mathf.Max(y0, clip); }
        if (x1 <= x0 || y1 <= y0) return;
        Q((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, x1 - x0, y1 - y0, 0f, Solid, col, false, 0f);
    }

    void Line(float ax, float ay, float bx, float by, float th, Color col, bool free = false, float minPx = 1f)
    {
        if (!free)
        {
            if (ay < clip && by < clip) return;
            if (ay < clip) { float t = (clip - ay) / (by - ay); ax += (bx - ax) * t; ay = clip; }
            else if (by < clip) { float t = (clip - by) / (ay - by); bx += (ax - bx) * t; by = clip; }
        }
        float dx = bx - ax, dy = by - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f) return;
        Q(ax, ay, len, th, Mathf.Atan2(dy, dx), Solid, col, true, minPx);
    }

    void Spr(float x, float y, float size, int spr, Color col, float rot = 0f, bool free = false, float minPx = 1f)
    {
        if (!free && y < clip) return;
        Q(x, y, size, size, rot, spr, col, false, minPx);
    }

    void SprWH(float x, float y, float w, float h, int spr, Color col, float rot = 0f, bool free = false)
    {
        if (!free && y < clip) return;
        Q(x, y, w, h, rot, spr, col, false, 1f);
    }

    // ============================================================================================
    // RACE PRIMITIVES
    // ============================================================================================

    /// A structural member from a to b. fresh 0..1: how newly placed it is (Pyrothian casts glow, Cryithn grows).
    void Girder(float ax, float ay, float bx, float by, float th, float fresh = 0f, bool free = false)
    {
        float dx = bx - ax, dy = by - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) return;
        float nx = -dy / len, ny = dx / len;
        switch (sp)
        {
            case TERRAN:
                Line(ax, ay, bx, by, th * 1.7f, R.dark, free);
                Line(ax, ay, bx, by, th, R.steel, free);
                break;
            case AQUARII:
            {
                // a smooth arc, rounded joints
                float bulge = 0.10f * len;
                float px = ax, py = ay;
                for (int k = 1; k <= 3; k++)
                {
                    float t = k / 3f, o = Sin(PI * t) * bulge;
                    float qx = ax + dx * t + nx * o, qy = ay + dy * t + ny * o;
                    Line(px, py, qx, qy, th * 1.3f, R.steel, free);
                    px = qx; py = qy;
                }
                Spr(ax, ay, th * 2.8f, Disc, R.accent2, 0f, free); Spr(bx, by, th * 2.8f, Disc, R.accent2, 0f, free);
                break;
            }
            case PYRO:
            {
                Line(ax, ay, bx, by, th * 2f, R.dark, free);
                float pulse = 0.65f + 0.35f * Sin(T * 3.1f + ax * 2.3f + ay * 1.7f);
                Line(ax, ay, bx, by, th * 0.7f, A(Mix(R.seam, C(1f, 0.85f, 0.5f), fresh), pulse), free);
                break;
            }
            case CRYITHN:
            {
                Line(ax, ay, bx, by, th * 1.1f, Mix(R.steel, R.accent2, 0.6f), free);
                int n = Mathf.Max(1, Mathf.RoundToInt(len / 0.22f));
                for (int k = 0; k <= n; k++)
                {
                    float t = k / (float)n, glint = Clamp01(Sin(T * 2.2f + (ax + bx) * 3f + k * 1.3f));
                    float grow = k == n ? Lerp(0.5f, 1f, 1f - fresh) : 1f;
                    Spr(ax + dx * t, ay + dy * t, th * 3f * grow, Diamond, Mix(Mix(R.steel, R.accent2, 0.4f), WHITE, glint * glint * 0.8f), 0f, free);
                }
                break;
            }
            case SYLVAN:
            {
                // a vine: four wobbling segments and a leaf
                float sway = 0.06f * len;
                float px = ax, py = ay;
                for (int k = 1; k <= 4; k++)
                {
                    float t = k / 4f, o = Sin(t * PI * 2f + ax * 5f + ay * 3f) * sway * (k < 4 ? 1f : 0f) + Sin(T * 0.9f + t * 3f) * 0.015f;
                    float qx = ax + dx * t + nx * o, qy = ay + dy * t + ny * o;
                    Line(px, py, qx, qy, th * 1.4f, R.steel, free);
                    px = qx; py = qy;
                }
                SprWH(ax + dx * 0.5f + nx * 0.05f, ay + dy * 0.5f + ny * 0.05f, th * 4.5f, th * 2.6f, Leaf, R.seam, Mathf.Atan2(dy, dx) + 0.7f, free);
                break;
            }
        }
    }

    /// A column from yb up to yt at x: the frame rising.
    void Column(float x, float yb, float yt, float th)
    {
        if (yt <= yb + 0.01f) return;
        if (sp == PYRO)
        {
            // magma-cast: the poured top still glows, the rest has cooled to basalt
            Girder(x, yb, x, yt, th, 0f);
            float hot = Mathf.Max(yb, yt - 0.28f);
            if (yt > clip) Line(x, Mathf.Max(hot, clip), x, yt, th * 1.3f, A(R.molten, 0.9f));
            Spr(x, yt, th * 3.2f, SoftDot, A(R.molten, 0.7f));
        }
        else Girder(x, yb, x, yt, th, (yt - yb) < 0.3f ? 1f : 0f);
    }

    /// The crane (or each race's equivalent): base (bx, by), mast height h, jib length len, angle ang.
    void Crane(float bx, float by, float h, float len, float ang, bool load = true)
    {
        if (h <= 0.02f) return;
        float tx = bx, ty = by + h;
        float jx = tx + Cos(ang) * len, jy = ty + Sin(ang) * len * 0.35f;   // the jib swings in plan: foreshortened
        float trolley = 0.45f + 0.35f * Sin(T * 0.7f + seed);
        float hx = Lerp(tx, jx, trolley), hy = Lerp(ty, jy, trolley);
        switch (sp)
        {
            case TERRAN:
            {
                Line(bx, by, tx, ty, 0.05f, R.dark, true);
                Line(bx + 0.02f, by, tx + 0.02f, ty, 0.022f, R.accent, true);
                Line(tx, ty, jx, jy, 0.045f, R.accent, true);
                for (int k = 0; k < 4; k++)   // hazard stripes on the jib
                {
                    float t0 = (k * 2 + 0.5f) / 8f, t1 = (k * 2 + 1.5f) / 8f;
                    Line(Lerp(tx, jx, t0), Lerp(ty, jy, t0), Lerp(tx, jx, t1), Lerp(ty, jy, t1), 0.045f, R.accent2, true);
                }
                Line(tx, ty, tx - Cos(ang) * len * 0.3f, ty - Sin(ang) * len * 0.1f, 0.05f, R.dark, true);
                Spr(tx - Cos(ang) * len * 0.3f, ty - Sin(ang) * len * 0.1f, 0.1f, Solid, R.dark, 0f, true);
                Line(hx, hy, hx, hy - 0.28f, 0.012f, R.accent2, true, 1f);
                if (load) Line(hx - 0.12f, hy - 0.3f, hx + 0.12f, hy - 0.3f, 0.04f, R.steel, true);
                Spr(tx, ty + 0.06f, 0.07f, SoftDot, A(C(1f, 0.3f, 0.2f), 0.5f + 0.5f * (Repeat(T, 1.2f) < 0.3f ? 1f : 0f)), 0f, true);
                break;
            }
            case AQUARII:
            {
                // a hydraulic arm: two smooth segments, teal joints, a piston, a jet at the nozzle
                float a1 = PI * 0.5f - 0.35f + 0.30f * Sin(T * 0.8f + seed);
                float l1 = h * 0.9f, ex = bx + Cos(a1) * l1, ey = by + Sin(a1) * l1;
                float a2 = a1 - 1.6f + 0.45f * Sin(T * 0.55f + seed * 2f);
                float nxp = ex + Cos(a2) * len * 0.7f, nyp = ey + Sin(a2) * len * 0.7f;
                Spr(bx, by, 0.2f, Disc, R.dark, 0f, true);
                Line(bx, by, ex, ey, 0.075f, R.steel, true);
                Line(bx + 0.05f, by + 0.02f, Lerp(bx, ex, 0.6f) + 0.05f, Lerp(by, ey, 0.6f), 0.025f, R.dark, true);
                Line(ex, ey, nxp, nyp, 0.06f, R.steel, true);
                Spr(ex, ey, 0.12f, Disc, R.accent2, 0f, true);
                Spr(nxp, nyp, 0.09f, Disc, R.accent, 0f, true);
                if (Due(6, 0.07f)) Emit(nxp, nyp, Cos(a2) * 0.9f + Rand(-0.15f, 0.15f), Sin(a2) * 0.9f - 0.2f, 0.45f, 0.05f, 0.03f, A(R.water, 0.9f), -2.5f, Disc);
                if (load) Spr(nxp, nyp - 0.12f, 0.13f, Disc, A(R.steel, 0.95f), 0f, true);
                break;
            }
            case PYRO:
            {
                // a basalt boom with a glowing seam and a ladle of magma at the end, dripping
                Line(bx, by, tx, ty, 0.07f, R.dark, true);
                Line(tx, ty, jx, jy, 0.06f, R.steel, true);
                Line(tx, ty, jx, jy, 0.018f, A(R.seam, 0.7f + 0.3f * Sin(T * 4f)), true);
                Line(hx, hy, hx, hy - 0.2f, 0.014f, R.dark, true);
                float tilt = 0.4f * Sin(T * 0.9f + seed);
                SprWH(hx, hy - 0.25f, 0.18f, 0.11f, Disc, R.dark, tilt, true);
                SprWH(hx, hy - 0.23f, 0.13f, 0.06f, Disc, R.molten, tilt, true);
                Spr(hx, hy - 0.24f, 0.3f, SoftDot, A(R.molten, 0.45f), 0f, true);
                if (Due(6, 0.35f)) Emit(hx + 0.05f, hy - 0.3f, 0f, -0.2f, 0.6f, 0.06f, 0.04f, R.molten, -2.2f, Disc);
                break;
            }
            case CRYITHN:
            {
                // no mast: a levitating crystal, a beam of light holding the load
                float fx = Lerp(tx, jx, trolley), fy = ty + 0.15f + 0.06f * Sin(T * 1.3f + seed);
                Spr(fx, fy, 0.34f, SoftDot, A(R.glow, 0.45f), 0f, true);
                SprWH(fx, fy, 0.16f, 0.26f, Diamond, Mix(R.steel, WHITE, 0.5f + 0.5f * Sin(T * 2.5f)), 0f, true);
                Line(fx, fy - 0.1f, fx, fy - 0.55f, 0.06f, A(R.glow, 0.28f), true);
                Line(fx, fy - 0.1f, fx, fy - 0.55f, 0.015f, A(WHITE, 0.6f), true);
                if (load) SprWH(fx, fy - 0.58f, 0.14f, 0.14f, Diamond, R.accent, T * 0.8f, true);
                break;
            }
            case SYLVAN:
            {
                // a tendril: a curling vine growing up and over, leaves at the joints, a seed pod at the tip
                float px = bx, py = by, a = PI * 0.5f;
                const int segs = 6;
                float sl = (h + len * 0.6f) / segs;
                for (int k = 0; k < segs; k++)
                {
                    a += ((ang - PI * 0.5f) / segs) * 1.2f + 0.18f * Sin(T * 0.6f + k * 0.6f + seed);
                    float qx = px + Cos(a) * sl, qy = py + Sin(a) * sl * (k < 3 ? 1f : 0.6f);
                    Line(px, py, qx, qy, 0.065f * (1f - k * 0.1f), R.steel, true);
                    if (k % 2 == 1) SprWH(qx, qy, 0.16f, 0.09f, Leaf, R.seam, a + 1.2f, true);
                    px = qx; py = qy;
                }
                Spr(px, py - 0.06f, 0.14f, Disc, R.accent2, 0f, true);
                Spr(px, py - 0.06f, 0.07f, Disc, R.accent, 0f, true);
                break;
            }
        }
    }

    /// A worker (or the race's equivalent) at x, y.
    void Worker(float x, float y, float phase)
    {
        if (!detail) return;
        switch (sp)
        {
            case TERRAN:
                Spr(x, y, 0.1f, Disc, R.worker, 0f, true);
                Spr(x, y + 0.06f, 0.065f, Disc, C(1f, 0.95f, 0.3f), 0f, true);
                break;
            case AQUARII:
            {
                float wy = y + 0.08f + 0.04f * Sin(T * 2.4f + phase * 6f);
                Spr(x, wy, 0.2f, Ring, A(R.accent2, 0.6f), 0f, true);
                Spr(x, wy, 0.09f, Disc, R.worker, 0f, true);
                break;
            }
            case PYRO:
                Spr(x, y, 0.2f, SoftDot, A(R.molten, 0.5f + 0.3f * Sin(T * 5f + phase * 9f)), 0f, true);
                Spr(x, y, 0.1f, Disc, R.dark, 0f, true);
                Spr(x, y + 0.01f, 0.04f, Disc, R.seam, 0f, true);
                break;
            case CRYITHN:
            {
                float wy = y + 0.1f + 0.05f * Sin(T * 1.6f + phase * 6f);
                SprWH(x, wy, 0.09f, 0.15f, Diamond, Mix(R.worker, WHITE, 0.3f + 0.3f * Sin(T * 3f + phase * 5f)), 0f, true);
                Spr(x, y, 0.08f, SoftDot, A(R.glow, 0.4f), 0f, true);
                break;
            }
            case SYLVAN:
                Spr(x, y, 0.1f, Disc, R.worker, 0f, true);
                SprWH(x + 0.03f, y + 0.05f, 0.11f, 0.06f, Leaf, R.seam, 0.6f + 0.3f * Sin(T * 3f + phase * 7f), true);
                break;
        }
    }

    /// A survey stake at a footprint corner.
    void Stake(float x, float y, int k)
    {
        switch (sp)
        {
            case TERRAN:
                Line(x, y, x, y + 0.3f, 0.035f, R.accent2, true);
                SprWH(x + 0.09f, y + 0.25f, 0.18f, 0.13f, Tri, (k & 1) != 0 ? R.accent : C(1f, 0.35f, 0.15f), -PI / 2f, true);
                Spr(x, y, 0.07f, Disc, R.accent, 0f, true);
                break;
            case AQUARII:
                Spr(x, y, 0.34f + 0.08f * Sin(T * 2f + k), Ring, A(R.accent2, 0.8f), 0f, true);
                Spr(x, y, 0.14f, Disc, R.accent, 0f, true);
                break;
            case PYRO:
                Spr(x, y, 0.36f, SoftDot, A(R.molten, 0.5f + 0.4f * Sin(T * 3f + k)), 0f, true);
                SprWH(x, y + 0.05f, 0.13f, 0.2f, Solid, R.dark, 0f, true);
                Line(x, y - 0.03f, x, y + 0.12f, 0.03f, R.seam, true);
                break;
            case CRYITHN:
                SprWH(x, y + 0.12f, 0.14f, 0.3f, Tri, Mix(R.steel, WHITE, 0.4f + 0.4f * Sin(T * 2f + k * 2f)), 0f, true);
                Spr(x, y + 0.12f, 0.3f, SoftDot, A(R.glow, 0.35f), 0f, true);
                break;
            case SYLVAN:
                Line(x, y - 0.02f, x, y + 0.14f, 0.03f, R.accent2, true);
                SprWH(x - 0.06f, y + 0.12f, 0.18f, 0.1f, Leaf, R.seam, 2.4f, true);
                SprWH(x + 0.06f, y + 0.15f, 0.18f, 0.1f, Leaf, R.seam, 0.7f, true);
                Spr(x, y + 0.2f, 0.07f, Disc, R.accent, 0f, true);
                break;
        }
    }

    /// Work sparks (or the race's equivalent) at x, y.
    void Sparks(float x, float y, float period)
    {
        if (!emit) return;
        switch (sp)
        {
            case TERRAN:
                if (Repeat(T * 7f + x * 3f, 1f) < 0.4f) Spr(x, y, 0.22f, SoftDot, A(C(0.8f, 0.92f, 1f), 0.85f), 0f, true);
                if (Due(0, period)) for (int k = 0; k < 4; k++) Emit(x, y, Rand(-0.8f, 0.8f), Rand(0.2f, 1f), 0.45f, 0.05f, 0.02f, R.spark, -3f, Streak);
                break;
            case AQUARII:
                if (Due(0, period))
                {
                    for (int k = 0; k < 3; k++) Emit(x, y, Rand(-0.5f, 0.5f), Rand(0.5f, 1f), 0.5f, 0.05f, 0.03f, A(R.water, 0.9f), -2.6f, Disc);
                    Emit(x, y, Rand(-0.05f, 0.05f), Rand(0.2f, 0.35f), 1.6f, 0.06f, 0.12f, A(R.spark, 0.8f), 0f, Ring);
                }
                break;
            case PYRO:
                Spr(x, y, 0.2f, SoftDot, A(R.molten, 0.6f + 0.3f * Sin(T * 9f)), 0f, true);
                if (Due(0, period))
                {
                    for (int k = 0; k < 2; k++) Emit(x, y, Rand(-0.15f, 0.15f), Rand(0.3f, 0.6f), 1.3f, 0.06f, 0.02f, R.spark, 0f, SoftDot);
                    Emit(x, y, Rand(-0.2f, 0.2f), 0.1f, 0.5f, 0.05f, 0.04f, R.molten, -2.4f, Disc);
                }
                break;
            case CRYITHN:
                if (Due(0, period * 1.3f))
                {
                    for (int k = 0; k < 2; k++) Emit(x + Rand(-0.15f, 0.15f), y + Rand(-0.1f, 0.1f), 0f, 0.05f, 0.7f, 0.13f, 0.05f, A(WHITE, 0.95f), 0f, Diamond);
                    Emit(x, y, Rand(-0.1f, 0.1f), Rand(-0.05f, 0.05f), 1.8f, 0.05f, 0.1f, R.dust, 0f, SoftDot);
                }
                break;
            case SYLVAN:
                if (Due(0, period * 1.2f))
                {
                    Emit(x, y, Rand(-0.15f, 0.15f), Rand(0.1f, 0.25f), 2.2f, 0.06f, 0.04f, A(R.spark, 0.9f), 0f, SoftDot);
                    if (Rand(0f, 1f) < 0.5f) Emit(x, y + 0.1f, Rand(-0.2f, 0.2f), Rand(-0.05f, 0.1f), 2f, 0.1f, 0.09f, R.seam, -0.15f, Leaf, Rand(-2f, 2f));
                }
                break;
        }
    }

    /// A dust puff (spoil, cleared ground, a pour settling).
    void Dust(float x, float y, float period, int slot = 1)
    {
        if (Due(slot, period)) Emit(x + Rand(-0.1f, 0.1f), y, Rand(-0.1f, 0.15f), Rand(0.15f, 0.35f), 1.6f, 0.18f, 0.5f, R.dust, 0f, SoftDot);
    }

    /// A light coming on.
    void Light(float x, float y, float on, float size = 0.1f)
    {
        if (on <= 0.01f) return;
        Spr(x, y, size * 2.4f, SoftDot, A(R.lamp, 0.45f * on), 0f, true);
        Spr(x, y, size * 0.6f, Solid, A(Mix(R.lamp, WHITE, 0.4f), on), 0f, true);
    }

    // ---- The ground: survey, foundation ---------------------------------------------------------------------

    void DrawSurvey()
    {
        for (int k = 0; k < 4; k++)
            Stake(S.stakes[k].x + ((k & 1) != 0 ? -0.1f : 0.1f), S.stakes[k].y + ((k & 2) != 0 ? -0.22f : 0.08f), k);
        if (P < ConstructionFx.StageEndOf(ConstructionFx.Survey) || !S.delivered)
        {
            float sx = bx0 + PingPong(T * 0.6f, 1f) * bw;
            Line(sx, by0, sx, by1, 0.03f, A(R.glow, 0.55f), true);
            Line(sx, by0, sx, by1, 0.12f, A(R.glow, 0.12f), true);
            float wx = bx0 + PingPong(T * 0.35f + 0.3f, 1f) * bw;
            Worker(wx, by0 + 0.12f, 0.2f);
        }
    }

    /// The foundation: ground dug, then poured, row by row from the bottom. u 0..1 through the stage.
    void DrawSlab(float u, float inset = 0.04f)
    {
        float rows = bh;
        for (int i = 0; i < S.runs.Count; i++)
        {
            var r = S.runs[i];   // (y, x0, x1)
            float k = (r.x - by0 + 0.5f) / rows;
            float dug = Clamp01((u - k * 0.4f) / 0.2f), pour = Clamp01((u - 0.35f - k * 0.4f) / 0.25f);
            if (dug <= 0f) continue;
            float x0 = r.y + inset, x1 = r.z - inset, y0 = r.x + inset, y1 = r.x + 1 - inset;
            Rect(x0, y0, x1, y1, A(R.dirt, 0.92f * dug));
            if (pour <= 0f) continue;
            Color col = R.slab;
            if (sp == PYRO) col = Mix(R.molten, R.slab, Clamp01((u - 0.55f - k * 0.3f) * 3f + (P > ConstructionFx.StageEndOf(ConstructionFx.Foundation) ? 1f : 0f)));
            Rect(x0 + 0.03f, y0 + 0.03f, Lerp(x0 + 0.03f, x1 - 0.03f, pour), y1 - 0.03f, A(col, 0.95f));
        }
        // race texture on the poured slab
        if (u > 0.5f)
        {
            if (sp == SYLVAN) for (int i = 0; i < S.runs.Count; i++) { var r = S.runs[i]; Girder(r.y + 0.1f, r.x + 0.3f, r.z - 0.1f, r.x + 0.55f, 0.025f, 0f); }
            if (sp == CRYITHN)
                for (int i = 0; i < Mathf.Min(8, S.cells.Count * 2); i++)
                {
                    var c = S.cells[i % S.cells.Count];
                    Spr(c.x + 0.2f + Hash(i + seed) * 0.6f, c.y + 0.2f + Hash(i * 3 + seed) * 0.6f, 0.08f, Diamond, A(WHITE, 0.3f + 0.6f * PingPong(T * 0.8f + i * 0.37f, 1f)));
                }
            if (sp == AQUARII) { float gx = bx0 + Repeat(T * 0.4f, 1.4f) * bw - 0.2f; Line(gx, by0 + 0.05f, gx + 0.25f, by1 - 0.05f, 0.05f, A(WHITE, 0.35f)); }
            if (sp == PYRO) for (int i = 0; i < S.runs.Count; i++) { var r = S.runs[i]; Line(r.y + 0.15f, r.x + 0.5f, r.z - 0.15f, r.x + 0.45f, 0.02f, A(R.seam, 0.5f + 0.3f * Sin(T * 2f + r.x))); }
        }
        if (u < 1f && u > 0f) Dust(Lerp(bx0, bx1, Hash(Floor(T * 2f))), by0 + 0.2f, 0.35f);
    }

    float CraneAngle()
    {
        // ±0.55 rad round "over the site". Terran: mechanical (a triangle wave); the others swing on a sine.
        float k = T * 0.35f + seed;
        if (sp == TERRAN) return 0.15f + (PingPong(k, 1f) * 2f - 1f) * 0.55f;
        return 0.15f + Sin(k * PI) * 0.55f;
    }

    // ============================================================================================
    // THE SITE
    // ============================================================================================

    bool detail;   // close enough for workers and particles

    void DrawSite(Site s, float dt, bool animated, bool fine)
    {
        S = s; sp = s.sp; R = ConstructionFx.Race(sp); P = s.p; DT = dt; timers = s.timers; seed = s.seed;
        bx0 = s.x0; by0 = s.y0; bx1 = s.x1; by1 = s.y1; bw = s.w; bh = s.h;
        motion = animated;
        detail = fine;
        emit = animated && fine && !s.paused && dt > 0f;
        if (motion && !s.paused) s.clock += dt * R.pace;
        T = s.clock;
        fin = Clamp01((P - ConstructionFx.FinishStart) / (1f - ConstructionFx.FinishStart));
        clip = P > ConstructionFx.CladStartFor(s.cat, s.sub) ? by0 + bh * ConstructionFx.CladFraction(s.cat, s.sub, P) : -1e9f;
        ft = by0 + bh * ConstructionFx.FrameFraction(P);
        siteQuads = 0;
        if (P < ConstructionFx.StageEndOf(ConstructionFx.Foundation) || !s.delivered) DrawSurvey();
        switch (s.cat)
        {
            case ConstructionCategory.Mine: MineRecipe(); break;
            case ConstructionCategory.Farm: FarmRecipe(); break;
            case ConstructionCategory.Power: PowerRecipe(); break;
            case ConstructionCategory.Factory: FactoryRecipe(); break;
            case ConstructionCategory.Housing: HousingRecipe(); break;
            case ConstructionCategory.Lab: LabRecipe(); break;
            case ConstructionCategory.Spaceport: SpaceportRecipe(); break;
            case ConstructionCategory.Storage: StorageRecipe(); break;
            case ConstructionCategory.Water: WaterRecipe(); break;
            case ConstructionCategory.Road: RoadRecipe(); break;
            case ConstructionCategory.Civic: CivicRecipe(); break;
            case ConstructionCategory.Defence: DefenceRecipe(); break;
        }
        // The cladding's working edge: a scaffold board and work along the line the real art has reached.
        if (P > ConstructionFx.CladStart && P < ConstructionFx.CladEnd && !OwnGround(s.cat)
            && !(s.cat == ConstructionCategory.Power && s.sub >= ConstructionFx.PwSolar) && s.cat != ConstructionCategory.Storage)
        {
            Girder(bx0 + 0.04f, clip, bx1 - 0.04f, clip, 0.02f, 0f, true);
            if (motion) Sparks(Lerp(bx0 + 0.15f, bx1 - 0.15f, PingPong(T * 0.4f + seed, 1f)), clip + 0.02f, 0.22f);
        }
        // finishing: tidy-up dust
        if (fin > 0f && fin < 1f) Dust(Lerp(bx0, bx1, Hash(Floor(T * 1.5f) + 7f)), by0 + 0.1f, 0.8f, 5);
    }

    /// Categories that draw their own ground (no generic cladding edge).
    static bool OwnGround(ConstructionCategory c)
        => c == ConstructionCategory.Mine || c == ConstructionCategory.Farm || c == ConstructionCategory.Lab
        || c == ConstructionCategory.Spaceport || c == ConstructionCategory.Water || c == ConstructionCategory.Road
        || c == ConstructionCategory.Defence;

    // ============================================================================================
    // THE CATEGORY RECIPES
    // ============================================================================================

    void MineRecipe()
    {
        // pits dug (foundation), drill rigs raised (frame), spinning, spoil piling up; rigs lowered when finishing
        float dig = Smooth((P - 0.05f) / 0.14f);
        float rise = Smooth((P - 0.18f) / 0.15f) * (1f - Smooth((P - 0.9f) / 0.1f));
        float scale = S.sub == ConstructionFx.MineDeepCore ? 1.5f : 1f;
        for (int i = 0; i < S.rigCount; i++)
        {
            var c = S.rigs[i];
            float x = c.x + 0.5f, y = c.y + 0.38f;
            if (S.sub == ConstructionFx.MineDeepCore) { x = S.cx; y = S.cy - 0.1f; }
            // pit and spoil
            Spr(x, y, 0.55f * dig * scale, Disc, A(R.dark, 0.9f));
            Spr(x, y, 0.38f * dig * scale, Disc, A(Mix(R.dark, BLACK, 0.5f), 0.9f));
            if (S.sub == ConstructionFx.MineDeepCore && dig > 0.5f) Spr(x, y, 0.3f * scale, SoftDot, A(R.molten, 0.35f + 0.15f * Sin(T * 2f)));
            float spoil = Clamp01(P * 1.3f);
            SprWH(x + 0.32f * scale, y - 0.08f, 0.32f * spoil + 0.04f, 0.22f * spoil + 0.02f, Tri, R.dirt);
            SprWH(x + 0.22f * scale, y - 0.12f, 0.22f * spoil, 0.14f * spoil, Tri, Mix(R.dirt, BLACK, 0.2f));
            if (rise <= 0.01f) { if (dig > 0f && dig < 1f) Dust(x, y, 0.4f); continue; }
            // the derrick
            float top = y + 0.62f * rise * scale;
            Girder(x - 0.2f * scale, y - 0.05f, x, top, 0.028f, 0f, true);
            Girder(x + 0.2f * scale, y - 0.05f, x, top, 0.028f, 0f, true);
            if (sp != SYLVAN && sp != AQUARII) Line(x - 0.12f * scale, y + 0.18f * rise, x + 0.12f * scale, y + 0.18f * rise, 0.02f, R.steel, true);
            // the bit, spinning
            float spin = (motion ? T : 0f) * (sp == CRYITHN ? 4f : 9f) * (S.paused ? 0f : 1f) + i;
            Color bitCol = sp == PYRO ? R.molten : sp == CRYITHN ? Mix(R.steel, WHITE, 0.5f) : sp == SYLVAN ? R.steel : sp == AQUARII ? R.accent2 : R.accent;
            for (int k = 0; k < 2; k++)
            {
                float a = spin + k * PI / 2f;
                Line(x - Cos(a) * 0.13f * scale, y - Sin(a) * 0.05f, x + Cos(a) * 0.13f * scale, y + Sin(a) * 0.05f, 0.035f, bitCol, true);
            }
            Line(x, y, x, top, 0.018f, A(R.dark, 0.9f), true);
            Spr(x, top, 0.07f, Disc, sp == TERRAN ? R.accent : R.seam, 0f, true);
            // spoil thrown out, the race's way
            int slot = 2 + (i & 1);
            if (sp == AQUARII) { if (Due(slot, 0.12f)) Emit(x, y, Rand(-0.5f, 0.5f), Rand(0.6f, 1f), 0.5f, 0.05f, 0.03f, A(R.water, 0.9f), -2.6f, Disc); }
            else if (sp == PYRO) { if (Due(slot, 0.3f)) Emit(x, y, Rand(-0.2f, 0.2f), Rand(0.3f, 0.6f), 1.2f, 0.06f, 0.02f, R.spark, 0f, SoftDot); }
            else if (sp == CRYITHN) { if (Due(slot, 0.4f)) Emit(x + Rand(-0.2f, 0.2f), y + Rand(0f, 0.2f), 0f, 0.05f, 0.6f, 0.12f, 0.04f, A(WHITE, 0.95f), 0f, Diamond); }
            else if (sp == SYLVAN) { if (Due(slot, 0.5f)) Emit(x, y, Rand(-0.2f, 0.2f), Rand(0.2f, 0.4f), 1.4f, 0.06f, 0.03f, R.dirt, -0.6f, SoftDot); }
            Dust(x + 0.2f, y - 0.05f, 0.3f, 4);
        }
        // a hauler running spoil off the site
        if (P > 0.15f && P < 0.95f && S.rigCount > 1)
        {
            var a = S.rigs[0]; var b = S.rigs[S.rigCount - 1];
            float u = Smooth(PingPong(T * 0.25f, 1f));
            float x = Lerp(a.x + 0.15f, b.x + 0.85f, u), y = Lerp(a.y, b.y, u) + 0.12f;
            Worker(x, y, 0.5f);
            if (detail) Rect(x - 0.07f, y - 0.06f, x + 0.07f, y - 0.01f, R.dirt, true);
        }
    }

    void FarmRecipe()
    {
        // plots tilled row by row along the serpentine, sprouts following a few cells behind
        int n = S.sweep.Count;
        float f = n * Smooth((P - 0.05f) / 0.8f);
        const float lag = 2.2f;
        for (int i = 0; i < n; i++)
        {
            var c = S.sweep[i];
            float x0 = c.x, y0 = c.y;
            float till = Clamp01(f - i);
            if (till <= 0f)
            {
                // marked out but untouched: faint pegs
                if (P > 0.02f) Spr(x0 + 0.5f, y0 + 0.5f, 0.05f, Disc, A(R.dirt, 0.5f), 0f, true);
                continue;
            }
            float dir = (c.y & 1) != 0 ? -1f : 1f;
            Rect(x0 + 0.04f, y0 + 0.04f, x0 + 0.96f, y0 + 0.96f, A(Mix(R.dirt, BLACK, 0.15f), 0.85f * Mathf.Min(1f, till * 3f)));
            for (int k = 0; k < 3; k++)
            {
                float fy = y0 + 0.22f + k * 0.28f;
                float a = dir > 0f ? x0 + 0.1f : x0 + 0.9f, b = dir > 0f ? x0 + 0.1f + 0.8f * till : x0 + 0.9f - 0.8f * till;
                Color fc = Mix(R.dirt, BLACK, 0.45f);
                if (sp == AQUARII) fc = A(R.water, 0.85f);
                if (sp == PYRO) fc = Mix(R.molten, Mix(R.dirt, BLACK, 0.4f), Clamp01((f - i) * 0.6f));
                if (sp == CRYITHN) fc = Mix(R.steel, WHITE, 0.3f);
                if (sp == SYLVAN) fc = Mix(R.steel, BLACK, 0.2f);
                Line(a, fy, b, fy, 0.06f, fc);
            }
            float sprout = Clamp01((f - i - lag) * 0.8f);
            if (sprout > 0f)
                for (int k = 0; k < 6; k++)
                {
                    float sx = x0 + 0.2f + (k % 3) * 0.3f, sy = y0 + 0.24f + (k / 3) * 0.42f;
                    float sz = 0.12f * sprout * (0.7f + 0.3f * Hash(i * 7 + k));
                    if (sp == CRYITHN) SprWH(sx, sy + sz * 0.4f, sz * 0.6f, sz * 1.4f, Diamond, Mix(R.accent, WHITE, 0.4f));
                    else if (sp == SYLVAN) { SprWH(sx, sy, sz * 1.4f, sz * 0.8f, Leaf, R.seam, 0.5f); if (Hash(i * 5 + k) > 0.7f && sprout > 0.8f) Spr(sx + 0.04f, sy + 0.05f, 0.05f, Disc, R.accent); }
                    else if (sp == PYRO) SprWH(sx, sy, sz * 0.9f, sz * 1.2f, Tri, C(0.85f, 0.35f, 0.12f));
                    else if (sp == AQUARII) SprWH(sx, sy, sz * 1.3f, sz * 0.8f, Leaf, C(0.3f, 0.75f, 0.6f), 1.3f + 0.2f * Sin(T * 1.5f + k));
                    else { SprWH(sx - 0.02f, sy, sz, sz * 0.6f, Leaf, C(0.4f, 0.8f, 0.3f), 0.6f); SprWH(sx + 0.02f, sy, sz, sz * 0.6f, Leaf, C(0.4f, 0.8f, 0.3f), 2.5f); }
                }
        }
        // the machine at the tilling front
        if (f > 0f && f < n)
        {
            int i = (int)f;
            var c = S.sweep[i];
            float u = f - i, dir = (c.y & 1) != 0 ? -1f : 1f;
            float x = dir > 0f ? c.x + 0.1f + 0.8f * u : c.x + 0.9f - 0.8f * u, y = c.y + 0.5f;
            switch (sp)
            {
                case TERRAN:
                    Rect(x - 0.13f, y - 0.08f, x + 0.13f, y + 0.08f, R.worker, true);
                    Rect(x - 0.13f * dir - 0.04f, y - 0.1f, x - 0.13f * dir + 0.04f, y + 0.1f, R.accent2, true);
                    Rect(x + 0.02f * dir - 0.04f, y, x + 0.06f * dir + 0.04f, y + 0.07f, C(0.75f, 0.9f, 1f), true);
                    Dust(x - 0.2f * dir, y, 0.15f, 2);
                    break;
                case AQUARII:
                    SprWH(x, y, 0.3f, 0.16f, Disc, R.steel, 0f, true); Spr(x, y, 0.1f, Disc, R.accent2, 0f, true);
                    if (Due(2, 0.08f)) Emit(x - 0.15f * dir, y, -dir * Rand(0.2f, 0.6f), Rand(0.4f, 0.8f), 0.45f, 0.05f, 0.03f, A(R.water, 0.9f), -2.6f, Disc);
                    break;
                case PYRO:
                    Spr(x, y, 0.45f, SoftDot, A(R.molten, 0.5f), 0f, true);
                    Rect(x - 0.12f, y - 0.08f, x + 0.12f, y + 0.08f, R.dark, true); Line(x - 0.1f, y, x + 0.1f, y, 0.03f, R.seam, true);
                    if (Due(2, 0.25f)) Emit(x - 0.15f * dir, y, Rand(-0.1f, 0.1f), Rand(0.3f, 0.5f), 1.2f, 0.06f, 0.02f, R.spark, 0f, SoftDot);
                    break;
                case CRYITHN:
                    SprWH(x, y + 0.08f + 0.04f * Sin(T * 2f), 0.14f, 0.22f, Diamond, Mix(R.steel, WHITE, 0.5f), T, true);
                    Line(x, y, x, y + 0.1f, 0.05f, A(R.glow, 0.3f), true);
                    if (Due(2, 0.3f)) Emit(x - 0.1f * dir, y, 0f, 0.05f, 0.7f, 0.12f, 0.04f, A(WHITE, 0.9f), 0f, Diamond);
                    break;
                case SYLVAN:
                    // a root running under the soil, heaving it up as it goes
                    for (int k = 0; k < 4; k++)
                        Line(x - dir * (0.05f + k * 0.08f), y + Sin(T * 4f + k) * 0.04f, x - dir * (0.13f + k * 0.08f), y + Sin(T * 4f + k + 1f) * 0.04f, 0.06f - k * 0.01f, R.steel, true);
                    Spr(x, y, 0.12f, Disc, R.worker, 0f, true);
                    if (Due(2, 0.3f)) Emit(x, y + 0.05f, Rand(-0.2f, 0.2f), Rand(0.1f, 0.3f), 2f, 0.1f, 0.08f, R.seam, -0.2f, Leaf, Rand(-2f, 2f));
                    break;
            }
        }
    }

    void PowerRecipe()
    {
        float fr = ConstructionFx.FrameFraction(P);
        if (S.sub == ConstructionFx.PwSolar) { SolarRecipe(); return; }
        if (S.sub == ConstructionFx.PwWind) { WindRecipe(fr); return; }
        if (S.sub == ConstructionFx.PwGrid) { GridRecipe(fr); return; }

        // THERMAL / REACTOR (and geothermal): slab, lattice frame, core glowing on, towers or vents, steam
        if (P > 0.06f) DrawSlab(Clamp01((P - 0.06f) / 0.16f));
        int levels = Mathf.Max(2, Mathf.RoundToInt(bh * 2.5f));
        int cols = Mathf.Max(2, Mathf.RoundToInt(bw * 2.5f));
        for (int i = 0; i <= cols; i++) Column(bx0 + 0.12f + (bw - 0.24f) * i / cols, by0 + 0.08f, Mathf.Max(by0 + 0.08f, ft - 0.05f), 0.03f);
        for (int l = 1; l <= levels; l++)
        {
            float ly = by0 + 0.08f + (bh - 0.2f) * l / levels;
            if (ly < ft - 0.05f) Girder(bx0 + 0.12f, ly, bx1 - 0.12f, ly, 0.022f, Clamp01(1f - (ft - ly) * 3f));
        }
        // the core
        float core = Smooth((P - 0.5f) / 0.35f);
        float cx = S.cx, cy = by0 + bh * 0.42f;
        if (core > 0f)
        {
            float pulse = 0.75f + 0.25f * Sin(T * (sp == CRYITHN ? 1.5f : 3f));
            Color cc = S.sub == ConstructionFx.PwGeo ? R.molten : sp == TERRAN ? C(0.45f, 0.9f, 1f) : R.glow;
            float m = Mathf.Min(bw, bh);
            Spr(cx, cy, 0.9f * m * core, SoftDot, A(cc, 0.7f * core * pulse), 0f, true);
            Spr(cx, cy, 0.3f * core, sp == CRYITHN ? Diamond : Disc, A(Mix(cc, WHITE, 0.5f), core), sp == CRYITHN ? T * 0.4f : 0f, true);
            if (fin > 0f) { float k = Repeat(T * 0.5f, 1f); Spr(cx, cy, Lerp(0.3f, 1.6f, k) * m, Ring, A(cc, (1f - k) * 0.8f * fin), 0f, true); }
        }
        if (S.sub == ConstructionFx.PwGeo)
        {
            // bore heads, then vents breathing steam
            for (int i = 0; i < 2; i++)
            {
                float vx = bx0 + bw * (0.25f + 0.5f * i), vy = by0 + bh * 0.75f;
                Spr(vx, vy, 0.28f * Smooth((P - 0.08f) / 0.2f), Disc, A(R.dark, 0.9f), 0f, true);
                float vent = Smooth((P - 0.35f) / 0.4f);
                if (vent > 0f)
                {
                    Spr(vx, vy, 0.4f, SoftDot, A(R.molten, 0.5f * vent), 0f, true);
                    if (Due(2 + i, Lerp(1.4f, 0.25f, vent)))
                        for (int k = 0; k < 3; k++) Emit(vx + Rand(-0.06f, 0.06f), vy, Rand(-0.08f, 0.08f), Rand(0.6f, 1.1f), 1.4f, 0.12f, 0.5f, C(0.95f, 0.97f, 1f, 0.65f), -0.3f, SoftDot);
                }
            }
        }
        else
        {
            // cooling towers rising at the back corners, steam once they top out
            float tw = Smooth((P - 0.3f) / 0.45f);
            for (int i = 0; i < 2 && tw > 0f; i++)
            {
                float tx = bx0 + bw * (i == 0 ? 0.24f : 0.76f), tb = by0 + bh * 0.55f, th = bh * 0.5f * tw;
                Color tcol = sp == CRYITHN ? Mix(R.steel, WHITE, 0.2f) : sp == TERRAN ? C(0.72f, 0.72f, 0.70f) : R.steel;
                if (sp == CRYITHN) SprWH(tx, tb + th * 0.5f, 0.36f, th, Tri, A(tcol, 0.95f), 0f, true);
                else
                {
                    SprWH(tx, tb + th * 0.5f, 0.34f, th, Solid, tcol, 0f, true);
                    SprWH(tx, tb + th * 0.5f, 0.22f, th, Solid, Mix(tcol, BLACK, 0.15f), 0f, true);
                    SprWH(tx, tb + th, 0.36f, 0.1f, Disc, Mix(tcol, BLACK, 0.4f), 0f, true);
                    if (sp == PYRO) Line(tx - 0.16f, tb + th, tx + 0.16f, tb + th, 0.02f, R.seam, true);
                    if (sp == SYLVAN) SprWH(tx + 0.12f, tb + th * 0.6f, 0.14f, 0.08f, Leaf, R.seam, 0.4f, true);
                }
                if (tw >= 1f && Due(2 + i, 0.3f)) Emit(tx + Rand(-0.05f, 0.05f), tb + th + 0.05f, Rand(0.02f, 0.1f), Rand(0.35f, 0.6f), 2.2f, 0.15f, 0.5f, C(0.95f, 0.97f, 1f, 0.6f), 0f, SoftDot);
            }
        }
        if (fr > 0f && fr < 1f)
        {
            float sx = bx0 + 0.2f + Hash(Floor(T * 1.5f) + seed) * (bw - 0.4f);
            Sparks(sx, ft - 0.05f, 0.18f);
        }
        if (P > 0.15f && P < 0.86f) Crane(bx0 - 0.05f, by0 + 0.1f, bh * 0.95f * (1f - fin), Mathf.Min(1.8f, bw * 0.8f + 0.3f), CraneAngle(), true);
    }

    void SolarRecipe()
    {
        // racks, then panels laid one by one along the serpentine, a carrier walking the front
        int n = S.sweep.Count;
        float f = n * Smooth((P - 0.18f) / 0.65f);
        for (int i = 0; i < n; i++)
        {
            var c = S.sweep[i];
            if (P > 0.15f) { Girder(c.x + 0.15f, c.y + 0.2f, c.x + 0.85f, c.y + 0.2f, 0.02f); Girder(c.x + 0.15f, c.y + 0.8f, c.x + 0.85f, c.y + 0.8f, 0.02f); }
            float k = Clamp01(f - i);
            if (k <= 0f) continue;
            float x0 = c.x + 0.1f, y0 = c.y + 0.12f, y1 = y0 + 0.76f * k;
            if (sp == SYLVAN) { for (int j = 0; j < 3; j++) SprWH(c.x + 0.5f, c.y + 0.25f + j * 0.25f, 0.75f * k, 0.26f * k, Leaf, Mix(R.seam, C(0.2f, 0.4f, 0.1f), j * 0.2f)); continue; }
            if (sp == CRYITHN) { for (int j = 0; j < 3; j++) SprWH(c.x + 0.25f + j * 0.25f, c.y + 0.5f, 0.24f * k, 0.7f * k, Diamond, Mix(R.steel, R.accent2, 0.4f + 0.3f * Sin(T * 2f + j + i))); continue; }
            Color pc = sp == PYRO ? C(0.25f, 0.08f, 0.04f) : sp == AQUARII ? C(0.25f, 0.55f, 0.65f) : C(0.12f, 0.2f, 0.42f);
            Color lc = A(sp == PYRO ? R.seam : C(0.6f, 0.75f, 1f), 0.7f);
            Rect(x0, y0, c.x + 0.9f, y1, pc);
            Line(x0, (y0 + y1) * 0.5f, c.x + 0.9f, (y0 + y1) * 0.5f, 0.015f, lc);
            Line(c.x + 0.5f, y0, c.x + 0.5f, y1, 0.015f, lc);
            float g = Repeat(T * 0.3f - i * 0.15f, 1.6f);
            if (k >= 1f && g < 0.25f) Spr(c.x + 0.3f + g * 1.6f, c.y + 0.5f, 0.2f, SoftDot, A(WHITE, 0.8f));
        }
        if (f > 0f && f < n) { var c = S.sweep[(int)f]; Worker(c.x + 0.5f, c.y + 0.3f, 0.3f); Sparks(c.x + 0.5f, c.y + 0.5f, 0.5f); }
    }

    void WindRecipe(float fr)
    {
        for (int i = 0; i < S.rigCount; i++)
        {
            var c = S.rigs[i];
            float x = c.x + 0.5f, y = c.y + 0.18f;
            Rect(x - 0.15f, y - 0.08f, x + 0.15f, y + 0.04f, R.slab, true);
            float hgt = 0.62f * fr;
            if (hgt > 0.02f) Column(x, y, y + hgt, 0.04f);
            if (P > 0.5f)
            {
                float top = y + hgt;
                float blades = Smooth((P - 0.5f) / 0.3f);
                float spin = (sp == CRYITHN ? 0.6f : 1.2f) * T * Smooth((P - 0.8f) / 0.2f) + i;
                Spr(x, top, 0.08f, Disc, R.steel, 0f, true);
                for (int k = 0; k < 3; k++)
                {
                    float a = spin + k * PI * 2f / 3f;
                    float len = 0.34f * blades;
                    if (sp == SYLVAN) SprWH(x + Cos(a) * len * 0.5f, top + Sin(a) * len * 0.5f, len, 0.09f, Leaf, R.seam, a, true);
                    else if (sp == CRYITHN) SprWH(x + Cos(a) * len * 0.5f, top + Sin(a) * len * 0.5f, len, 0.07f, Diamond, Mix(R.steel, WHITE, 0.4f), a, true);
                    else Line(x, top, x + Cos(a) * len, top + Sin(a) * len, 0.035f, sp == PYRO ? R.steel : WHITE, true);
                }
                if (sp == PYRO) Spr(x, top, 0.14f, SoftDot, A(R.molten, 0.7f), 0f, true);
            }
            if (fr > 0f && fr < 1f) Sparks(x, y + hgt, 0.4f);
        }
    }

    void GridRecipe(float fr)
    {
        // a pylon: an A-frame mast, a cross arm, cables strung, an arc when it is energised
        float x = S.cx, y = by0 + 0.12f, hgt = Mathf.Min(0.85f, bh * 0.8f) * fr;
        if (hgt > 0.02f)
        {
            Girder(x - 0.18f, y, x, y + hgt, 0.025f, 0f, true);
            Girder(x + 0.18f, y, x, y + hgt, 0.025f, 0f, true);
            if (hgt > 0.4f) Girder(x - 0.25f, y + hgt - 0.12f, x + 0.25f, y + hgt - 0.12f, 0.025f, 0f, true);
        }
        float cab = Smooth((P - 0.55f) / 0.3f);
        if (cab > 0f)
            for (int k = -1; k <= 1; k += 2)
            {
                float ax = x + k * 0.25f, ay = y + hgt - 0.12f;
                float ex = ax + k * 0.9f * cab, ey = ay - 0.1f;
                float mx = Lerp(ax, ex, 0.5f), my = Lerp(ay, ey, 0.5f) - 0.06f;
                Line(ax, ay, mx, my, 0.012f, A(R.dark, 0.9f), true);
                Line(mx, my, ex, ey, 0.012f, A(R.dark, 0.9f), true);
            }
        if (fin > 0f)
        {
            if (Repeat(T * 1.3f, 1f) < 0.15f)
            {
                Line(x - 0.25f, y + hgt - 0.1f, x + 0.05f, y + hgt + 0.05f, 0.02f, A(R.glow, 0.9f), true);
                Line(x + 0.05f, y + hgt + 0.05f, x + 0.25f, y + hgt - 0.12f, 0.02f, A(R.glow, 0.9f), true);
            }
            Light(x, y + hgt + 0.04f, fin, 0.07f);
        }
        if (fr > 0f && fr < 1f) Sparks(x, y + hgt, 0.35f);
    }

    void FactoryRecipe()
    {
        // girders going up level by level, welding at the top, a crane swinging over the site
        if (P > 0.06f) DrawSlab(Clamp01((P - 0.06f) / 0.16f));
        int cols = Mathf.Max(2, Mathf.RoundToInt(bw * 2.5f));
        int levels = Mathf.Max(3, Mathf.RoundToInt(bh * 3f));
        float top = by1 - 0.08f, bas = by0 + 0.08f;
        // level by level: the current level's columns rise, then its beams slide in
        float lv = ConstructionFx.FrameFraction(P) * levels;
        for (int l = 0; l < levels; l++)
        {
            float k = Clamp01(lv - l);
            if (k <= 0f) break;
            float yb = bas + (top - bas) * l / levels, yt = yb + (top - bas) / levels;
            float colK = Clamp01(k * 2f), beamK = Clamp01(k * 2f - 1f);
            for (int i = 0; i <= cols; i++) Column(bx0 + 0.1f + (bw - 0.2f) * i / cols, yb, Lerp(yb, yt, colK), 0.03f);
            if (beamK > 0f)
            {
                float xa = bx0 + 0.1f, xb = Lerp(xa, bx1 - 0.1f, beamK);
                Girder(xa, yt, xb, yt, 0.024f, 1f - beamK);
                if (sp == TERRAN && l % 2 == 0)
                    for (int i = 0; i < cols; i++)   // cross bracing
                    {
                        float x = bx0 + 0.1f + (bw - 0.2f) * i / cols, x2 = bx0 + 0.1f + (bw - 0.2f) * (i + 1) / cols;
                        if (x2 <= xb) Line(x, yb, x2, yt, 0.012f, A(R.steel, 0.8f));
                    }
            }
            if (k < 1f && motion)
            {
                float wx = bx0 + 0.1f + (bw - 0.2f) * Floor(Hash(Floor(T * 1.2f) + l + seed) * (cols + 0.99f)) / cols;
                Sparks(wx, Lerp(yb, yt, colK), 0.12f);
                Worker(Lerp(bx0 + 0.2f, bx1 - 0.2f, PingPong(T * 0.3f, 1f)), yb + 0.05f, 0.4f);
            }
        }
        // a stack topping out late, its first smoke at finishing
        if (P > 0.6f)
        {
            float sx = bx1 - 0.25f, sb = by0 + bh * 0.6f, st = sb + 0.4f * Smooth((P - 0.6f) / 0.25f);
            Line(sx, sb, sx, st, 0.08f, sp == PYRO ? R.steel : R.dark, true);
            if (sp == PYRO) Spr(sx, st, 0.16f, SoftDot, A(R.molten, 0.8f), 0f, true);
            if (fin > 0f && Due(5, 0.45f)) Emit(sx, st + 0.04f, Rand(0.03f, 0.1f), Rand(0.3f, 0.5f), 2.2f, 0.12f, 0.45f, sp == PYRO ? R.smoke : C(0.45f, 0.45f, 0.47f, 0.6f), 0f, SoftDot);
        }
        if (P > 0.12f && P < 0.9f) Crane(bx0 + 0.05f, by0 + 0.1f, (bh + 0.25f) * (1f - fin), Mathf.Min(2f, bw * 0.85f + 0.3f), CraneAngle(), true);
        if (P > 0.4f && P < 0.9f) for (int k = 0; k < 2; k++) Sparks(Lerp(bx0 + 0.2f, bx1 - 0.2f, Hash(Floor(T * 2f) * 3f + k)), clip + 0.02f, 0.25f);
    }

    void HousingRecipe()
    {
        // scaffolding round the plot, floors stacking, workers on the boards, windows lighting at the end
        if (P > 0.06f) DrawSlab(Clamp01((P - 0.06f) / 0.16f));
        int floors = Mathf.Max(3, Mathf.RoundToInt(bh * 3.5f));
        float bas = by0 + 0.06f, top = by1 - 0.06f;
        float fl = ConstructionFx.FrameFraction(P) * floors;
        Color plate = sp == SYLVAN ? Mix(R.seam, R.steel, 0.5f) : sp == PYRO ? R.steel : sp == CRYITHN ? Mix(R.slab, R.accent2, 0.2f) : sp == AQUARII ? R.slab : C(0.7f, 0.7f, 0.68f);
        Color wallC = A(sp == SYLVAN ? Mix(R.steel, R.dirt, 0.3f) : sp == AQUARII ? Mix(R.slab, R.accent, 0.15f) : R.slab, 0.55f);
        for (int ri = 0; ri < S.runs.Count; ri++)
        {
            var r = S.runs[ri];   // (y, x0, x1)
            for (int l = 0; l < floors; l++)
            {
                float k = Clamp01(fl - l);
                if (k <= 0f) break;
                float yb = bas + (top - bas) * l / floors, yt = yb + (top - bas) / floors;
                if (yb < r.x || yb >= r.x + 1) continue;
                // a floor plate sliding in, then its walls
                float xe = Lerp(r.y + 0.1f, r.z - 0.1f, Mathf.Min(1f, k * 1.5f));
                Rect(r.y + 0.1f, yb, xe, yb + 0.05f, plate);
                if (sp == PYRO) Line(r.y + 0.1f, yb + 0.025f, xe, yb + 0.025f, 0.012f, A(R.seam, 0.8f));
                if (k > 0.5f) Rect(r.y + 0.14f, yb + 0.05f, r.z - 0.14f, Lerp(yb + 0.05f, yt, Clamp01(k * 2f - 1f)), wallC);
            }
        }
        // scaffolding: poles across the front, boards at each floor
        float scaffTop = Mathf.Min(by1 + 0.15f, Mathf.Max(bas, bas + (top - bas) * Mathf.Min(floors, fl + 1f) / floors + 0.1f));
        if (P > 0.2f && P < 0.92f)
        {
            int nPoles = Mathf.Max(2, Mathf.RoundToInt(bw * 2f));
            for (int i = 0; i <= nPoles; i++)
            {
                float x = bx0 + 0.05f + (bw - 0.1f) * i / nPoles;
                Girder(x, Mathf.Max(bas, clip), x, scaffTop, 0.016f, 0f, true);
            }
            for (int l = 0; l <= floors; l++)
            {
                float y = bas + (top - bas) * l / floors;
                if (y > scaffTop || y < clip) continue;
                Line(bx0 + 0.05f, y, bx1 - 0.05f, y, 0.022f, sp == TERRAN ? R.accent : A(R.steel, 0.9f), true);
            }
            float wy = bas + (top - bas) * Mathf.Min(floors - 1, Floor(fl)) / floors + 0.06f;
            for (int w = 0; w < Mathf.Min(3, S.cells.Count); w++) Worker(Lerp(bx0 + 0.15f, bx1 - 0.15f, PingPong(T * (0.2f + w * 0.07f) + w * 0.33f, 1f)), wy, w * 0.3f);
            if (fl < floors) Sparks(Lerp(bx0 + 0.2f, bx1 - 0.2f, Hash(Floor(T * 1.5f) + seed)), wy, 0.3f);
        }
        if (S.cells.Count >= 4 && P > 0.15f && P < 0.88f) Crane(bx1 - 0.1f, by0 + 0.1f, (bh + 0.2f) * (1f - fin), Mathf.Min(1.7f, bw * 0.8f), PI - CraneAngle(), true);
        // windows lighting up, one by one
        if (P > 0.7f)
        {
            float on = Clamp01((P - 0.7f) / 0.3f);
            int lit = 0;
            for (int ci = 0; ci < S.cells.Count && lit < 48; ci++)
            {
                var c = S.cells[ci];
                for (int k = 0; k < 4; k++)
                {
                    float hsh = Hash(c.x * 31 + c.y * 17 + k + seed);
                    if (hsh > on * 1.05f) continue;
                    Light(c.x + 0.28f + (k & 1) * 0.44f, c.y + 0.3f + (k >> 1) * 0.4f, Clamp01((on * 1.05f - hsh) * 6f), 0.06f);
                    lit++;
                }
            }
        }
    }

    void LabRecipe()
    {
        // a round pad, then the dome assembling segment by segment, a segment carried in, then it lights
        float r = Mathf.Min(bw, bh) * 0.42f, cx = S.cx, cy = S.cy;
        float pad = Smooth((P - 0.06f) / 0.16f);
        if (pad > 0f)
        {
            Spr(cx, cy, r * 2.15f * pad, Disc, A(R.dirt, 0.9f));
            Spr(cx, cy, r * 2f * Smooth((P - 0.12f) / 0.1f), Disc, A(R.slab, 0.95f));
            Spr(cx, cy, r * 1.4f * Smooth((P - 0.15f) / 0.1f), Ring, A(R.dark, 0.5f));
        }
        const int N = 12;
        float seg = Smooth((P - 0.2f) / 0.55f) * N;
        for (int i = 0; i < N; i++)
        {
            float k = Clamp01(seg - i);
            if (k <= 0f) break;
            float a = PI / 2f - i * PI * 2f / N;   // clockwise from the top
            float fly = 1f - Smooth(k);
            float dist = r * 0.55f + fly * r * 1.6f;   // the segment being placed is carried in from outside
            float sx = cx + Cos(a) * dist, sy = cy + Sin(a) * dist + fly * 0.4f;
            float L = r * 0.95f, Wd = r * 0.55f;
            bool flying = fly > 0.02f;
            switch (sp)
            {
                case TERRAN: SprWH(sx, sy, L, Wd, Tri, A(Mix(C(0.55f, 0.8f, 1f), WHITE, 0.2f * Sin(T + i)), 0.9f), a + PI / 2f, flying); Line(cx, cy, cx + Cos(a) * r, cy + Sin(a) * r, 0.02f, R.steel); break;
                case AQUARII: SprWH(sx, sy, L * 0.9f, Wd * 1.1f, Disc, A(Mix(R.steel, R.accent, 0.15f + 0.1f * Sin(i)), 0.9f), a, flying); break;
                case PYRO:
                    SprWH(sx, sy, L, Wd, Tri, R.steel, a + PI / 2f, flying);
                    Line(cx + Cos(a + 0.26f) * r * 0.2f, cy + Sin(a + 0.26f) * r * 0.2f, cx + Cos(a + 0.26f) * r, cy + Sin(a + 0.26f) * r, 0.018f, A(Mix(R.seam, C(1f, 0.85f, 0.5f), fly), 0.85f));
                    break;
                case CRYITHN: SprWH(sx, sy, L * 0.9f, Wd * 0.8f, Diamond, Mix(R.steel, WHITE, 0.3f + 0.5f * PingPong(T * 0.7f + i * 0.3f, 1f)), a, flying); break;
                case SYLVAN: SprWH(sx, sy, L * 1.05f, Wd * 0.85f, Leaf, Mix(R.seam, C(0.15f, 0.35f, 0.1f), (i & 1) * 0.3f), a, flying); break;
            }
            if (flying && motion)
            {
                // what carries it in
                if (sp == TERRAN) { Line(sx, sy, sx, sy + 0.4f, 0.012f, R.accent2, true); Worker(sx, sy + 0.45f, 0f); }
                else if (sp == CRYITHN) Line(sx, sy, sx, sy + 0.45f, 0.05f, A(R.glow, 0.3f), true);
                else if (sp == AQUARII) { if (Due(2, 0.15f)) Emit(sx, sy, Rand(-0.1f, 0.1f), Rand(0.2f, 0.35f), 1.4f, 0.05f, 0.1f, A(R.spark, 0.8f), 0f, Ring); Worker(sx, sy + 0.25f, 0f); }
                else if (sp == PYRO) { Spr(sx, sy, 0.3f, SoftDot, A(R.molten, 0.5f), 0f, true); Worker(sx, sy + 0.25f, 0f); }
                else Line(sx, sy, sx - 0.2f, sy + 0.4f, 0.04f, R.steel, true);
                Sparks(cx + Cos(a) * r * 0.55f, cy + Sin(a) * r * 0.55f, 0.25f);
            }
        }
        if (seg >= N)
        {
            // the dome closes: a rim, then a glow from inside and the antenna blinking
            Spr(cx, cy, r * 2.05f, Ring, A(sp == TERRAN ? R.steel : R.seam, 0.9f));
            float lit = Smooth((P - 0.78f) / 0.2f);
            Spr(cx, cy, r * 1.6f, SoftDot, A(R.glow, 0.5f * lit * (0.8f + 0.2f * Sin(T * 2f))));
            if (fin > 0f)
            {
                Line(cx, cy, cx, cy + r + 0.25f * fin, 0.025f, R.steel, true);
                Light(cx, cy + r + 0.25f * fin, (Repeat(T, 1.2f) < 0.4f ? 1f : 0.3f) * fin, 0.06f);
                float ang = T * 1.4f;
                Line(cx, cy, cx + Cos(ang) * r * 1.3f, cy + Sin(ang) * r * 1.3f, 0.03f, A(R.glow, 0.35f * fin), true);
            }
        }
    }

    void SpaceportRecipe()
    {
        // the pad poured outward from the middle, its markings painted, a gantry rising beside it
        float cx = S.cx - bw * 0.08f, cy = S.cy, r = Mathf.Min(bw, bh) * 0.46f;
        float pour = Smooth((P - 0.06f) / 0.2f);
        if (pour > 0f)
        {
            Rect(bx0 + 0.04f, by0 + 0.04f, bx1 - 0.04f, by1 - 0.04f, A(R.dirt, 0.9f * Clamp01(pour * 3f)));
            Color pc = R.slab;
            if (sp == PYRO) pc = Mix(R.molten, R.slab, Clamp01((P - 0.15f) * 8f));
            Spr(cx, cy, r * 2f * pour, Disc, pc);
            if (pour < 1f && motion)
            {
                float a = T * 2f;
                if (detail) Spr(cx + Cos(a) * r * pour, cy + Sin(a) * r * pour, 0.12f, Disc, sp == TERRAN ? R.worker : R.accent2, 0f, true);
                Dust(cx + Cos(a) * r * pour, cy + Sin(a) * r * pour, 0.3f);
            }
        }
        float mark = Smooth((P - 0.26f) / 0.15f);
        if (mark > 0f)
        {
            Color wm = A(WHITE, 0.85f * mark);
            Spr(cx, cy, r * 1.6f, Ring, A(sp == TERRAN ? R.accent : R.accent2, 0.9f * mark));
            Line(cx - r * 0.35f * mark, cy - r * 0.3f, cx - r * 0.35f * mark, cy + r * 0.3f, 0.05f, wm);
            Line(cx + r * 0.35f * mark, cy - r * 0.3f, cx + r * 0.35f * mark, cy + r * 0.3f, 0.05f, wm);
            Line(cx - r * 0.35f * mark, cy, cx + r * 0.35f * mark, cy, 0.05f, wm);
        }
        // the gantry: a lattice tower at the pad's side, then its service arm swinging out
        float g = Smooth((P - 0.3f) / 0.45f);
        if (g > 0f)
        {
            float gx = bx1 - 0.2f, gb = by0 + 0.15f, gt = gb + (bh + 0.35f) * g;
            Girder(gx - 0.09f, gb, gx - 0.09f, gt, 0.025f, 0f, true);
            Girder(gx + 0.09f, gb, gx + 0.09f, gt, 0.025f, 0f, true);
            if (sp == TERRAN || sp == PYRO)
                for (float y = gb; y < gt - 0.15f; y += 0.18f)
                    Line(gx - 0.09f, y, gx + 0.09f, y + 0.18f, 0.012f, sp == TERRAN ? R.steel : A(R.seam, 0.7f), true);
            if (P < 0.75f && motion) Sparks(gx, gt, 0.3f);
            float arm = Smooth((P - 0.7f) / 0.2f);
            if (arm > 0f) Girder(gx - 0.09f, gt - 0.2f, gx - 0.09f - (gx - cx) * 0.75f * arm, gt - 0.22f, 0.025f, 1f - arm, true);
            if (sp == TERRAN) Light(gx, gt + 0.03f, Repeat(T, 1f) < 0.25f ? 1f : 0.25f, 0.05f);
        }
        if (fin > 0f)
            for (int i = 0; i < 8; i++)
            {
                float a = i * PI / 4f, on = Repeat(T * 1.5f - i / 8f, 1f) < 0.2f ? 1f : 0.2f;
                Light(cx + Cos(a) * r * 0.85f, cy + Sin(a) * r * 0.85f, on * fin, 0.05f);
            }
        if (P > 0.08f && P < 0.3f) Worker(Lerp(bx0 + 0.2f, bx1 - 0.3f, PingPong(T * 0.3f, 1f)), by0 + 0.15f, 0.1f);
    }

    void StorageRecipe()
    {
        // racks raised, crates delivered and stacked, a hauler shuttling in from outside the plot
        if (P > 0.06f) DrawSlab(Clamp01((P - 0.06f) / 0.16f));
        float rk = ConstructionFx.FrameFraction(P);
        if (rk > 0f)
            for (int ri = 0; ri < S.runs.Count; ri++)
            {
                var r = S.runs[ri];
                for (int k = 0; k < 2; k++)
                {
                    float y = r.x + 0.25f + k * 0.5f;
                    Girder(r.y + 0.1f, y - 0.15f, Lerp(r.y + 0.1f, r.z - 0.1f, rk), y - 0.15f, 0.02f, 0f, true);
                }
            }
        int slots = Mathf.Min(64, S.cells.Count * 4);
        int placed = (int)Floor(slots * Smooth((P - 0.25f) / 0.65f));
        Color crate = sp == TERRAN ? C(0.78f, 0.55f, 0.28f) : sp == AQUARII ? R.accent : sp == PYRO ? R.steel : sp == CRYITHN ? Mix(R.steel, WHITE, 0.3f) : C(0.6f, 0.45f, 0.25f);
        for (int i = 0; i < placed; i++)
        {
            var c = S.cells[(i / 4) % S.cells.Count];
            int q = i % 4;
            DrawCrate(c.x + 0.3f + (q & 1) * 0.4f, c.y + 0.3f + (q >> 1) * 0.4f, crate, i, false);
        }
        // the delivery: a hauler from outside the plot's left edge to the next free slot, then back
        if (P > 0.22f && P < 0.92f && placed < slots)
        {
            var c = S.cells[(placed / 4) % S.cells.Count];
            int q = placed % 4;
            float dx = c.x + 0.3f + (q & 1) * 0.4f, dy = c.y + 0.3f + (q >> 1) * 0.4f;
            float k = Repeat(T * 0.35f, 1f);
            float u = k < 0.45f ? Smooth(k / 0.45f) : k < 0.55f ? 1f : 1f - Smooth((k - 0.55f) / 0.45f);
            float sx = bx0 - 0.7f, sy = by0 + 0.3f;
            float x = Lerp(sx, dx, u), y = Lerp(sy, dy, u);
            if (sp == TERRAN)
            {
                Rect(x - 0.15f, y - 0.1f, x + 0.12f, y + 0.04f, R.accent, true);
                Rect(x + 0.06f, y - 0.1f, x + 0.16f, y + 0.06f, C(0.6f, 0.75f, 0.9f), true);
                Rect(x - 0.15f, y - 0.12f, x + 0.16f, y - 0.1f, R.accent2, true);
            }
            else if (sp == CRYITHN) { Line(x, y + 0.05f, x, y + 0.45f, 0.04f, A(R.glow, 0.3f), true); SprWH(x, y + 0.45f, 0.1f, 0.16f, Diamond, Mix(R.steel, WHITE, 0.5f), 0f, true); }
            else Worker(x, y - 0.06f, 0.2f);
            if (k < 0.5f) DrawCrate(x, y + 0.08f, crate, placed, true);
            if (sp == TERRAN && k < 0.5f) Dust(x - 0.18f, y - 0.08f, 0.25f, 2);
        }
    }

    void DrawCrate(float x, float y, Color col, int i, bool free)
    {
        const float s = 0.15f;
        switch (sp)
        {
            case AQUARII: Spr(x, y, s * 2.1f, Disc, col, 0f, free); Spr(x - 0.04f, y + 0.04f, s * 0.8f, Disc, A(WHITE, 0.4f), 0f, free); break;
            case PYRO:
                Rect(x - s, y - s, x + s, y + s, R.dark, free);
                Rect(x - s + 0.025f, y - s + 0.025f, x + s - 0.025f, y + s - 0.025f, C(0.42f, 0.34f, 0.30f), free);
                Line(x - s, y - 0.02f, x + s, y + 0.02f, 0.025f, R.seam, free);
                break;
            case CRYITHN:
                SprWH(x, y, s * 2.2f, s * 2.2f, Diamond, R.accent2, 0f, free);
                SprWH(x, y, s * 1.5f, s * 1.5f, Diamond, Mix(R.steel, R.accent, 0.3f), 0f, free);
                Spr(x - 0.03f, y + 0.03f, s * 0.6f, Diamond, A(WHITE, 0.5f + 0.5f * Sin(T * 2f + i)), 0f, free);
                break;
            case SYLVAN: Spr(x, y, s * 2f, Disc, col, 0f, free); Line(x - s, y, x + s, y, 0.02f, R.seam, free); SprWH(x + 0.05f, y + s, 0.1f, 0.06f, Leaf, R.seam, 0.5f, free); break;
            default:
                Rect(x - s, y - s, x + s, y + s, Mix(col, BLACK, 0.35f), free);
                Rect(x - s + 0.025f, y - s + 0.025f, x + s - 0.025f, y + s - 0.025f, col, free);
                Line(x - s + 0.03f, y - s + 0.03f, x + s - 0.03f, y + s - 0.03f, 0.018f, Mix(col, BLACK, 0.35f), free);
                break;
        }
    }

    void WaterRecipe()
    {
        // a trench dug, pipes laid along it, the housing raised, then water filling in
        int n = Mathf.Min(48, S.cells.Count);
        float trench = Smooth((P - 0.06f) / 0.18f) * n;
        float pipe = Smooth((P - 0.2f) / 0.35f) * n;
        float fill = Smooth((P - 0.55f) / 0.35f);
        Color pc = sp == CRYITHN ? Mix(R.steel, WHITE, 0.2f) : sp == TERRAN ? C(0.55f, 0.58f, 0.62f) : R.steel;
        for (int i = 0; i < n; i++)
        {
            var c = S.cells[i];
            float x = c.x + 0.5f, y = c.y + 0.5f;
            float t = Clamp01(trench - i);
            if (t > 0f) Rect(c.x + 0.08f, c.y + 0.08f, c.x + 0.92f, c.y + 0.08f + 0.84f * t, A(R.dirt, 0.9f));
            float pk = Clamp01(pipe - i);
            if (pk > 0f)
            {
                float xa = c.x + 0.1f, xb = Lerp(xa, c.x + 0.9f, pk);
                if (sp == SYLVAN) Girder(xa, y - 0.15f, xb, y - 0.1f, 0.04f, 0f);
                else { Line(xa, y - 0.15f, xb, y - 0.15f, 0.1f, pc); Line(xa, y - 0.12f, xb, y - 0.12f, 0.025f, A(WHITE, 0.3f)); }
                if (sp == TERRAN) for (int k = 0; k < 3; k++) if (xa + 0.1f + k * 0.3f < xb) Rect(xa + 0.08f + k * 0.3f, y - 0.22f, xa + 0.13f + k * 0.3f, y - 0.08f, R.dark);
                if (sp == AQUARII) Spr(xb, y - 0.15f, 0.13f, Disc, R.accent2);
                if (sp == PYRO) Line(xa, y - 0.15f, xb, y - 0.15f, 0.02f, A(R.seam, 0.7f));
                if (sp == CRYITHN) Spr(xb, y - 0.15f, 0.14f, Diamond, Mix(R.steel, WHITE, 0.6f));
                if (pk < 1f && motion) { Worker(xb, y - 0.02f, 0.1f); Sparks(xb, y - 0.15f, 0.25f); }
            }
            if (fill > 0f)
            {
                // water rising in each cell, ripples riding it
                float wl = c.y + 0.08f + 0.84f * Clamp01(fill * 1.3f - Hash(i + seed) * 0.3f);
                Rect(c.x + 0.1f, c.y + 0.08f, c.x + 0.9f, wl, A(R.water, 0.85f));
                Line(c.x + 0.1f, wl, c.x + 0.9f, wl, 0.025f, A(Mix(R.water, WHITE, 0.6f), 0.9f));
                float rk = Repeat(T * 0.6f + Hash(i * 3) * 2f, 1f);
                if (wl > c.y + 0.4f) Spr(x, (c.y + wl) * 0.5f, Lerp(0.1f, 0.6f, rk), Ring, A(WHITE, 0.5f * (1f - rk)));
                if (sp == AQUARII && Due(2, 0.4f)) Emit(x + Rand(-0.3f, 0.3f), c.y + 0.2f, 0f, Rand(0.15f, 0.3f), 1.8f, 0.05f, 0.1f, A(WHITE, 0.7f), 0f, Ring);
                if (sp == PYRO && Due(2, 0.3f)) Emit(x + Rand(-0.3f, 0.3f), wl, Rand(-0.05f, 0.05f), Rand(0.3f, 0.5f), 1.6f, 0.1f, 0.35f, C(0.95f, 0.97f, 1f, 0.55f), 0f, SoftDot);
                if (sp == CRYITHN && Repeat(T * 0.5f + i, 2f) < 0.3f) Spr(x + 0.2f, wl - 0.1f, 0.1f, Diamond, A(WHITE, 0.9f));
                if (sp == SYLVAN && fill > 0.6f) SprWH(x - 0.2f, wl - 0.05f, 0.16f, 0.09f, Leaf, R.seam, 0.2f + 0.2f * Sin(T + i));
            }
        }
        // the pump / intake housing rising at the first cell
        float hk = ConstructionFx.FrameFraction(P);
        if (hk > 0f)
        {
            var c = S.cells[0];
            float x = c.x + 0.5f, y = c.y + 0.55f;
            Column(x - 0.25f, y, y + 0.35f * hk, 0.025f); Column(x + 0.25f, y, y + 0.35f * hk, 0.025f);
            if (hk >= 1f) Girder(x - 0.25f, y + 0.35f, x + 0.25f, y + 0.35f, 0.025f, 0f, true);
        }
    }

    /// Is the run horizontal at cell i, and which way does it go (+1 / -1)?
    void RoadDir(int i, int n, out bool horiz, out float dirS)
    {
        var c = S.cells[i];
        var nx = i + 1 < n ? S.cells[i + 1] : c;
        var px = i > 0 ? S.cells[i - 1] : c;
        horiz = Mathf.Abs(nx.x - px.x) >= Mathf.Abs(nx.y - px.y);
        int d = horiz ? nx.x - px.x : nx.y - px.y;
        dirS = d < 0 ? -1f : 1f;
    }

    void RoadRecipe()
    {
        // the paver line sweeping along the painted run: graded gravel ahead, laid surface behind
        int n = Mathf.Min(64, S.cells.Count);
        float f = n * Smooth((P - 0.04f) / 0.92f);
        Color surf = sp == TERRAN ? C(0.22f, 0.22f, 0.24f) : sp == AQUARII ? C(0.55f, 0.75f, 0.78f) : sp == PYRO ? C(0.16f, 0.12f, 0.11f) : sp == CRYITHN ? C(0.72f, 0.8f, 0.92f) : C(0.32f, 0.48f, 0.22f);
        for (int i = 0; i < n; i++)
        {
            var c = S.cells[i];
            float k = Clamp01(f - i);
            // graded ahead of the paver: dotted gravel
            if (P > 0.02f && k < 1f) for (int j = 0; j < 4; j++) Spr(c.x + 0.2f + (j & 1) * 0.6f, c.y + 0.25f + (j >> 1) * 0.5f, 0.06f, Disc, A(R.dirt, 0.8f));
            if (k <= 0f) continue;
            // laid in the direction of travel
            RoadDir(i, n, out bool horiz, out float dirS);
            float x0 = c.x + 0.06f, x1 = c.x + 0.94f, y0 = c.y + 0.06f, y1 = c.y + 0.94f;
            if (horiz) { if (dirS > 0f) x1 = Lerp(x0, x1, k); else x0 = Lerp(x1, x0, k); }
            else { if (dirS > 0f) y1 = Lerp(y0, y1, k); else y0 = Lerp(y1, y0, k); }
            Color col = surf;
            if (sp == PYRO) col = Mix(R.molten, surf, Clamp01((f - i - 0.5f) * 0.7f));
            Rect(x0, y0, x1, y1, col);
            if (k >= 1f)
            {
                if (sp == TERRAN) { if (horiz) Line(c.x + 0.3f, c.y + 0.5f, c.x + 0.6f, c.y + 0.5f, 0.04f, R.accent); else Line(c.x + 0.5f, c.y + 0.3f, c.x + 0.5f, c.y + 0.6f, 0.04f, R.accent); }
                else if (sp == AQUARII) Spr(c.x + 0.5f, c.y + 0.5f, 0.12f, Disc, A(R.accent2, 0.8f));
                else if (sp == PYRO) { if (horiz) Line(c.x + 0.1f, c.y + 0.5f, c.x + 0.9f, c.y + 0.48f, 0.02f, A(R.seam, 0.5f)); else Line(c.x + 0.5f, c.y + 0.1f, c.x + 0.48f, c.y + 0.9f, 0.02f, A(R.seam, 0.5f)); }
                else if (sp == CRYITHN) Spr(c.x + 0.5f, c.y + 0.5f, 0.12f, Diamond, A(WHITE, 0.4f + 0.4f * Sin(T * 2f + i)));
                else SprWH(c.x + 0.3f, c.y + 0.3f, 0.14f, 0.08f, Leaf, R.seam, i);
            }
        }
        // the paver
        if (f > 0f && f < n)
        {
            int i = (int)f;
            var c = S.cells[i];
            float k = f - i;
            RoadDir(i, n, out bool horiz, out float dirS);
            float x = horiz ? c.x + 0.5f + (k - 0.5f) * 0.88f * dirS : c.x + 0.5f;
            float y = horiz ? c.y + 0.5f : c.y + 0.5f + (k - 0.5f) * 0.88f * dirS;
            switch (sp)
            {
                case TERRAN:
                    SprWH(x, y, horiz ? 0.36f : 0.7f, horiz ? 0.7f : 0.36f, Solid, R.accent, 0f, true);
                    SprWH(x, y, horiz ? 0.1f : 0.7f, horiz ? 0.7f : 0.1f, Solid, R.accent2, 0f, true);
                    Spr(x, y, 0.14f, Solid, C(0.6f, 0.75f, 0.9f), 0f, true);
                    if (Due(2, 0.2f)) Emit(x, y + 0.15f, Rand(-0.05f, 0.05f), Rand(0.3f, 0.5f), 1.6f, 0.12f, 0.4f, C(0.9f, 0.9f, 0.92f, 0.5f), 0f, SoftDot);
                    break;
                case AQUARII:
                    SprWH(x, y, 0.4f, 0.4f, Disc, R.steel, 0f, true); Spr(x, y, 0.2f, Ring, R.accent2, 0f, true);
                    if (Due(2, 0.08f)) Emit(x, y, Rand(-0.6f, 0.6f), Rand(0.2f, 0.7f), 0.5f, 0.05f, 0.03f, A(R.water, 0.9f), -2f, Disc);
                    break;
                case PYRO:
                    Spr(x, y, 0.7f, SoftDot, A(R.molten, 0.6f), 0f, true); SprWH(x, y, 0.32f, 0.32f, Solid, R.dark, 0f, true); Spr(x, y, 0.12f, Disc, R.seam, 0f, true);
                    if (Due(2, 0.2f)) Emit(x, y, Rand(-0.2f, 0.2f), Rand(0.3f, 0.6f), 1.2f, 0.06f, 0.02f, R.spark, 0f, SoftDot);
                    break;
                case CRYITHN:
                    SprWH(x, y + 0.1f + 0.04f * Sin(T * 2f), 0.18f, 0.28f, Diamond, Mix(R.steel, WHITE, 0.5f), 0f, true);
                    Spr(x, y, 0.5f, SoftDot, A(R.glow, 0.35f), 0f, true);
                    if (Due(2, 0.25f)) Emit(x + Rand(-0.2f, 0.2f), y + Rand(-0.2f, 0.2f), 0f, 0.03f, 0.7f, 0.12f, 0.04f, A(WHITE, 0.95f), 0f, Diamond);
                    break;
                case SYLVAN:
                    for (int k2 = 0; k2 < 5; k2++) { float a = k2 * 1.256f + T; SprWH(x + Cos(a) * 0.2f, y + Sin(a) * 0.2f, 0.18f, 0.09f, Leaf, R.seam, a, true); }
                    Spr(x, y, 0.14f, Disc, R.worker, 0f, true);
                    if (Due(2, 0.3f)) Emit(x, y, Rand(-0.15f, 0.15f), Rand(0.1f, 0.25f), 2.2f, 0.06f, 0.04f, A(R.spark, 0.9f), 0f, SoftDot);
                    break;
            }
        }
    }

    void CivicRecipe()
    {
        // a stepped plinth, a colonnade rising, the central hall, a flag run up and lights at the end
        if (P > 0.06f) DrawSlab(Clamp01((P - 0.06f) / 0.16f));
        float step = Smooth((P - 0.16f) / 0.1f);
        if (step > 0f) Rect(bx0 + 0.18f, by0 + 0.18f, bx0 + 0.18f + (bw - 0.36f) * step, by1 - 0.18f, A(Mix(R.slab, WHITE, 0.15f), 0.95f));
        float fr = ConstructionFx.FrameFraction(P);
        int cols = Mathf.Max(3, Mathf.RoundToInt(bw * 2.5f));
        float yb = by0 + 0.22f, yt = yb + (bh * 0.62f) * fr;
        for (int i = 0; i <= cols; i++)
        {
            float x = bx0 + 0.25f + (bw - 0.5f) * i / cols;
            float own = Clamp01(fr * (cols + 1) - i * 0.6f);
            if (own <= 0f) continue;
            float top = Lerp(yb, yt, own);
            if (sp == TERRAN || sp == PYRO)
            {
                Rect(x - 0.065f, yb, x + 0.065f, top, R.dark);
                Rect(x - 0.045f, yb, x + 0.045f, top, sp == PYRO ? R.steel : C(0.92f, 0.9f, 0.85f));
                if (sp == PYRO) Line(x, yb, x, top, 0.015f, A(R.seam, 0.8f));
            }
            else Column(x, yb, top, 0.035f);
        }
        if (fr >= 1f)
        {
            float ped = Smooth((P - 0.56f) / 0.12f);
            float py = yt + 0.04f;
            if (sp == CRYITHN) SprWH(S.cx, py + 0.15f * ped, (bw - 0.4f) * ped, 0.32f * ped, Tri, Mix(R.steel, WHITE, 0.3f), 0f, true);
            else if (sp == SYLVAN) for (int k = 0; k < 5; k++) SprWH(bx0 + 0.3f + (bw - 0.6f) * k / 4f, py + 0.06f, 0.3f * ped, 0.16f * ped, Leaf, R.seam, 0.3f * (k - 2), true);
            else if (sp == AQUARII) SprWH(S.cx, py, (bw - 0.3f) * ped, 0.35f * ped, Disc, R.steel, 0f, true);
            else SprWH(S.cx, py + 0.12f * ped, (bw - 0.35f) * ped, 0.25f * ped, Tri, sp == PYRO ? R.dark : C(0.75f, 0.75f, 0.72f), 0f, true);
        }
        // the flag goes up
        float flag = Smooth((P - 0.6f) / 0.38f);
        if (flag > 0f)
        {
            float fx = S.cx, fb = Mathf.Max(yt, by0 + bh * 0.65f), ftp = fb + 0.55f;
            Line(fx, fb, fx, ftp, 0.02f, R.dark, true);
            float fy = Lerp(fb + 0.05f, ftp - 0.08f, flag);
            float wave = 0.8f + 0.2f * Sin(T * 5f);
            Color fc = sp == TERRAN ? C(0.25f, 0.45f, 0.9f) : R.accent;
            SprWH(fx + 0.12f * wave, fy, 0.24f * wave, 0.13f, Solid, fc, 0.08f * Sin(T * 4f), true);
            if (sp == PYRO) Spr(fx + 0.12f, fy, 0.3f, SoftDot, A(R.molten, 0.4f), 0f, true);
        }
        if (fin > 0f)
        {
            for (int k = -1; k <= 1; k += 2)
            {
                float a = PI / 2f + k * (0.35f + 0.2f * Sin(T * 0.6f + k));
                float sx = S.cx + k * bw * 0.3f;
                Line(sx, by0 + 0.1f, sx + Cos(a) * 1.4f, by0 + 0.1f + Sin(a) * 1.4f, 0.12f, A(R.lamp, 0.18f * fin), true);
            }
            for (int i = 0; i <= cols; i++) Light(bx0 + 0.25f + (bw - 0.5f) * i / cols, yb + 0.05f, Clamp01(fin * (cols + 1) - i), 0.05f);
        }
        if (fr > 0f && fr < 1f) Sparks(Lerp(bx0 + 0.3f, bx1 - 0.3f, Hash(Floor(T * 1.3f) + seed)), yt, 0.25f);
        if (P > 0.15f && P < 0.86f) Crane(bx1 - 0.1f, by0 + 0.1f, (bh + 0.2f) * (1f - fin), Mathf.Min(1.8f, bw * 0.8f), PI - CraneAngle(), true);
    }

    void DefenceRecipe()
    {
        // a berm round the plot, bunker walls rising, the turret ring set, the gun swung in, a searchlight
        float berm = Smooth((P - 0.06f) / 0.16f);
        Color wcol = sp == TERRAN ? C(0.45f, 0.48f, 0.42f) : sp == CRYITHN ? Mix(R.steel, WHITE, 0.2f) : R.steel;
        if (berm > 0f)
        {
            Rect(bx0 + 0.05f, by0 + 0.05f, bx1 - 0.05f, by1 - 0.05f, A(R.dirt, 0.9f * berm));
            Rect(bx0 + 0.2f, by0 + 0.2f, bx1 - 0.2f, by1 - 0.2f, A(R.slab, 0.95f * Smooth((P - 0.14f) / 0.08f)));
        }
        float fr = ConstructionFx.FrameFraction(P);
        float x0 = bx0 + 0.12f, x1 = bx1 - 0.12f, y0 = by0 + 0.12f, y1 = by1 - 0.12f;
        if (fr > 0f)
        {
            // four walls, built round the perimeter in turn
            float per = fr * 4f;
            for (int k = 0; k < 4; k++)
            {
                float u = Clamp01(per - k);
                if (u <= 0f) break;
                // bottom, right, top, left: each wall starts where the last one ended
                float sx0 = k == 0 || k == 3 ? x0 : x1, sy0 = k < 2 ? y0 : y1;
                float sx1 = k < 2 ? x1 : x0, sy1 = k == 0 || k == 3 ? y0 : y1;
                if (k == 3) sy0 = y1;
                float ex = Lerp(sx0, sx1, u), ey = Lerp(sy0, sy1, u);
                if (sp == SYLVAN)
                {
                    Girder(sx0, sy0, ex, ey, 0.04f, 0f, false);
                    for (int j = 0; j < 3; j++) { float q = (j + 0.5f) / 3f; if (q < u) SprWH(Lerp(sx0, sx1, q), Lerp(sy0, sy1, q) + 0.06f, 0.08f, 0.14f, Tri, R.dark); }
                }
                else if (sp == CRYITHN)
                {
                    for (int j = 0; j <= 4; j++) { float q = j / 4f; if (q <= u) SprWH(Lerp(sx0, sx1, q), Lerp(sy0, sy1, q) + 0.06f, 0.12f, 0.22f, Tri, Mix(wcol, WHITE, 0.3f * Sin(T * 2f + j))); }
                }
                else if (sp == AQUARII) { Line(sx0, sy0, ex, ey, 0.12f, wcol); Spr(ex, ey, 0.16f, Disc, R.accent2); }
                else
                {
                    Line(sx0, sy0, ex, ey, 0.2f, Mix(wcol, BLACK, 0.45f));
                    Line(sx0, sy0 + 0.03f, ex, ey + 0.03f, 0.12f, wcol);
                    if (sp == PYRO) Line(sx0, sy0 + 0.03f, ex, ey + 0.03f, 0.025f, A(R.seam, 0.9f));
                }
                if (u < 1f && motion) { Sparks(ex, ey, 0.2f); Worker(ex - 0.1f, ey + 0.1f, 0.2f); }
            }
            if (sp == TERRAN && fr >= 1f)
                for (int k = 0; k < 4; k++) { float x = Lerp(x0 + 0.1f, x1 - 0.1f, (k + 0.5f) / 4f); Line(x - 0.06f, y0 - 0.05f, x + 0.06f, y0 + 0.05f, 0.05f, (k & 1) != 0 ? R.accent : R.accent2); }
        }
        float ring = Smooth((P - 0.55f) / 0.15f);
        if (ring > 0f)
        {
            Spr(S.cx, S.cy, 0.75f * ring, Disc, Mix(wcol, BLACK, 0.25f), 0f, true);
            Spr(S.cx, S.cy, 0.75f * ring, Ring, sp == TERRAN ? R.accent : R.seam, 0f, true);
        }
        float gun = Smooth((P - 0.7f) / 0.15f);
        if (gun > 0f)
        {
            float aa = 0.6f * Sin((motion ? T * 0.6f : 0f) + seed);
            Spr(S.cx, S.cy, 0.42f, Disc, wcol, 0f, true);
            Line(S.cx, S.cy, S.cx + Cos(aa + 0.5f) * 0.6f * gun, S.cy + Sin(aa + 0.5f) * 0.6f * gun, 0.06f, Mix(wcol, BLACK, 0.4f), true);
            if (sp == AQUARII) Spr(S.cx, S.cy, 1.4f * gun, Ring, A(R.glow, 0.25f + 0.1f * Sin(T * 2f)), 0f, true);
        }
        if (fin > 0f)
        {
            float a = PI / 2f + 0.9f * Sin(T * 0.5f);
            Line(bx1 - 0.3f, by1 - 0.3f, bx1 - 0.3f + Cos(a) * 1.6f, by1 - 0.3f + Sin(a) * 1.6f, 0.14f, A(R.lamp, 0.2f * fin), true);
            Light(bx1 - 0.3f, by1 - 0.3f, fin, 0.07f);
        }
        if (P > 0.2f && P < 0.86f) Crane(bx0 + 0.05f, by0 + 0.1f, (bh + 0.1f) * (1f - fin), Mathf.Min(1.6f, bw * 0.75f), CraneAngle(), true);
    }

    // ============================================================================================
    // EVENTS: completion, demolition, upgrade
    // ============================================================================================

    void DrawEvent(Event ev, float dt, bool fine)
    {
        sp = ev.sp; R = ConstructionFx.Race(sp); clip = -1e9f; siteQuads = 0; DT = dt; timers = ev.timers; seed = ev.seed;
        emit = fine && dt > 0f; detail = fine; motion = true;
        T = ev.age;
        bx0 = ev.x0; by0 = ev.y0; bx1 = ev.x1; by1 = ev.y1; bw = bx1 - bx0; bh = by1 - by0;
        float k = ev.age / ev.life, cx = (bx0 + bx1) * 0.5f, cy = (by0 + by1) * 0.5f, sz = Mathf.Max(bw, bh);
        switch (ev.kind)
        {
            case EvKind.Complete:
            {
                // a glow pop, a ring, a dust puff off the footprint's edges, then the lights coming on
                float pop = Sin(PI * Clamp01(k / 0.35f));
                Color pc = sp == TERRAN ? C(1f, 0.95f, 0.8f) : R.glow;
                Spr(cx, cy, sz * Lerp(0.8f, 1.6f, Clamp01(k / 0.35f)), SoftDot, A(pc, 0.75f * pop), 0f, true);
                Spr(cx, cy, sz * Lerp(0.6f, 2.2f, Clamp01(k / 0.6f)), Ring, A(pc, 0.8f * (1f - Clamp01(k / 0.6f))), 0f, true);
                if (!ev.puffed && emit)
                {
                    ev.puffed = true;
                    for (int i = 0; i < 12; i++)
                    {
                        float a = i * PI * 2f / 12f;
                        Emit(cx + Cos(a) * sz * 0.5f, cy + Sin(a) * sz * 0.45f, Cos(a) * 0.5f, Sin(a) * 0.3f + 0.1f, 1.2f, 0.2f, 0.55f, R.dust, 0f, SoftDot);
                    }
                    for (int i = 0; i < 10; i++)
                    {
                        float a = Rand(0f, PI * 2f);
                        if (sp == TERRAN) Emit(cx, cy, Cos(a) * 1.2f, Sin(a) * 1.2f + 0.5f, 0.6f, 0.06f, 0.02f, R.spark, -2.5f, Streak);
                        else if (sp == AQUARII) Emit(cx + Cos(a) * 0.3f, cy, Cos(a) * 0.3f, Rand(0.3f, 0.6f), 1.6f, 0.06f, 0.14f, A(WHITE, 0.8f), 0f, Ring);
                        else if (sp == PYRO) Emit(cx, cy, Cos(a) * 0.5f, Rand(0.4f, 0.9f), 1.4f, 0.08f, 0.02f, R.spark, 0f, SoftDot);
                        else if (sp == CRYITHN) Emit(cx, cy, Cos(a) * 0.9f, Sin(a) * 0.9f, 0.8f, 0.14f, 0.05f, A(WHITE, 0.95f), 0f, Diamond, Rand(-3f, 3f));
                        else Emit(cx, cy, Cos(a) * 0.6f, Sin(a) * 0.4f + 0.3f, 2f, 0.12f, 0.1f, (i & 1) != 0 ? R.seam : R.accent, -0.3f, Leaf, Rand(-3f, 3f));
                    }
                }
                float on = Clamp01((k - 0.15f) / 0.6f), off = 1f - Clamp01((k - 0.8f) / 0.2f);
                for (int i = 0; i < ev.cells.Count && i < 24; i++)
                    for (int j = 0; j < 2; j++)
                    {
                        var c = ev.cells[i];
                        float h = Hash(i * 5 + j + 3);
                        if (h > on) continue;
                        Light(c.x + 0.3f + j * 0.4f, c.y + 0.35f + h * 0.3f, Clamp01((on - h) * 5f) * off, 0.07f);
                    }
                break;
            }
            case EvKind.Demolish:
            {
                // the structure drops into its own dust: a darkening collapse, chunks thrown, a long cloud
                float fall = Clamp01(k / 0.4f);
                Rect(bx0 + 0.05f, by0 + 0.05f, bx1 - 0.05f, Lerp(by1, by0 + 0.1f, fall), A(R.dark, 0.6f * (1f - fall)), true);
                if (!ev.puffed && emit)
                {
                    ev.puffed = true;
                    int dustN = Mathf.Min(14, 4 + ev.cells.Count * 2);
                    for (int i = 0; i < dustN; i++)
                        Emit(Lerp(bx0, bx1, Rand(0f, 1f)), Lerp(by0, by1, Rand(0f, 0.6f)), Rand(-0.3f, 0.3f), Rand(0.1f, 0.4f), 2f, 0.3f, 0.8f, sp == PYRO ? R.smoke : R.dust, 0f, SoftDot);
                    int chunk = sp == CRYITHN ? Diamond : sp == SYLVAN ? Leaf : Solid;
                    Color cc = sp == CRYITHN ? Mix(R.steel, WHITE, 0.3f) : sp == SYLVAN ? R.steel : R.dark;
                    for (int i = 0; i < 10; i++) Emit(cx, cy, Rand(-1f, 1f), Rand(0.5f, 1.4f), 0.9f, 0.08f, 0.08f, cc, -3f, chunk, Rand(-5f, 5f));
                }
                break;
            }
            case EvKind.Upgrade:
            {
                // scaffolding wraps the building, sparks run over it, a shine sweeps up, a pop at the end
                float wrap = Mathf.Min(Clamp01(k / 0.15f), 1f - Clamp01((k - 0.8f) / 0.2f));
                int nP = Mathf.Max(2, Mathf.RoundToInt(bw * 2f));
                Color pole = A(sp == TERRAN ? R.accent : R.steel, 0.9f);
                for (int i = 0; i <= nP; i++) { float x = bx0 + 0.05f + (bw - 0.1f) * i / nP; Line(x, by0, x, Lerp(by0, by1 + 0.1f, wrap), 0.02f, pole, true); }
                for (float y = by0 + 0.3f; y < Lerp(by0, by1, wrap); y += 0.33f) Line(bx0, y, bx1, y, 0.02f, A(R.steel, 0.85f), true);
                if (k < 0.8f && Due(0, 0.15f))
                {
                    float x = Lerp(bx0 + 0.1f, bx1 - 0.1f, Rand(0f, 1f)), y = Lerp(by0 + 0.1f, by1 - 0.1f, Rand(0f, 1f));
                    for (int i = 0; i < 3; i++) Emit(x, y, Rand(-0.7f, 0.7f), Rand(0.2f, 1f), 0.45f, 0.05f, 0.02f, R.spark, -3f, sp == TERRAN ? Streak : SoftDot);
                }
                float sweep = Clamp01((k - 0.45f) / 0.4f);
                if (sweep > 0f && sweep < 1f) { float y = Lerp(by0, by1, sweep); Line(bx0, y, bx1, y, 0.12f, A(Mix(R.glow, WHITE, 0.5f), 0.5f * Sin(PI * sweep)), true); }
                if (k > 0.85f) { float q = (k - 0.85f) / 0.15f; Spr(cx, cy, sz * Lerp(0.6f, 1.5f, q), Ring, A(R.glow, 0.8f * (1f - q)), 0f, true); }
                break;
            }
        }
    }
}
