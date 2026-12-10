// ============================================================================================
// CONSTRUCTION ANIMATION PREVIEW — a JS mirror of UI/ConstructionAnimRecipes.cs (2026-12-10)
//
//   node tools/construction-anim-preview.mjs [outDir]
//
// Renders contact sheets of every construction category x race x stage, plus in-motion frames, with no
// Unity: the same recipes, the same primitives, the same sprite shapes (ConstructionAnimGraphic's atlas)
// and the same stage timings (ConstructionFx). The finished-building underlay is a stand-in for the real
// BuildingArt fill, which PlanetViewWindow draws rising behind the overlay.
//
// KEEP IN STEP WITH ConstructionFx.cs / ConstructionAnimRecipes.cs: the stage numbers, race palettes and
// recipe geometry are the same numbers in the same order. Change one, change the other.
// ============================================================================================
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';

const OUT = process.argv[2] || path.join(process.env.TEMP || '.', 'construct');
fs.mkdirSync(OUT, { recursive: true });

// ---- math (Mathf twins) ----------------------------------------------------------------------
const Lerp = (a, b, t) => a + (b - a) * Math.min(1, Math.max(0, t));
const Clamp01 = v => Math.min(1, Math.max(0, v));
const Clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const Smooth = u => { u = Clamp01(u); return u * u * (3 - 2 * u); };
const Repeat = (t, l) => t - Math.floor(t / l) * l;
const PingPong = (t, l) => { t = Repeat(t, l * 2); return l - Math.abs(t - l); };
const Sin = Math.sin, Cos = Math.cos, PI = Math.PI, Floor = Math.floor;
const Hash = i => { const s = Math.sin(i * 12.9898 + 78.233) * 43758.5453; return s - Math.floor(s); };
let rngState = 12345;
const Rand = (a, b) => { rngState = (rngState * 1103515245 + 12345) & 0x7fffffff; return a + (b - a) * (rngState / 0x7fffffff); };

const C = (r, g, b, a = 1) => ({ r, g, b, a });
const A = (c, a) => ({ r: c.r, g: c.g, b: c.b, a: c.a * a });
const Mix = (x, y, t) => { t = Clamp01(t); return { r: x.r + (y.r - x.r) * t, g: x.g + (y.g - x.g) * t, b: x.b + (y.b - x.b) * t, a: x.a + (y.a - x.a) * t }; };
const WHITE = C(1, 1, 1);

// ---- ConstructionFx: stages ----------------------------------------------------------------------
const Survey = 0, Foundation = 1, Frame = 2, Cladding = 3, Finishing = 4;
const StageEnd = [0.06, 0.22, 0.48, 0.86, 1.0];
const StageNames = ['SURVEY', 'FOUNDATION', 'FRAME', 'CLADDING', 'FINISHING', 'COMPLETE'];
const FrameStart = 0.20, FrameEnd = 0.56, CladStart = 0.40, CladEnd = 0.90, FinishStart = 0.86;
const StageOf = p => { for (let i = 0; i < 5; i++) if (p < StageEnd[i]) return i; return Finishing; };
const CladFraction = p => Smooth((p - CladStart) / (CladEnd - CladStart));
// SWEEP builds (farm, road, water, solar) lay their own surface cell by cell: the real art waits for the end
const SweepCladStart = 0.88;
const Sweeps = (cat, sub) => cat === Cat.Farm || cat === Cat.Road || cat === Cat.Water || (cat === Cat.Power && sub === PwSolar);
const CladFor = (cat, sub, p) => Sweeps(cat, sub) ? Smooth((p - SweepCladStart) / (1 - SweepCladStart)) : CladFraction(p);
const CladStartFor = (cat, sub) => Sweeps(cat, sub) ? SweepCladStart : CladStart;
const FrameFraction = p => Smooth((p - FrameStart) / (FrameEnd - FrameStart));

// ---- Categories ---------------------------------------------------------------------------------
const Cat = { Mine: 0, Farm: 1, Power: 2, Factory: 3, Housing: 4, Lab: 5, Spaceport: 6, Storage: 7, Water: 8, Road: 9, Civic: 10, Defence: 11 };
const CatNames = ['MINE', 'FARM', 'POWER', 'FACTORY', 'HOUSING', 'LAB', 'SPACEPORT', 'STORAGE', 'WATER', 'ROAD', 'CIVIC', 'DEFENCE'];
// Power variants
const PwThermal = 0, PwGeo = 1, PwSolar = 2, PwWind = 3, PwGrid = 4;

// ---- Race palettes (ConstructionFx.Race) ----------------------------------------------------------
const RaceNames = ['TERRAN', 'AQUARII', 'PYROTHIAN', 'CRYITHN', 'SYLVAN'];
const RACES = [
  { // Terran: steel cranes, yellow-black hazard, welding sparks
    steel: C(0.66, 0.70, 0.76), dark: C(0.26, 0.29, 0.34), seam: C(0.5, 0.85, 1), slab: C(0.62, 0.62, 0.60), dirt: C(0.50, 0.40, 0.28),
    accent: C(1, 0.80, 0.10), accent2: C(0.10, 0.10, 0.10), spark: C(1, 0.86, 0.40), dust: C(0.62, 0.52, 0.40, 0.7),
    worker: C(1, 0.50, 0.10), lamp: C(1, 0.88, 0.50), glow: C(0.50, 0.85, 1), water: C(0.35, 0.6, 0.95), molten: C(1, 0.5, 0.15),
    pace: 1.0, wall: C(0.78, 0.78, 0.76), roof: C(0.45, 0.50, 0.56),
  },
  { // Aquarii: hydraulic arms, water jets, bubbles, smooth curves
    steel: C(0.88, 0.92, 0.93), dark: C(0.18, 0.44, 0.50), seam: C(0.40, 0.95, 0.85), slab: C(0.50, 0.66, 0.68), dirt: C(0.34, 0.44, 0.45),
    accent: C(1, 0.56, 0.50), accent2: C(0.10, 0.75, 0.70), spark: C(0.55, 1, 0.90), dust: C(0.72, 0.92, 0.96, 0.6),
    worker: C(0.40, 0.95, 0.85), lamp: C(0.55, 1, 0.90), glow: C(0.40, 0.95, 0.85), water: C(0.35, 0.85, 0.95), molten: C(0.55, 1, 0.9),
    pace: 0.85, wall: C(0.90, 0.88, 0.84), roof: C(0.95, 0.62, 0.55),
  },
  { // Pyrothian: molten pours, glowing seams, embers, magma-cast frames
    steel: C(0.30, 0.24, 0.22), dark: C(0.12, 0.09, 0.09), seam: C(1, 0.45, 0.08), slab: C(0.30, 0.25, 0.24), dirt: C(0.28, 0.24, 0.22),
    accent: C(1, 0.60, 0.20), accent2: C(1, 0.30, 0.05), spark: C(1, 0.55, 0.15), dust: C(0.20, 0.16, 0.14, 0.7),
    worker: C(1, 0.40, 0.10), lamp: C(1, 0.60, 0.20), glow: C(1, 0.45, 0.15), water: C(0.35, 0.6, 0.85), molten: C(1, 0.38, 0.06),
    pace: 0.9, wall: C(0.30, 0.26, 0.26), roof: C(0.18, 0.15, 0.15),
  },
  { // Cryithn: crystal lattices growing, facets catching light, frost
    steel: C(0.76, 0.86, 1), dark: C(0.40, 0.45, 0.70), seam: C(0.88, 0.80, 1), slab: C(0.58, 0.66, 0.80), dirt: C(0.52, 0.57, 0.66),
    accent: C(0.85, 0.65, 1), accent2: C(0.55, 0.50, 1), spark: C(0.90, 0.95, 1), dust: C(0.88, 0.92, 1, 0.55),
    worker: C(0.70, 0.85, 1), lamp: C(0.85, 0.65, 1), glow: C(0.70, 0.85, 1), water: C(0.6, 0.85, 1), molten: C(0.8, 0.9, 1),
    pace: 0.65, wall: C(0.86, 0.92, 0.98), roof: C(0.62, 0.62, 0.92),
  },
  { // Sylvan: grown — roots and vines weave the frame; spores and leaves
    steel: C(0.48, 0.34, 0.20), dark: C(0.26, 0.18, 0.10), seam: C(0.40, 0.82, 0.30), slab: C(0.34, 0.50, 0.24), dirt: C(0.36, 0.28, 0.18),
    accent: C(1, 0.85, 0.40), accent2: C(0.30, 0.70, 0.25), spark: C(0.80, 1, 0.40), dust: C(1, 0.92, 0.50, 0.6),
    worker: C(0.30, 0.75, 0.30), lamp: C(1, 0.92, 0.45), glow: C(0.60, 1, 0.45), water: C(0.35, 0.7, 0.85), molten: C(0.8, 1, 0.4),
    pace: 0.75, wall: C(0.55, 0.40, 0.25), roof: C(0.30, 0.55, 0.25),
  },
];
const TERRAN = 0, AQUARII = 1, PYRO = 2, CRYITHN = 3, SYLVAN = 4;

// ---- Sprites (ConstructionAnimGraphic atlas cells) -----------------------------------------------
const Solid = 0, SoftDot = 1, Ring = 2, Disc = 3, Tri = 4, Diamond = 5, Leaf = 6, Streak = 7;
function sprite(s, u, v) {
  const dx = u - 0.5, dy = v - 0.5, d = Math.sqrt(dx * dx + dy * dy) / 0.5;
  switch (s) {
    case Solid: return 1;
    case SoftDot: { const k = Clamp01(1 - d); return k * k; }
    case Ring: return Clamp01(1 - Math.abs(d - 0.8) / 0.16);
    case Disc: return Clamp01((1 - d) * 12);
    case Tri: return Clamp01((0.5 * (1 - v) - Math.abs(dx)) * 24) * (v > 0.02 ? 1 : 0);
    case Diamond: return Clamp01((0.5 - Math.abs(dx) - Math.abs(dy)) * 20);
    case Leaf: return Clamp01((0.34 * Math.sin(PI * Clamp01(u)) - Math.abs(dy)) * 20);
    case Streak: { const k = Clamp01(1 - Math.abs(dy) * 2); return k * k * Math.sqrt(Math.max(0, Math.sin(PI * u))); }
  }
  return 0;
}

// ---- Quad list (the batched overlay) --------------------------------------------------------------
// x, y: centre (or start when pivotLeft); w, h in grid units; rot radians CCW; minPx: a floor on h (lines/dots)
let quads = [];
let quadCap = 99999, siteQuads = 0, siteQuadCap = 220;
function Q(x, y, w, h, rot, spr, col, pivotLeft = false, minPx = 0) {
  if (col.a <= 0.01 || siteQuads >= siteQuadCap) return;
  siteQuads++;
  quads.push({ x, y, w, h, rot, spr, col, pivotLeft, minPx });
}

// ---- Particles (a fixed pool) ----------------------------------------------------------------------
let parts = [];
let maxParts = 320;
function Emit(x, y, vx, vy, life, s0, s1, col, grav, spr = SoftDot, spin = 0) {
  if (parts.length >= maxParts) return;
  parts.push({ x, y, vx, vy, age: 0, life, s0, s1, col, grav, spr, rot: Rand(0, 6.28), spin });
}
function TickParticles(dt) {
  for (let i = parts.length - 1; i >= 0; i--) {
    const q = parts[i];
    q.age += dt;
    if (q.age >= q.life) { parts.splice(i, 1); continue; }
    q.vy += q.grav * dt; q.x += q.vx * dt; q.y += q.vy * dt; q.rot += q.spin * dt;
  }
}
function DrawParticles() {
  for (const q of parts) {
    const k = q.age / q.life;
    const s = Lerp(q.s0, q.s1, k);
    const fade = q.spr === Diamond ? Math.sin(PI * k) : 1 - k;
    const rot = q.spr === Streak ? Math.atan2(q.vy, q.vx) : q.rot;
    quads.push({ x: q.x, y: q.y, w: q.spr === Streak ? s * 2.6 : s, h: s, rot, spr: q.spr, col: A(q.col, fade), pivotLeft: false, minPx: 1 });
  }
}

// ============================================================================================
// THE DRAW CONTEXT (ConstructionAnim.Site + the per-frame values the recipes read)
// ============================================================================================
let S;        // the site being drawn
let R;        // its race palette
let sp;       // its species index
let T;        // the site's motion clock, race-paced, seconds of game time
let P;        // progress 0..1
let clip;     // the cladding line: structure below it has been clad (the real art shows there)
let ft;       // the frame's top line
let fin;      // finishing 0..1
let motion;   // animate (inside the site cap) — static stage drawing otherwise
let emit;     // particles allowed (motion and close enough)
let DT;       // this frame's game delta, for emitters

function MakeSite(cells, cat, sub, species, seed = 1) {
  let x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9, sx = 0, sy = 0;
  for (const c of cells) { x0 = Math.min(x0, c[0]); y0 = Math.min(y0, c[1]); x1 = Math.max(x1, c[0] + 1); y1 = Math.max(y1, c[1] + 1); sx += c[0] + 0.5; sy += c[1] + 0.5; }
  // Row runs (one slab quad per run, not per cell)
  const rows = new Map();
  for (const c of cells) { if (!rows.has(c[1])) rows.set(c[1], []); rows.get(c[1]).push(c[0]); }
  const runs = [];
  for (const [y, xs] of [...rows.entries()].sort((a, b) => a[0] - b[0])) {
    xs.sort((a, b) => a - b);
    let s = xs[0], e = xs[0];
    for (let i = 1; i <= xs.length; i++) {
      if (i < xs.length && xs[i] === e + 1) { e = xs[i]; continue; }
      runs.push({ y, x0: s, x1: e + 1 }); if (i < xs.length) { s = e = xs[i]; }
    }
  }
  // Serpentine sweep order (farm tilling, solar panels): rows bottom-up, alternate direction
  const sweep = cells.slice().sort((a, b) => a[1] !== b[1] ? a[1] - b[1] : ((a[1] & 1) ? b[0] - a[0] : a[0] - b[0]));
  // Rig cells (mines, wind masts): evenly spaced picks from the sweep, at most 4
  const nr = Math.min(4, Math.max(1, Math.round(cells.length / 2)));
  const rigs = [];
  if (cat === Cat.Mine && sub === 1) rigs.push(sweep[Math.floor(sweep.length / 2)]);   // the deep core: one big rig
  else for (let i = 0; i < nr; i++) rigs.push(sweep[Math.floor((i + 0.5) * sweep.length / nr)]);
  // Survey stakes: the corner of the cell nearest each corner of the box, so an L or a road is staked on itself
  const stakes = [];
  for (let k = 0; k < 4; k++) {
    const bx = k & 1 ? x1 : x0, by = k & 2 ? y1 : y0;
    let best = cells[0], bd = 1e9;
    for (const c of cells) { const d = Math.abs(c[0] + 0.5 - bx) + Math.abs(c[1] + 0.5 - by); if (d < bd) { bd = d; best = c; } }
    stakes.push([best[0] + (k & 1 ? 1 : 0), best[1] + (k & 2 ? 1 : 0)]);
  }
  return {
    cells, cat, sub, sp: species, runs, sweep, rigs, stakes, order: cells.slice(),
    x0, y0, x1, y1, w: x1 - x0, h: y1 - y0, cx: sx / cells.length, cy: sy / cells.length, seed, clock: 0, p: 0, delivered: true, paused: false,
    timers: new Float32Array(8),
  };
}

// An emitter's countdown: true when it fires (and re-arms, jittered). period in seconds of site clock.
function Due(slot, period) {
  if (!emit) return false;
  S.timers[slot] -= DT * R.pace;
  if (S.timers[slot] > 0) return false;
  S.timers[slot] = period * Rand(0.7, 1.3);
  return true;
}

