// Contact sheet for the ship status icons (Assets/Scripts/UI/ShipStatusIcons.cs), without Unity.
//
//   node tools/ship-status-icons-preview.mjs [out.png]
//
// A LINE-FOR-LINE mirror of ShipStatusIcons.Make / Plate / DrawGlyph / Sdf: change one, change the other.
// Each cell: the 64 px icon at 2x, then the icon box-filtered to 24 px and 16 px at 1x (what a 16-24 px UI
// slot shows through the mips), the 16 px one again at 4x so its pixels can be judged, and the 32 px badge
// art at 9 px (its billboard size) at 4x. A last row shows billboards as they appear: a 16 px icon with two
// 9 px badges, at 1x and 4x.
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';

const OUT = process.argv[2] || path.join(process.cwd(), 'shipicons.png');

// ---- states, categories, colours (ShipStatusIcons) ---------------------------------------------------------
const CAT = { Info: 0, Movement: 1, Combat: 2, Work: 3, Problem: 4 };
const STATES = [
  ['Retreating', CAT.Combat], ['Fighting', CAT.Combat],
  ['Stranded', CAT.Problem], ['OutOfAmmo', CAT.Problem], ['NeedsRepair', CAT.Problem], ['Ionized', CAT.Problem], ['Outdated', CAT.Problem],
  ['Travelling', CAT.Movement], ['Charging', CAT.Movement], ['JumpCharge', CAT.Movement], ['Warp', CAT.Movement],
  ['Hyperlane', CAT.Movement], ['Wormhole', CAT.Movement], ['Fling', CAT.Movement],
  ['Colonising', CAT.Work], ['Surveying', CAT.Work], ['DeepSurvey', CAT.Work], ['Constructing', CAT.Work], ['Studying', CAT.Work],
  ['Repairing', CAT.Work], ['Rearming', CAT.Work], ['Mining', CAT.Work], ['Hauling', CAT.Work],
  ['Idle', CAT.Info], ['Orbiting', CAT.Info], ['Holding', CAT.Info],
  ['Custom', CAT.Info], ['Standard', CAT.Info], ['Commander', CAT.Info], ['Cloaked', CAT.Info],
];
const hex = h => [((h >> 16) & 255) / 255, ((h >> 8) & 255) / 255, (h & 255) / 255];
const CATCOL = { [CAT.Combat]: hex(0xE5484D), [CAT.Movement]: hex(0x3F8CFF), [CAT.Work]: hex(0x36B867), [CAT.Problem]: hex(0xF2A73B), [CAT.Info]: hex(0x7A889B) };
const GOLD = hex(0xFFD24D), DARKGLYPH = hex(0x2B1B06), OUTLINE = [0.02, 0.03, 0.06], WHITE = [1, 1, 1], BLACK = [0, 0, 0];
const lerp3 = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
const clamp01 = v => v < 0 ? 0 : v > 1 ? 1 : v;
const D2R = Math.PI / 180;

