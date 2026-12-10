// Preview sheet for UI/TechIcons.cs — a line-for-line JS mirror of the C# icon generator, so the icons
// can be looked at on a machine with no Unity. Reads the tech list straight out of Systems/Tech.cs and
// Systems/TechContent.cs (literal T(...)/N(...) calls, plus the numbered loops expanded by hand below).
//
//   node tools/tech-icons-preview.mjs [out.png]
//
// KEEP IN STEP WITH TechIcons.cs: the theme rules, glyph shapes, colours and decoration rules are the same
// numbers in the same order. If you change one, change the other.
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const SYS = path.join(HERE, '..', 'Assets', 'Scripts', 'Systems');
const OUT = process.argv[2] || path.join(HERE, '..', 'Art', '_review', 'techicons.png');

// ------------------------------------------------------------------------------------------------
// Tech data
// ------------------------------------------------------------------------------------------------
function readTechs() {
  const techs = [];
  const add = (id, name, branch, tier, prereqs, pool) => techs.push({ id, name, branch, tier: +tier, prereqs, pool });
  const pre = s => !s || s === 'null' ? [] : [...s.matchAll(/"([^"]+)"/g)].map(m => m[1]);
  const a = fs.readFileSync(path.join(SYS, 'Tech.cs'), 'utf8');
  for (const m of a.matchAll(/T\("([^"]+)", "([^"]+)", TechBranch\.(\w+), (\d+), (\d+), (\d+), (null|new\[\] \{[^}]*\})/g))
    add(m[1], m[2], m[3], m[4], pre(m[7]), null);
  const b = fs.readFileSync(path.join(SYS, 'TechContent.cs'), 'utf8');
  for (const m of b.matchAll(/N\("([^"]+)", "([^"]+)", TechBranch\.(\w+), (\d+), (\d+), (null|new\[\] \{[^}]*\})/g)) {
    const rest = b.slice(m.index, b.indexOf('all.Add', m.index + 5) >>> 0);
    const ip = rest.match(/InPool\(ResearchPool\.(\w+)\)/);
    add(m[1], m[2], m[3], m[4], pre(m[6]), ip ? ip[1] : null);
  }
  const R = ['', 'I', 'II', 'III', 'IV', 'V'];
  for (let i = 1; i <= 4; i++) add('SO_CIVIC' + i, 'Power Transmission ' + R[i], 'Logistics', Math.min(3, 1 + (i >> 1)), [i === 1 ? 'SO_ROADS' : 'SO_CIVIC' + (i - 1)], null);
  for (let i = 1; i <= 3; i++) add('SO_LOGI' + i, 'Logistics Networks ' + R[i], 'Logistics', Math.min(3, i), [i === 1 ? 'SO_ROADS' : 'SO_LOGI' + (i - 1)], null);
  for (let i = 1; i <= 3; i++) add('EN_FLEET' + i, 'Fleet Logistics ' + R[i], 'Hulls', i, i === 1 ? ['EN_HULL2'] : ['EN_FLEET' + (i - 1), i === 2 ? 'EN_HULL4' : 'EN_HULL5'], null);
  for (let i = 1; i <= 4; i++) add('PH_SENS' + i, 'Sensors ' + R[i], 'Sensors', Math.min(3, i), i === 1 ? [] : ['PH_SENS' + (i - 1)], null);
  for (let i = 1; i <= 5; i++) add('SUP_REACH' + i, 'Support Reach ' + R[i], 'Industry', i === 1 ? 1 : i <= 3 ? 2 : 3, [i === 1 ? 'F1' : 'SUP_REACH' + (i - 1)], null);
  for (let i = 1; i <= 4; i++) add('SUP_YIELD' + i, 'Support Efficiency ' + R[i], 'Industry', i === 1 ? 1 : i === 2 ? 2 : 3, [i === 1 ? 'F1' : 'SUP_YIELD' + (i - 1)], null);
  for (const m of b.matchAll(/Hidden\(all, "([^"]+)", "([^"]+)", ResearchPool\.(\w+)/g)) add(m[1], m[2], 'Hidden', 3, [], m[3]);
  const seen = new Set();
  return techs.filter(t => !seen.has(t.id) && seen.add(t.id));
}

function poolOf(t) {
  if (t.pool) return t.pool;
  switch (t.branch) {
    case 'Foundations': return t.id === 'F2' || t.id === 'F3' ? 'Physics' : 'Engineering';
    case 'Science': case 'Exploration': case 'Ancients': case 'Propulsion': case 'Power': case 'Sensors': return 'Physics';
    case 'Expansion': case 'Doctrine': case 'Logistics': return 'Society';
    default: return 'Engineering';
  }
}

// ------------------------------------------------------------------------------------------------
// Themes (TechIcons.Rules / Fallback / Modifiers / GlyphHex) — same order as the C#.
// ------------------------------------------------------------------------------------------------
const RULES = [
  ['hangar', 'Hangar'], ['fleet logistics', 'Fleet'],
  ['armor', 'Armor'], ['armour', 'Armor'], ['plating', 'Armor'],
  ['point-defen', 'Reticle'], ['point defen', 'Reticle'], ['flak', 'Reticle'], ['tracking', 'Reticle'],
  ['shield', 'Shield'], ['deflector', 'Shield'],
  ['planetcracker', 'PlanetCrack'], ['bombard', 'PlanetCrack'],
  ['missile', 'Missile'], ['torpedo', 'Missile'], ['warhead', 'Missile'],
  ['laser', 'Beam'], ['ion cannon', 'Beam'],
  ['autocannon', 'Kinetic'], ['ballistic', 'Kinetic'], ['railgun', 'Kinetic'], ['penetrator', 'Kinetic'],
  ['hull', 'Hull'],
  ['thruster', 'Thruster'], ['rocket', 'Thruster'], [' drive', 'Thruster'],
  ['jump', 'Jump'], ['wormhole', 'Wormhole'], ['fling', 'Fling'], ['hyperlane', 'Lane'], ['warp', 'Warp'],
  ['transmission', 'Pylon'], ['switchyard', 'Pylon'],
  ['reactor', 'Reactor'], ['fission', 'Reactor'], ['fusion', 'Reactor'], ['zero point', 'Reactor'],
  ['survey drone', 'Drone'], ['sensor', 'Sensor'], ['scanner', 'Sensor'], ['array', 'Sensor'],
  ['geothermal', 'Flame'], ['support reach', 'Reach'], ['support efficiency', 'Chevrons'],
  ['irrigation', 'Droplet'], ['hydrosphere', 'Droplet'], ['comet', 'Comet'], ['desiccation', 'Desert'],
  ['climate', 'Thermometer'], ['ecopoiesis', 'Leaf'], ['ecoforming', 'Leaf'], ['life support', 'Leaf'],
  ['xeno-adapt', 'Helix'], ['cargo', 'Trade'], ['trade', 'Trade'], ['stellar', 'Sun'], ['solar', 'Mirror'], ['magnetospher', 'Magnet'],
  ['rotational', 'Rotation'], ['moon', 'Moon'], ['crust', 'Strata'], ['deep core', 'Strata'],
  ['shellworld', 'Shell'], ['atmospher', 'Planet'], ['remodel', 'Planet'], ['worldshaping', 'Planet'],
  ['doctrine', 'Banner'], ['mobilization', 'Banner'], ['unified theory', 'Banner'], ['frontier', 'Banner'], ['post-scarcity', 'Banner'],
  ['precursor', 'Rune'], ['xenoarch', 'Rune'], ['cloak', 'Cloak'],
  ['accelerator', 'Collider'], ['proving', 'Burst'],
  ['computing', 'Chip'], ['cognition', 'Chip'], ['think-tank', 'Chip'],
  ['exotic', 'Atom'], ['laborator', 'Flask'], ['research', 'Flask'], ['science', 'Flask'],
  ['mining', 'Pickaxe'], ['materials', 'Ingot'], ['refiner', 'Ingot'],
  ['damage control', 'Wrench'], ['repair', 'Wrench'],
  ['orbital construction', 'Station'], ['shipyard', 'Dock'], ['slipway', 'Dock'], ['drydock', 'Dock'], ['foundry', 'Dock'],
  ['construction', 'Gear'], ['factory', 'Gear'], ['fabricat', 'Gear'], ['assembly', 'Gear'],
  ['road', 'Road'], ['storage', 'Crate'],
  ['logistics', 'Network'], ['administration', 'Civic'], ['institute', 'Civic'], ['charter', 'City'], ['urban', 'City'],
  ['crystal', 'Crystal'], ['xeno', 'Helix'],
];
const FALLBACK = {
  Foundations: 'Ingot', Warfare: 'Kinetic', Science: 'Atom', Expansion: 'Planet', Exploration: 'Sensor',
  Industry: 'Gear', Doctrine: 'Banner', Ancients: 'Rune', Logistics: 'Network', Hulls: 'Hull', Weapons: 'Kinetic',
  Defense: 'Armor', Propulsion: 'Thruster', Power: 'Reactor', Sensors: 'Sensor', Hidden: 'Crystal',
};
const MODIFIERS = [
  ['antimatter', 'Atom'], ['fusion', 'Sun'], ['zero point', 'Wormhole'], ['zpe', 'Wormhole'], ['plasma', 'Flame'],
  ['quantum', 'Atom'], ['nano', 'Chip'], ['robotic', 'Chip'], ['crystal', 'Crystal'], ['living', 'Leaf'],
  ['lumen', 'Sun'], ['monolith', 'Strata'], ['xeno', 'Helix'], ['gravit', 'Moon'], ['reactive', 'Burst'],
  ['ablative', 'Flame'], ['spaced', 'Strata'], ['shaped', 'Burst'], ['focused', 'Reticle'], ['harmonic', 'Sensor'],
  ['parallel', 'Fleet'], ['distributed', 'Network'], ['modular', 'Chip'], ['autonomous', 'Chip'], ['electro', 'Reactor'],
  ['nuclear', 'Atom'], ['ion', 'Beam'], ['self-sufficient', 'Leaf'], ['long-range', 'Sensor'], ['improved', 'Chevrons'],
];
const GLYPH_HEX = {
  Kinetic: 'F2C14E', Missile: 'FF6B4A', Beam: 'FF5C9A', PlanetCrack: 'FF7A4A',
  Shield: '4DE3FF', Armor: 'B8C9DA', Reticle: 'FFD84A',
  Hull: '9CD3FF', Fleet: '9CD3FF', Hangar: '9CD3FF',
  Thruster: 'FF9B3D', Warp: 'B58CFF', Jump: 'B58CFF', Wormhole: 'B58CFF', Fling: 'B58CFF', Lane: 'B58CFF',
  Reactor: 'FFE04A', Pylon: 'F2C23A', Flame: 'FF7F3A',
  Sensor: '5CE6C8', Drone: '5CE6C8', Atom: 'C9A2FF', Flask: 'C9A2FF', Chip: '7FE3FF', Collider: 'C9A2FF', Burst: 'FFB04A',
  Pickaxe: 'D7A46A', Ingot: 'C8D2DC', Gear: 'FF9A4A', Dock: 'FFB86A', Station: '9CD3FF', Wrench: 'D0DAE4',
  Reach: 'FFC35A', Chevrons: 'FFC35A',
  Network: '6EE29A', Road: '9EDB7A', Crate: 'D3A066', Trade: 'FFD27A', Civic: 'FFA6CF', City: 'FFA6CF',
  Planet: '74DB5A', Droplet: '52B8FF', Leaf: '7EE05A', Thermometer: 'FF8A6A', Sun: 'FFD24A', Magnet: '7FB8FF',
  Rotation: '8FD8FF', Moon: 'D8DEE8', Strata: 'D2A070', Comet: '9FE8FF', Shell: 'A8C8FF', Mirror: 'FFE58A',
  Desert: 'E8B070', Helix: '8AF0B0', Banner: 'FF6A6A', Rune: 'EACB6E', Cloak: 'B07CFF', Crystal: 'D98CFF',
};
const POOL_HEX = { Physics: '5AB4FF', Society: '5AD88C', Engineering: 'FFAA4D' };

function glyphOf(t) {
  const n = t.name.toLowerCase();
  for (const [k, g] of RULES) if (n.includes(k)) return g;
  return FALLBACK[t.branch] || 'Atom';
}
function modifierOf(t, g) {
  const n = ' ' + t.name.toLowerCase();
  for (const [k, m] of MODIFIERS) if (m !== g && n.includes(k === 'ion' ? ' ion' : k)) return m;
  return null;
}

// ------------------------------------------------------------------------------------------------
// Tree facts: depth, chain level, badge.
// ------------------------------------------------------------------------------------------------
function analyse(techs) {
  const byId = new Map(techs.map(t => [t.id, t]));
  const depth = new Map(), level = new Map();
  const D = (t, guard = 0) => {
    if (depth.has(t.id)) return depth.get(t.id);
    let d = 1;
    if (guard < 40) for (const p of t.prereqs) { const pt = byId.get(p); if (pt) d = Math.max(d, D(pt, guard + 1) + 1); }
    depth.set(t.id, d); return d;
  };
  const L = (t, guard = 0) => {
    if (level.has(t.id)) return level.get(t.id);
    let l = romanSuffix(t.name);
    if (l === 0) {
      l = 1;
      const g = glyphOf(t);
      if (guard < 40) for (const p of t.prereqs) { const pt = byId.get(p); if (pt && glyphOf(pt) === g) l = Math.max(l, L(pt, guard + 1) + 1); }
    }
    level.set(t.id, l); return l;
  };
  for (const t of techs) {
    t.glyph = glyphOf(t); t.depth = D(t); t.level = L(t); t.poolName = poolOf(t);
    t.badge = null;
    for (const p of t.prereqs) { const pt = byId.get(p); if (pt && glyphOf(pt) !== t.glyph) { t.badge = glyphOf(pt); break; } }
    if (!t.badge) t.badge = modifierOf(t, t.glyph);
  }
}
function romanSuffix(name) {
  const m = name.match(/ (I|II|III|IV|V|VI)$/);
  return m ? ['', 'I', 'II', 'III', 'IV', 'V', 'VI'].indexOf(m[1]) : 0;
}

// ------------------------------------------------------------------------------------------------
// SDF shape builder (TechIcons.Shape) — ops in icon space (-1..1, y up).
// ------------------------------------------------------------------------------------------------
const OP = { Circle: 0, Seg: 1, Box: 2, Poly: 3, Arc: 4, Ellipse: 5 };
const MODE = { Add: 0, Cut: 1, Clip: 2 };
class Shape {
  constructor() { this.ops = []; this.ox = 0; this.oy = 0; this.s = 1; this.c = 1; this.sn = 0; this.mode = MODE.Add; }
  at(ox, oy, s, rotDeg = 0) { this.ox = ox; this.oy = oy; this.s = s; const r = rotDeg * Math.PI / 180; this.c = Math.cos(r); this.sn = Math.sin(r); return this; }
  X(x, y) { return this.ox + (x * this.c - y * this.sn) * this.s; }
  Y(x, y) { return this.oy + (x * this.sn + y * this.c) * this.s; }
  rot() { return Math.atan2(this.sn, this.c); }
  push(o) { o.mode = this.mode; this.ops.push(o); return this; }
  add() { this.mode = MODE.Add; return this; }
  cut() { this.mode = MODE.Cut; return this; }
  circle(x, y, r, sw = 0) { return this.push({ t: OP.Circle, a: this.X(x, y), b: this.Y(x, y), c: r * this.s, sw: sw * this.s }); }
  seg(x0, y0, x1, y1, w) { return this.push({ t: OP.Seg, a: this.X(x0, y0), b: this.Y(x0, y0), c: this.X(x1, y1), d: this.Y(x1, y1), e: w * 0.5 * this.s, sw: 0 }); }
  box(x, y, hw, hh, rotDeg = 0, rad = 0, sw = 0) {
    return this.push({ t: OP.Box, a: this.X(x, y), b: this.Y(x, y), c: hw * this.s, d: hh * this.s, e: rotDeg * Math.PI / 180 + this.rot(), f: rad * this.s, sw: sw * this.s });
  }
  poly(pts, sw = 0) {
    const p = [];
    for (let i = 0; i < pts.length; i += 2) p.push(this.X(pts[i], pts[i + 1]), this.Y(pts[i], pts[i + 1]));
    return this.push({ t: OP.Poly, pts: p, sw: sw * this.s });
  }
  ngon(x, y, r, n, rotDeg = 0, sw = 0) {
    const p = [];
    for (let i = 0; i < n; i++) { const a = (rotDeg + 90 + i * 360 / n) * Math.PI / 180; p.push(x + Math.cos(a) * r, y + Math.sin(a) * r); }
    return this.poly(p, sw);
  }
  // Stroked arc from a0 to a1 degrees (counter-clockwise), centre x,y radius r, width w.
  arc(x, y, r, a0, a1, w) {
    const rr = this.rot() * 180 / Math.PI;
    return this.push({ t: OP.Arc, a: this.X(x, y), b: this.Y(x, y), c: r * this.s, d: (a0 + rr) * Math.PI / 180, e: (a1 + rr) * Math.PI / 180, f: w * 0.5 * this.s, sw: 0 });
  }
  ellipse(x, y, ra, rb, rotDeg, w) {
    return this.push({ t: OP.Ellipse, a: this.X(x, y), b: this.Y(x, y), c: ra * this.s, d: rb * this.s, e: rotDeg * Math.PI / 180 + this.rot(), f: w * 0.5 * this.s, sw: 0 });
  }
  arrowHead(x, y, dirDeg, size) {
    const a = dirDeg * Math.PI / 180, cx = Math.cos(a), sy = Math.sin(a);
    return this.poly([x + cx * size, y + sy * size, x - cx * size * 0.6 - sy * size * 0.8, y - sy * size * 0.6 + cx * size * 0.8,
      x - cx * size * 0.6 + sy * size * 0.8, y - sy * size * 0.6 - cx * size * 0.8]);
  }
}

function sdOp(o, px, py) {
  let d;
  switch (o.t) {
    case OP.Circle: d = Math.hypot(px - o.a, py - o.b) - o.c; break;
    case OP.Seg: {
      const bax = o.c - o.a, bay = o.d - o.b, pax = px - o.a, pay = py - o.b;
      const h = Math.max(0, Math.min(1, (pax * bax + pay * bay) / Math.max(1e-6, bax * bax + bay * bay)));
      d = Math.hypot(pax - bax * h, pay - bay * h) - o.e; break;
    }
    case OP.Box: {
      const cs = Math.cos(-o.e), sn = Math.sin(-o.e);
      const lx = (px - o.a) * cs - (py - o.b) * sn, ly = (px - o.a) * sn + (py - o.b) * cs;
      const qx = Math.abs(lx) - o.c + o.f, qy = Math.abs(ly) - o.d + o.f;
      d = Math.hypot(Math.max(qx, 0), Math.max(qy, 0)) + Math.min(Math.max(qx, qy), 0) - o.f; break;
    }
    case OP.Poly: {
      const v = o.pts, n = v.length / 2;
      let dd = (px - v[0]) ** 2 + (py - v[1]) ** 2, s = 1;
      for (let i = 0, j = n - 1; i < n; j = i, i++) {
        const ex = v[j * 2] - v[i * 2], ey = v[j * 2 + 1] - v[i * 2 + 1];
        const wx = px - v[i * 2], wy = py - v[i * 2 + 1];
        const h = Math.max(0, Math.min(1, (wx * ex + wy * ey) / Math.max(1e-9, ex * ex + ey * ey)));
        const bx = wx - ex * h, by = wy - ey * h;
        dd = Math.min(dd, bx * bx + by * by);
        const c1 = py >= v[i * 2 + 1], c2 = py < v[j * 2 + 1], c3 = ex * wy > ey * wx;
        if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
      }
      d = s * Math.sqrt(dd); break;
    }
    case OP.Arc: {
      const dx = px - o.a, dy = py - o.b;
      let ang = Math.atan2(dy, dx);
      const span = o.e - o.d;
      let rel = ang - o.d; rel -= Math.floor(rel / (2 * Math.PI)) * 2 * Math.PI;
      if (rel <= span) d = Math.abs(Math.hypot(dx, dy) - o.c) - o.f;
      else {
        const e0x = o.a + Math.cos(o.d) * o.c, e0y = o.b + Math.sin(o.d) * o.c;
        const e1x = o.a + Math.cos(o.e) * o.c, e1y = o.b + Math.sin(o.e) * o.c;
        d = Math.min(Math.hypot(px - e0x, py - e0y), Math.hypot(px - e1x, py - e1y)) - o.f;
      }
      break;
    }
    case OP.Ellipse: {
      const cs = Math.cos(-o.e), sn = Math.sin(-o.e);
      const lx = (px - o.a) * cs - (py - o.b) * sn, ly = (px - o.a) * sn + (py - o.b) * cs;
      const k0 = Math.hypot(lx / o.c, ly / o.d), k1 = Math.hypot(lx / (o.c * o.c), ly / (o.d * o.d));
      d = Math.abs(k1 > 1e-6 ? k0 * (k0 - 1) / k1 : -Math.min(o.c, o.d)) - o.f; break;
    }
  }
  if (o.sw > 0) d = Math.abs(d) - o.sw * 0.5;
  return d;
}
function sdShape(sh, px, py) {
  let d = 1e9;
  for (const o of sh.ops) {
    const di = sdOp(o, px, py);
    if (o.mode === MODE.Add) d = Math.min(d, di);
    else if (o.mode === MODE.Cut) d = Math.max(d, -di);
    else d = Math.max(d, di);
  }
  return d;
}

// ------------------------------------------------------------------------------------------------
// Glyphs (TechIcons.DrawGlyph). Glyph-local box -1..1; W = the one stroke weight.
// ------------------------------------------------------------------------------------------------
const W = 0.17;
function drawGlyph(g, s, acc, level) {
  switch (g) {
    case 'Kinetic': {
      // two shells side by side, tilted; casing bands cut out
      for (const ox of [-0.32, 0.32]) {
        s.poly([ox - 0.2, -0.7, ox + 0.2, -0.7, ox + 0.2, 0.2, ox + 0.1, 0.5, ox, 0.68, ox - 0.1, 0.5, ox - 0.2, 0.2]);
        s.cut().box(ox, -0.42, 0.3, 0.045).add();
      }
      break;
    }
    case 'Missile': {
      s.poly([-0.17, -0.45, 0.17, -0.45, 0.17, 0.4, 0, 0.82, -0.17, 0.4]);
      s.poly([-0.17, -0.05, -0.45, -0.5, -0.45, -0.68, -0.17, -0.45]);
      s.poly([0.17, -0.05, 0.45, -0.5, 0.45, -0.68, 0.17, -0.45]);
      acc.poly([-0.12, -0.55, 0.12, -0.55, 0, -0.95]);
      break;
    }
    case 'Beam': {
      s.circle(-0.52, -0.52, 0.3);
      s.cut().circle(-0.52, -0.52, 0.13).add();
      acc.seg(-0.35, -0.35, 0.62, 0.62, 0.16);
      acc.seg(0.62, 0.3, 0.62, 0.94, 0.09); acc.seg(0.3, 0.62, 0.94, 0.62, 0.09);
      break;
    }
    case 'PlanetCrack': {
      s.circle(0, -0.05, 0.72);
      s.cut().poly([-0.1, 0.75, 0.12, 0.3, -0.08, 0.05, 0.18, -0.3, 0.02, -0.8, 0.0, -0.3, -0.22, -0.02, -0.02, 0.3]).add();
      acc.seg(0.45, 0.75, 0.85, 0.95, 0.1); acc.seg(0.62, 0.55, 0.95, 0.6, 0.1);
      break;
    }
    case 'Shield': {
      s.arc(0, -0.35, 0.95, 15, 165, W);
      s.arc(0, -0.35, 0.6, 20, 160, W);
      acc.arc(0, -0.35, 0.26, 0, 180, W);
      s.seg(-0.85, -0.45, 0.85, -0.45, W);
      break;
    }
    case 'Armor': {
      const pts = [-0.68, 0.72, 0, 0.88, 0.68, 0.72, 0.62, 0.0, 0, -0.85, -0.62, 0.0];
      s.poly(pts);
      s.cut().poly(pts.map((v, i) => v * 0.68 + (i % 2 ? 0.02 : 0)), 0.09).add();
      acc.poly([-0.3, 0.32, 0, 0.12, 0.3, 0.32, 0.3, 0.12, 0, -0.1, -0.3, 0.12]);
      break;
    }
    case 'Reticle': {
      s.circle(0, 0, 0.62, W);
      for (let i = 0; i < 4; i++) { const a = i * Math.PI / 2; s.seg(Math.cos(a) * 0.35, Math.sin(a) * 0.35, Math.cos(a) * 0.95, Math.sin(a) * 0.95, W); }
      acc.circle(0, 0, 0.14);
      break;
    }
    case 'Hull': {
      const k = 1 + Math.min(level - 1, 6) * 0.04;
      s.poly([0, 0.9 * k, 0.3, 0.1, 0.7, -0.38, 0.7, -0.62, 0.22, -0.48, 0, -0.75, -0.22, -0.48, -0.7, -0.62, -0.7, -0.38, -0.3, 0.1]);
      acc.poly([0, 0.5, 0.11, 0.18, 0, 0.08, -0.11, 0.18]);
      if (level >= 4) { s.seg(-0.45, -0.3, -0.45, 0.15, 0.09); s.seg(0.45, -0.3, 0.45, 0.15, 0.09); }
      break;
    }
    case 'Fleet': {
      const one = (x, y, k) => s.poly([x, y + 0.42 * k, x + 0.3 * k, y - 0.3 * k, x, y - 0.15 * k, x - 0.3 * k, y - 0.3 * k]);
      one(0, 0.35, 1.05); one(-0.55, -0.35, 0.85); one(0.55, -0.35, 0.85);
      break;
    }
    case 'Hangar': {
      s.box(0, -0.25, 0.8, 0.5, 0, 0.12, W);
      s.cut().box(0, 0.25, 0.48, 0.3).add();
      acc.poly([0, 0.8, 0.26, 0.2, 0, 0.32, -0.26, 0.2]);
      s.seg(-0.45, -0.45, 0.45, -0.45, 0.09);
      break;
    }
    case 'Thruster': {
      s.box(0, 0.64, 0.24, 0.2, 0, 0.05);
      s.poly([-0.15, 0.46, 0.15, 0.46, 0.52, -0.06, -0.52, -0.06]);
      acc.poly([-0.42, -0.16, 0.42, -0.16, 0.34, -0.5, 0.16, -0.42, 0, -0.96, -0.16, -0.42, -0.34, -0.5]);
      break;
    }
    case 'Warp': {
      s.arc(0, 0, 0.75, 40, 320, W);
      s.arc(0, 0, 0.42, 220, 500, W);
      s.arrowHead(Math.cos(40 * Math.PI / 180) * 0.75, Math.sin(40 * Math.PI / 180) * 0.75, 130, 0.26);
      acc.circle(0, 0, 0.14);
      break;
    }
    case 'Jump': {
      s.arc(0, -0.35, 0.68, 15, 165, W);
      s.arrowHead(Math.cos(15 * Math.PI / 180) * 0.68, -0.35 + Math.sin(15 * Math.PI / 180) * 0.68, -80, 0.26);
      acc.circle(-0.68, -0.55, 0.17); acc.circle(0.68, -0.72, 0.1);
      s.seg(-0.95, -0.85, 0.95, -0.85, 0.08);
      break;
    }
    case 'Wormhole': {
      s.circle(0, 0, 0.82, W * 0.8);
      s.circle(0.08, 0.04, 0.55, W * 0.8);
      s.circle(0.15, 0.08, 0.3, W * 0.8);
      acc.circle(0.2, 0.1, 0.1);
      break;
    }
    case 'Fling': {
      acc.circle(-0.55, -0.55, 0.22);
      s.arc(0.25, -0.75, 0.8, 95, 175, W);
      s.arc(-0.75, 0.25, 0.8, -85, -5, W);
      s.arrowHead(0.62, 0.62, 45, 0.3);
      break;
    }
    case 'Lane': {
      s.arc(-1.4, -0.1, 1.3, -40, 40, W);
      s.arc(-1.9, -0.1, 1.3, -38, 38, W * 0.7);
      acc.circle(-0.1, -0.1, 0.16); acc.circle(-0.38, 0.62, 0.11); acc.circle(-0.38, -0.82, 0.11);
      s.arrowHead(0.55, -0.1, 0, 0.28);
      break;
    }
    case 'Reactor': {
      s.ngon(0, 0, 0.82, 6, 0, W);
      acc.poly([0.12, 0.62, -0.32, -0.05, -0.04, -0.05, -0.14, -0.62, 0.32, 0.08, 0.04, 0.08]);
      break;
    }
    case 'Pylon': {
      s.seg(-0.38, -0.85, 0, 0.8, W); s.seg(0.38, -0.85, 0, 0.8, W);
      s.seg(-0.68, 0.38, 0.68, 0.38, W); s.seg(-0.42, -0.05, 0.42, -0.05, W * 0.8);
      acc.circle(-0.68, 0.26, 0.09); acc.circle(0.68, 0.26, 0.09);
      break;
    }
    case 'Flame': {
      s.poly([0, 0.85, 0.35, 0.3, 0.45, -0.1, 0.32, -0.42, 0, -0.55, -0.32, -0.42, -0.45, -0.1, -0.3, 0.2, -0.12, 0.05, -0.1, 0.45]);
      acc.poly([0.02, 0.25, 0.18, -0.08, 0.12, -0.32, 0, -0.4, -0.12, -0.32, -0.16, -0.1]);
      s.seg(-0.85, -0.78, 0.85, -0.78, W);
      break;
    }
    case 'Sensor': {
      acc.circle(-0.6, -0.6, 0.16);
      s.arc(-0.6, -0.6, 0.55, 0, 90, W);
      s.arc(-0.6, -0.6, 0.95, 0, 90, W);
      s.arc(-0.6, -0.6, 1.35, 5, 85, W);
      break;
    }
    case 'Drone': {
      s.box(0, 0, 0.22, 0.22, 45, 0.05);
      for (const [x, y] of [[-0.55, 0.55], [0.55, 0.55], [-0.55, -0.55], [0.55, -0.55]]) { s.seg(0, 0, x, y, 0.1); s.circle(x, y, 0.26, 0.09); }
      acc.circle(0, 0, 0.08);
      break;
    }
    case 'Atom': {
      acc.circle(0, 0, 0.17);
      s.ellipse(0, 0, 0.88, 0.32, 0, W * 0.75);
      s.ellipse(0, 0, 0.88, 0.32, 60, W * 0.75);
      s.ellipse(0, 0, 0.88, 0.32, 120, W * 0.75);
      break;
    }
    case 'Flask': {
      s.poly([-0.17, 0.62, 0.17, 0.62, 0.17, 0.22, 0.62, -0.68, -0.62, -0.68, -0.17, 0.22], W * 0.85);
      s.seg(-0.3, 0.72, 0.3, 0.72, W);
      acc.poly([-0.42, -0.3, 0.42, -0.3, 0.55, -0.58, -0.55, -0.58]);
      break;
    }
    case 'Chip': {
      s.box(0, 0, 0.5, 0.5, 0, 0.08);
      s.cut().box(0, 0, 0.28, 0.28, 0, 0.04, 0.08).add();
      for (let i = -1; i <= 1; i++) {
        const o = i * 0.28;
        s.seg(o, 0.5, o, 0.85, 0.1); s.seg(o, -0.5, o, -0.85, 0.1);
        s.seg(0.5, o, 0.85, o, 0.1); s.seg(-0.5, o, -0.85, o, 0.1);
      }
      acc.box(0, 0, 0.12, 0.12);
      break;
    }
    case 'Collider': {
      s.circle(0, 0, 0.68, W);
      acc.circle(0.68 * Math.cos(0.6), 0.68 * Math.sin(0.6), 0.16);
      acc.circle(-0.68 * Math.cos(0.6), -0.68 * Math.sin(0.6), 0.16);
      s.seg(-0.95, -0.2, -0.45, -0.2, 0.09); s.seg(0.45, 0.2, 0.95, 0.2, 0.09);
      acc.circle(0, 0, 0.1);
      break;
    }
    case 'Burst': {
      const p = [];
      for (let i = 0; i < 16; i++) { const a = i * Math.PI / 8 + 0.2, r = i % 2 ? 0.42 : 0.9; p.push(Math.cos(a) * r, Math.sin(a) * r); }
      s.poly(p);
      s.cut().circle(0, 0, 0.26).add();
      acc.circle(0, 0, 0.16);
      break;
    }
    case 'Pickaxe': {
      s.seg(-0.6, -0.75, 0.4, 0.45, W);
      s.poly([-0.55, 0.38, -0.1, 0.72, 0.35, 0.78, 0.82, 0.6, 1.0, 0.12, 0.75, 0.46, 0.35, 0.56, -0.08, 0.52]);
      acc.circle(0.4, 0.45, 0.12);
      break;
    }
    case 'Ingot': {
      const bar = (x, y) => s.poly([x - 0.42, y - 0.18, x + 0.42, y - 0.18, x + 0.3, y + 0.18, x - 0.3, y + 0.18]);
      bar(-0.45, -0.55); bar(0.45, -0.55); bar(0, -0.08);
      acc.poly([-0.3, 0.42, 0.3, 0.42, 0.22, 0.68, -0.22, 0.68]);
      break;
    }
    case 'Gear': {
      s.circle(0, 0, 0.55);
      for (let i = 0; i < 8; i++) { const a = i * 45; const r = a * Math.PI / 180; s.box(Math.cos(r) * 0.66, Math.sin(r) * 0.66, 0.16, 0.13, a, 0.03); }
      s.cut().circle(0, 0, 0.24).add();
      acc.circle(0, 0, 0.11);
      break;
    }
    case 'Dock': {
      s.seg(-0.78, 0.7, -0.78, -0.65, W); s.seg(-0.78, -0.65, 0.78, -0.65, W); s.seg(0.78, -0.65, 0.78, 0.7, W);
      s.seg(-0.95, 0.7, -0.45, 0.7, W * 0.8); s.seg(0.95, 0.7, 0.45, 0.7, W * 0.8);
      acc.poly([0, 0.55, 0.3, -0.05, 0.3, -0.4, 0, -0.28, -0.3, -0.4, -0.3, -0.05]);
      break;
    }
    case 'Station': {
      s.circle(0, 0, 0.72, W);
      for (let i = 0; i < 4; i++) { const a = i * Math.PI / 2 + Math.PI / 4; s.seg(Math.cos(a) * 0.2, Math.sin(a) * 0.2, Math.cos(a) * 0.72, Math.sin(a) * 0.72, 0.1); }
      acc.circle(0, 0, 0.24);
      for (let i = 0; i < 4; i++) { const a = i * Math.PI / 2; s.box(Math.cos(a) * 0.72, Math.sin(a) * 0.72, 0.13, 0.13, i * 90 + 45, 0.02); }
      break;
    }
    case 'Wrench': {
      s.seg(-0.68, -0.68, 0.2, 0.2, 0.27);
      s.circle(0.38, 0.38, 0.44);
      s.cut().box(0.64, 0.64, 0.16, 0.4, 45).add();
      acc.circle(-0.6, -0.6, 0.08);
      break;
    }
    case 'Reach': {
      acc.box(0, 0, 0.18, 0.18, 0, 0.03);
      s.box(0, 0, 0.5, 0.5, 0, 0.05, 0.11);
      s.box(0, 0, 0.84, 0.84, 0, 0.08, 0.09);
      s.cut().box(0, 0, 0.12, 1.0).box(0, 0, 1.0, 0.12).add();
      break;
    }
    case 'Chevrons': {
      for (let i = 0; i < 3; i++) { const y = -0.62 + i * 0.5; (i === 2 ? acc : s).poly([-0.7, y - 0.12, 0, y + 0.45, 0.7, y - 0.12, 0.7, y - 0.4, 0, y + 0.15, -0.7, y - 0.4]); }
      break;
    }
    case 'Network': {
      const P = [[0, 0.68], [-0.66, -0.5], [0.66, -0.5]];
      for (let i = 0; i < 3; i++) s.seg(P[i][0], P[i][1], P[(i + 1) % 3][0], P[(i + 1) % 3][1], 0.11);
      for (const [x, y] of P) s.circle(x, y, 0.25);
      acc.circle(0, -0.1, 0.17);
      s.seg(0, -0.1, 0, 0.68, 0.08);
      break;
    }
    case 'Road': {
      s.poly([-0.85, -0.85, -0.42, -0.85, -0.08, 0.85, -0.2, 0.85]);
      s.poly([0.85, -0.85, 0.42, -0.85, 0.08, 0.85, 0.2, 0.85]);
      acc.box(0, -0.6, 0.06, 0.16); acc.box(0, -0.08, 0.05, 0.12); acc.box(0, 0.36, 0.04, 0.08);
      break;
    }
    case 'Crate': {
      s.box(0, -0.05, 0.72, 0.68, 0, 0.06);
      s.cut().box(0, -0.05, 0.5, 0.46, 0, 0.02).add();
      acc.seg(-0.4, -0.42, 0.4, 0.32, 0.13); acc.seg(-0.4, 0.32, 0.4, -0.42, 0.13);
      break;
    }
    case 'Trade': {
      s.seg(-0.75, 0.32, 0.42, 0.32, W); s.arrowHead(0.6, 0.32, 0, 0.3);
      acc.seg(0.75, -0.32, -0.42, -0.32, W); acc.arrowHead(-0.6, -0.32, 180, 0.3);
      break;
    }
    case 'Civic': {
      s.poly([-0.88, 0.3, 0.88, 0.3, 0, 0.85]);
      s.box(0, -0.75, 0.88, 0.1);
      for (let i = -1; i <= 1; i += 2) for (const x of [0.25, 0.62]) s.box(i * x, -0.22, 0.09, 0.43);
      acc.circle(0, 0.5, 0.1);
      break;
    }
    case 'City': {
      s.box(-0.55, -0.35, 0.22, 0.5); s.box(0, -0.1, 0.22, 0.75); s.box(0.55, -0.45, 0.22, 0.4);
      s.seg(0, 0.65, 0, 0.95, 0.07);
      s.seg(-0.95, -0.85, 0.95, -0.85, 0.1);
      for (const y of [0.3, 0.0, -0.3]) acc.box(0, y, 0.08, 0.06);
      break;
    }
    case 'Planet': {
      s.circle(0, 0.02, 0.6);
      s.cut().box(0.15, 0.26, 0.6, 0.05, -18).add();
      s.cut().ellipse(0, 0, 0.98, 0.28, -18, 0.24).add();
      acc.ellipse(0, 0, 0.98, 0.28, -18, 0.09);
      break;
    }
    case 'Droplet': {
      s.circle(0, -0.25, 0.52);
      s.poly([-0.45, -0.02, 0.45, -0.02, 0, 0.88]);
      acc.arc(0, -0.25, 0.32, 200, 260, 0.1);
      break;
    }
    case 'Leaf': {
      leaf(s); leafVein(acc);
      break;
    }
    case 'Helix': {
      for (let i = 0; i < 8; i++) {
        const y0 = -0.85 + i * 0.2125, y1 = y0 + 0.2125;
        const x0 = Math.sin(y0 * 3.3) * 0.42, x1 = Math.sin(y1 * 3.3) * 0.42;
        s.seg(x0, y0, x1, y1, 0.14); s.seg(-x0, y0, -x1, y1, 0.14);
        if (i % 2 === 1) acc.seg(-x1 * 0.8, y1, x1 * 0.8, y1, 0.08);
      }
      break;
    }
    case 'Thermometer': {
      s.seg(0, -0.4, 0, 0.72, 0.36);
      s.circle(0, -0.55, 0.34);
      s.cut().seg(0, -0.4, 0, 0.72, 0.16).add();
      acc.circle(0, -0.55, 0.2); acc.seg(0, -0.5, 0, 0.25, 0.12);
      for (const y of [0.55, 0.3, 0.05]) s.seg(0.28, y, 0.5, y, 0.07);
      break;
    }
    case 'Sun': {
      acc.circle(0, 0, 0.4);
      for (let i = 0; i < 8; i++) { const a = i * Math.PI / 4; s.seg(Math.cos(a) * 0.58, Math.sin(a) * 0.58, Math.cos(a) * 0.9, Math.sin(a) * 0.9, W * 0.9); }
      break;
    }
    case 'Magnet': {
      acc.circle(0, 0, 0.3);
      s.arc(0.0, 0, 0.62, -55, 55, W * 0.8); s.arc(0.0, 0, 0.62, 125, 235, W * 0.8);
      s.arc(0.0, 0, 0.9, -40, 40, W * 0.8); s.arc(0.0, 0, 0.9, 140, 220, W * 0.8);
      break;
    }
    case 'Rotation': {
      s.arc(0, 0, 0.68, 60, 330, W);
      s.arrowHead(Math.cos(60 * Math.PI / 180) * 0.68, Math.sin(60 * Math.PI / 180) * 0.68, 150, 0.3);
      acc.circle(0, 0, 0.22);
      break;
    }
    case 'Moon': {
      s.circle(0, 0, 0.75);
      s.cut().circle(0.38, 0.25, 0.62).add();
      acc.circle(0.5, 0.42, 0.12);
      break;
    }
    case 'Strata': {
      s.box(0, 0.5, 0.85, 0.12, 0, 0.04); s.box(0, 0.05, 0.85, 0.12, 0, 0.04); s.box(0, -0.4, 0.85, 0.12, 0, 0.04);
      acc.poly([-0.1, 0.95, 0.1, 0.95, 0.1, -0.45, 0, -0.85, -0.1, -0.45]);
      break;
    }
    case 'Shell': {
      acc.circle(0, 0, 0.32);
      s.ngon(0, 0, 0.82, 6, 0, W * 0.8);
      for (let i = 0; i < 6; i++) { const a = (90 + i * 60) * Math.PI / 180; s.seg(Math.cos(a) * 0.4, Math.sin(a) * 0.4, Math.cos(a) * 0.75, Math.sin(a) * 0.75, 0.08); }
      break;
    }
    case 'Comet': {
      acc.circle(0.42, 0.42, 0.28);
      s.poly([0.25, 0.65, 0.65, 0.25, -0.85, -0.85]);
      s.cut().seg(0.1, 0.1, -0.6, -0.6, 0.06).add();
      break;
    }
    case 'Mirror': {
      acc.circle(-0.5, 0.5, 0.26);
      s.box(0.25, -0.25, 0.55, 0.12, 45, 0.03);
      s.seg(0.25, -0.25, 0.65, -0.65, 0.1);
      s.seg(-0.2, 0.2, -0.05, 0.05, 0.06);
      break;
    }
    case 'Desert': {
      acc.circle(0.45, 0.5, 0.26);
      s.box(0, -0.45, 0.85, 0.32, 0, 0.06);
      s.cut().poly([-0.5, -0.13, -0.38, -0.13, -0.2, -0.45, -0.32, -0.77, -0.44, -0.77, -0.32, -0.45]).poly([0.25, -0.13, 0.37, -0.13, 0.5, -0.5, 0.35, -0.77, 0.23, -0.77, 0.38, -0.5]).add();
      break;
    }
    case 'Banner': {
      s.seg(-0.6, -0.9, -0.6, 0.85, 0.12);
      s.poly([-0.55, 0.8, 0.8, 0.8, 0.5, 0.35, 0.8, -0.1, -0.55, -0.1]);
      acc.ngon(0.06, 0.35, 0.22, 5, 0);
      break;
    }
    case 'Rune': {
      s.poly([0, 0.85, 0.85, -0.68, -0.85, -0.68], W * 0.8);
      acc.ellipse(0, -0.12, 0.38, 0.2, 0, 0.09);
      acc.circle(0, -0.12, 0.1);
      break;
    }
    case 'Cloak': {
      s.ellipse(0, 0, 0.8, 0.42, 0, W * 0.8);
      acc.circle(0, 0, 0.2);
      s.cut().seg(-0.8, -0.8, 0.8, 0.8, 0.22).add();
      s.seg(-0.75, -0.75, 0.75, 0.75, 0.09);
      break;
    }
    case 'Crystal': {
      s.poly([0, 0.9, 0.5, 0.35, 0.32, -0.7, 0, -0.9, -0.32, -0.7, -0.5, 0.35]);
      acc.poly([0, 0.9, 0.18, 0.3, 0, -0.9, -0.18, 0.3]);
      break;
    }
    default: s.circle(0, 0, 0.5);
  }
}
function wave(amp, sign) {
  const p = [];
  for (let i = 0; i <= 10; i++) { const y = -0.85 + i * 0.17; p.push(Math.sin(y * 3.6) * amp * sign + 0.06, y); }
  for (let i = 10; i >= 0; i--) { const y = -0.85 + i * 0.17; p.push(Math.sin(y * 3.6) * amp * sign - 0.06, y); }
  return p;
}

// ------------------------------------------------------------------------------------------------
// Compositing
// ------------------------------------------------------------------------------------------------
const hex = h => [parseInt(h.slice(0, 2), 16) / 255, parseInt(h.slice(2, 4), 16) / 255, parseInt(h.slice(4, 6), 16) / 255];
const lerp = (a, b, t) => a + (b - a) * t;
const lerp3 = (a, b, t) => [lerp(a[0], b[0], t), lerp(a[1], b[1], t), lerp(a[2], b[2], t)];
const clamp01 = v => v < 0 ? 0 : v > 1 ? 1 : v;
const sstep = (a, b, x) => { const t = clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); };