// ---- Geometry helpers (clipped to the cladding line unless free) -----------------------------------
function Rect(x0, y0, x1, y1, col, free = false) {
  if (!free) { if (y1 <= clip) return; y0 = Math.max(y0, clip); }
  if (x1 <= x0 || y1 <= y0) return;
  Q((x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0, 0, Solid, col);
}
function Line(ax, ay, bx, by, th, col, free = false, minPx = 1) {
  if (!free) {
    if (ay < clip && by < clip) return;
    if (ay < clip) { const t = (clip - ay) / (by - ay); ax += (bx - ax) * t; ay = clip; }
    else if (by < clip) { const t = (clip - by) / (ay - by); bx += (ax - bx) * t; by = clip; }
  }
  const dx = bx - ax, dy = by - ay, len = Math.sqrt(dx * dx + dy * dy);
  if (len < 1e-4) return;
  Q(ax, ay, len, th, Math.atan2(dy, dx), Solid, col, true, minPx);
}
function Spr(x, y, size, spr, col, rot = 0, free = false, minPx = 1) {
  if (!free && y < clip) return;
  Q(x, y, size, size, rot, spr, col, false, minPx);
}
function SprWH(x, y, w, h, spr, col, rot = 0, free = false) {
  if (!free && y < clip) return;
  Q(x, y, w, h, rot, spr, col, false, 1);
}

// ============================================================================================
// RACE PRIMITIVES — the same call, five looks and five motions
// ============================================================================================

/// A structural member from a to b. fresh 0..1: how newly placed it is (Pyrothian casts glow, Cryithn grows).
function Girder(ax, ay, bx, by, th, fresh = 0, free = false) {
  const dx = bx - ax, dy = by - ay, len = Math.sqrt(dx * dx + dy * dy);
  if (len < 1e-3) return;
  const nx = -dy / len, ny = dx / len;
  switch (sp) {
    case TERRAN:
      Line(ax, ay, bx, by, th * 1.7, R.dark, free);
      Line(ax, ay, bx, by, th, R.steel, free);
      break;
    case AQUARII: {
      // a smooth arc, rounded joints
      const bulge = 0.10 * len;
      let px = ax, py = ay;
      for (let k = 1; k <= 3; k++) {
        const t = k / 3, o = Sin(PI * t) * bulge;
        const qx = ax + dx * t + nx * o, qy = ay + dy * t + ny * o;
        Line(px, py, qx, qy, th * 1.3, R.steel, free);
        px = qx; py = qy;
      }
      Spr(ax, ay, th * 2.8, Disc, R.accent2, 0, free); Spr(bx, by, th * 2.8, Disc, R.accent2, 0, free);
      break;
    }
    case PYRO: {
      Line(ax, ay, bx, by, th * 2.0, R.dark, free);
      const pulse = 0.65 + 0.35 * Sin(T * 3.1 + ax * 2.3 + ay * 1.7);
      Line(ax, ay, bx, by, th * 0.7, A(Mix(R.seam, C(1, 0.85, 0.5), fresh), pulse), free);
      break;
    }
    case CRYITHN: {
      Line(ax, ay, bx, by, th * 1.1, Mix(R.steel, R.accent2, 0.6), free);
      const n = Math.max(1, Math.round(len / 0.22));
      for (let k = 0; k <= n; k++) {
        const t = k / n, glint = Clamp01(Sin(T * 2.2 + (ax + bx) * 3 + k * 1.3));
        const grow = k === n ? Lerp(0.5, 1, 1 - fresh) : 1;
        Spr(ax + dx * t, ay + dy * t, th * 3.0 * grow, Diamond, Mix(Mix(R.steel, R.accent2, 0.4), WHITE, glint * glint * 0.8), 0, free);
      }
      break;
    }
    case SYLVAN: {
      // a vine: three wobbling segments and a leaf
      const sway = 0.06 * len;
      let px = ax, py = ay;
      for (let k = 1; k <= 4; k++) {
        const t = k / 4, o = Sin(t * PI * 2 + ax * 5 + ay * 3) * sway * (k < 4 ? 1 : 0) + Sin(T * 0.9 + t * 3) * 0.015;
        const qx = ax + dx * t + nx * o, qy = ay + dy * t + ny * o;
        Line(px, py, qx, qy, th * 1.4, R.steel, free);
        px = qx; py = qy;
      }
      const lt = 0.5, lx = ax + dx * lt + nx * 0.05, ly = ay + dy * lt + ny * 0.05;
      SprWH(lx, ly, th * 4.5, th * 2.6, Leaf, R.seam, Math.atan2(dy, dx) + 0.7, free);
      break;
    }
  }
}

/// A column from yb up to yt at x: the frame rising.
function Column(x, yb, yt, th) {
  if (yt <= yb + 0.01) return;
  if (sp === PYRO) {
    // magma-cast: the poured top still glows, the rest has cooled to basalt
    Girder(x, yb, x, yt, th, 0);
    const hot = Math.max(yb, yt - 0.28);
    if (yt > clip) Line(x, Math.max(hot, clip), x, yt, th * 1.3, A(R.molten, 0.9));
    Spr(x, yt, th * 3.2, SoftDot, A(R.molten, 0.7));
  } else Girder(x, yb, x, yt, th, Clamp01((yt - yb) < 0.3 ? 1 : 0));
}

/// The crane (or what each race uses for one): base at (bx, by), mast height h, jib length len, angle ang
/// (radians, 0 = pointing right). Carries a load at the hook.
function Crane(bx, by, h, len, ang, load = true) {
  if (h <= 0.02) return;
  const tx = bx, ty = by + h;
  const jx = tx + Cos(ang) * len, jy = ty + Sin(ang) * len * 0.35;   // jib foreshortened: it swings in plan
  const trolley = 0.45 + 0.35 * Sin(T * 0.7 + S.seed);
  const hx = Lerp(tx, jx, trolley), hy = Lerp(ty, jy, trolley);
  switch (sp) {
    case TERRAN: {
      Line(bx, by, tx, ty, 0.05, R.dark, true);
      Line(bx + 0.02, by, tx + 0.02, ty, 0.022, R.accent, true);
      Line(tx, ty, jx, jy, 0.045, R.accent, true);
      for (let k = 0; k < 4; k++) {   // hazard stripes on the jib
        const t0 = (k * 2 + 0.5) / 8, t1 = (k * 2 + 1.5) / 8;
        Line(Lerp(tx, jx, t0), Lerp(ty, jy, t0), Lerp(tx, jx, t1), Lerp(ty, jy, t1), 0.045, R.accent2, true);
      }
      Line(tx, ty, tx - Cos(ang) * len * 0.3, ty - Sin(ang) * len * 0.1, 0.05, R.dark, true);
      Spr(tx - Cos(ang) * len * 0.3, ty - Sin(ang) * len * 0.1, 0.1, Solid, R.dark, 0, true);
      Line(hx, hy, hx, hy - 0.28, 0.012, R.accent2, true, 1);
      if (load) Line(hx - 0.12, hy - 0.3, hx + 0.12, hy - 0.3, 0.04, R.steel, true);
      Spr(tx, ty + 0.06, 0.07, SoftDot, A(C(1, 0.3, 0.2), 0.5 + 0.5 * (Repeat(T, 1.2) < 0.3 ? 1 : 0)), 0, true);
      break;
    }
    case AQUARII: {
      // a hydraulic arm: two smooth segments, teal joints, a piston, a jet at the nozzle
      const a1 = PI * 0.5 - 0.35 + 0.30 * Sin(T * 0.8 + S.seed);
      const l1 = h * 0.9, ex = bx + Cos(a1) * l1, ey = by + Sin(a1) * l1;
      const a2 = a1 - 1.6 + 0.45 * Sin(T * 0.55 + S.seed * 2);
      const nxp = ex + Cos(a2) * len * 0.7, nyp = ey + Sin(a2) * len * 0.7;
      Spr(bx, by, 0.2, Disc, R.dark, 0, true);
      Line(bx, by, ex, ey, 0.075, R.steel, true);
      Line(bx + 0.05, by + 0.02, Lerp(bx, ex, 0.6) + 0.05, Lerp(by, ey, 0.6), 0.025, R.dark, true);
      Line(ex, ey, nxp, nyp, 0.06, R.steel, true);
      Spr(ex, ey, 0.12, Disc, R.accent2, 0, true);
      Spr(nxp, nyp, 0.09, Disc, R.accent, 0, true);
      if (Due(6, 0.07)) Emit(nxp, nyp, Cos(a2) * 0.9 + Rand(-0.15, 0.15), Sin(a2) * 0.9 - 0.2, 0.45, 0.05, 0.03, A(R.water, 0.9), -2.5, Disc);
      if (load) Spr(nxp, nyp - 0.12, 0.13, Disc, A(R.steel, 0.95), 0, true);
      break;
    }
    case PYRO: {
      // a basalt boom with a glowing seam and a ladle of magma at the end, dripping
      Line(bx, by, tx, ty, 0.07, R.dark, true);
      Line(tx, ty, jx, jy, 0.06, R.steel, true);
      Line(tx, ty, jx, jy, 0.018, A(R.seam, 0.7 + 0.3 * Sin(T * 4)), true);
      Line(hx, hy, hx, hy - 0.2, 0.014, R.dark, true);
      const tilt = 0.4 * Sin(T * 0.9 + S.seed);
      SprWH(hx, hy - 0.25, 0.18, 0.11, Disc, R.dark, tilt, true);
      SprWH(hx, hy - 0.23, 0.13, 0.06, Disc, R.molten, tilt, true);
      Spr(hx, hy - 0.24, 0.3, SoftDot, A(R.molten, 0.45), 0, true);
      if (Due(6, 0.35)) Emit(hx + 0.05, hy - 0.3, 0, -0.2, 0.6, 0.06, 0.04, R.molten, -2.2, Disc);
      break;
    }
    case CRYITHN: {
      // no mast: a levitating crystal, a beam of light holding the load
      const fx = Lerp(tx, jx, trolley), fy = ty + 0.15 + 0.06 * Sin(T * 1.3 + S.seed);
      Spr(fx, fy, 0.34, SoftDot, A(R.glow, 0.45), 0, true);
      SprWH(fx, fy, 0.16, 0.26, Diamond, Mix(R.steel, WHITE, 0.5 + 0.5 * Sin(T * 2.5)), 0, true);
      Line(fx, fy - 0.1, fx, fy - 0.55, 0.06, A(R.glow, 0.28), true);
      Line(fx, fy - 0.1, fx, fy - 0.55, 0.015, A(WHITE, 0.6), true);
      if (load) SprWH(fx, fy - 0.58, 0.14, 0.14, Diamond, R.accent, T * 0.8, true);
      break;
    }
    case SYLVAN: {
      // a tendril: a curling vine growing up and over, leaves at the joints, a seed pod at the tip
      let px = bx, py = by, a = PI * 0.5;
      const segs = 6, sl = (h + len * 0.6) / segs;
      const target = ang;   // curl toward the jib direction
      for (let k = 0; k < segs; k++) {
        a += ((target - PI * 0.5) / segs) * 1.2 + 0.18 * Sin(T * 0.6 + k * 0.6 + S.seed);
        const qx = px + Cos(a) * sl, qy = py + Sin(a) * sl * (k < 3 ? 1 : 0.6);
        Line(px, py, qx, qy, 0.065 * (1 - k * 0.1), R.steel, true);
        if (k % 2 === 1) SprWH(qx, qy, 0.16, 0.09, Leaf, R.seam, a + 1.2, true);
        px = qx; py = qy;
      }
      Spr(px, py - 0.06, 0.14, Disc, R.accent2, 0, true);
      Spr(px, py - 0.06, 0.07, Disc, R.accent, 0, true);
      break;
    }
  }
}

/// A worker (or a race's equivalent) at x, y.
function Worker(x, y, phase) {
  switch (sp) {
    case TERRAN:
      Spr(x, y, 0.1, Disc, R.worker, 0, true);
      Spr(x, y + 0.06, 0.065, Disc, C(1, 0.95, 0.3), 0, true);
      break;
    case AQUARII: {
      const by = y + 0.08 + 0.04 * Sin(T * 2.4 + phase * 6);
      Spr(x, by, 0.2, Ring, A(R.accent2, 0.6), 0, true);
      Spr(x, by, 0.09, Disc, R.worker, 0, true);
      break;
    }
    case PYRO:
      Spr(x, y, 0.2, SoftDot, A(R.molten, 0.5 + 0.3 * Sin(T * 5 + phase * 9)), 0, true);
      Spr(x, y, 0.1, Disc, R.dark, 0, true);
      Spr(x, y + 0.01, 0.04, Disc, R.seam, 0, true);
      break;
    case CRYITHN: {
      const by = y + 0.1 + 0.05 * Sin(T * 1.6 + phase * 6);
      SprWH(x, by, 0.09, 0.15, Diamond, Mix(R.worker, WHITE, 0.3 + 0.3 * Sin(T * 3 + phase * 5)), 0, true);
      Spr(x, y, 0.08, SoftDot, A(R.glow, 0.4), 0, true);
      break;
    }
    case SYLVAN:
      Spr(x, y, 0.1, Disc, R.worker, 0, true);
      SprWH(x + 0.03, y + 0.05, 0.11, 0.06, Leaf, R.seam, 0.6 + 0.3 * Sin(T * 3 + phase * 7), true);
      break;
  }
}

/// A survey stake at a footprint corner.
function Stake(x, y, k) {
  switch (sp) {
    case TERRAN:
      Line(x, y, x, y + 0.3, 0.035, R.accent2, true);
      SprWH(x + 0.09, y + 0.25, 0.18, 0.13, Tri, (k & 1) ? R.accent : C(1, 0.35, 0.15), -PI / 2, true);
      Spr(x, y, 0.07, Disc, R.accent, 0, true);
      break;
    case AQUARII:
      Spr(x, y, 0.34 + 0.08 * Sin(T * 2 + k), Ring, A(R.accent2, 0.8), 0, true);
      Spr(x, y, 0.14, Disc, R.accent, 0, true);
      break;
    case PYRO:
      Spr(x, y, 0.36, SoftDot, A(R.molten, 0.5 + 0.4 * Sin(T * 3 + k)), 0, true);
      SprWH(x, y + 0.05, 0.13, 0.2, Solid, R.dark, 0, true);
      Line(x, y - 0.03, x, y + 0.12, 0.03, R.seam, true);
      break;
    case CRYITHN:
      SprWH(x, y + 0.12, 0.14, 0.3, Tri, Mix(R.steel, WHITE, 0.4 + 0.4 * Sin(T * 2 + k * 2)), 0, true);
      Spr(x, y + 0.12, 0.3, SoftDot, A(R.glow, 0.35), 0, true);
      break;
    case SYLVAN:
      Line(x, y - 0.02, x, y + 0.14, 0.03, R.accent2, true);
      SprWH(x - 0.06, y + 0.12, 0.18, 0.1, Leaf, R.seam, 2.4, true);
      SprWH(x + 0.06, y + 0.15, 0.18, 0.1, Leaf, R.seam, 0.7, true);
      Spr(x, y + 0.2, 0.07, Disc, R.accent, 0, true);
      break;
  }
}

/// Work sparks (or the race's equivalent) at x, y.
function Sparks(x, y, period) {
  if (!emit) return;
  // the flash itself is a quad, so it shows on static frames too
  switch (sp) {
    case TERRAN:
      if (Repeat(T * 7 + x * 3, 1) < 0.4) Spr(x, y, 0.22, SoftDot, A(C(0.8, 0.92, 1), 0.85), 0, true);
      if (Due(0, period)) for (let k = 0; k < 4; k++) Emit(x, y, Rand(-0.8, 0.8), Rand(0.2, 1.0), 0.45, 0.05, 0.02, R.spark, -3, Streak);
      break;
    case AQUARII:
      if (Due(0, period)) {
        for (let k = 0; k < 3; k++) Emit(x, y, Rand(-0.5, 0.5), Rand(0.5, 1.0), 0.5, 0.05, 0.03, A(R.water, 0.9), -2.6, Disc);
        Emit(x, y, Rand(-0.05, 0.05), Rand(0.2, 0.35), 1.6, 0.06, 0.12, A(R.spark, 0.8), 0, Ring);
      }
      break;
    case PYRO:
      Spr(x, y, 0.2, SoftDot, A(R.molten, 0.6 + 0.3 * Sin(T * 9)), 0, true);
      if (Due(0, period)) {
        for (let k = 0; k < 2; k++) Emit(x, y, Rand(-0.15, 0.15), Rand(0.3, 0.6), 1.3, 0.06, 0.02, R.spark, 0, SoftDot);
        Emit(x, y, Rand(-0.2, 0.2), 0.1, 0.5, 0.05, 0.04, R.molten, -2.4, Disc);
      }
      break;
    case CRYITHN:
      if (Due(0, period * 1.3)) {
        for (let k = 0; k < 2; k++) Emit(x + Rand(-0.15, 0.15), y + Rand(-0.1, 0.1), 0, 0.05, 0.7, 0.13, 0.05, A(WHITE, 0.95), 0, Diamond);
        Emit(x, y, Rand(-0.1, 0.1), Rand(-0.05, 0.05), 1.8, 0.05, 0.1, R.dust, 0, SoftDot);
      }
      break;
    case SYLVAN:
      if (Due(0, period * 1.2)) {
        Emit(x, y, Rand(-0.15, 0.15), Rand(0.1, 0.25), 2.2, 0.06, 0.04, A(R.spark, 0.9), 0, SoftDot);
        if (Rand(0, 1) < 0.5) Emit(x, y + 0.1, Rand(-0.2, 0.2), Rand(-0.05, 0.1), 2.0, 0.1, 0.09, R.seam, -0.15, Leaf, Rand(-2, 2));
      }
      break;
  }
}

/// A dust puff (spoil, cleared ground, a pour settling).
function Dust(x, y, period, slot = 1) {
  if (Due(slot, period)) Emit(x + Rand(-0.1, 0.1), y, Rand(-0.1, 0.15), Rand(0.15, 0.35), 1.6, 0.18, 0.5, R.dust, 0, SoftDot);
}

/// A light coming on.
function Light(x, y, on, size = 0.1) {
  if (on <= 0.01) return;
  Spr(x, y, size * 2.4, SoftDot, A(R.lamp, 0.45 * on), 0, true);
  Spr(x, y, size * 0.6, Solid, A(Mix(R.lamp, WHITE, 0.4), on), 0, true);
}

// ---- The site's ground: survey, foundation ------------------------------------------------------------

function DrawSurvey(su) {
  // stakes at the footprint's corners, a scan line sweeping, a surveyor walking the edge
  for (let k = 0; k < 4; k++) Stake(S.stakes[k][0] + (k & 1 ? -0.1 : 0.1), S.stakes[k][1] + (k & 2 ? -0.22 : 0.08), k);
  if (P < StageEnd[Survey] || !S.delivered) {
    const sx = S.x0 + PingPong(T * 0.6, 1) * S.w;
    Line(sx, S.y0, sx, S.y1, 0.03, A(R.glow, 0.55), true);
    Line(sx, S.y0, sx, S.y1, 0.12, A(R.glow, 0.12), true);
    const wx = S.x0 + PingPong(T * 0.35 + 0.3, 1) * S.w;
    Worker(wx, S.y0 + 0.12, 0.2);
  }
}

/// The foundation: ground dug, then poured, row by row from the bottom. u 0..1 through the stage.
function DrawSlab(u, inset = 0.04) {
  const rows = S.h;
  for (const r of S.runs) {
    const k = (r.y - S.y0 + 0.5) / rows;
    const dug = Clamp01((u - k * 0.4) / 0.2), pour = Clamp01((u - 0.35 - k * 0.4) / 0.25);
    if (dug <= 0) continue;
    const x0 = r.x0 + inset, x1 = r.x1 - inset, y0 = r.y + inset, y1 = r.y + 1 - inset;
    Rect(x0, y0, x1, y1, A(R.dirt, 0.92 * dug));
    if (pour <= 0) continue;
    let col = R.slab;
    if (sp === PYRO) col = Mix(R.molten, R.slab, Clamp01((u - 0.55 - k * 0.3) * 3 + (P > StageEnd[Foundation] ? 1 : 0)));
    Rect(x0 + 0.03, y0 + 0.03, Lerp(x0 + 0.03, x1 - 0.03, pour), y1 - 0.03, A(col, 0.95));
  }
  // race texture on the poured slab
  if (u > 0.5) {
    if (sp === SYLVAN) for (const r of S.runs) Girder(r.x0 + 0.1, r.y + 0.3, r.x1 - 0.1, r.y + 0.55, 0.025, 0);
    if (sp === CRYITHN) for (let i = 0; i < Math.min(8, S.cells.length * 2); i++) {
      const c = S.cells[i % S.cells.length];
      Spr(c[0] + 0.2 + Hash(i + S.seed) * 0.6, c[1] + 0.2 + Hash(i * 3 + S.seed) * 0.6, 0.08, Diamond, A(WHITE, 0.3 + 0.6 * PingPong(T * 0.8 + i * 0.37, 1)));
    }
    if (sp === AQUARII) { const gx = S.x0 + Repeat(T * 0.4, 1.4) * S.w - 0.2; Line(gx, S.y0 + 0.05, gx + 0.25, S.y1 - 0.05, 0.05, A(WHITE, 0.35)); }
    if (sp === PYRO) for (const r of S.runs) Line(r.x0 + 0.15, r.y + 0.5, r.x1 - 0.15, r.y + 0.45, 0.02, A(R.seam, 0.5 + 0.3 * Sin(T * 2 + r.y)));
  }
  if (u < 1 && u > 0) Dust(Lerp(S.x0, S.x1, Hash(Floor(T * 2))), S.y0 + 0.2, 0.35);
}

// ============================================================================================
// THE CATEGORY RECIPES
// ============================================================================================

function MineRecipe() {
  // pits dug (foundation), drill rigs raised (frame), spinning, spoil piling up; rigs lowered when finishing
  const dig = Smooth((P - 0.05) / 0.14);
  const rise = Smooth((P - 0.18) / 0.15) * (1 - Smooth((P - 0.9) / 0.1));
  const scale = S.sub === 1 ? 1.5 : 1;
  for (let i = 0; i < S.rigs.length; i++) {
    const c = S.rigs[i];
    let x = c[0] + 0.5, y = c[1] + 0.38;
    if (S.sub === 1) { x = S.cx; y = S.cy - 0.1; }
    // pit and spoil
    Spr(x, y, 0.55 * dig * scale, Disc, A(R.dark, 0.9), 0, false);
    Spr(x, y, 0.38 * dig * scale, Disc, A(Mix(R.dark, C(0, 0, 0), 0.5), 0.9), 0, false);
    if (S.sub === 1 && dig > 0.5) Spr(x, y, 0.3 * scale, SoftDot, A(R.molten, 0.35 + 0.15 * Sin(T * 2)));
    const spoil = Clamp01(P * 1.3);
    SprWH(x + 0.32 * scale, y - 0.08, 0.32 * spoil + 0.04, 0.22 * spoil + 0.02, Tri, R.dirt, 0, false);
    SprWH(x + 0.22 * scale, y - 0.12, 0.22 * spoil, 0.14 * spoil, Tri, Mix(R.dirt, C(0, 0, 0), 0.2), 0, false);
    if (rise <= 0.01) { if (dig > 0 && dig < 1) Dust(x, y, 0.4); continue; }
    // the derrick
    const top = y + 0.62 * rise * scale;
    Girder(x - 0.2 * scale, y - 0.05, x, top, 0.028, 0, true);
    Girder(x + 0.2 * scale, y - 0.05, x, top, 0.028, 0, true);
    if (sp !== SYLVAN && sp !== AQUARII) Line(x - 0.12 * scale, y + 0.18 * rise, x + 0.12 * scale, y + 0.18 * rise, 0.02, R.steel, true);
    // the bit: spinning
    const spin = (motion ? T : 0) * (sp === CRYITHN ? 4 : 9) * (S.paused ? 0 : 1) + i;
    const bitCol = sp === PYRO ? R.molten : sp === CRYITHN ? Mix(R.steel, WHITE, 0.5) : sp === SYLVAN ? R.steel : sp === AQUARII ? R.accent2 : R.accent;
    for (let k = 0; k < 2; k++) Line(x - Cos(spin + k * PI / 2) * 0.13 * scale, y - Sin(spin + k * PI / 2) * 0.05, x + Cos(spin + k * PI / 2) * 0.13 * scale, y + Sin(spin + k * PI / 2) * 0.05, 0.035, bitCol, true);
    Line(x, y, x, top, 0.018, A(R.dark, 0.9), true);
    Spr(x, top, 0.07, Disc, sp === TERRAN ? R.accent : R.seam, 0, true);
    // spoil thrown out, the race's way
    if (sp === AQUARII) { if (Due(2 + (i & 1), 0.12)) Emit(x, y, Rand(-0.5, 0.5), Rand(0.6, 1.0), 0.5, 0.05, 0.03, A(R.water, 0.9), -2.6, Disc); }
    else if (sp === PYRO) { if (Due(2 + (i & 1), 0.3)) Emit(x, y, Rand(-0.2, 0.2), Rand(0.3, 0.6), 1.2, 0.06, 0.02, R.spark, 0, SoftDot); }
    else if (sp === CRYITHN) { if (Due(2 + (i & 1), 0.4)) Emit(x + Rand(-0.2, 0.2), y + Rand(0, 0.2), 0, 0.05, 0.6, 0.12, 0.04, A(WHITE, 0.95), 0, Diamond); }
    else if (sp === SYLVAN) { if (Due(2 + (i & 1), 0.5)) Emit(x, y, Rand(-0.2, 0.2), Rand(0.2, 0.4), 1.4, 0.06, 0.03, R.dirt, -0.6, SoftDot); }
    Dust(x + 0.2, y - 0.05, 0.3, 4);
  }
  // an ore cart (or the race's hauler) running spoil off the site
  if (P > 0.15 && P < 0.95 && S.rigs.length > 1) {
    const a = S.rigs[0], b = S.rigs[S.rigs.length - 1];
    const u = Smooth(PingPong(T * 0.25, 1));
    const x = Lerp(a[0] + 0.15, b[0] + 0.85, u), y = Lerp(a[1], b[1], u) + 0.12;
    Worker(x, y, 0.5);
    Rect(x - 0.07, y - 0.06, x + 0.07, y - 0.01, R.dirt, true);
  }
}

function FarmRecipe() {
  // plots tilled row by row along the serpentine, sprouts following a few cells behind
  const n = S.sweep.length;
  const f = n * Smooth((P - 0.05) / 0.8);
  const lag = 2.2;
  for (let i = 0; i < n; i++) {
    const c = S.sweep[i], x0 = c[0], y0 = c[1];
    const till = Clamp01(f - i);
    if (till <= 0) {
      // marked out but untouched: faint pegs
      if (P > 0.02) Spr(x0 + 0.5, y0 + 0.5, 0.05, Disc, A(R.dirt, 0.5), 0, false);
      continue;
    }
    const dir = (c[1] & 1) ? -1 : 1;
    Rect(x0 + 0.04, y0 + 0.04, x0 + 0.96, y0 + 0.96, A(Mix(R.dirt, C(0, 0, 0), 0.15), 0.85 * Math.min(1, till * 3)), false);
    for (let k = 0; k < 3; k++) {
      const fy = y0 + 0.22 + k * 0.28;
      const a = dir > 0 ? x0 + 0.1 : x0 + 0.9, b = dir > 0 ? x0 + 0.1 + 0.8 * till : x0 + 0.9 - 0.8 * till;
      let fc = Mix(R.dirt, C(0, 0, 0), 0.45);
      if (sp === AQUARII) fc = A(R.water, 0.85);
      if (sp === PYRO) fc = Mix(R.molten, Mix(R.dirt, C(0, 0, 0), 0.4), Clamp01((f - i) * 0.6));
      if (sp === CRYITHN) fc = Mix(R.steel, WHITE, 0.3);
      if (sp === SYLVAN) fc = Mix(R.steel, C(0, 0, 0), 0.2);
      Line(a, fy, b, fy, 0.06, fc, false);
    }
    const sprout = Clamp01((f - i - lag) * 0.8);
    if (sprout > 0) for (let k = 0; k < 6; k++) {
      const sx = x0 + 0.2 + (k % 3) * 0.3, sy = y0 + 0.24 + Floor(k / 3) * 0.42;
      const s = 0.12 * sprout * (0.7 + 0.3 * Hash(i * 7 + k));
      if (sp === CRYITHN) SprWH(sx, sy + s * 0.4, s * 0.6, s * 1.4, Diamond, Mix(R.accent, WHITE, 0.4), 0, false);
      else if (sp === SYLVAN) { SprWH(sx, sy, s * 1.4, s * 0.8, Leaf, R.seam, 0.5, false); if (Hash(i * 5 + k) > 0.7 && sprout > 0.8) Spr(sx + 0.04, sy + 0.05, 0.05, Disc, R.accent, 0, false); }
      else if (sp === PYRO) { SprWH(sx, sy, s * 0.9, s * 1.2, Tri, C(0.85, 0.35, 0.12), 0, false); }
      else if (sp === AQUARII) { SprWH(sx, sy, s * 1.3, s * 0.8, Leaf, C(0.3, 0.75, 0.6), 1.3 + 0.2 * Sin(T * 1.5 + k), false); }
      else { SprWH(sx - 0.02, sy, s, s * 0.6, Leaf, C(0.4, 0.8, 0.3), 0.6, false); SprWH(sx + 0.02, sy, s, s * 0.6, Leaf, C(0.4, 0.8, 0.3), 2.5, false); }
    }
  }
  // the machine at the tilling front
  if (f > 0 && f < n) {
    const i = Floor(f), c = S.sweep[i], u = f - i, dir = (c[1] & 1) ? -1 : 1;
    const x = dir > 0 ? c[0] + 0.1 + 0.8 * u : c[0] + 0.9 - 0.8 * u, y = c[1] + 0.5;
    switch (sp) {
      case TERRAN:
        Rect(x - 0.13, y - 0.08, x + 0.13, y + 0.08, R.worker, true);
        Rect(x - 0.13 * dir - 0.04, y - 0.1, x - 0.13 * dir + 0.04, y + 0.1, R.accent2, true);
        Rect(x + 0.02 * dir - 0.04, y, x + 0.06 * dir + 0.04, y + 0.07, C(0.75, 0.9, 1), true);
        Dust(x - 0.2 * dir, y, 0.15, 2);
        break;
      case AQUARII:
        SprWH(x, y, 0.3, 0.16, Disc, R.steel, 0, true); Spr(x, y, 0.1, Disc, R.accent2, 0, true);
        if (Due(2, 0.08)) Emit(x - 0.15 * dir, y, -dir * Rand(0.2, 0.6), Rand(0.4, 0.8), 0.45, 0.05, 0.03, A(R.water, 0.9), -2.6, Disc);
        break;
      case PYRO:
        Spr(x, y, 0.45, SoftDot, A(R.molten, 0.5), 0, true);
        Rect(x - 0.12, y - 0.08, x + 0.12, y + 0.08, R.dark, true); Line(x - 0.1, y, x + 0.1, y, 0.03, R.seam, true);
        if (Due(2, 0.25)) Emit(x - 0.15 * dir, y, Rand(-0.1, 0.1), Rand(0.3, 0.5), 1.2, 0.06, 0.02, R.spark, 0, SoftDot);
        break;
      case CRYITHN:
        SprWH(x, y + 0.08 + 0.04 * Sin(T * 2), 0.14, 0.22, Diamond, Mix(R.steel, WHITE, 0.5), T, true);
        Line(x, y, x, y + 0.1, 0.05, A(R.glow, 0.3), true);
        if (Due(2, 0.3)) Emit(x - 0.1 * dir, y, 0, 0.05, 0.7, 0.12, 0.04, A(WHITE, 0.9), 0, Diamond);
        break;
      case SYLVAN: {
        // a root running under the soil, heaving it up as it goes
        for (let k = 0; k < 4; k++) Line(x - dir * (0.05 + k * 0.08), y + Sin(T * 4 + k) * 0.04, x - dir * (0.13 + k * 0.08), y + Sin(T * 4 + k + 1) * 0.04, 0.06 - k * 0.01, R.steel, true);
        Spr(x, y, 0.12, Disc, R.worker, 0, true);
        if (Due(2, 0.3)) Emit(x, y + 0.05, Rand(-0.2, 0.2), Rand(0.1, 0.3), 2, 0.1, 0.08, R.seam, -0.2, Leaf, Rand(-2, 2));
        break;
      }
    }
  }
}

function PowerRecipe() {
  const fr = FrameFraction(P);
  if (S.sub === PwSolar) {
    // panels laid one by one along the serpentine, a carrier walking the front
    const n = S.sweep.length;
    const f = n * Smooth((P - 0.18) / 0.65);
    for (let i = 0; i < n; i++) {
      const c = S.sweep[i];
      // racks first (frame), then the panel
      if (P > 0.15) { Girder(c[0] + 0.15, c[1] + 0.2, c[0] + 0.85, c[1] + 0.2, 0.02); Girder(c[0] + 0.15, c[1] + 0.8, c[0] + 0.85, c[1] + 0.8, 0.02); }
      const k = Clamp01(f - i);
      if (k <= 0) continue;
      const x0 = c[0] + 0.1, y0 = c[1] + 0.12, y1 = y0 + 0.76 * k;
      if (sp === SYLVAN) { for (let j = 0; j < 3; j++) SprWH(c[0] + 0.5, c[1] + 0.25 + j * 0.25, 0.75 * k, 0.26 * k, Leaf, Mix(R.seam, C(0.2, 0.4, 0.1), j * 0.2), 0, false); continue; }
      if (sp === CRYITHN) { for (let j = 0; j < 3; j++) SprWH(c[0] + 0.25 + j * 0.25, c[1] + 0.5, 0.24 * k, 0.7 * k, Diamond, Mix(R.steel, R.accent2, 0.4 + 0.3 * Sin(T * 2 + j + i)), 0, false); continue; }
      const pc = sp === PYRO ? C(0.25, 0.08, 0.04) : sp === AQUARII ? C(0.25, 0.55, 0.65) : C(0.12, 0.2, 0.42);
      Rect(x0, y0, c[0] + 0.9, y1, pc, false);
      Line(x0, (y0 + y1) / 2, c[0] + 0.9, (y0 + y1) / 2, 0.015, A(sp === PYRO ? R.seam : C(0.6, 0.75, 1), 0.7), false);
      Line(c[0] + 0.5, y0, c[0] + 0.5, y1, 0.015, A(sp === PYRO ? R.seam : C(0.6, 0.75, 1), 0.7), false);
      if (k >= 1 && Repeat(T * 0.3 - i * 0.15, 1.6) < 0.25) Spr(c[0] + 0.3 + Repeat(T * 0.3 - i * 0.15, 1.6) * 1.6, c[1] + 0.5, 0.2, SoftDot, A(WHITE, 0.8), 0, false);
    }
    if (f > 0 && f < n) { const c = S.sweep[Floor(f)]; Worker(c[0] + 0.5, c[1] + 0.3, 0.3); Sparks(c[0] + 0.5, c[1] + 0.5, 0.5); }
    return;
  }
  if (S.sub === PwWind) {
    for (let i = 0; i < S.rigs.length; i++) {
      const c = S.rigs[i], x = c[0] + 0.5, y = c[1] + 0.18;
      Rect(x - 0.15, y - 0.08, x + 0.15, y + 0.04, R.slab, true);
      const hgt = 0.62 * fr;
      if (hgt > 0.02) Column(x, y, y + hgt, 0.04);
      if (P > 0.5) {
        const top = y + hgt;
        const blades = Smooth((P - 0.5) / 0.3);
        const spin = (sp === CRYITHN ? 0.6 : 1.2) * Math.max(0, T - 0) * Smooth((P - 0.8) / 0.2) + i;
        Spr(x, top, 0.08, Disc, R.steel, 0, true);
        for (let k = 0; k < 3; k++) {
          const a = spin + k * PI * 2 / 3;
          const len = 0.34 * blades;
          if (sp === SYLVAN) SprWH(x + Cos(a) * len * 0.5, top + Sin(a) * len * 0.5, len, 0.09, Leaf, R.seam, a, true);
          else if (sp === CRYITHN) SprWH(x + Cos(a) * len * 0.5, top + Sin(a) * len * 0.5, len, 0.07, Diamond, Mix(R.steel, WHITE, 0.4), a, true);
          else Line(x, top, x + Cos(a) * len, top + Sin(a) * len, 0.035, sp === PYRO ? R.steel : WHITE, true);
        }
        if (sp === PYRO) Spr(x, top, 0.14, SoftDot, A(R.molten, 0.7), 0, true);
      }
      if (fr > 0 && fr < 1) Sparks(x, y + hgt, 0.4);
    }
    return;
  }
  if (S.sub === PwGrid) {
    // a pylon: an A-frame mast, a cross arm, cables strung, an arc when it is energised
    const x = S.cx, y = S.y0 + 0.12, hgt = Math.min(0.85, S.h * 0.8) * fr;
    if (hgt > 0.02) {
      Girder(x - 0.18, y, x, y + hgt, 0.025, 0, true);
      Girder(x + 0.18, y, x, y + hgt, 0.025, 0, true);
      if (hgt > 0.4) Girder(x - 0.25, y + hgt - 0.12, x + 0.25, y + hgt - 0.12, 0.025, 0, true);
    }
    const cab = Smooth((P - 0.55) / 0.3);
    if (cab > 0) for (let k = -1; k <= 1; k += 2) {
      const ax = x + k * 0.25, ay = y + hgt - 0.12;
      const bx = ax + k * 0.9 * cab, by = ay - 0.1;
      Line(ax, ay, Lerp(ax, bx, 0.5), Lerp(ay, by, 0.5) - 0.06, 0.012, A(R.dark, 0.9), true);
      Line(Lerp(ax, bx, 0.5), Lerp(ay, by, 0.5) - 0.06, bx, by, 0.012, A(R.dark, 0.9), true);
    }
    if (fin > 0) {
      if (Repeat(T * 1.3, 1) < 0.15) { Line(x - 0.25, y + hgt - 0.1, x + 0.05, y + hgt + 0.05, 0.02, A(R.glow, 0.9), true); Line(x + 0.05, y + hgt + 0.05, x + 0.25, y + hgt - 0.12, 0.02, A(R.glow, 0.9), true); }
      Light(x, y + hgt + 0.04, fin, 0.07);
    }
    if (fr > 0 && fr < 1) Sparks(x, y + hgt, 0.35);
    return;
  }
  // THERMAL / REACTOR (and geothermal): slab, lattice frame, core glowing on, cooling towers rising, steam
  if (P > 0.06) DrawSlab(Clamp01((P - 0.06) / 0.16));
  const levels = Math.max(2, Math.round(S.h * 2.5));
  const cols = Math.max(2, Math.round(S.w * 2.5));
  for (let i = 0; i <= cols; i++) Column(S.x0 + 0.12 + (S.w - 0.24) * i / cols, S.y0 + 0.08, Math.max(S.y0 + 0.08, ft - 0.05), 0.03);
  for (let l = 1; l <= levels; l++) {
    const ly = S.y0 + 0.08 + (S.h - 0.2) * l / levels;
    if (ly < ft - 0.05) Girder(S.x0 + 0.12, ly, S.x1 - 0.12, ly, 0.022, Clamp01(1 - (ft - ly) * 3));
  }
  // the core
  const core = Smooth((P - 0.5) / 0.35);
  const cx = S.cx, cy = S.y0 + S.h * 0.42;
  if (core > 0) {
    const pulse = 0.75 + 0.25 * Sin(T * (sp === CRYITHN ? 1.5 : 3));
    const cc = S.sub === PwGeo ? R.molten : sp === TERRAN ? C(0.45, 0.9, 1) : R.glow;
    Spr(cx, cy, 0.9 * Math.min(S.w, S.h) * core, SoftDot, A(cc, 0.7 * core * pulse), 0, true);
    Spr(cx, cy, 0.3 * core, sp === CRYITHN ? Diamond : Disc, A(Mix(cc, WHITE, 0.5), core), sp === CRYITHN ? T * 0.4 : 0, true);
    if (fin > 0) { const k = Repeat(T * 0.5, 1); Spr(cx, cy, Lerp(0.3, 1.6, k) * Math.min(S.w, S.h), Ring, A(cc, (1 - k) * 0.8 * fin), 0, true); }
  }
  if (S.sub === PwGeo) {
    // bore heads, then vents breathing steam
    for (let i = 0; i < 2; i++) {
      const vx = S.x0 + S.w * (0.25 + 0.5 * i), vy = S.y0 + S.h * 0.75;
      Spr(vx, vy, 0.28 * Smooth((P - 0.08) / 0.2), Disc, A(R.dark, 0.9), 0, true);
      const vent = Smooth((P - 0.35) / 0.4);
      if (vent > 0) {
        Spr(vx, vy, 0.4, SoftDot, A(R.molten, 0.5 * vent), 0, true);
        if (Due(2 + i, Lerp(1.4, 0.25, vent))) for (let k = 0; k < 3; k++) Emit(vx + Rand(-0.06, 0.06), vy, Rand(-0.08, 0.08), Rand(0.6, 1.1), 1.4, 0.12, 0.5, C(0.95, 0.97, 1, 0.65), -0.3, SoftDot);
      }
    }
  } else {
    // cooling towers rising at the back corners, steam once they top out
    const tw = Smooth((P - 0.3) / 0.45);
    for (let i = 0; i < 2; i++) {
      if (tw <= 0) break;
      const tx = S.x0 + S.w * (i === 0 ? 0.24 : 0.76), tb = S.y0 + S.h * 0.55, th = S.h * 0.5 * tw;
      const tcol = sp === PYRO ? R.steel : sp === SYLVAN ? R.steel : sp === CRYITHN ? Mix(R.steel, WHITE, 0.2) : sp === AQUARII ? R.steel : C(0.72, 0.72, 0.70);
      if (sp === CRYITHN) SprWH(tx, tb + th * 0.5, 0.36, th, Tri, A(tcol, 0.95), 0, true);
      else {
        SprWH(tx, tb + th * 0.5, 0.34, th, Solid, tcol, 0, true);
        SprWH(tx, tb + th * 0.5, 0.22, th, Solid, Mix(tcol, C(0, 0, 0), 0.15), 0, true);
        SprWH(tx, tb + th, 0.36, 0.1, Disc, Mix(tcol, C(0, 0, 0), 0.4), 0, true);
        if (sp === PYRO) Line(tx - 0.16, tb + th, tx + 0.16, tb + th, 0.02, R.seam, true);
        if (sp === SYLVAN) SprWH(tx + 0.12, tb + th * 0.6, 0.14, 0.08, Leaf, R.seam, 0.4, true);
      }
      if (tw >= 1 && Due(2 + i, 0.3)) Emit(tx + Rand(-0.05, 0.05), tb + th + 0.05, Rand(0.02, 0.1), Rand(0.35, 0.6), 2.2, 0.15, 0.5, C(0.95, 0.97, 1, 0.6), 0, SoftDot);
    }
  }
  if (fr > 0 && fr < 1) {
    const sx = S.x0 + 0.2 + Hash(Floor(T * 1.5) + S.seed) * (S.w - 0.4);
    Sparks(sx, ft - 0.05, 0.18);
  }
  if (P > 0.15 && P < 0.86) Crane(S.x0 - 0.05, S.y0 + 0.1, S.h * 0.95 * (1 - fin), Math.min(1.8, S.w * 0.8 + 0.3), CraneAngle(), true);
}

function CraneAngle() {
  // ±0.6 rad round "over the site". Terran: mechanical (triangle wave); others: smooth sine.
  const k = T * 0.35 + S.seed;
  if (sp === TERRAN) return 0.15 + (PingPong(k, 1) * 2 - 1) * 0.55;
  return 0.15 + Sin(k * PI) * 0.55;
}

function FactoryRecipe() {
  // girders going up level by level, welding at the top, a crane swinging over the site
  if (P > 0.06) DrawSlab(Clamp01((P - 0.06) / 0.16));
  const cols = Math.max(2, Math.round(S.w * 2.5));
  const levels = Math.max(3, Math.round(S.h * 3));
  const top = S.y1 - 0.08, base = S.y0 + 0.08;
  // level by level: the current level's columns rise, then its beams slide in
  const lv = FrameFraction(P) * levels;
  for (let l = 0; l < levels; l++) {
    const k = Clamp01(lv - l);
    if (k <= 0) break;
    const yb = base + (top - base) * l / levels, yt = yb + (top - base) / levels;
    const colK = Clamp01(k * 2), beamK = Clamp01(k * 2 - 1);
    for (let i = 0; i <= cols; i++) {
      const x = S.x0 + 0.1 + (S.w - 0.2) * i / cols;
      Column(x, yb, Lerp(yb, yt, colK), 0.03);
    }
    if (beamK > 0) {
      const xa = S.x0 + 0.1, xb = Lerp(xa, S.x1 - 0.1, beamK);
      Girder(xa, yt, xb, yt, 0.024, 1 - beamK);
      if (sp === TERRAN && l % 2 === 0) for (let i = 0; i < cols; i++) {   // cross bracing
        const x = S.x0 + 0.1 + (S.w - 0.2) * i / cols, x2 = S.x0 + 0.1 + (S.w - 0.2) * (i + 1) / cols;
        if (x2 <= xb) Line(x, yb, x2, yt, 0.012, A(R.steel, 0.8));
      }
    }
    if (k < 1 && motion) {
      const wx = S.x0 + 0.1 + (S.w - 0.2) * Floor(Hash(Floor(T * 1.2) + l + S.seed) * (cols + 0.99)) / cols;
      Sparks(wx, Lerp(yb, yt, colK), 0.12);
      Worker(Lerp(S.x0 + 0.2, S.x1 - 0.2, PingPong(T * 0.3, 1)), yb + 0.05, 0.4);
    }
  }
  // a stack topping out late, its first smoke at finishing
  if (P > 0.6) {
    const sx = S.x1 - 0.25, sb = S.y0 + S.h * 0.6, st = sb + 0.4 * Smooth((P - 0.6) / 0.25);
    Line(sx, sb, sx, st, 0.08, sp === PYRO ? R.steel : R.dark, true);
    if (sp === PYRO) Spr(sx, st, 0.16, SoftDot, A(R.molten, 0.8), 0, true);
    if (fin > 0 && Due(5, 0.45)) Emit(sx, st + 0.04, Rand(0.03, 0.1), Rand(0.3, 0.5), 2.2, 0.12, 0.45, sp === PYRO ? C(0.2, 0.16, 0.14, 0.7) : C(0.45, 0.45, 0.47, 0.6), 0, SoftDot);
  }
  if (P > 0.12 && P < 0.9) Crane(S.x0 + 0.05, S.y0 + 0.1, (S.h + 0.25) * (1 - fin), Math.min(2, S.w * 0.85 + 0.3), CraneAngle(), true);
  if (P > 0.4 && P < 0.9) for (let k = 0; k < 2; k++) Sparks(Lerp(S.x0 + 0.2, S.x1 - 0.2, Hash(Floor(T * 2) * 3 + k)), clip + 0.02, 0.25);
}

function HousingRecipe() {
  // scaffolding round the plot, floors stacking, workers on the boards, windows lighting at the end
  if (P > 0.06) DrawSlab(Clamp01((P - 0.06) / 0.16));
  const floors = Math.max(3, Math.round(S.h * 3.5));
  const base = S.y0 + 0.06, top = S.y1 - 0.06;
  const fl = FrameFraction(P) * floors;
  for (const r of S.runs) {
    for (let l = 0; l < floors; l++) {
      const k = Clamp01(fl - l);
      if (k <= 0) break;
      const yb = base + (top - base) * l / floors, yt = yb + (top - base) / floors;
      if (yb < r.y || yb >= r.y + 1) continue;
      // a floor plate sliding in, then its walls
      const plate = sp === SYLVAN ? Mix(R.seam, R.steel, 0.5) : sp === PYRO ? R.steel : sp === CRYITHN ? Mix(R.slab, R.accent2, 0.2) : sp === AQUARII ? R.slab : C(0.7, 0.7, 0.68);
      Rect(r.x0 + 0.1, yb, Lerp(r.x0 + 0.1, r.x1 - 0.1, Math.min(1, k * 1.5)), yb + 0.05, plate);
      if (sp === PYRO) Line(r.x0 + 0.1, yb + 0.025, Lerp(r.x0 + 0.1, r.x1 - 0.1, Math.min(1, k * 1.5)), yb + 0.025, 0.012, A(R.seam, 0.8));
      if (k > 0.5) {
        const wall = Clamp01(k * 2 - 1);
        Rect(r.x0 + 0.14, yb + 0.05, r.x1 - 0.14, Lerp(yb + 0.05, yt, wall), A(sp === SYLVAN ? Mix(R.steel, R.dirt, 0.3) : sp === AQUARII ? Mix(R.slab, R.accent, 0.15) : R.slab, 0.55));
      }
    }
  }
  // scaffolding: poles at the corners and every half tile along the front, boards at each floor
  const scaffTop = Math.min(S.y1 + 0.15, Math.max(base, (base + (top - base) * Math.min(floors, fl + 1) / floors) + 0.1));
  if (P > 0.2 && P < 0.92) {
    const nPoles = Math.max(2, Math.round(S.w * 2)) ;
    for (let i = 0; i <= nPoles; i++) {
      const x = S.x0 + 0.05 + (S.w - 0.1) * i / nPoles;
      Girder(x, Math.max(base, clip), x, scaffTop, 0.016, 0, true);
    }
    for (let l = 0; l <= floors; l++) {
      const y = base + (top - base) * l / floors;
      if (y > scaffTop || y < clip) continue;
      Line(S.x0 + 0.05, y, S.x1 - 0.05, y, 0.022, sp === TERRAN ? R.accent : A(R.steel, 0.9), true);
    }
    const wy = base + (top - base) * Math.min(floors - 1, Floor(fl)) / floors + 0.06;
    for (let w = 0; w < Math.min(3, S.cells.length); w++) Worker(Lerp(S.x0 + 0.15, S.x1 - 0.15, PingPong(T * (0.2 + w * 0.07) + w * 0.33, 1)), wy, w * 0.3);
    if (fl < floors) Sparks(Lerp(S.x0 + 0.2, S.x1 - 0.2, Hash(Floor(T * 1.5) + S.seed)), wy, 0.3);
  }
  if (S.cells.length >= 4 && P > 0.15 && P < 0.88) Crane(S.x1 - 0.1, S.y0 + 0.1, (S.h + 0.2) * (1 - fin), Math.min(1.7, S.w * 0.8), PI - CraneAngle(), true);
  // windows lighting up, one by one
  if (fin > 0 || P > 0.7) {
    const on = Clamp01((P - 0.7) / 0.3);
    for (const c of S.cells) for (let k = 0; k < 4; k++) {
      const h = Hash(c[0] * 31 + c[1] * 17 + k + S.seed);
      if (h > on * 1.05) continue;
      Light(c[0] + 0.28 + (k & 1) * 0.44, c[1] + 0.3 + (k >> 1) * 0.4, Clamp01((on * 1.05 - h) * 6), 0.06);
    }
  }
}

function LabRecipe() {
  // a round pad, then the dome assembling segment by segment, a segment carried in, then it lights
  const r = Math.min(S.w, S.h) * 0.42, cx = S.cx, cy = S.cy;
  const pad = Smooth((P - 0.06) / 0.16);
  if (pad > 0) {
    Spr(cx, cy, r * 2.15 * pad, Disc, A(R.dirt, 0.9), 0, false);
    Spr(cx, cy, r * 2.0 * Smooth((P - 0.12) / 0.1), Disc, A(R.slab, 0.95), 0, false);
    Spr(cx, cy, r * 1.4 * Smooth((P - 0.15) / 0.1), Ring, A(R.dark, 0.5), 0, false);
  }
  const N = 12;
  const seg = Smooth((P - 0.2) / 0.55) * N;
  for (let i = 0; i < N; i++) {
    const k = Clamp01(seg - i);
    if (k <= 0) break;
    const a = PI / 2 - i * PI * 2 / N;   // clockwise from the top
    let dist = r * 0.55;
    const fly = 1 - Smooth(k);
    // the segment being placed is carried in from outside
    dist += fly * r * 1.6;
    const sx = cx + Cos(a) * dist, sy = cy + Sin(a) * dist + fly * 0.4;
    const L = r * 0.95, Wd = r * 0.55, flying = fly > 0.02;
    switch (sp) {
      case TERRAN: SprWH(sx, sy, L, Wd, Tri, A(Mix(C(0.55, 0.8, 1), WHITE, 0.2 * Sin(T + i)), 0.9), a + PI / 2, flying); Line(cx, cy, cx + Cos(a) * r, cy + Sin(a) * r, 0.02, R.steel); break;
      case AQUARII: SprWH(sx, sy, L * 0.9, Wd * 1.1, Disc, A(Mix(R.steel, R.accent, 0.15 + 0.1 * Sin(i)), 0.9), a, flying); break;
      case PYRO: SprWH(sx, sy, L, Wd, Tri, R.steel, a + PI / 2, flying); Line(cx + Cos(a + 0.26) * r * 0.2, cy + Sin(a + 0.26) * r * 0.2, cx + Cos(a + 0.26) * r, cy + Sin(a + 0.26) * r, 0.018, A(Mix(R.seam, C(1, 0.85, 0.5), fly), 0.85)); break;
      case CRYITHN: SprWH(sx, sy, L * 0.9, Wd * 0.8, Diamond, Mix(R.steel, WHITE, 0.3 + 0.5 * PingPong(T * 0.7 + i * 0.3, 1)), a, flying); break;
      case SYLVAN: SprWH(sx, sy, L * 1.05, Wd * 0.85, Leaf, Mix(R.seam, C(0.15, 0.35, 0.1), (i & 1) * 0.3), a, flying); break;
    }
    if (fly > 0.02 && motion) {
      // what carries it in
      if (sp === TERRAN) { Line(sx, sy, sx, sy + 0.4, 0.012, R.accent2, true); Worker(sx, sy + 0.45, 0); }
      else if (sp === CRYITHN) Line(sx, sy, sx, sy + 0.45, 0.05, A(R.glow, 0.3), true);
      else if (sp === AQUARII) { if (Due(2, 0.15)) Emit(sx, sy, Rand(-0.1, 0.1), Rand(0.2, 0.35), 1.4, 0.05, 0.1, A(R.spark, 0.8), 0, Ring); Worker(sx, sy + 0.25, 0); }
      else if (sp === PYRO) { Spr(sx, sy, 0.3, SoftDot, A(R.molten, 0.5), 0, true); Worker(sx, sy + 0.25, 0); }
      else { Line(sx, sy, sx - 0.2, sy + 0.4, 0.04, R.steel, true); }
      Sparks(cx + Cos(a) * r * 0.55, cy + Sin(a) * r * 0.55, 0.25);
    }
  }
  if (seg >= N) {
    // the dome closes: a rim, then a glow from inside and the antenna blinking
    Spr(cx, cy, r * 2.05, Ring, A(sp === TERRAN ? R.steel : R.seam, 0.9));
    const lit = Smooth((P - 0.78) / 0.2);
    Spr(cx, cy, r * 1.6, SoftDot, A(R.glow, 0.5 * lit * (0.8 + 0.2 * Sin(T * 2))));
    if (fin > 0) {
      Line(cx, cy, cx, cy + r + 0.25 * fin, 0.025, R.steel, true);
      Light(cx, cy + r + 0.25 * fin, (Repeat(T, 1.2) < 0.4 ? 1 : 0.3) * fin, 0.06);
      const ang = T * 1.4;
      Line(cx, cy, cx + Cos(ang) * r * 1.3, cy + Sin(ang) * r * 1.3, 0.03, A(R.glow, 0.35 * fin), true);
    }
  }
}

function SpaceportRecipe() {
  // the pad poured outward from the middle, its markings painted, a gantry rising beside it
  const cx = S.cx - S.w * 0.08, cy = S.cy, r = Math.min(S.w, S.h) * 0.46;
  const pour = Smooth((P - 0.06) / 0.2);
  if (pour > 0) {
    Rect(S.x0 + 0.04, S.y0 + 0.04, S.x1 - 0.04, S.y1 - 0.04, A(R.dirt, 0.9 * Clamp01(pour * 3)), false);
    let pc = R.slab;
    if (sp === PYRO) pc = Mix(R.molten, R.slab, Clamp01((P - 0.15) * 8));
    Spr(cx, cy, r * 2 * pour, Disc, pc, 0, false);
    if (pour < 1 && motion) { const a = T * 2; Spr(cx + Cos(a) * r * pour, cy + Sin(a) * r * pour, 0.12, Disc, sp === TERRAN ? R.worker : R.accent2, 0, false); Dust(cx + Cos(a) * r * pour, cy + Sin(a) * r * pour, 0.3); }
  }
  const mark = Smooth((P - 0.26) / 0.15);
  if (mark > 0) {
    Spr(cx, cy, r * 1.6, Ring, A(sp === TERRAN ? R.accent : R.accent2, 0.9 * mark), 0, false);
    Line(cx - r * 0.35 * mark, cy - r * 0.3, cx - r * 0.35 * mark, cy + r * 0.3, 0.05, A(WHITE, 0.85 * mark), false);
    Line(cx + r * 0.35 * mark, cy - r * 0.3, cx + r * 0.35 * mark, cy + r * 0.3, 0.05, A(WHITE, 0.85 * mark), false);
    Line(cx - r * 0.35 * mark, cy, cx + r * 0.35 * mark, cy, 0.05, A(WHITE, 0.85 * mark), false);
  }
  // the gantry: a lattice tower at the pad's side, then its service arm swinging out
  const g = Smooth((P - 0.3) / 0.45);
  if (g > 0) {
    const gx = S.x1 - 0.2, gb = S.y0 + 0.15, gt = gb + (S.h + 0.35) * g;
    Girder(gx - 0.09, gb, gx - 0.09, gt, 0.025, 0, true);
    Girder(gx + 0.09, gb, gx + 0.09, gt, 0.025, 0, true);
    if (sp === TERRAN || sp === PYRO) for (let y = gb; y < gt - 0.15; y += 0.18) Line(gx - 0.09, y, gx + 0.09, y + 0.18, 0.012, sp === TERRAN ? R.steel : A(R.seam, 0.7), true);
    if (fr_ok(gt)) Sparks(gx, gt, 0.3);
    const arm = Smooth((P - 0.7) / 0.2);
    if (arm > 0) Girder(gx - 0.09, gt - 0.2, gx - 0.09 - (gx - cx) * 0.75 * arm, gt - 0.22, 0.025, 1 - arm, true);
    if (sp === TERRAN) Light(gx, gt + 0.03, Repeat(T, 1) < 0.25 ? 1 : 0.25, 0.05);
  }
  if (fin > 0) {
    for (let i = 0; i < 8; i++) {
      const a = i * PI / 4, on = Repeat(T * 1.5 - i / 8, 1) < 0.2 ? 1 : 0.2;
      Light(cx + Cos(a) * r * 0.85, cy + Sin(a) * r * 0.85, on * fin, 0.05);
    }
  }
  if (P > 0.08 && P < 0.3) Worker(Lerp(S.x0 + 0.2, S.x1 - 0.3, PingPong(T * 0.3, 1)), S.y0 + 0.15, 0.1);
}
function fr_ok(gt) { return P < 0.75 && motion; }

function StorageRecipe() {
  // racks raised, crates delivered and stacked, a hauler shuttling in from outside the plot
  if (P > 0.06) DrawSlab(Clamp01((P - 0.06) / 0.16));
  const rk = FrameFraction(P);
  for (const r of S.runs) {
    for (let k = 0; k < 2; k++) {
      const y = r.y + 0.25 + k * 0.5;
      if (rk > 0) Girder(r.x0 + 0.1, y - 0.15, Lerp(r.x0 + 0.1, r.x1 - 0.1, rk), y - 0.15, 0.02, 0, true);
    }
  }
  const slots = S.cells.length * 4;
  const placed = Floor(slots * Smooth((P - 0.25) / 0.65));
  const crate = sp === TERRAN ? C(0.78, 0.55, 0.28) : sp === AQUARII ? R.accent : sp === PYRO ? R.steel : sp === CRYITHN ? Mix(R.steel, WHITE, 0.3) : C(0.6, 0.45, 0.25);
  for (let i = 0; i < placed; i++) {
    const c = S.cells[Floor(i / 4) % S.cells.length], q = i % 4;
    const x = c[0] + 0.3 + (q & 1) * 0.4, y = c[1] + 0.3 + (q >> 1) * 0.4;
    DrawCrate(x, y, crate, i, false);
  }
  // the delivery: a hauler from outside the plot's left edge to the next free slot, then back
  if (P > 0.22 && P < 0.92 && placed < slots) {
    const c = S.cells[Floor(placed / 4) % S.cells.length], q = placed % 4;
    const dx = c[0] + 0.3 + (q & 1) * 0.4, dy = c[1] + 0.3 + (q >> 1) * 0.4;
    const k = Repeat(T * 0.35, 1);
    const u = k < 0.45 ? Smooth(k / 0.45) : k < 0.55 ? 1 : 1 - Smooth((k - 0.55) / 0.45);
    const sx = S.x0 - 0.7, sy = S.y0 + 0.3;
    const x = Lerp(sx, dx, u), y = Lerp(sy, dy, u);
    if (sp === TERRAN) { Rect(x - 0.15, y - 0.1, x + 0.12, y + 0.04, R.accent, true); Rect(x + 0.06, y - 0.1, x + 0.16, y + 0.06, C(0.6, 0.75, 0.9), true); Rect(x - 0.15, y - 0.12, x + 0.16, y - 0.1, R.accent2, true); }
    else if (sp === CRYITHN) { Line(x, y + 0.05, x, y + 0.45, 0.04, A(R.glow, 0.3), true); SprWH(x, y + 0.45, 0.1, 0.16, Diamond, Mix(R.steel, WHITE, 0.5), 0, true); }
    else Worker(x, y - 0.06, 0.2);
    if (k < 0.5) DrawCrate(x, y + 0.08, crate, placed, true);
    if (sp === TERRAN && k < 0.5) Dust(x - 0.18, y - 0.08, 0.25, 2);
  }
}
function DrawCrate(x, y, col, i, free) {
  const s = 0.15;
  switch (sp) {
    case AQUARII: Spr(x, y, s * 2.1, Disc, col, 0, free); Spr(x - 0.04, y + 0.04, s * 0.8, Disc, A(WHITE, 0.4), 0, free); break;
    case PYRO: Rect(x - s, y - s, x + s, y + s, R.dark, free); Rect(x - s + 0.025, y - s + 0.025, x + s - 0.025, y + s - 0.025, C(0.42, 0.34, 0.30), free); Line(x - s, y - 0.02, x + s, y + 0.02, 0.025, R.seam, free); break;
    case CRYITHN: SprWH(x, y, s * 2.2, s * 2.2, Diamond, R.accent2, 0, free); SprWH(x, y, s * 1.5, s * 1.5, Diamond, Mix(R.steel, R.accent, 0.3), 0, free); Spr(x - 0.03, y + 0.03, s * 0.6, Diamond, A(WHITE, 0.5 + 0.5 * Sin(T * 2 + i)), 0, free); break;
    case SYLVAN: Spr(x, y, s * 2, Disc, col, 0, free); Line(x - s, y, x + s, y, 0.02, R.seam, free); SprWH(x + 0.05, y + s, 0.1, 0.06, Leaf, R.seam, 0.5, free); break;
    default: Rect(x - s, y - s, x + s, y + s, Mix(col, C(0, 0, 0), 0.35), free); Rect(x - s + 0.025, y - s + 0.025, x + s - 0.025, y + s - 0.025, col, free); Line(x - s + 0.03, y - s + 0.03, x + s - 0.03, y + s - 0.03, 0.018, Mix(col, C(0, 0, 0), 0.35), free); break;
  }
}

function WaterRecipe() {
  // a trench dug, pipes laid along it, the housing raised, then water filling in
  const n = S.order.length;
  const trench = Smooth((P - 0.06) / 0.18) * n;
  const pipe = Smooth((P - 0.2) / 0.35) * n;
  const fill = Smooth((P - 0.55) / 0.35);
  // the pipe route: through the cells' centres in order
  for (let i = 0; i < n; i++) {
    const c = S.order[i];
    const x = c[0] + 0.5, y = c[1] + 0.5;
    const t = Clamp01(trench - i);
    if (t > 0) Rect(c[0] + 0.08, c[1] + 0.08, c[0] + 0.92, c[1] + 0.08 + 0.84 * t, A(R.dirt, 0.9), false);
    const pk = Clamp01(pipe - i);
    if (pk > 0) {
      const pc = sp === AQUARII ? R.steel : sp === PYRO ? R.steel : sp === CRYITHN ? Mix(R.steel, WHITE, 0.2) : sp === SYLVAN ? R.steel : C(0.55, 0.58, 0.62);
      const xa = c[0] + 0.1, xb = Lerp(xa, c[0] + 0.9, pk);
      if (sp === SYLVAN) Girder(xa, y - 0.15, xb, y - 0.1, 0.04, 0, false);
      else { Line(xa, y - 0.15, xb, y - 0.15, 0.1, pc, false); Line(xa, y - 0.12, xb, y - 0.12, 0.025, A(WHITE, 0.3), false); }
      if (sp === TERRAN) for (let k = 0; k < 3; k++) if (xa + 0.1 + k * 0.3 < xb) Rect(xa + 0.08 + k * 0.3, y - 0.22, xa + 0.13 + k * 0.3, y - 0.08, R.dark, false);
      if (sp === AQUARII) Spr(xb, y - 0.15, 0.13, Disc, R.accent2, 0, false);
      if (sp === PYRO) Line(xa, y - 0.15, xb, y - 0.15, 0.02, A(R.seam, 0.7), false);
      if (sp === CRYITHN) Spr(xb, y - 0.15, 0.14, Diamond, Mix(R.steel, WHITE, 0.6), 0, false);
      if (i < n && pk < 1 && motion) { Worker(xb, y - 0.02, 0.1); Sparks(xb, y - 0.15, 0.25); }
    }
    if (fill > 0) {
      // water rising in each cell, ripples riding it
      const wl = c[1] + 0.08 + 0.84 * Clamp01(fill * 1.3 - Hash(i + S.seed) * 0.3);
      Rect(c[0] + 0.1, c[1] + 0.08, c[0] + 0.9, wl, A(R.water, 0.85), false);
      Line(c[0] + 0.1, wl, c[0] + 0.9, wl, 0.025, A(Mix(R.water, WHITE, 0.6), 0.9), false);
      const rk = Repeat(T * 0.6 + Hash(i * 3) * 2, 1);
      if (wl > c[1] + 0.4) Spr(x, (c[1] + wl) / 2, Lerp(0.1, 0.6, rk), Ring, A(WHITE, 0.5 * (1 - rk)), 0, false);
      if (sp === AQUARII && Due(2, 0.4)) Emit(x + Rand(-0.3, 0.3), c[1] + 0.2, 0, Rand(0.15, 0.3), 1.8, 0.05, 0.1, A(WHITE, 0.7), 0, Ring);
      if (sp === PYRO && Due(2, 0.3)) Emit(x + Rand(-0.3, 0.3), wl, Rand(-0.05, 0.05), Rand(0.3, 0.5), 1.6, 0.1, 0.35, C(0.95, 0.97, 1, 0.55), 0, SoftDot);
      if (sp === CRYITHN && Repeat(T * 0.5 + i, 2) < 0.3) Spr(x + 0.2, wl - 0.1, 0.1, Diamond, A(WHITE, 0.9), 0, false);
      if (sp === SYLVAN && fill > 0.6) SprWH(x - 0.2, wl - 0.05, 0.16, 0.09, Leaf, R.seam, 0.2 + 0.2 * Sin(T + i), false);
    }
  }
  // the pump / intake housing rising at the first cell
  const hk = FrameFraction(P);
  if (hk > 0) {
    const c = S.order[0], x = c[0] + 0.5, y = c[1] + 0.55;
    Column(x - 0.25, y, y + 0.35 * hk, 0.025); Column(x + 0.25, y, y + 0.35 * hk, 0.025);
    if (hk >= 1) Girder(x - 0.25, y + 0.35, x + 0.25, y + 0.35, 0.025, 0, true);
  }
}

function RoadRecipe() {
  // the paver line sweeping along the painted run: graded gravel ahead, laid surface behind
  const n = S.order.length;
  const f = n * Smooth((P - 0.04) / 0.92);
  const surf = sp === TERRAN ? C(0.22, 0.22, 0.24) : sp === AQUARII ? C(0.55, 0.75, 0.78) : sp === PYRO ? C(0.16, 0.12, 0.11) : sp === CRYITHN ? C(0.72, 0.8, 0.92) : C(0.32, 0.48, 0.22);
  for (let i = 0; i < n; i++) {
    const c = S.order[i];
    const k = Clamp01(f - i);
    // graded ahead of the paver: dotted gravel
    if (P > 0.02 && k < 1) for (let j = 0; j < 4; j++) Spr(c[0] + 0.2 + (j & 1) * 0.6, c[1] + 0.25 + (j >> 1) * 0.5, 0.06, Disc, A(R.dirt, 0.8), 0, false);
    if (k <= 0) continue;
    // laid in the direction of travel
    const nx = i + 1 < n ? S.order[i + 1] : c, px = i > 0 ? S.order[i - 1] : c;
    const horiz = Math.abs((nx[0] - px[0])) >= Math.abs(nx[1] - px[1]);
    const dirS = horiz ? Math.sign((nx[0] - px[0]) || 1) : Math.sign((nx[1] - px[1]) || 1);
    let x0 = c[0] + 0.06, x1 = c[0] + 0.94, y0 = c[1] + 0.06, y1 = c[1] + 0.94;
    if (horiz) { if (dirS > 0) x1 = Lerp(x0, x1, k); else x0 = Lerp(x1, x0, k); }
    else { if (dirS > 0) y1 = Lerp(y0, y1, k); else y0 = Lerp(y1, y0, k); }
    let col = surf;
    if (sp === PYRO) col = Mix(R.molten, surf, Clamp01((f - i - 0.5) * 0.7));
    Rect(x0, y0, x1, y1, col, false);
    if (k >= 1) {
      if (sp === TERRAN) { if (horiz) Line(c[0] + 0.3, c[1] + 0.5, c[0] + 0.6, c[1] + 0.5, 0.04, R.accent, false); else Line(c[0] + 0.5, c[1] + 0.3, c[0] + 0.5, c[1] + 0.6, 0.04, R.accent, false); }
      else if (sp === AQUARII) Spr(c[0] + 0.5, c[1] + 0.5, 0.12, Disc, A(R.accent2, 0.8), 0, false);
      else if (sp === PYRO) { if (horiz) Line(c[0] + 0.1, c[1] + 0.5, c[0] + 0.9, c[1] + 0.48, 0.02, A(R.seam, 0.5), false); else Line(c[0] + 0.5, c[1] + 0.1, c[0] + 0.48, c[1] + 0.9, 0.02, A(R.seam, 0.5), false); }
      else if (sp === CRYITHN) Spr(c[0] + 0.5, c[1] + 0.5, 0.12, Diamond, A(WHITE, 0.4 + 0.4 * Sin(T * 2 + i)), 0, false);
      else if (sp === SYLVAN) SprWH(c[0] + 0.3, c[1] + 0.3, 0.14, 0.08, Leaf, R.seam, i, false);
    }
  }
  // the paver
  if (f > 0 && f < n) {
    const i = Floor(f), c = S.order[i], k = f - i;
    const nx = i + 1 < n ? S.order[i + 1] : c, px = i > 0 ? S.order[i - 1] : c;
    const horiz = Math.abs(nx[0] - px[0]) >= Math.abs(nx[1] - px[1]);
    const dirS = horiz ? Math.sign((nx[0] - px[0]) || 1) : Math.sign((nx[1] - px[1]) || 1);
    const x = horiz ? c[0] + 0.5 + (k - 0.5) * 0.88 * dirS : c[0] + 0.5;
    const y = horiz ? c[1] + 0.5 : c[1] + 0.5 + (k - 0.5) * 0.88 * dirS;
    switch (sp) {
      case TERRAN:
        SprWH(x, y, horiz ? 0.36 : 0.7, horiz ? 0.7 : 0.36, Solid, R.accent, 0, true);
        SprWH(x, y, horiz ? 0.1 : 0.7, horiz ? 0.7 : 0.1, Solid, R.accent2, 0, true);
        Spr(x, y, 0.14, Solid, C(0.6, 0.75, 0.9), 0, true);
        if (Due(2, 0.2)) Emit(x, y + 0.15, Rand(-0.05, 0.05), Rand(0.3, 0.5), 1.6, 0.12, 0.4, C(0.9, 0.9, 0.92, 0.5), 0, SoftDot);
        break;
      case AQUARII:
        SprWH(x, y, 0.4, 0.4, Disc, R.steel, 0, true); Spr(x, y, 0.2, Ring, R.accent2, 0, true);
        if (Due(2, 0.08)) Emit(x, y, Rand(-0.6, 0.6), Rand(0.2, 0.7), 0.5, 0.05, 0.03, A(R.water, 0.9), -2, Disc);
        break;
      case PYRO:
        Spr(x, y, 0.7, SoftDot, A(R.molten, 0.6), 0, true); SprWH(x, y, 0.32, 0.32, Solid, R.dark, 0, true); Spr(x, y, 0.12, Disc, R.seam, 0, true);
        if (Due(2, 0.2)) Emit(x, y, Rand(-0.2, 0.2), Rand(0.3, 0.6), 1.2, 0.06, 0.02, R.spark, 0, SoftDot);
        break;
      case CRYITHN:
        SprWH(x, y + 0.1 + 0.04 * Sin(T * 2), 0.18, 0.28, Diamond, Mix(R.steel, WHITE, 0.5), 0, true);
        Spr(x, y, 0.5, SoftDot, A(R.glow, 0.35), 0, true);
        if (Due(2, 0.25)) Emit(x + Rand(-0.2, 0.2), y + Rand(-0.2, 0.2), 0, 0.03, 0.7, 0.12, 0.04, A(WHITE, 0.95), 0, Diamond);
        break;
      case SYLVAN:
        for (let k2 = 0; k2 < 5; k2++) { const a = k2 * 1.256 + T; SprWH(x + Cos(a) * 0.2, y + Sin(a) * 0.2, 0.18, 0.09, Leaf, R.seam, a, true); }
        Spr(x, y, 0.14, Disc, R.worker, 0, true);
        if (Due(2, 0.3)) Emit(x, y, Rand(-0.15, 0.15), Rand(0.1, 0.25), 2.2, 0.06, 0.04, A(R.spark, 0.9), 0, SoftDot);
        break;
    }
  }
}

function CivicRecipe() {
  // a stepped plinth, a colonnade rising, the central hall, a flag run up and lights at the end
  if (P > 0.06) DrawSlab(Clamp01((P - 0.06) / 0.16));
  const step = Smooth((P - 0.16) / 0.1);
  if (step > 0) Rect(S.x0 + 0.18, S.y0 + 0.18, S.x0 + 0.18 + (S.w - 0.36) * step, S.y1 - 0.18, A(Mix(R.slab, WHITE, 0.15), 0.95));
  const fr = FrameFraction(P);
  const cols = Math.max(3, Math.round(S.w * 2.5));
  const yb = S.y0 + 0.22, yt = yb + (S.h * 0.62) * fr;
  for (let i = 0; i <= cols; i++) {
    const x = S.x0 + 0.25 + (S.w - 0.5) * i / cols;
    const own = Clamp01(fr * (cols + 1) - i * 0.6);
    if (own <= 0) continue;
    const top = Lerp(yb, yt, own);
    if (sp === TERRAN || sp === PYRO) { Rect(x - 0.065, yb, x + 0.065, top, R.dark); Rect(x - 0.045, yb, x + 0.045, top, sp === PYRO ? R.steel : C(0.92, 0.9, 0.85)); if (sp === PYRO) Line(x, yb, x, top, 0.015, A(R.seam, 0.8)); }
    else Column(x, yb, top, 0.035);
  }
  if (fr >= 1) {
    const ped = Smooth((P - 0.56) / 0.12);
    const py = yt + 0.04;
    if (sp === CRYITHN) SprWH(S.cx, py + 0.15 * ped, (S.w - 0.4) * ped, 0.32 * ped, Tri, Mix(R.steel, WHITE, 0.3), 0, true);
    else if (sp === SYLVAN) for (let k = 0; k < 5; k++) SprWH(S.x0 + 0.3 + (S.w - 0.6) * k / 4, py + 0.06, 0.3 * ped, 0.16 * ped, Leaf, R.seam, 0.3 * (k - 2), true);
    else if (sp === AQUARII) SprWH(S.cx, py, (S.w - 0.3) * ped, 0.35 * ped, Disc, R.steel, 0, true);
    else SprWH(S.cx, py + 0.12 * ped, (S.w - 0.35) * ped, 0.25 * ped, Tri, sp === PYRO ? R.dark : C(0.75, 0.75, 0.72), 0, true);
  }
  // the flag goes up
  const flag = Smooth((P - 0.6) / 0.38);
  if (flag > 0) {
    const fx = S.cx, fb = Math.max(yt, S.y0 + S.h * 0.65), ftp = fb + 0.55;
    Line(fx, fb, fx, ftp, 0.02, R.dark, true);
    const fy = Lerp(fb + 0.05, ftp - 0.08, flag);
    const wave = 0.8 + 0.2 * Sin(T * 5);
    const fc = sp === TERRAN ? C(0.25, 0.45, 0.9) : R.accent;
    SprWH(fx + 0.12 * wave, fy, 0.24 * wave, 0.13, Solid, fc, 0.08 * Sin(T * 4), true);
    if (sp === PYRO) Spr(fx + 0.12, fy, 0.3, SoftDot, A(R.molten, 0.4), 0, true);
  }
  if (fin > 0) {
    for (let k = -1; k <= 1; k += 2) {
      const a = PI / 2 + k * (0.35 + 0.2 * Sin(T * 0.6 + k));
      Line(S.cx + k * S.w * 0.3, S.y0 + 0.1, S.cx + k * S.w * 0.3 + Cos(a) * 1.4, S.y0 + 0.1 + Sin(a) * 1.4, 0.12, A(R.lamp, 0.18 * fin), true);
    }
    for (let i = 0; i <= cols; i++) Light(S.x0 + 0.25 + (S.w - 0.5) * i / cols, yb + 0.05, Clamp01(fin * (cols + 1) - i), 0.05);
  }
  if (fr > 0 && fr < 1) Sparks(Lerp(S.x0 + 0.3, S.x1 - 0.3, Hash(Floor(T * 1.3) + S.seed)), yt, 0.25);
  if (P > 0.15 && P < 0.86) Crane(S.x1 - 0.1, S.y0 + 0.1, (S.h + 0.2) * (1 - fin), Math.min(1.8, S.w * 0.8), PI - CraneAngle(), true);
}

function DefenceRecipe() {
  // a berm round the plot, bunker walls rising, the turret ring set, the gun swung in, a searchlight
  const berm = Smooth((P - 0.06) / 0.16);
  const wcol = sp === TERRAN ? C(0.45, 0.48, 0.42) : sp === AQUARII ? R.steel : sp === PYRO ? R.steel : sp === CRYITHN ? Mix(R.steel, WHITE, 0.2) : R.steel;
  if (berm > 0) {
    Rect(S.x0 + 0.05, S.y0 + 0.05, S.x1 - 0.05, S.y1 - 0.05, A(R.dirt, 0.9 * berm));
    Rect(S.x0 + 0.2, S.y0 + 0.2, S.x1 - 0.2, S.y1 - 0.2, A(R.slab, 0.95 * Smooth((P - 0.14) / 0.08)));
  }
  const fr = FrameFraction(P);
  if (fr > 0) {
    const t = 0.14 * fr + 0.02;
    // four walls, built round the perimeter in turn
    const per = fr * 4;
    const x0 = S.x0 + 0.12, x1 = S.x1 - 0.12, y0 = S.y0 + 0.12, y1 = S.y1 - 0.12;
    const segs = [[x0, y0, x1, y0], [x1, y0, x1, y1], [x1, y1, x0, y1], [x0, y1, x0, y0]];
    for (let k = 0; k < 4; k++) {
      const u = Clamp01(per - k);
      if (u <= 0) break;
      const s = segs[k], ex = Lerp(s[0], s[2], u), ey = Lerp(s[1], s[3], u);
      if (sp === SYLVAN) { Girder(s[0], s[1], ex, ey, 0.04, 0, false); for (let j = 0; j < 3; j++) { const q = (j + 0.5) / 3; if (q < u) SprWH(Lerp(s[0], s[2], q), Lerp(s[1], s[3], q) + 0.06, 0.08, 0.14, Tri, R.dark, 0); } }
      else if (sp === CRYITHN) { const n = 4; for (let j = 0; j <= n; j++) { const q = j / n; if (q <= u) SprWH(Lerp(s[0], s[2], q), Lerp(s[1], s[3], q) + 0.06, 0.12, 0.22, Tri, Mix(wcol, WHITE, 0.3 * Sin(T * 2 + j)), 0); } }
      else if (sp === AQUARII) { Line(s[0], s[1], ex, ey, 0.12, wcol); Spr(ex, ey, 0.16, Disc, R.accent2); }
      else { Line(s[0], s[1], ex, ey, 0.2, Mix(wcol, C(0, 0, 0), 0.45)); Line(s[0], s[1] + 0.03, ex, ey + 0.03, 0.12, wcol); if (sp === PYRO) Line(s[0], s[1] + 0.03, ex, ey + 0.03, 0.025, A(R.seam, 0.9)); }
      if (u < 1 && motion) { Sparks(ex, ey, 0.2); Worker(ex - 0.1, ey + 0.1, 0.2); }
    }
    if (sp === TERRAN && fr >= 1) for (let k = 0; k < 4; k++) { const x = Lerp(x0 + 0.1, x1 - 0.1, (k + 0.5) / 4); Line(x - 0.06, y0 - 0.05, x + 0.06, y0 + 0.05, 0.05, k & 1 ? R.accent : R.accent2); }
  }
  const ring = Smooth((P - 0.55) / 0.15);
  if (ring > 0) {
    Spr(S.cx, S.cy, 0.75 * ring, Disc, Mix(wcol, C(0, 0, 0), 0.25), 0, true);
    Spr(S.cx, S.cy, 0.75 * ring, Ring, sp === TERRAN ? R.accent : R.seam, 0, true);
  }
  const gun = Smooth((P - 0.7) / 0.15);
  if (gun > 0) {
    const a = (motion ? T * 0.6 : 0) + S.seed;
    const aa = 0.6 * Sin(a);
    Spr(S.cx, S.cy, 0.42, Disc, wcol, 0, true);
    Line(S.cx, S.cy, S.cx + Cos(aa + 0.5) * 0.6 * gun, S.cy + Sin(aa + 0.5) * 0.6 * gun, 0.06, Mix(wcol, C(0, 0, 0), 0.4), true);
    if (sp === AQUARII) Spr(S.cx, S.cy, 1.4 * gun, Ring, A(R.glow, 0.25 + 0.1 * Sin(T * 2)), 0, true);
  }
  if (fin > 0) {
    const a = PI / 2 + 0.9 * Sin(T * 0.5);
    Line(S.x1 - 0.3, S.y1 - 0.3, S.x1 - 0.3 + Cos(a) * 1.6, S.y1 - 0.3 + Sin(a) * 1.6, 0.14, A(R.lamp, 0.2 * fin), true);
    Light(S.x1 - 0.3, S.y1 - 0.3, fin, 0.07);
  }
  if (P > 0.2 && P < 0.86) Crane(S.x0 + 0.05, S.y0 + 0.1, (S.h + 0.1) * (1 - fin), Math.min(1.6, S.w * 0.75), CraneAngle(), true);
}

const RECIPES = [MineRecipe, FarmRecipe, PowerRecipe, FactoryRecipe, HousingRecipe, LabRecipe, SpaceportRecipe, StorageRecipe, WaterRecipe, RoadRecipe, CivicRecipe, DefenceRecipe];
// Which categories pour a general slab / show the survey stakes themselves (the rest draw their own ground)
const OWN_GROUND = new Set([Cat.Mine, Cat.Farm, Cat.Lab, Cat.Spaceport, Cat.Water, Cat.Road, Cat.Defence]);

/// One site, one frame. The whole recipe: survey, its category, the cladding's working edge, finishing.
function DrawSite(site, dt, isMotion, allowParticles) {
  S = site; sp = site.sp; R = RACES[sp]; P = site.p; DT = dt;
  motion = isMotion; emit = isMotion && allowParticles;
  if (motion && !site.paused) site.clock += dt * R.pace;
  T = site.clock;
  fin = Clamp01((P - FinishStart) / (1 - FinishStart));
  clip = P > CladStartFor(site.cat, site.sub) ? site.y0 + site.h * CladFor(site.cat, site.sub, P) : -1e9;
  ft = site.y0 + site.h * FrameFraction(P);
  siteQuads = 0;
  if (P < StageEnd[Foundation] || !site.delivered) DrawSurvey(Clamp01(P / StageEnd[Survey]));
  RECIPES[site.cat]();
  // the cladding's working edge: a scaffold board and work along the line the real art has reached
  if (P > CladStart && P < CladEnd && !OWN_GROUND.has(site.cat) && !(site.cat === Cat.Power && site.sub >= PwSolar) && site.cat !== Cat.Storage) {
    Girder(site.x0 + 0.04, clip, site.x1 - 0.04, clip, 0.02, 0, true);
    if (motion) Sparks(Lerp(site.x0 + 0.15, site.x1 - 0.15, PingPong(T * 0.4 + site.seed, 1)), clip + 0.02, 0.22);
  }
  // finishing: tidy-up dust
  if (fin > 0 && fin < 1) Dust(Lerp(site.x0, site.x1, Hash(Floor(T * 1.5) + 7)), site.y0 + 0.1, 0.8, 5);
}

// ---- Completion flourish, demolition, upgrade (ConstructionAnim events) ----------------------------
function DrawEvent(ev, dt) {
  sp = ev.sp; R = RACES[sp]; clip = -1e9; siteQuads = 0; emit = true; DT = dt;
  S = ev; T = ev.age;
  const k = ev.age / ev.life, cx = (ev.x0 + ev.x1) / 2, cy = (ev.y0 + ev.y1) / 2, sz = Math.max(ev.x1 - ev.x0, ev.y1 - ev.y0);
  if (ev.kind === 'complete') {
    // a glow pop, a ring, a dust puff off the footprint's edges, then the lights coming on
    const pop = Math.sin(PI * Clamp01(k / 0.35));
    const pc = sp === TERRAN ? C(1, 0.95, 0.8) : R.glow;
    Spr(cx, cy, sz * Lerp(0.8, 1.6, Clamp01(k / 0.35)), SoftDot, A(pc, 0.75 * pop), 0, true);
    Spr(cx, cy, sz * Lerp(0.6, 2.2, Clamp01(k / 0.6)), Ring, A(pc, 0.8 * (1 - Clamp01(k / 0.6))), 0, true);
    if (!ev.puffed) {
      ev.puffed = true;
      for (let i = 0; i < 12; i++) {
        const a = i * PI * 2 / 12;
        const ex = cx + Cos(a) * sz * 0.5, ey = cy + Sin(a) * sz * 0.45;
        Emit(ex, ey, Cos(a) * 0.5, Sin(a) * 0.3 + 0.1, 1.2, 0.2, 0.55, R.dust, 0, SoftDot);
      }
      for (let i = 0; i < 10; i++) {
        const a = Rand(0, PI * 2);
        if (sp === TERRAN) Emit(cx, cy, Cos(a) * 1.2, Sin(a) * 1.2 + 0.5, 0.6, 0.06, 0.02, R.spark, -2.5, Streak);
        else if (sp === AQUARII) Emit(cx + Cos(a) * 0.3, cy, Cos(a) * 0.3, Rand(0.3, 0.6), 1.6, 0.06, 0.14, A(WHITE, 0.8), 0, Ring);
        else if (sp === PYRO) Emit(cx, cy, Cos(a) * 0.5, Rand(0.4, 0.9), 1.4, 0.08, 0.02, R.spark, 0, SoftDot);
        else if (sp === CRYITHN) Emit(cx, cy, Cos(a) * 0.9, Sin(a) * 0.9, 0.8, 0.14, 0.05, A(WHITE, 0.95), 0, Diamond, Rand(-3, 3));
        else Emit(cx, cy, Cos(a) * 0.6, Sin(a) * 0.4 + 0.3, 2.0, 0.12, 0.1, i & 1 ? R.seam : R.accent, -0.3, Leaf, Rand(-3, 3));
      }
    }
    const on = Clamp01((k - 0.15) / 0.6);
    for (let i = 0; i < ev.cells.length && i < 24; i++) for (let j = 0; j < 2; j++) {
      const c = ev.cells[i], h = Hash(i * 5 + j + 3);
      if (h > on) continue;
      Light(c[0] + 0.3 + j * 0.4, c[1] + 0.35 + h * 0.3, Clamp01((on - h) * 5) * (1 - Clamp01((k - 0.8) / 0.2)), 0.07);
    }
  } else if (ev.kind === 'demolish') {
    // the structure drops into its own dust: a darkening collapse, chunks thrown, a long cloud
    const fall = Clamp01(k / 0.4);
    Rect(ev.x0 + 0.05, ev.y0 + 0.05, ev.x1 - 0.05, Lerp(ev.y1, ev.y0 + 0.1, fall) , A(R.dark, 0.6 * (1 - fall)), true);
    if (!ev.puffed) {
      ev.puffed = true;
      for (let i = 0; i < 14; i++) Emit(Lerp(ev.x0, ev.x1, Rand(0, 1)), Lerp(ev.y0, ev.y1, Rand(0, 0.6)), Rand(-0.3, 0.3), Rand(0.1, 0.4), 2.0, 0.3, 0.8, sp === PYRO ? C(0.2, 0.16, 0.14, 0.75) : R.dust, 0, SoftDot);
      for (let i = 0; i < 10; i++) Emit(cx, cy, Rand(-1, 1), Rand(0.5, 1.4), 0.9, 0.08, 0.08, sp === CRYITHN ? Mix(R.steel, WHITE, 0.3) : sp === SYLVAN ? R.steel : R.dark, -3, sp === CRYITHN ? Diamond : sp === SYLVAN ? Leaf : Solid, Rand(-5, 5));
    }
  } else if (ev.kind === 'upgrade') {
    // scaffolding wraps the building, sparks run over it, a shine sweeps up, a pop at the end
    const wrap = Math.min(Clamp01(k / 0.15), 1 - Clamp01((k - 0.8) / 0.2));
    const nP = Math.max(2, Math.round((ev.x1 - ev.x0) * 2));
    for (let i = 0; i <= nP; i++) { const x = ev.x0 + 0.05 + (ev.x1 - ev.x0 - 0.1) * i / nP; Line(x, ev.y0, x, Lerp(ev.y0, ev.y1 + 0.1, wrap), 0.02, A(sp === TERRAN ? R.accent : R.steel, 0.9), true); }
    for (let y = ev.y0 + 0.3; y < Lerp(ev.y0, ev.y1, wrap); y += 0.33) Line(ev.x0, y, ev.x1, y, 0.02, A(R.steel, 0.85), true);
    if (k < 0.8) { if (Due(0, 0.15)) { const x = Lerp(ev.x0 + 0.1, ev.x1 - 0.1, Rand(0, 1)), y = Lerp(ev.y0 + 0.1, ev.y1 - 0.1, Rand(0, 1)); for (let i = 0; i < 3; i++) Emit(x, y, Rand(-0.7, 0.7), Rand(0.2, 1), 0.45, 0.05, 0.02, R.spark, -3, sp === TERRAN ? Streak : SoftDot); } }
    const sweep = Clamp01((k - 0.45) / 0.4);
    if (sweep > 0 && sweep < 1) { const y = Lerp(ev.y0, ev.y1, sweep); Line(ev.x0, y, ev.x1, y, 0.12, A(Mix(R.glow, WHITE, 0.5), 0.5 * Math.sin(PI * sweep)), true); }
    if (k > 0.85) { const q = (k - 0.85) / 0.15; Spr(cx, cy, sz * Lerp(0.6, 1.5, q), Ring, A(R.glow, 0.8 * (1 - q)), 0, true); }
  }
}

// ============================================================================================
// THE RASTERIZER — a tiny float RGBA canvas
// ============================================================================================
class Canvas {
  constructor(w, h, bg) { this.w = w; this.h = h; this.d = new Float32Array(w * h * 3); for (let i = 0; i < w * h; i++) { this.d[i * 3] = bg.r; this.d[i * 3 + 1] = bg.g; this.d[i * 3 + 2] = bg.b; } }
  blend(x, y, c, a) {
    x = Math.floor(x); y = Math.floor(y);
    if (x < 0 || y < 0 || x >= this.w || y >= this.h || a <= 0) return;
    const i = (y * this.w + x) * 3; a = Math.min(1, a);
    this.d[i] += (c.r - this.d[i]) * a; this.d[i + 1] += (c.g - this.d[i + 1]) * a; this.d[i + 2] += (c.b - this.d[i + 2]) * a;
  }
  rect(x0, y0, x1, y1, c) { for (let y = Math.max(0, y0 | 0); y < Math.min(this.h, y1); y++) for (let x = Math.max(0, x0 | 0); x < Math.min(this.w, x1); x++) this.blend(x, y, c, c.a); }
  png(file) {
    const raw = Buffer.alloc((this.w * 3 + 1) * this.h);
    for (let y = 0; y < this.h; y++) {
      raw[y * (this.w * 3 + 1)] = 0;
      for (let x = 0; x < this.w; x++) for (let k = 0; k < 3; k++) raw[y * (this.w * 3 + 1) + 1 + x * 3 + k] = Math.max(0, Math.min(255, Math.round(Math.pow(Clamp01(this.d[(y * this.w + x) * 3 + k]), 1) * 255)));
    }
    const chunks = [];
    const crcT = []; for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crcT[n] = c >>> 0; }
    const crc = b => { let c = 0xffffffff; for (const v of b) c = crcT[(c ^ v) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
    const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const cr = Buffer.alloc(4); cr.writeUInt32BE(crc(td)); chunks.push(len, td, cr); };
    const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(this.w, 0); ihdr.writeUInt32BE(this.h, 4); ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
    chunk('IHDR', ihdr); chunk('IDAT', zlib.deflateSync(raw)); chunk('IEND', Buffer.alloc(0));
    fs.writeFileSync(file, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), ...chunks]));
  }
}