// ---- the Sdf shape list (ShipStatusIcons.Sdf) ---------------------------------------------------------------
const OP = { Circle: 0, Seg: 1, Box: 2, Poly: 3, Arc: 4, Ellipse: 5 };
class Sdf {
  constructor() { this.ops = []; this.ox = 0; this.oy = 0; this.sc = 1; this.cut = false; }
  At(x, y, s) { this.ox = x; this.oy = y; this.sc = s; return this; }
  Add() { this.cut = false; return this; }
  Cut() { this.cut = true; return this; }
  X(x) { return this.ox + x * this.sc; }
  Y(y) { return this.oy + y * this.sc; }
  push(o) { o.cut = this.cut; o.sw = o.sw || 0; this.ops.push(o); return this; }
  Circle(x, y, r, sw = 0) { return this.push({ t: OP.Circle, a: this.X(x), b: this.Y(y), c: r * this.sc, sw: sw * this.sc }); }
  Seg(x0, y0, x1, y1, w) { return this.push({ t: OP.Seg, a: this.X(x0), b: this.Y(y0), c: this.X(x1), d: this.Y(y1), e: w * 0.5 * this.sc }); }
  Box(x, y, hw, hh, rot = 0, rad = 0) { return this.push({ t: OP.Box, a: this.X(x), b: this.Y(y), c: hw * this.sc, d: hh * this.sc, e: rot * D2R, f: rad * this.sc }); }
  Poly(...p) { const pts = []; for (let i = 0; i + 1 < p.length; i += 2) pts.push(this.X(p[i]), this.Y(p[i + 1])); return this.push({ t: OP.Poly, pts }); }
  Ngon(x, y, r, n, rot = 0) {
    const p = [];
    for (let i = 0; i < n; i++) { const a = (rot + 90 + i * 360 / n) * D2R; p.push(x + Math.cos(a) * r, y + Math.sin(a) * r); }
    return this.Poly(...p);
  }
  Arc(x, y, r, a0, a1, w) { return this.push({ t: OP.Arc, a: this.X(x), b: this.Y(y), c: r * this.sc, d: a0 * D2R, e: a1 * D2R, f: w * 0.5 * this.sc }); }
  Ellipse(x, y, ra, rb, rot, w) { return this.push({ t: OP.Ellipse, a: this.X(x), b: this.Y(y), c: ra * this.sc, d: rb * this.sc, e: rot * D2R, f: w * 0.5 * this.sc }); }
  Arrow(x, y, dir, size) {
    const a = dir * D2R, cx = Math.cos(a), sy = Math.sin(a);
    return this.Poly(x + cx * size, y + sy * size,
      x - cx * size * 0.6 - sy * size * 0.8, y - sy * size * 0.6 + cx * size * 0.8,
      x - cx * size * 0.6 + sy * size * 0.8, y - sy * size * 0.6 - cx * size * 0.8);
  }
  Sd(px, py) {
    let d = 1e9;
    for (const o of this.ops) { const di = sdOp(o, px, py); d = o.cut ? Math.max(d, -di) : Math.min(d, di); }
    return d;
  }
}
const len = (x, y) => Math.sqrt(x * x + y * y);
function sdOp(o, px, py) {
  let d;
  switch (o.t) {
    case OP.Circle: d = len(px - o.a, py - o.b) - o.c; break;
    case OP.Seg: {
      const bax = o.c - o.a, bay = o.d - o.b, pax = px - o.a, pay = py - o.b;
      const h = clamp01((pax * bax + pay * bay) / Math.max(1e-6, bax * bax + bay * bay));
      d = len(pax - bax * h, pay - bay * h) - o.e; break;
    }
    case OP.Box: {
      const bc = Math.cos(-o.e), bs = Math.sin(-o.e);
      const lx = (px - o.a) * bc - (py - o.b) * bs, ly = (px - o.a) * bs + (py - o.b) * bc;
      const qx = Math.abs(lx) - o.c + o.f, qy = Math.abs(ly) - o.d + o.f;
      d = len(Math.max(qx, 0), Math.max(qy, 0)) + Math.min(Math.max(qx, qy), 0) - o.f; break;
    }
    case OP.Poly: {
      const p = o.pts, n = p.length / 2;
      let dd = (px - p[0]) ** 2 + (py - p[1]) ** 2, sgn = 1;
      for (let i = 0, j = n - 1; i < n; j = i, i++) {
        const vix = p[i * 2], viy = p[i * 2 + 1], ex = p[j * 2] - vix, ey = p[j * 2 + 1] - viy, wx = px - vix, wy = py - viy;
        const h = clamp01((wx * ex + wy * ey) / Math.max(1e-9, ex * ex + ey * ey));
        const bx = wx - ex * h, by = wy - ey * h;
        dd = Math.min(dd, bx * bx + by * by);
        const c1 = py >= viy, c2 = py < p[j * 2 + 1], c3 = ex * wy > ey * wx;
        if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) sgn = -sgn;
      }
      d = sgn * Math.sqrt(dd); break;
    }
    case OP.Arc: {
      const dx = px - o.a, dy = py - o.b, ang = Math.atan2(dy, dx), span = o.e - o.d;
      let rel = ang - o.d; rel -= Math.floor(rel / (2 * Math.PI)) * 2 * Math.PI;
      if (rel <= span) d = Math.abs(len(dx, dy) - o.c) - o.f;
      else {
        const e0x = o.a + Math.cos(o.d) * o.c, e0y = o.b + Math.sin(o.d) * o.c, e1x = o.a + Math.cos(o.e) * o.c, e1y = o.b + Math.sin(o.e) * o.c;
        d = Math.min(len(px - e0x, py - e0y), len(px - e1x, py - e1y)) - o.f;
      }
      break;
    }
    case OP.Ellipse: {
      const ec = Math.cos(-o.e), es = Math.sin(-o.e);
      const lx = (px - o.a) * ec - (py - o.b) * es, ly = (px - o.a) * es + (py - o.b) * ec;
      const k0 = len(lx / o.c, ly / o.d), k1 = len(lx / (o.c * o.c), ly / (o.d * o.d));
      d = Math.abs(k1 > 1e-6 ? k0 * (k0 - 1) / k1 : -Math.min(o.c, o.d)) - o.f; break;
    }
    default: d = 1e9;
  }
  if (o.sw > 0) d = Math.abs(d) - o.sw * 0.5;
  return d;
}