function over(buf, i, rgb, a) {
  if (a <= 0) return;
  const da = buf[i + 3], oa = a + da * (1 - a);
  for (let k = 0; k < 3; k++) buf[i + k] = oa > 0 ? (rgb[k] * a + buf[i + k] * da * (1 - a)) / oa : 0;
  buf[i + 3] = oa;
}

// The emblem's frame: circle (tier 1), hexagon (tier 2), octagon (tier 3+).
function frameShape(tier, r, sw) {
  const s = new Shape();
  if (tier <= 1) s.circle(0, 0, r, sw);
  else s.ngon(0, 0, r, tier === 2 ? 6 : 8, tier === 2 ? 0 : 22.5, sw);
  return s;
}

function drawIconInto(buf, size, t) {
  const px = 2 / size;
  const pool = hex(POOL_HEX[t.poolName]);
  const gc = hex(GLYPH_HEX[t.glyph] || 'FFFFFF');
  const tier = Math.max(1, Math.min(3, t.tier));
  const L = Math.max(1, t.level);
  const plate = frameShape(tier, 0.9, 0);
  const rim = frameShape(tier, 0.9, 0.075);
  const inner = frameShape(tier, 0.76, 0.03);
  const inner2 = frameShape(tier, 0.7, 0.025);

  // glyph
  const main = new Shape(), acc = new Shape();
  const gs = 0.56 * (1 + Math.min(L - 1, 5) * 0.012);
  main.at(0, 0.02, gs); acc.at(0, 0.02, gs);
  drawGlyph(t.glyph, main, acc, L);

  // depth rings / orbit pips / rays
  const orbit = new Shape();
  const pips = Math.min(L - 1, 6);
  for (let i = 0; i < pips; i++) {
    const a = (-90 + (i - (pips - 1) / 2) * 16) * Math.PI / 180;
    orbit.ngon(Math.cos(a) * 0.88, Math.sin(a) * 0.88, 0.11, 4, 0);
  }
  const rays = new Shape();
  if (L >= 3) { for (let i = 0; i < 12; i++) { const a = i * Math.PI / 6 + Math.PI / 12; rays.seg(Math.cos(a) * 0.5, Math.sin(a) * 0.5, Math.cos(a) * (L >= 5 ? 0.7 : 0.62), Math.sin(a) * (L >= 5 ? 0.7 : 0.62), 0.035); } }

  // badge
  let badgeDisc = null, badgeMain = null, badgeAcc = null, bc = null;
  if (t.badge) {
    badgeDisc = new Shape().circle(0.62, 0.62, 0.3);
    badgeMain = new Shape().at(0.62, 0.62, 0.19); badgeAcc = new Shape().at(0.62, 0.62, 0.19);
    drawGlyph(t.badge, badgeMain, badgeAcc, 1);
    bc = hex(GLYPH_HEX[t.badge] || 'FFFFFF');
  }

  const dark = [0.02, 0.03, 0.06];
  const plateTop = lerp3(dark, pool, 0.30), plateBot = lerp3(dark, pool, 0.08);
  const rimTop = lerp3(pool, [1, 1, 1], 0.45), rimBot = lerp3(pool, dark, 0.35);
  const gTop = lerp3(gc, [1, 1, 1], 0.35), gBot = lerp3(gc, dark, 0.3);
  const aCol = lerp3(gc, [1, 1, 1], 0.62);
  const aa = d => clamp01(0.5 - d / px);

  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    const u = (x + 0.5) * px - 1, v = 1 - (y + 0.5) * px;
    const i = (y * size + x) * 4;
    const vy = (v + 1) * 0.5;      // 0 bottom .. 1 top

    // drop shadow
    const dPlate = sdShape(plate, u, v);
    const dShadow = sdShape(plate, u + 0.03, v + 0.05);
    over(buf, i, [0, 0, 0], 0.5 * clamp01(0.5 - (dShadow - 0.02) / (px * 3)));
    const inBadge = !!badgeDisc && (u - 0.62) ** 2 + (v - 0.62) ** 2 < 0.13;
    if (dPlate > 0.08 && !inBadge && !(pips > 0 && v < -0.6)) continue;
    const rc = Math.hypot(u, v);
    // plate with radial + vertical gradient
    const rr = Math.hypot(u, v - 0.25);
    const pc = lerp3(plateBot, plateTop, clamp01(vy * 0.7 + (1 - rr) * 0.35));
    over(buf, i, pc, aa(dPlate));
    // inner ring
    if (t.depth >= 4) over(buf, i, pool, 0.45 * aa(sdShape(inner, u, v)));
    if (t.depth >= 7) over(buf, i, pool, 0.35 * aa(sdShape(inner2, u, v)));
    // halo + rays behind the glyph for higher levels
    if (L >= 2) { const hr = Math.hypot(u, v); over(buf, i, gc, (0.10 + 0.03 * Math.min(L, 6)) * clamp01(1 - hr / 0.7)); }
    if (L >= 3 && rc > 0.44 && rc < 0.76) over(buf, i, gc, 0.55 * aa(sdShape(rays, u, v)));
    // glyph: outline, fill with gradient + bevel, accent
    const dm = rc < 0.82 ? sdShape(main, u, v) : 1, da = rc < 0.82 ? sdShape(acc, u, v) : 1;
    const du = Math.min(dm, da);
    over(buf, i, dark, 0.9 * aa(du - 0.065));
    const bevel = clamp01(-dm / 0.07);
    const gcol = lerp3(lerp3(gBot, gTop, vy), [1, 1, 1], 0.0);
    over(buf, i, gcol.map(c => c * (0.78 + 0.22 * bevel)), aa(dm));
    over(buf, i, aCol, aa(da));
    // rim, lit from above
    const rimCol = lerp3(rimBot, rimTop, sstep(-0.6, 0.8, v - u * 0.25));
    over(buf, i, rimCol, aa(sdShape(rim, u, v)));
    // level pips over the rim
    if (pips > 0 && v < -0.6) {
      const dp = sdShape(orbit, u, v);
      over(buf, i, dark, aa(dp - 0.04));
      over(buf, i, lerp3(gc, [1, 1, 1], 0.5), aa(dp));
    }
    // badge
    if (inBadge) {
      const db = sdShape(badgeDisc, u, v);
      over(buf, i, dark, aa(db - 0.04));
      over(buf, i, lerp3(dark, bc, 0.22), aa(db));
      over(buf, i, bc, aa(Math.abs(db + 0.02) - 0.022));
      const dbm = sdShape(badgeMain, u, v), dba = sdShape(badgeAcc, u, v);
      over(buf, i, bc, aa(dbm));
      over(buf, i, lerp3(bc, [1, 1, 1], 0.6), aa(dba));
    }
  }
}
function leaf(s) {
  // vesica: intersection of two circles, rotated 45 degrees
  const c = Math.cos(Math.PI / 4), sn = Math.sin(Math.PI / 4);
  s.add().circle(-0.42 * c, 0.42 * sn, 0.85);
  s.mode = MODE.Clip; s.circle(0.42 * c, -0.42 * sn, 0.85); s.mode = MODE.Add;
  s.seg(-0.55, -0.55, -0.85, -0.85, 0.12);
}
function leafVein(acc) { acc.seg(-0.45, -0.45, 0.45, 0.45, 0.08); }