// grid -> pixel for one panel
function drawQuad(cv, q, view) {
  const ppt = view.ppt;
  const toPx = (gx, gy) => [view.ox + (gx - view.gx0) * ppt, view.oy + (view.gy1 - gy) * ppt];
  let w = q.w * ppt, h = Math.max(q.h * ppt, q.minPx);
  if (!q.pivotLeft && q.spr !== Solid) { w = Math.max(w, q.minPx); }
  const cs = Math.cos(q.rot), sn = Math.sin(q.rot);
  let [cx, cy] = toPx(q.x, q.y);
  // local axes in pixel space (y flipped)
  const ux = cs, uy = -sn, vx = -sn, vy = -cs;   // u along +x rotated, v along +y rotated (pixel space)
  let ox = cx, oy = cy;   // the local origin = centre, or start for pivotLeft
  const u0 = q.pivotLeft ? 0 : -w / 2, u1 = q.pivotLeft ? w : w / 2;
  const v0 = -h / 2, v1 = h / 2;
  const corners = [[u0, v0], [u1, v0], [u0, v1], [u1, v1]].map(([a, b]) => [ox + ux * a + vx * b, oy + uy * a + vy * b]);
  const xs = corners.map(c => c[0]), ys = corners.map(c => c[1]);
  const xmin = Math.max(view.clipX0, Math.floor(Math.min(...xs))), xmax = Math.min(view.clipX1, Math.ceil(Math.max(...xs)));
  const ymin = Math.max(view.clipY0, Math.floor(Math.min(...ys))), ymax = Math.min(view.clipY1, Math.ceil(Math.max(...ys)));
  const SS = 2;
  for (let py = ymin; py < ymax; py++) for (let px = xmin; px < xmax; px++) {
    let cov = 0;
    for (let sy = 0; sy < SS; sy++) for (let sx = 0; sx < SS; sx++) {
      const dx = px + (sx + 0.5) / SS - ox, dy = py + (sy + 0.5) / SS - oy;
      const a = dx * ux + dy * uy, b = dx * vx + dy * vy;
      if (a < u0 || a > u1 || b < v0 || b > v1) continue;
      cov += sprite(q.spr, (a - u0) / (u1 - u0), (b - v0) / (v1 - v0));
    }
    cov /= SS * SS;
    if (cov > 0) cv.blend(px, py, q.col, q.col.a * cov);
  }
}