// ---- ShipStatusIcons.Plate / DrawGlyph -----------------------------------------------------------------------
function plate(cat) {
  const p = new Sdf();
  switch (cat) {
    case CAT.Combat: p.Box(0, 0, 0.66, 0.66, 45, 0.2); return [p, 0.5];
    case CAT.Work: p.Box(0, 0, 0.7, 0.7, 0, 0.24); return [p, 0.56];
    case CAT.Problem: p.Ngon(0, 0, 0.88, 6); return [p, 0.52];
    case CAT.Movement: p.Circle(0, 0, 0.86); return [p, 0.54];
    default: p.Circle(0, 0, 0.82); return [p, 0.5];
  }
}

function drawGlyph(s, g) {
  switch (s) {
    case 'Orbiting':
      g.Ellipse(0, 0, 0.95, 0.42, 20, 0.17); g.Cut().Circle(0, 0, 0.55);
      g.Add().Circle(0, 0, 0.36); g.Circle(0.78, 0, 0.17); break;
    case 'Holding':
      g.Box(-0.33, 0, 0.15, 0.62, 0, 0.06); g.Box(0.33, 0, 0.15, 0.62, 0, 0.06); break;
    case 'Idle':
      g.Poly(-0.55, 0.72, 0.55, 0.72, 0.1, 0, 0.55, -0.72, -0.55, -0.72, -0.1, 0);
      g.Box(0, 0.82, 0.68, 0.1, 0, 0.04); g.Box(0, -0.82, 0.68, 0.1, 0, 0.04); break;
    case 'Travelling':
      g.Seg(-0.55, 0, 0.3, 0, 0.26); g.Arrow(0.4, 0, 0, 0.55);
      g.Seg(-0.95, 0.45, -0.55, 0.45, 0.15); g.Seg(-0.95, -0.45, -0.55, -0.45, 0.15); break;
    case 'Charging':
      g.Poly(0.135, 0.71, -0.34, -0.04, -0.015, -0.04, -0.15, -0.71, 0.34, 0.09, 0.015, 0.09);
      g.Arc(0, 0, 0.9, 200, 450, 0.15); break;
    case 'JumpCharge':
      g.Arc(0, -0.35, 0.72, 20, 160, 0.2); g.Arrow(0.68, -0.1, -70, 0.36);
      g.Circle(-0.78, -0.72, 0.14); g.Circle(0.78, -0.72, 0.14); break;
    case 'Warp':
      g.Ellipse(0, 0, 0.92, 0.52, 0, 0.15); g.Poly(0.6, 0, -0.4, 0.32, -0.18, 0, -0.4, -0.32); break;
    case 'Hyperlane':
      g.Arc(0, -1.05, 1.2, 45, 135, 0.17); g.Circle(-0.85, -0.2, 0.26); g.Circle(0.85, -0.2, 0.26);
      g.Circle(0, 0.15, 0.17); break;
    case 'Wormhole':
      g.Arc(0, 0, 0.8, 30, 300, 0.17); g.Arc(0, 0, 0.48, 210, 480, 0.16); g.Circle(0, 0, 0.17); break;
    case 'Fling':
      g.Arc(-0.2, 0, 0.55, 90, 270, 0.2); g.Seg(-0.2, -0.55, 0.4, -0.55, 0.2);
      g.Arrow(0.4, -0.55, 0, 0.4); g.Circle(-0.2, 0, 0.17); break;
    case 'Fighting':
      g.Seg(-0.72, -0.72, 0.75, 0.75, 0.2); g.Seg(0.72, -0.72, -0.75, 0.75, 0.2);
      g.Seg(-0.66, -0.3, -0.3, -0.66, 0.2); g.Seg(0.66, -0.3, 0.3, -0.66, 0.2); break;
    case 'Retreating':
      g.Seg(0.05, 0.62, -0.5, 0, 0.24); g.Seg(-0.5, 0, 0.05, -0.62, 0.24);
      g.Seg(0.6, 0.62, 0.05, 0, 0.24); g.Seg(0.05, 0, 0.6, -0.62, 0.24); break;
    case 'Surveying':
      g.Circle(-0.6, -0.6, 0.18); g.Arc(-0.6, -0.6, 0.62, 5, 85, 0.17);
      g.Arc(-0.6, -0.6, 1.05, 8, 82, 0.17); g.Arc(-0.6, -0.6, 1.48, 12, 78, 0.17); break;
    case 'DeepSurvey':
      g.Circle(-0.15, 0.15, 0.5, 0.2); g.Seg(0.22, -0.22, 0.75, -0.75, 0.3); g.Circle(-0.15, 0.15, 0.14); break;
    case 'Studying':
      g.Box(0, 0.6, 0.17, 0.24); g.Poly(-0.17, 0.42, 0.17, 0.42, 0.7, -0.6, 0.62, -0.8, -0.62, -0.8, -0.7, -0.6);
      g.Box(0, 0.86, 0.32, 0.08, 0, 0.04); g.Cut().Circle(0.15, -0.48, 0.13); g.Circle(-0.18, -0.25, 0.09); break;
    case 'Constructing':
      g.Seg(-0.7, -0.7, 0.15, 0.15, 0.22); g.Box(0.32, 0.32, 0.5, 0.2, -45, 0.05); break;
    case 'Mining':
      g.Arc(0, -0.25, 0.92, 35, 145, 0.22); g.Seg(0, 0.67, 0, -0.9, 0.2); break;
    case 'Hauling':
      g.Box(-0.44, -0.44, 0.38, 0.38, 0, 0.07); g.Box(0.44, -0.44, 0.38, 0.38, 0, 0.07);
      g.Box(0, 0.4, 0.38, 0.38, 0, 0.07); break;
    case 'Colonising':
      g.Seg(-0.5, -0.78, -0.5, 0.88, 0.17); g.Poly(-0.42, 0.88, 0.78, 0.56, -0.42, 0.22);
      g.Box(-0.05, -0.84, 0.72, 0.1, 0, 0.05); break;
    case 'Repairing':
      g.Seg(-0.62, -0.62, 0.2, 0.2, 0.26); g.Circle(0.42, 0.42, 0.4); g.Circle(-0.66, -0.66, 0.18);
      g.Cut().Box(0.68, 0.68, 0.32, 0.15, 45); break;
    case 'Rearming':
      g.Box(-0.25, -0.22, 0.22, 0.48, 0, 0.04); g.Circle(-0.25, 0.26, 0.22); g.Box(-0.25, -0.76, 0.3, 0.08, 0, 0.03);
      g.Seg(0.55, 0.3, 0.55, -0.3, 0.2); g.Seg(0.25, 0, 0.85, 0, 0.2); break;
    case 'NeedsRepair':
      g.Poly(-0.72, 0.78, 0.72, 0.78, 0.72, 0.05, 0, -0.92, -0.72, 0.05);
      g.Cut().Seg(0.02, 0.82, -0.16, 0.28, 0.15); g.Seg(-0.16, 0.28, 0.16, -0.06, 0.15); g.Seg(0.16, -0.06, -0.04, -0.6, 0.15); break;
    case 'OutOfAmmo':
      g.Box(0, -0.22, 0.24, 0.5, 0, 0.04); g.Circle(0, 0.28, 0.24); g.Box(0, -0.78, 0.32, 0.08, 0, 0.03);
      g.Cut().Seg(-0.85, -0.85, 0.85, 0.85, 0.36); g.Add().Seg(-0.78, -0.78, 0.78, 0.78, 0.16); break;
    case 'Stranded':
      g.Circle(0, 0, 0.84, 0.16); g.Poly(0.48, 0, -0.4, 0.34, -0.18, 0, -0.4, -0.34);
      g.Cut().Seg(-0.7, 0.7, 0.7, -0.7, 0.34); g.Add().Seg(-0.62, 0.62, 0.62, -0.62, 0.16); break;
    case 'Ionized':
      g.Poly(0.18, 0.95, -0.45, -0.05, -0.02, -0.05, -0.2, -0.95, 0.45, 0.12, 0.02, 0.12);
      g.Cut().Seg(-0.85, 0.85, 0.85, -0.85, 0.34); g.Add().Seg(-0.78, 0.78, 0.78, -0.78, 0.16); break;
    case 'Custom':
      g.Poly(0, 0.95, 0.2, 0.2, 0.95, 0, 0.2, -0.2, 0, -0.95, -0.2, -0.2, -0.95, 0, -0.2, 0.2);
      g.Circle(0.62, 0.62, 0.13); break;
    case 'Standard':
      g.Box(-0.36, 0.36, 0.26, 0.26, 0, 0.06); g.Box(0.36, 0.36, 0.26, 0.26, 0, 0.06);
      g.Box(-0.36, -0.36, 0.26, 0.26, 0, 0.06); g.Box(0.36, -0.36, 0.26, 0.26, 0, 0.06); break;
    case 'Outdated':
      g.Seg(0, -0.72, 0, 0.1, 0.3); g.Arrow(0, 0.35, 90, 0.55); g.Box(0, -0.86, 0.55, 0.08, 0, 0.04); break;
    case 'Commander':
      g.Poly(-0.8, -0.5, 0.8, -0.5, 0.86, 0.42, 0.42, 0.02, 0, 0.58, -0.42, 0.02, -0.86, 0.42);
      g.Circle(-0.86, 0.52, 0.12); g.Circle(0, 0.7, 0.12); g.Circle(0.86, 0.52, 0.12);
      g.Box(0, -0.7, 0.8, 0.1, 0, 0.04); break;
    case 'Cloaked':
      g.Ellipse(0, 0, 0.88, 0.46, 0, 0.17); g.Circle(0, 0, 0.24);
      g.Cut().Seg(-0.8, -0.75, 0.8, 0.75, 0.34); g.Add().Seg(-0.72, -0.68, 0.72, 0.68, 0.15); break;
  }
}