// ------------------------------------------------------------------------------------------------
// PNG
// ------------------------------------------------------------------------------------------------
function crc32(buf) {
  let c, crc = 0xffffffff;
  for (let n = 0; n < buf.length; n++) { c = (crc ^ buf[n]) & 0xff; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; crc = (crc >>> 8) ^ c; }
  return (crc ^ 0xffffffff) >>> 0;
}
function png(w, h, rgba) {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (w * 4 + 1)] = 0; rgba.copy(raw, y * (w * 4 + 1) + 1, y * w * 4, (y + 1) * w * 4); }
  const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const c = Buffer.alloc(4); c.writeUInt32BE(crc32(td)); return Buffer.concat([len, td, c]); };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 6;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

// ------------------------------------------------------------------------------------------------
let techs = readTechs();
analyse(techs);
if (process.argv[3]) { const want = process.argv[3].split(','); techs = techs.filter(t => want.includes(t.id)); }
// order: by pool, then glyph family (first appearance in RULES), then level
const order = Object.keys(GLYPH_HEX);
techs.sort((a, b) => (a.poolName > b.poolName ? 1 : a.poolName < b.poolName ? -1 : 0) || order.indexOf(a.glyph) - order.indexOf(b.glyph) || a.level - b.level || a.depth - b.depth);
const S = 64, SCALE = process.argv[3] ? 4 : 2, CELL = S * SCALE + 8, COLS = 14;
const rows = Math.ceil(techs.length / COLS);
const W2 = COLS * CELL, H2 = rows * CELL;
const sheet = Buffer.alloc(W2 * H2 * 4);
for (let i = 0; i < W2 * H2; i++) { sheet[i * 4] = 18; sheet[i * 4 + 1] = 22; sheet[i * 4 + 2] = 32; sheet[i * 4 + 3] = 255; }
const listing = [];
techs.forEach((t, k) => {
  const buf = new Float32Array(S * S * 4);
  drawIconInto(buf, S, t);
  const cx = (k % COLS) * CELL + 4, cy = Math.floor(k / COLS) * CELL + 4;
  for (let y = 0; y < S * SCALE; y++) for (let x = 0; x < S * SCALE; x++) {
    const si = ((y / SCALE | 0) * S + (x / SCALE | 0)) * 4, di = ((cy + y) * W2 + cx + x) * 4;
    const a = buf[si + 3];
    for (let c = 0; c < 3; c++) sheet[di + c] = Math.round(sheet[di + c] * (1 - a) + Math.min(1, buf[si + c]) * 255 * a);
  }
  listing.push(`${String(k).padStart(3)} r${Math.floor(k / COLS)}c${k % COLS} ${t.id.padEnd(14)} ${t.name.padEnd(28)} ${t.glyph}/L${t.level}/T${t.tier}/D${t.depth}${t.badge ? ' +' + t.badge : ''}`);
});
fs.mkdirSync(path.dirname(OUT), { recursive: true });
fs.writeFileSync(OUT, png(W2, H2, sheet));
console.log(listing.join('\n'));
console.log(`\n${techs.length} techs -> ${OUT}`);