// ---- A tiny 3x5 font for labels ----
const FONT = {
  A: '010101111101101', B: '110101110101110', C: '011100100100011', D: '110101101101110', E: '111100110100111', F: '111100110100100', G: '011100101101011',
  H: '101101111101101', I: '111010010010111', J: '001001001101010', K: '101101110101101', L: '100100100100111', M: '101111111101101', N: '110101101101101',
  O: '010101101101010', P: '110101110100100', Q: '010101101111011', R: '110101110101101', S: '011100010001110', T: '111010010010010', U: '101101101101111',
  V: '101101101101010', W: '101101111111101', X: '101101010101101', Y: '101101010010010', Z: '111001010100111', '0': '111101101101111', '1': '010110010010111',
  '2': '110001010100111', '3': '110001010001110', '4': '101101111001001', '5': '111100110001110', '6': '011100111101111', '7': '111001010010010', '8': '111101111101111',
  '9': '111101111001110', ' ': '000000000000000', '-': '000000111000000', '.': '000000000000010', '/': '001001010100100', '%': '101001010100101', 'x': '000101010101000',
};
function text(cv, x, y, s, scale = 2, col = C(0.9, 0.92, 0.95)) {
  for (const ch of s.toUpperCase()) {
    const g = FONT[ch] || FONT[' '];
    for (let r = 0; r < 5; r++) for (let c = 0; c < 3; c++) if (g[r * 3 + c] === '1') cv.rect(x + c * scale, y + r * scale, x + (c + 1) * scale, y + (r + 1) * scale, col);
    x += 4 * scale;
  }
}