// ---- ShipStatusIcons.Make (rows TOP-DOWN here; v is flipped so the art matches Unity's bottom-up rows) --------
function over(buf, i, c, a) {
  if (a <= 0) return; if (a > 1) a = 1;
  const da = buf[i + 3], oa = a + da * (1 - a); if (oa <= 0) return;
  const k = da * (1 - a);
  for (let q = 0; q < 3; q++) buf[i + q] = (c[q] * a + buf[i + q] * k) / oa;
  buf[i + 3] = oa;
}
const AA = (d, px) => clamp01(0.5 - d / px);
function make(state, cat, n) {
  const [pl, gs] = plate(cat);
  const glyph = new Sdf().At(0, 0, gs);
  drawGlyph(state, glyph);
  const base = CATCOL[cat], top = lerp3(base, WHITE, 0.2), bot = lerp3(base, BLACK, 0.3);
  const gCol = state === 'Commander' ? GOLD : cat === CAT.Problem ? DARKGLYPH : WHITE;
  const gOutline = cat !== CAT.Problem, px = 2 / n;
  const buf = new Float32Array(n * n * 4);
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    const u = (x + 0.5) * px - 1, v = 1 - (y + 0.5) * px, i = (y * n + x) * 4;
    const dp = pl.Sd(u, v);
    over(buf, i, OUTLINE, AA(dp - 0.1, px));
    over(buf, i, lerp3(bot, top, (v + 1) * 0.5), AA(dp, px));
    over(buf, i, WHITE, 0.2 * AA(Math.abs(dp + 0.07) - 0.025, px));
    const dg = glyph.Sd(u, v);
    if (gOutline) over(buf, i, OUTLINE, 0.85 * AA(dg - 0.075, px));
    over(buf, i, gCol, AA(dg, px));
  }
  return { n, buf };
}