// ---- The underlay: ground, the ghost, the real art rising (a stand-in for BuildingArt) ----------------
function drawUnderlay(cv, site, view, p) {
  const R0 = RACES[site.sp];
  const ppt = view.ppt;
  const px = (gx, gy) => [view.ox + (gx - view.gx0) * ppt, view.oy + (view.gy1 - gy) * ppt];
  // ground
  for (let y = view.clipY0; y < view.clipY1; y++) for (let x = view.clipX0; x < view.clipX1; x++) {
    const n = Hash(Math.floor(x / 3) * 7 + Math.floor(y / 3) * 131) * 0.04;
    cv.blend(x, y, C(0.30 + n, 0.36 + n, 0.24 + n), 1);
  }
  // the finished-art stand-in, per category
  const clad = CladFor(site.cat, site.sub, p);
  const drawArt = (alpha, upto) => {
    for (const c of site.cells) {
      const [x0, y1] = px(c[0], c[1]); const [x1, y0] = px(c[0] + 1, c[1] + 1);
      const top = Math.max(y0, y1 - (y1 - y0) * Clamp01((upto - c[1])));
      if (top >= y1) continue;
      let wall = R0.wall, roof = R0.roof;
      if (site.cat === Cat.Farm) { wall = C(0.55, 0.62, 0.25); roof = C(0.42, 0.55, 0.2); }
      if (site.cat === Cat.Road) { wall = C(0.3, 0.3, 0.32); roof = wall; }
      if (site.cat === Cat.Water) { wall = C(0.3, 0.55, 0.8); roof = C(0.55, 0.6, 0.65); }
      if (site.cat === Cat.Mine) { wall = C(0.45, 0.38, 0.3); roof = C(0.35, 0.3, 0.25); }
      cv.rect(x0, top, x1, y1, A(wall, alpha));
      cv.rect(x0, top, x1, Math.min(y1, top + (y1 - y0) * 0.18), A(roof, alpha));
      cv.rect(x0, top, x1, top + 1, A(C(0.05, 0.05, 0.07), alpha));
      if (site.cat !== Cat.Farm && site.cat !== Cat.Road) for (let k = 0; k < 4; k++) {
        const wx = x0 + (x1 - x0) * (0.25 + (k & 1) * 0.4), wy = y0 + (y1 - y0) * (0.4 + (k >> 1) * 0.3);
        if (wy > top) cv.rect(wx, wy, wx + (x1 - x0) * 0.12, wy + (y1 - y0) * 0.1, A(C(0.2, 0.25, 0.3), alpha));
      }
    }
  };
  drawArt(0.26, 1e9);                       // the breathing ghost
  if (p > CladStartFor(site.cat, site.sub)) drawArt(1, site.y0 + site.h * clad);   // the real art, rising
  // the footprint outline (PlanetViewWindow.OutlineFootprint stand-in)
  for (const c of site.cells) {
    const [x0, y1] = px(c[0], c[1]); const [x1, y0] = px(c[0] + 1, c[1] + 1);
    const has = (dx, dy) => site.cells.some(d => d[0] === c[0] + dx && d[1] === c[1] + dy);
    const oc = C(0.95, 0.75, 0.3, 0.85);
    if (!has(-1, 0)) cv.rect(x0, y0, x0 + 1, y1, oc); if (!has(1, 0)) cv.rect(x1 - 1, y0, x1, y1, oc);
    if (!has(0, 1)) cv.rect(x0, y0, x1, y0 + 1, oc); if (!has(0, -1)) cv.rect(x0, y1 - 1, x1, y1, oc);
  }
}

function renderPanel(cv, site, p, view, { simulate = 3, dt = 1 / 30, label = null, event = null, keepClock = false } = {}) {
  quads = []; parts = []; rngState = 777 + site.cat * 31 + site.sp * 7;
  site.p = p; if (!keepClock) site.clock = 0; site.timers.fill(0);
  // warm up the particles and the clock
  const steps = Math.round(simulate / dt);
  for (let i = 0; i < steps; i++) { quads = []; DrawSite(site, dt, true, true); TickParticles(dt); }
  quads = [];
  drawUnderlay(cv, site, view, p);
  if (event) {
    // the event runs over a finished building
    const ev = { ...event, sp: site.sp, cells: site.cells, x0: site.x0, y0: site.y0, x1: site.x1, y1: site.y1, age: 0, puffed: false, timers: new Float32Array(8), seed: site.seed };
    parts = [];
    const n = Math.round(event.at / dt);
    for (let i = 0; i < n; i++) { quads = []; ev.age += dt; DrawEvent(ev, dt); TickParticles(dt); }
    quads = []; DrawEvent(ev, 0);
  } else DrawSite(site, 0, true, false);
  DrawParticles();
  for (const q of quads) drawQuad(cv, q, view);
  if (label) text(cv, view.clipX0 + 4, view.clipY0 + 4, label, 2);
}