// Box-filter downscale with premultiplied alpha (≈ what trilinear mips give at that size).
function down(img, m) {
  const { n, buf } = img, out = new Float32Array(m * m * 4), r = n / m;
  for (let y = 0; y < m; y++) for (let x = 0; x < m; x++) {
    let R = 0, G = 0, B = 0, A = 0, cnt = 0;
    for (let sy = Math.floor(y * r); sy < Math.ceil((y + 1) * r); sy++) for (let sx = Math.floor(x * r); sx < Math.ceil((x + 1) * r); sx++) {
      const wy = Math.min(sy + 1, (y + 1) * r) - Math.max(sy, y * r), wx = Math.min(sx + 1, (x + 1) * r) - Math.max(sx, x * r), w = wx * wy;
      const i = (sy * n + sx) * 4, a = buf[i + 3];
      R += buf[i] * a * w; G += buf[i + 1] * a * w; B += buf[i + 2] * a * w; A += a * w; cnt += w;
    }
    const o = (y * m + x) * 4;
    out[o + 3] = A / cnt;
    if (A > 0) { out[o] = R / A; out[o + 1] = G / A; out[o + 2] = B / A; }
  }
  return { n: m, buf: out };
}

// ---- sheet --------------------------------------------------------------------------------------------------
const BG = [14, 18, 28];
function blit(sheet, W2, img, x0, y0, scale) {
  const { n, buf } = img;
  for (let y = 0; y < n * scale; y++) for (let x = 0; x < n * scale; x++) {
    const si = (((y / scale) | 0) * n + ((x / scale) | 0)) * 4, di = ((y0 + y) * W2 + x0 + x) * 4, a = buf[si + 3];
    for (let c = 0; c < 3; c++) sheet[di + c] = Math.round(sheet[di + c] * (1 - a) + clamp01(buf[si + c]) * 255 * a);
  }
}
const FONT = {
  A: '010101111101101', B: '110101110101110', C: '011100100100011', D: '110101101101110', E: '111100110100111',
  F: '111100110100100', G: '011100101101011', H: '101101111101101', I: '111010010010111', J: '001001001101010',
  K: '101101110101101', L: '100100100100111', M: '101111111101101', N: '110101101101101', O: '010101101101010',
  P: '110101110100100', Q: '010101101110011', R: '110101110101101', S: '011100010001110', T: '111010010010010',
  U: '101101101101111', V: '101101101101010', W: '101101111111101', X: '101101010101101', Y: '101101010010010',
  Z: '111001010100111', 0: '111101101101111', 1: '010110010010111', 2: '110001010100111', 3: '110001010001110',
  4: '101101111001001', 5: '111100110001110', 6: '011100111101111', 7: '111001010010010', 8: '111101111101111',
  9: '111101111001110', ' ': '000000000000000', '+': '000010111010000', '-': '000000111000000',
};
function label(sheet, W2, x0, y0, text) {
  const k = 2; text = text.toUpperCase();
  for (let c = 0; c < text.length; c++) {
    const f = FONT[text[c]]; if (!f) continue;
    for (let r = 0; r < 5; r++) for (let q = 0; q < 3; q++) if (f[r * 3 + q] === '1')
      for (let dy = 0; dy < k; dy++) for (let dx = 0; dx < k; dx++) {
        const di = ((y0 + r * k + dy) * W2 + x0 + c * 4 * k + q * k + dx) * 4;
        sheet[di] = 225; sheet[di + 1] = 230; sheet[di + 2] = 240;
      }
  }
}