// ---- Footprints for the preview ----
const FP = {
  l4: [[0, 0], [1, 0], [2, 0], [0, 1]],
  b2: [[0, 0], [1, 0], [0, 1], [1, 1]],
  b3x2: [[0, 0], [1, 0], [2, 0], [0, 1], [1, 1], [2, 1]],
  r3: [[0, 0], [1, 0], [2, 0]],
  r2: [[0, 0], [1, 0]],
  one: [[0, 0]],
  road: [[0, 0], [1, 0], [2, 0], [2, 1], [3, 1]],
};
const PREVIEW = [
  { name: 'MINE', cat: Cat.Mine, sub: 0, fp: FP.l4 },
  { name: 'FARM', cat: Cat.Farm, sub: 0, fp: FP.b3x2 },
  { name: 'POWER REACTOR', cat: Cat.Power, sub: PwThermal, fp: FP.b2 },
  { name: 'FACTORY', cat: Cat.Factory, sub: 0, fp: FP.b2 },
  { name: 'HOUSING', cat: Cat.Housing, sub: 0, fp: FP.b2 },
  { name: 'LAB', cat: Cat.Lab, sub: 0, fp: FP.b2 },
  { name: 'SPACEPORT', cat: Cat.Spaceport, sub: 0, fp: FP.b2 },
  { name: 'STORAGE', cat: Cat.Storage, sub: 0, fp: FP.r2 },
  { name: 'WATER', cat: Cat.Water, sub: 0, fp: FP.b2 },
  { name: 'ROAD', cat: Cat.Road, sub: 0, fp: FP.road },
  { name: 'CIVIC', cat: Cat.Civic, sub: 0, fp: FP.b2 },
  { name: 'DEFENCE', cat: Cat.Defence, sub: 0, fp: FP.b2 },
];
const POWER_VARIANTS = [
  { name: 'GEOTHERMAL', cat: Cat.Power, sub: PwGeo, fp: FP.b2 },
  { name: 'SOLAR', cat: Cat.Power, sub: PwSolar, fp: FP.r3 },
  { name: 'WIND', cat: Cat.Power, sub: PwWind, fp: FP.r3 },
  { name: 'GRID PYLON', cat: Cat.Power, sub: PwGrid, fp: FP.one },
  { name: 'DEEP CORE MINE', cat: Cat.Mine, sub: 1, fp: FP.b2 },
];
const STAGE_P = [0.03, 0.15, 0.34, 0.62, 0.94];