const S = 64, CELLW = 128 + 8 + 24 + 6 + 64 + 6 + 36 + 10, CELLH = 128 + 22, COLS = 4;
const rows = Math.ceil(STATES.length / COLS) + 1;
const W2 = COLS * CELLW, H2 = rows * CELLH + 10;
const sheet = Buffer.alloc(W2 * H2 * 4);
for (let i = 0; i < W2 * H2; i++) { sheet[i * 4] = BG[0]; sheet[i * 4 + 1] = BG[1]; sheet[i * 4 + 2] = BG[2]; sheet[i * 4 + 3] = 255; }
const cache = {};
const catOf = Object.fromEntries(STATES);
const icon = s => cache[s] || (cache[s] = make(s, catOf[s], S));
const badge = s => cache['b' + s] || (cache['b' + s] = make(s, catOf[s], 32));

STATES.forEach(([s], k) => {
  const x0 = (k % COLS) * CELLW + 6, y0 = Math.floor(k / COLS) * CELLH + 6;
  const big = icon(s);
  blit(sheet, W2, big, x0, y0, 2);
  let x = x0 + 128 + 8;
  blit(sheet, W2, down(big, 24), x, y0, 1);
  blit(sheet, W2, down(big, 16), x + 4, y0 + 30, 1);
  x += 24 + 6;
  blit(sheet, W2, down(big, 16), x, y0, 4);
  x += 64 + 6;
  blit(sheet, W2, down(badge(s), 9), x, y0, 4);
  label(sheet, W2, x0, y0 + 128 + 4, s);
});