const PPT = 44, PANEL_W = Math.round(4.6 * PPT), PANEL_H = Math.round(3.6 * PPT), PAD = 6, HEAD = 22, LEFT = 120;

function viewFor(site, col, row) {
  const ox = LEFT + col * (PANEL_W + PAD), oy = HEAD + row * (PANEL_H + PAD);
  // centre the footprint, leave room above for cranes
  const gx0 = site.x0 - (4.6 - site.w) / 2, gy1 = site.y1 + 1.35 + (2.25 - site.h) / 2;
  return { ppt: PPT, ox, oy, gx0, gy1, clipX0: ox, clipY0: oy, clipX1: ox + PANEL_W, clipY1: oy + PANEL_H };
}

function sheet(file, rows, cols, cellFn, colLabels, rowLabels) {
  const W = LEFT + cols * (PANEL_W + PAD), H = HEAD + rows * (PANEL_H + PAD);
  const cv = new Canvas(Math.ceil(W), Math.ceil(H), C(0.08, 0.09, 0.11));
  colLabels.forEach((l, i) => text(cv, LEFT + i * (PANEL_W + PAD) + 4, 5, l, 2));
  rowLabels.forEach((l, i) => { const parts = l.split(' '); parts.forEach((s, k) => text(cv, 4, HEAD + i * (PANEL_H + PAD) + 8 + k * 14, s, 2)); });
  for (let r = 0; r < rows; r++) for (let c = 0; c < cols; c++) cellFn(cv, r, c);
  cv.png(file);
  console.log('wrote', file);
}

// 1) one sheet per race: category x stage (+ the completion flourish), in two halves so each reads at 1:1
const ONLY = process.env.ONLY || '';
const want = n => !ONLY || ONLY.split(',').some(k => n.includes(k));
for (let s = 0; s < 5; s++) for (let half = 0; half < 2; half++) {
  const defs = PREVIEW.slice(half * 6, half * 6 + 6);
  const name = `stages-${RaceNames[s].toLowerCase()}-${half ? 'b' : 'a'}.png`;
  if (!want(name)) continue;
  sheet(path.join(OUT, name), defs.length, 6, (cv, r, c) => {
    const def = defs[r];
    const site = MakeSite(def.fp.map(x => [x[0] + 10, x[1] + 10]), def.cat, def.sub, s, 3 + r);
    const view = viewFor(site, c, r);
    if (c < 5) renderPanel(cv, site, STAGE_P[c], view, { simulate: 2.5 });
    else renderPanel(cv, site, 1, view, { event: { kind: 'complete', life: 1.6, at: 0.45 } });
  }, [...STAGE_NAMES_FOR_COLS()], defs.map(d => d.name));
}
function STAGE_NAMES_FOR_COLS() { return ['SURVEY 3%', 'FOUNDATION 15%', 'FRAME 34%', 'CLADDING 62%', 'FINISHING 94%', 'COMPLETE']; }

// 2) power variants x stage, all races stacked
if (want('stages-power-variants')) sheet(path.join(OUT, 'stages-power-variants.png'), POWER_VARIANTS.length * 2, 5, (cv, r, c) => {
  const def = POWER_VARIANTS[r >> 1], s = (r & 1) ? 2 : 0;
  const site = MakeSite(def.fp.map(x => [x[0] + 10, x[1] + 10]), def.cat, def.sub, s, 5 + r);
  renderPanel(cv, site, STAGE_P[c], viewFor(site, c, r), { simulate: 2.5 });
}, STAGE_NAMES_FOR_COLS().slice(0, 5), POWER_VARIANTS.flatMap(d => [d.name + ' TERRAN', d.name + ' PYRO']));

// 3) race comparison: category x race, mid-build (frame/cladding)
if (want('races-compare')) sheet(path.join(OUT, 'races-compare.png'), PREVIEW.length, 5, (cv, r, c) => {
  const def = PREVIEW[r];
  const site = MakeSite(def.fp.map(x => [x[0] + 10, x[1] + 10]), def.cat, def.sub, c, 3 + r);
  renderPanel(cv, site, def.cat === Cat.Farm || def.cat === Cat.Road ? 0.55 : 0.47, viewFor(site, c, r), { simulate: 2.5 });
}, RaceNames, PREVIEW.map(d => d.name));

// 4) motion: a few categories, six consecutive frames 0.25 s apart at a fixed progress
const MOTION = [
  { def: PREVIEW[3], s: TERRAN, p: 0.38 }, { def: PREVIEW[3], s: AQUARII, p: 0.38 }, { def: PREVIEW[0], s: PYRO, p: 0.5 },
  { def: PREVIEW[5], s: CRYITHN, p: 0.5 }, { def: PREVIEW[4], s: SYLVAN, p: 0.45 }, { def: PREVIEW[9], s: TERRAN, p: 0.5 },
];
if (want('motion')) sheet(path.join(OUT, 'motion.png'), MOTION.length, 6, (cv, r, c) => {
  const m = MOTION[r];
  const site = MakeSite(m.def.fp.map(x => [x[0] + 10, x[1] + 10]), m.def.cat, m.def.sub, m.s, 11);
  renderPanel(cv, site, m.p, viewFor(site, c, r), { simulate: 2 + c * 0.25 });
}, ['T+0', 'T+0.25S', 'T+0.5S', 'T+0.75S', 'T+1S', 'T+1.25S'], MOTION.map(m => m.def.name + ' ' + RaceNames[m.s]));

// 5) events: completion, upgrade, demolition per race
if (want('events')) sheet(path.join(OUT, 'events.png'), 5, 6, (cv, r, c) => {
  const site = MakeSite(FP.b2.map(x => [x[0] + 10, x[1] + 10]), Cat.Factory, 0, r, 4);
  const evs = [{ kind: 'complete', life: 1.6, at: 0.12 }, { kind: 'complete', life: 1.6, at: 0.7 }, { kind: 'upgrade', life: 2.4, at: 0.6 }, { kind: 'upgrade', life: 2.4, at: 1.6 }, { kind: 'demolish', life: 1.8, at: 0.15 }, { kind: 'demolish', life: 1.8, at: 0.8 }];
  renderPanel(cv, site, 1, viewFor(site, c, r), { event: evs[c] });
}, ['DONE 0.1S', 'DONE 0.7S', 'UPGRADE 0.6S', 'UPGRADE 1.6S', 'DEMOLISH 0.15S', 'DEMOLISH 0.8S'], RaceNames);