// Billboards as drawn: a 16 px primary with two 9 px badges on its right edge (ShipStatusBillboards.Place).
const demos = [['Fighting', 'NeedsRepair', 'Commander'], ['Travelling', 'OutOfAmmo', 'Custom'], ['Warp', 'Outdated', null],
               ['Stranded', 'Ionized', null], ['Repairing', 'Commander', 'Cloaked'], ['Orbiting', 'NeedsRepair', null]];
const by = (rows - 1) * CELLH + 6;
demos.forEach(([s, b0, b1], k) => {
  const W = 16 + 1 + 9, H = 16, comp = { n: 28, buf: new Float32Array(28 * 28 * 4) };
  const put = (img, ox, oy) => { for (let y = 0; y < img.n; y++) for (let x = 0; x < img.n; x++) { const si = (y * img.n + x) * 4, di = ((oy + y) * 28 + ox + x) * 4; over(comp.buf, di, [img.buf[si], img.buf[si + 1], img.buf[si + 2]], img.buf[si + 3]); } };
  put(down(icon(s), 16), 2, 6);
  if (b0) put(down(badge(b0), 9), 2 + 16 + 1 - 4, 6 - 1);
  if (b1) put(down(badge(b1), 9), 2 + 16 + 1 - 4, 6 + 16 - 9 + 1);
  const x0 = 6 + k * (28 * 4 + 40);
  blit(sheet, W2, comp, x0, by, 1);
  blit(sheet, W2, comp, x0 + 34, by, 4);
  label(sheet, W2, x0, by + 28 * 4 + 4, s);
});

fs.mkdirSync(path.dirname(OUT), { recursive: true });
fs.writeFileSync(OUT, png(W2, H2, sheet));
console.log(`${STATES.length} icons -> ${OUT}`);

function crc32(b) {
  let c, crc = 0xffffffff;
  for (let n = 0; n < b.length; n++) { c = (crc ^ b[n]) & 0xff; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crc = (crc >>> 8) ^ c; }
  return (crc ^ 0xffffffff) >>> 0;
}
function png(w, h, rgba) {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (w * 4 + 1)] = 0; rgba.copy(raw, y * (w * 4 + 1) + 1, y * w * 4, (y + 1) * w * 4); }
  const chunk = (type, data) => { const l = Buffer.alloc(4); l.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const c = Buffer.alloc(4); c.writeUInt32BE(crc32(td)); return Buffer.concat([l, td, c]); };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 6;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}
