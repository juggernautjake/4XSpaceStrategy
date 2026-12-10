// ============================================================================================
// SURFACE TRAFFIC PREVIEW — node port of Visual/SurfaceTraffic*.cs, for review sheets
//
//   (library; run tools/surface-traffic-preview.mjs)
//
// Reads the sprite grids and palettes straight out of Assets/Scripts/Visual/SurfaceTrafficArt.cs, builds
// the same 256x128 atlas, and renders (1) the atlas, (2) frames of a busy capital and a small colony for
// every race, using the same drawing rules as SurfaceTraffic.Emit (shadow offset by altitude, scale with
// altitude, bank squash, lights, trails). No dependencies: its own rasteriser and PNG writer.
// ============================================================================================
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import { fileURLToPath } from 'node:url';

export const PROJ = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

// ---- PNG -----------------------------------------------------------------------------------------
const CRC = new Int32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c; });
function crc32(buf) { let c = -1; for (const b of buf) c = CRC[(c ^ b) & 255] ^ (c >>> 8); return (c ^ -1) >>> 0; }
function chunk(type, data) {
  const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
  const td = Buffer.concat([Buffer.from(type), data]);
  const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}
export function writePng(file, w, h, rgba /* Float32 0..1 */) {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) {
    raw[y * (w * 4 + 1)] = 0;
    for (let x = 0; x < w * 4; x++) raw[y * (w * 4 + 1) + 1 + x] = Math.max(0, Math.min(255, Math.round(rgba[((h - 1 - y) * w) * 4 + x] * 255)));
  }
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 6;
  fs.writeFileSync(file, Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]));
}

// ---- The art, parsed from the C# ------------------------------------------------------------------
const ART = fs.readFileSync(path.join(PROJ, 'Assets/Scripts/Visual/SurfaceTrafficArt.cs'), 'utf8');
function block(src, startMarker, endMarker) { const i = src.indexOf(startMarker); const j = src.indexOf(endMarker, i); return src.slice(i, j); }
const strings = s => [...s.matchAll(/"([^"]*)"/g)].map(m => m[1]);
const palettes = (() => { const b = block(ART, 'Palettes =', '};'); const all = strings(b); const out = []; for (let i = 0; i < all.length; i += 9) out.push(all.slice(i, i + 9)); return out; })();
const KEYS = 'kbdhagecw';
const gridStrs = strings(block(ART, 'Grids =', 'CargoGrid'));
const grids = []; for (let r = 0; r < 5; r++) { grids.push([]); for (let c = 0; c < 4; c++) grids[r].push(gridStrs.slice((r * 4 + c) * 16, (r * 4 + c) * 16 + 16)); }
const cargoGrid = strings(block(ART, 'CargoGrid =', '};'));
const leafGrid = strings(block(ART, 'LeafGrid =', '};'));
const girderGrid = strings(block(ART, 'GirderGrid =', '};'));
for (const [name, g] of [['cargo', cargoGrid], ['leaf', leafGrid], ['girder', girderGrid], ...grids.flatMap((r, ri) => r.map((g, ci) => [`r${ri}c${ci}`, g]))]) {
  if (g.length !== 16 || g.some(l => l.length !== 16)) { console.error(`grid ${name} is not 16x16:`, g.map(l => l.length).join(',')); process.exitCode = 1; }
}

export const CELL = 32, COLS = 8, ROWS = 4, AW = 256, AH = 128;
export const C = { Dot: 20, Ring: 21, Cargo: 22, Solid: 23, Glint: 24, Leaf: 25, Girder: 26, Streak: 27 };
const hex = s => [parseInt(s.slice(1, 3), 16) / 255, parseInt(s.slice(3, 5), 16) / 255, parseInt(s.slice(5, 7), 16) / 255, 1];
export const atlas = new Float32Array(AW * AH * 4);
function cellOrigin(cell) { return [(cell % COLS) * CELL, (ROWS - 1 - Math.floor(cell / COLS)) * CELL]; }
function paint(cell, grid, pal) {
  const [ox, oy] = cellOrigin(cell);
  for (let row = 0; row < 16; row++) for (let col = 0; col < 16; col++) {
    const k = KEYS.indexOf(grid[row][col]); if (k < 0) continue;
    for (let sy = 0; sy < 2; sy++) for (let sx = 0; sx < 2; sx++) {
      const x = ox + col * 2 + sx, y = oy + (CELL - 1 - (row * 2 + sy));
      atlas.set(pal[k], (y * AW + x) * 4);
    }
  }
}
function setA(cell, x, y, a) { const [ox, oy] = cellOrigin(cell); atlas.set([1, 1, 1, Math.max(0, Math.min(1, a))], ((oy + y) * AW + ox + x) * 4); }
for (let r = 0; r < 5; r++) for (let c = 0; c < 4; c++) paint(r * 4 + c, grids[r][c], palettes[r].map(hex));
const grey = KEYS.split('').map(() => [1, 1, 1, 1]); grey[0] = [64 / 255, 64 / 255, 64 / 255, 1]; grey[1] = [178 / 255, 178 / 255, 178 / 255, 1]; grey[2] = [128 / 255, 128 / 255, 128 / 255, 1]; grey[3] = [217 / 255, 217 / 255, 217 / 255, 1];
paint(C.Cargo, cargoGrid, grey); paint(C.Leaf, leafGrid, grey); paint(C.Girder, girderGrid, grey);
const clamp01 = v => Math.max(0, Math.min(1, v));
for (let y = 0; y < CELL; y++) for (let x = 0; x < CELL; x++) {
  const dx = (x + 0.5) / CELL * 2 - 1, dy = (y + 0.5) / CELL * 2 - 1, d = Math.hypot(dx, dy);
  let dot = clamp01(1 - d); dot *= dot;
  setA(C.Dot, x, y, dot);
  setA(C.Ring, x, y, clamp01(1 - Math.abs(d - 0.8) / 0.14));
  setA(C.Solid, x, y, (x > 0 && y > 0 && x < CELL - 1 && y < CELL - 1) ? 1 : 0);
  const gl = clamp01(1 - Math.abs(dx) * 7) * clamp01(1 - Math.abs(dy)) + clamp01(1 - Math.abs(dy) * 7) * clamp01(1 - Math.abs(dx));
  setA(C.Glint, x, y, clamp01(gl + dot * 0.6));
  const ex = dx, ey = dy * 3.2; let s = clamp01(1 - Math.hypot(ex, ey)); s *= s;
  setA(C.Streak, x, y, s);
}
export function uvOf(cell) { const [ox, oy] = cellOrigin(cell); return [(ox + 0.5) / AW, (oy + 0.5) / AH, (CELL - 1) / AW, (CELL - 1) / AH]; }
function sample(u, v) {   // bilinear, clamp
  const x = u * AW - 0.5, y = v * AH - 0.5, x0 = Math.floor(x), y0 = Math.floor(y), fx = x - x0, fy = y - y0;
  const out = [0, 0, 0, 0];
  for (const [xx, yy, w] of [[x0, y0, (1 - fx) * (1 - fy)], [x0 + 1, y0, fx * (1 - fy)], [x0, y0 + 1, (1 - fx) * fy], [x0 + 1, y0 + 1, fx * fy]]) {
    const cx = Math.max(0, Math.min(AW - 1, xx)), cy = Math.max(0, Math.min(AH - 1, yy)), i = (cy * AW + cx) * 4;
    // premultiplied interpolation, so transparent texels do not darken the edge
    out[0] += atlas[i] * atlas[i + 3] * w; out[1] += atlas[i + 1] * atlas[i + 3] * w; out[2] += atlas[i + 2] * atlas[i + 3] * w; out[3] += atlas[i + 3] * w;
  }
  if (out[3] > 1e-5) { out[0] /= out[3]; out[1] /= out[3]; out[2] /= out[3]; }
  return out;
}

// ---- A canvas: quads, exactly as the C# emits them (centre, size, rotation, colour) -----------------
export class Canvas {
  constructor(w, h) { this.w = w; this.h = h; this.px = new Float32Array(w * h * 4); }
  fill(c) { for (let i = 0; i < this.w * this.h; i++) this.px.set(c, i * 4); }
  rect(x0, y0, x1, y1, c) {
    for (let y = Math.max(0, Math.floor(y0)); y < Math.min(this.h, Math.ceil(y1)); y++)
      for (let x = Math.max(0, Math.floor(x0)); x < Math.min(this.w, Math.ceil(x1)); x++) this.blend(x, y, c);
  }
  blend(x, y, c) {
    const i = (y * this.w + x) * 4, a = c[3];
    this.px[i] = this.px[i] * (1 - a) + c[0] * a; this.px[i + 1] = this.px[i + 1] * (1 - a) + c[1] * a; this.px[i + 2] = this.px[i + 2] * (1 - a) + c[2] * a; this.px[i + 3] = 1;
  }
  /// centre (cx, cy) px, width w (across), height h (along `fwd`), heading angle in radians (0 = +y).
  quad(cell, cx, cy, w, h, ang, col) {
    const [u0, v0, du, dv] = uvOf(cell);
    const cs = Math.cos(ang), sn = Math.sin(ang);
    const r = Math.hypot(w, h) / 2 + 1;
    for (let y = Math.max(0, Math.floor(cy - r)); y < Math.min(this.h, Math.ceil(cy + r)); y++)
      for (let x = Math.max(0, Math.floor(cx - r)); x < Math.min(this.w, Math.ceil(cx + r)); x++) {
        const dx = x + 0.5 - cx, dy = y + 0.5 - cy;
        // into the quad's frame: right = (cos, -sin), forward = (sin, cos)  (ang measured clockwise from +y)
        const lx = dx * cs - dy * sn, ly = dx * sn + dy * cs;
        const s = lx / w + 0.5, t = ly / h + 0.5;
        if (s < 0 || s > 1 || t < 0 || t > 1) continue;
        const tx = sample(u0 + s * du, v0 + t * dv);
        const a = tx[3] * col[3]; if (a <= 0.002) continue;
        this.blend(x, y, [tx[0] * col[0], tx[1] * col[1], tx[2] * col[2], a]);
      }
  }
  save(file) { writePng(file, this.w, this.h, this.px); }
}


// ============================================================================================
// THE PORT — Systems/SurfaceTrafficRoutes.cs + Visual/SurfaceTraffic.cs, function for function.
// Keep in step with the C# when tuning numbers (speeds, altitudes, sizes, timings, colours).
// The canvas is y-UP like the map: grid (gx, gy) → px (ox + gx·tile, oy + gy·tile).
// ============================================================================================
export const TK = { Ore: 0, Metal: 1, Goods: 2, Food: 3, Water: 4, Fuel: 5, Data: 6, Commute: 7, Civic: 8, Orbital: 9, Service: 10, Construction: 11 };
export const CR = { Hauler: 0, Lifter: 1, Shuttle: 2, Crawler: 3 };
const groundBound = (race, c) => !(c === CR.Lifter || c === CR.Shuttle) && !(race === 4 && c === CR.Hauler);
const skims = (race, c) => groundBound(race, c) && (race === 1 || (race === 3 && c === CR.Hauler));
function cruiseAlt(race, c) {
  if (c === CR.Hauler) return race === 4 ? 0.3 : skims(race, c) ? 0.07 : 0;
  if (c === CR.Crawler) return skims(race, c) ? 0.07 : 0;
  if (c === CR.Lifter) return race === 3 ? 0.75 : 0.6;
  return race === 4 ? 0.85 : 1.0;
}
function speedOf(race, c, onRoad) {
  let s = c === CR.Hauler ? (race === 4 ? 1.2 : 1.35) : c === CR.Crawler ? 1.1 : c === CR.Lifter ? 2.0 : 2.7;
  if (race === 2 && groundBound(race, c)) s *= 0.8;
  if (race === 1 && skims(race, c)) s *= 1.3;
  if (onRoad) s *= 1.5;
  return s;
}
const wrapDx = (dx, w) => { const h = w / 2; while (dx > h) dx -= w; while (dx < -h) dx += w; return dx; };
const len2 = (a, b) => Math.hypot(b[0] - a[0], b[1] - a[1]);
const lerp = (a, b, t) => a + (b - a) * t;
const smooth = k => k * k * (3 - 2 * k);
const sizeOf = c => c === CR.Hauler ? 0.5 : c === CR.Lifter ? 0.6 : c === CR.Crawler ? 0.55 : 0.48;

const TRAIL = [[0.92, 0.93, 0.95, 0.55], [0.75, 0.95, 1, 0.75], [1, 0.55, 0.15, 0.95], [0.8, 0.95, 1, 0.95], [0.75, 0.9, 0.35, 0.9]];
const DUST = r => r === 2 ? [0.28, 0.24, 0.22, 0.7] : r === 3 ? [0.88, 0.92, 1, 0.6] : r === 4 ? [0.55, 0.48, 0.3, 0.6] : [0.66, 0.55, 0.4, 0.6];
const LAMP = [[1, 0.88, 0.5], [0.55, 1, 0.9], [1, 0.6, 0.2], [0.85, 0.65, 1], [1, 0.9, 0.45]];
export const CARGO = { ore: [0.66, 0.45, 0.24, 1], metal: [0.68, 0.76, 0.85, 1], goods: [0.9, 0.55, 0.22, 1], food: [0.79, 0.84, 0.29, 1], water: [0.35, 0.68, 1, 1], fuel: [0.35, 0.33, 0.32, 1], data: [0.5, 0.88, 1, 1], none: [1, 1, 1, 0] };

// ---- A fake world: terrain + buildings + roads + jobs ------------------------------------------------
export const T = { Ocean: 0, Plains: 1, Forest: 2, Hills: 3, Desert: 4, Lake: 5, Ice: 6, Lava: 7 };
const TCOL = { 0: [0.14, 0.33, 0.55], 1: [0.42, 0.58, 0.3], 2: [0.24, 0.44, 0.22], 3: [0.5, 0.48, 0.34], 4: [0.76, 0.66, 0.44], 5: [0.2, 0.42, 0.62], 6: [0.82, 0.88, 0.94], 7: [0.3, 0.2, 0.18] };
const isWater = t => t === T.Ocean || t === T.Lake;
function hash(x, y, s) { let h = (x * 374761393 + y * 668265263 + s * 1442695041) | 0; h = Math.imul(h ^ (h >>> 13), 1274126177); return ((h ^ (h >>> 16)) >>> 0) / 4294967296; }
function noise(x, y, s) {
  const x0 = Math.floor(x), y0 = Math.floor(y), fx = x - x0, fy = y - y0, sm = t => t * t * (3 - 2 * t);
  const a = hash(x0, y0, s), b = hash(x0 + 1, y0, s), c = hash(x0, y0 + 1, s), d = hash(x0 + 1, y0 + 1, s);
  return lerp(lerp(a, b, sm(fx)), lerp(c, d, sm(fx)), sm(fy));
}
export function makeTerrain(W, H, race, seed, keepDry) {
  const t = [];
  for (let y = 0; y < H; y++) { t.push([]); for (let x = 0; x < W; x++) {
    const n = noise(x / 7, y / 7, seed) * 0.65 + noise(x / 3, y / 3, seed + 9) * 0.35;
    const edge = Math.min(x, W - 1 - x) / W;
    let tt = (n < 0.33 || edge < 0.05) && !(keepDry && keepDry(x, y)) ? T.Ocean : n < 0.55 ? T.Plains : n < 0.68 ? T.Forest : T.Hills;
    if (race === 3 && tt !== T.Ocean) tt = n < 0.6 ? T.Ice : T.Hills;
    if (race === 2 && tt !== T.Ocean) tt = n < 0.5 ? T.Desert : n < 0.7 ? T.Hills : T.Lava;
    if (race === 4 && tt === T.Plains) tt = n < 0.45 ? T.Plains : T.Forest;
    t[y].push(tt);
  } }
  return t;
}

export const BT = {
  PlanetCapitol: { name: 'Planet Capitol', col: [0.85, 0.8, 0.55], seat: true, storage: true, housing: true, cat: 'Civil' },
  ColonyShipBase: { name: 'Colony Ship Base', col: [0.75, 0.75, 0.8], seat: true, storage: true, housing: true, cat: 'Civil' },
  Mine: { name: 'Mine', col: [0.55, 0.4, 0.28], cat: 'Industry', metal: 3 },
  Refinery: { name: 'Refinery', col: [0.6, 0.35, 0.25], cat: 'Industry', metal: 0.8 },
  Factory: { name: 'Factory', col: [0.55, 0.55, 0.6], cat: 'Industry' },
  Spaceport: { name: 'Spaceport', col: [0.4, 0.45, 0.55], cat: 'Military', port: true },
  Farm: { name: 'Farmland', col: [0.7, 0.72, 0.3], cat: 'Agriculture' },
  CityBlock: { name: 'City', col: [0.75, 0.7, 0.62], housing: true, cat: 'Civil' },
  Habitat: { name: 'Habitat', col: [0.7, 0.7, 0.75], housing: true, cat: 'Civil' },
  ResearchOutpost: { name: 'Research Lab', col: [0.45, 0.6, 0.8], cat: 'Science', research: 2 },
  ResearchCenter: { name: 'Research Center', col: [0.35, 0.5, 0.85], cat: 'Science', research: 4 },
  DesalinationPlant: { name: 'Desalination Plant', col: [0.5, 0.75, 0.85], cat: 'Agriculture' },
  CombustionPlant: { name: 'Combustion Plant', col: [0.5, 0.4, 0.4], cat: 'Electrical' },
  FusionReactor: { name: 'Fusion Reactor', col: [0.6, 0.5, 0.8], cat: 'Electrical' },
  StorageFacility: { name: 'Storage Facility', col: [0.6, 0.55, 0.45], storage: true, cat: 'Civil' },
  LogisticsHub: { name: 'Logistics Hub', col: [0.65, 0.6, 0.4], storage: true, cat: 'Civil' },
  CityCenter: { name: 'City Center', col: [0.85, 0.78, 0.6], housing: true, storage: true, cat: 'Civil', city: true },
};
export function rect(x, y, w, h) { const c = []; for (let j = 0; j < h; j++) for (let i = 0; i < w; i++) c.push([x + i, y + j]); return c; }

// ---- Plan (SurfaceTrafficRoutes.Build) -----------------------------------------------------------------
export function buildPlan(world) {
  const { W, H, race, population } = world;
  const plan = { W, H, race, population, nodes: [], lanes: [], storage: [], structures: 0, roadTiles: 0, goods: 0 };
  plan.road = new Uint8Array(W * H);
  for (const [x, y] of world.roads) { plan.road[y * W + ((x % W) + W) % W] = 1; plan.roadTiles++; }
  for (const b of world.buildings) {
    const cells = b.cells, x0 = cells[0][0];
    let sx = 0, sy = 0, mn = [1e9, 1e9], mx = [-1e9, -1e9];
    for (const [x, y] of cells) { const cx = x0 + wrapDx(x - x0, W); sx += cx + 0.5; sy += y + 0.5; mn = [Math.min(mn[0], cx), Math.min(mn[1], y)]; mx = [Math.max(mx[0], cx + 1), Math.max(mx[1], y + 1)]; }
    const n = { b, type: b.type, name: BT[b.type].name, tiles: cells.length, centre: [sx / cells.length, sy / cells.length], min: mn, max: mx };
    if (BT[b.type].storage) plan.storage.push(plan.nodes.length);
    plan.nodes.push(n);
    plan.structures += b.painted ? Math.max(1, Math.floor(cells.length / 4)) : 1;
  }
  plan.roadComp = new Int32Array(W * H).fill(-1); let comp = 0;
  for (let i = 0; i < W * H; i++) { if (!plan.road[i] || plan.roadComp[i] >= 0) continue; const st = [i]; plan.roadComp[i] = comp;
    while (st.length) { const c = st.pop(), x = c % W, y = (c / W) | 0; for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) { const ny = y + dy; if (ny < 0 || ny >= H) continue; const ni = ny * W + ((x + dx + W) % W); if (plan.road[ni] && plan.roadComp[ni] < 0) { plan.roadComp[ni] = comp; st.push(ni); } } } comp++; }
  if (plan.nodes.length) addLanes(plan, world);
  plan.density = plan.nodes.length === 0 ? 0 : 1.4 * Math.sqrt(population) + 1.1 * Math.sqrt(plan.goods) + 0.45 * plan.structures + 0.05 * plan.roadTiles;
  plan.totalWeight = plan.lanes.reduce((a, l) => a + l.weight, 0);
  return plan;
}
const boxDist = (plan, a, b) => Math.max(0, Math.max(Math.abs(wrapDx(b.centre[0] - a.centre[0], plan.W)) - ((a.max[0] - a.min[0]) + (b.max[0] - b.min[0])) / 2, Math.abs(b.centre[1] - a.centre[1]) - ((a.max[1] - a.min[1]) + (b.max[1] - b.min[1])) / 2));
function nearest(plan, from, ok, maxD = 1e9) { let best = -1, bd = maxD; const a = plan.nodes[from];
  plan.nodes.forEach((n, i) => { if (i === from || !ok(n)) return; const d = boxDist(plan, a, n) + len2(a.centre, n.centre) * 0.01; if (d < bd) { bd = d; best = i; } }); return best; }
function nearestStorage(plan, from) { let best = -1, bd = 1e9; for (const i of plan.storage) { if (i === from) continue; const d = boxDist(plan, plan.nodes[from], plan.nodes[i]); if (d < bd) { bd = d; best = i; } } return best; }
const isHousing = t => !!BT[t].housing, isResearch = t => !!BT[t].research, isPort = t => !!BT[t].port;
const isWorkplace = t => (!isHousing(t) || BT[t].seat) && (['Industry', 'Science', 'Military'].includes(BT[t].cat) || isPort(t) || BT[t].seat || t === 'LogisticsHub');
function addLanes(plan, world) {
  const nodes = plan.nodes; const seat = nodes.findIndex(n => BT[n.type].seat);
  const housingTiles = nodes.filter(n => isHousing(n.type)).reduce((a, n) => a + n.tiles, 0);
  nodes.forEach((n, i) => {
    const t = n.type, b = n.b;
    if (t === 'Mine') { let to = nearest(plan, i, x => x.type === 'Refinery', 10); if (to < 0) to = nearestStorage(plan, i); freight(plan, world, i, to, TK.Ore, 'Ore', CARGO.ore, 3); }
    if (t === 'Refinery') { let to = nearest(plan, i, x => x.type === 'Factory', 14); if (to < 0) to = nearestStorage(plan, i); freight(plan, world, i, to, TK.Metal, 'Refined metal', CARGO.metal, 0.8); }
    if (t === 'Factory') { let to = nearest(plan, i, x => isPort(x.type), 16); if (to < 0) to = nearestStorage(plan, i); freight(plan, world, i, to, TK.Goods, 'Manufactured parts', CARGO.goods, 5); }
    if (t === 'Farm') freight(plan, world, i, nearest(plan, i, x => isHousing(x.type)), TK.Food, 'Harvest', CARGO.food, n.tiles * 0.6);
    if (t === 'DesalinationPlant') freight(plan, world, i, nearest(plan, i, x => isHousing(x.type)), TK.Water, 'Fresh water', CARGO.water, 2);
    if (t === 'CombustionPlant') { let f = nearest(plan, i, x => x.type === 'Mine', 14); if (f < 0) f = nearestStorage(plan, i); freight(plan, world, f, i, TK.Fuel, 'Fuel', CARGO.fuel, 1.2); }
    if (t === 'FusionReactor') freight(plan, world, nearestStorage(plan, i), i, TK.Fuel, 'Fuel cells', CARGO.fuel, 0.5, CR.Lifter);
    if (isResearch(t) && t !== 'ResearchCenter') { let to = nearest(plan, i, x => x.type === 'ResearchCenter'); if (to < 0) to = seat; if (to >= 0) addLane(plan, world, TK.Data, i, to, CR.Shuttle, 0.35 + Math.min(1.5, BT[t].research * 0.4), 0, 'Data courier', CARGO.data, false); }
    if (isHousing(t) && !BT[t].seat && plan.population > 0) {
      const share = housingTiles > 0 ? plan.population * n.tiles / housingTiles : 0, w = Math.min(1.5, 0.25 + Math.sqrt(share) * 0.2);
      const a = nearest(plan, i, x => isWorkplace(x.type)); if (a >= 0) addLane(plan, world, TK.Commute, i, a, CR.Shuttle, w, 0, 'Commuters', CARGO.none, false);
      const c2 = nearest(plan, i, x => x !== nodes[a < 0 ? i : a] && isWorkplace(x.type)); if (c2 >= 0 && c2 !== a) addLane(plan, world, TK.Commute, i, c2, CR.Shuttle, w * 0.6, 0, 'Commuters', CARGO.none, false);
    }
    if (seat >= 0 && i !== seat && BT[t].city) addLane(plan, world, TK.Civic, seat, i, CR.Shuttle, 0.4 + Math.min(1, plan.population * 0.004), 0, 'Officials', CARGO.none, true);
    if ((b.health ?? 1) < 0.97) { const f = nearestStorage(plan, i); if (f >= 0) addLane(plan, world, TK.Service, f, i, CR.Shuttle, 0.6 + (1 - b.health) * 4, 0, 'Repair crew', CARGO.none, true); }
  });
  let anyPort = false;
  nodes.forEach((n, i) => { if (!isPort(n.type)) return; anyPort = true; addLane(plan, world, TK.Orbital, i, -1, CR.Shuttle, 1.2 + Math.sqrt(plan.population) * 0.25 + (world.trades || 0) * 0.5, 0, 'Orbital shuttle', CARGO.goods, false); });
  if (!anyPort && seat >= 0 && plan.population > 0) addLane(plan, world, TK.Orbital, seat, -1, CR.Shuttle, 0.35 + Math.sqrt(plan.population) * 0.08, 0, 'Orbital shuttle', CARGO.none, false);
}
function freight(plan, world, from, to, kind, what, cargo, perDay, craft = CR.Hauler) {
  if (from < 0 || to < 0 || from === to) return; plan.goods += perDay;
  addLane(plan, world, kind, from, to, craft, Math.min(4, 0.45 + perDay * 0.35), perDay, what, cargo, true);
}
function addLane(plan, world, kind, from, to, craft, weight, goods, what, cargo, roundTrip) {
  const a = plan.nodes[from]; const lane = { kind, from, to, craft, weight, cargo, cargoName: what, roundTrip, acc: 0 };
  if (to < 0) { lane.ground = false; lane.padMin = [Math.min(a.centre[0], a.min[0] + 0.4), Math.min(a.centre[1], a.min[1] + 0.4)]; lane.padMax = [Math.max(a.centre[0], a.max[0] - 0.4), Math.max(a.centre[1], a.max[1] - 0.4)]; lane.path = [a.centre.slice()]; lane.length = 0; lane.label = `${what}: ${a.name} → orbit`; lane.labelBack = `${what}: orbit → ${a.name}`; plan.lanes.push(lane); return; }
  const b = plan.nodes[to]; lane.label = `${what}: ${a.name} → ${b.name}`; lane.labelBack = `${what}: ${b.name} → ${a.name}`;
  lane.ground = groundBound(plan.race, craft);
  if (lane.ground && !routePath(plan, world, lane, a, b)) { lane.ground = false; lane.craft = CR.Lifter; }
  if (!lane.ground) airPath(plan, lane, a.centre, b.centre, from * 31 + to * 17);
  plan.lanes.push(lane);
}
function airPath(plan, lane, a, bPos, seed) {
  const end = [a[0] + wrapDx(bPos[0] - a[0], plan.W), bPos[1]]; const d = [end[0] - a[0], end[1] - a[1]], len = Math.hypot(...d);
  const perp = len > 0.001 ? [-d[1] / len, d[0] / len] : [0, 0];
  const bow = ((Number((BigInt(seed) * 2654435761n) >> 16n) % 1000) / 1000 - 0.5) * 0.45 * len;
  const ctrl = [(a[0] + end[0]) / 2 + perp[0] * bow, (a[1] + end[1]) / 2 + perp[1] * bow];
  lane.path = []; for (let i = 0; i < 9; i++) { const t = i / 8, u = 1 - t; lane.path.push([u * u * a[0] + 2 * u * t * ctrl[0] + t * t * end[0], u * u * a[1] + 2 * u * t * ctrl[1] + t * t * end[1]]); }
  lane.length = pathLen(lane.path);
}
const pathLen = p => { let l = 0; for (let i = 1; i < p.length; i++) l += len2(p[i - 1], p[i]); return l; };
function isRoad(plan, x, y) { if (y < 0 || y >= plan.H) return false; return !!plan.road[y * plan.W + ((x % plan.W) + plan.W) % plan.W]; }
function nearestRoad(plan, n) {
  if (!plan.roadTiles) return -1; let best = -1, bd = 2.6;
  for (let y = Math.max(0, Math.floor(n.min[1]) - 2); y <= Math.min(plan.H - 1, Math.ceil(n.max[1]) + 2); y++)
    for (let x = Math.floor(n.min[0]) - 2; x <= Math.ceil(n.max[0]) + 2; x++) {
      if (!isRoad(plan, x, y)) continue;
      const d = Math.max(Math.max(0, Math.max(n.min[0] - (x + 1), x - n.max[0])), Math.max(0, Math.max(n.min[1] - (y + 1), y - n.max[1]))) + 0.01 * (Math.abs(x + 0.5 - n.centre[0]) + Math.abs(y + 0.5 - n.centre[1]));
      if (d < bd) { bd = d; best = y * plan.W + ((x % plan.W) + plan.W) % plan.W; }
    }
  return best;
}
function routePath(plan, world, lane, a, b) {
  const ra = nearestRoad(plan, a), rb = nearestRoad(plan, b);
  if (ra >= 0 && rb >= 0 && plan.roadComp[ra] === plan.roadComp[rb] && roadPath(plan, lane, a, b, ra, rb)) { lane.onRoad = true; return true; }
  const end = [a.centre[0] + wrapDx(b.centre[0] - a.centre[0], plan.W), b.centre[1]];
  if (!skims(plan.race, lane.craft)) {
    const steps = Math.max(2, Math.ceil(len2(a.centre, end) / 0.5));
    for (let i = 1; i < steps; i++) { const q = [lerp(a.centre[0], end[0], i / steps), lerp(a.centre[1], end[1], i / steps)];
      const x = ((Math.floor(q[0]) % plan.W) + plan.W) % plan.W, y = Math.floor(q[1]); if (isWater(world.terrain[y][x])) return false; }
  }
  lane.path = [a.centre.slice(), end]; lane.length = len2(a.centre, end); return true;
}
function roadPath(plan, lane, a, b, ra, rb) {
  const W = plan.W, N = W * plan.H, prev = new Int32Array(N).fill(-2), q = [ra]; prev[ra] = -1; let head = 0;
  while (head < q.length && prev[rb] === -2) { const c = q[head++], x = c % W, y = (c / W) | 0;
    for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) { const ny = y + dy; if (ny < 0 || ny >= plan.H) continue; const ni = ny * W + ((x + dx + W) % W); if (!plan.road[ni] || prev[ni] !== -2) continue; prev[ni] = c; q.push(ni); } }
  if (prev[rb] === -2) return false;
  const chain = []; for (let c = rb; c !== -1; c = prev[c]) chain.push(c);
  const corners = []; let last = a.centre.slice();
  for (let k = chain.length - 1; k >= 0; k--) { const c = chain[k]; const cell = [c % W + 0.5, ((c / W) | 0) + 0.5]; cell[0] = last[0] + wrapDx(cell[0] - last[0], W);
    let corner = k === chain.length - 1 || k === 0;
    if (!corner) { const pc = chain[k + 1], nx = chain[k - 1]; corner = ((c % W) - (pc % W)) !== ((nx % W) - (c % W)) || (((c / W) | 0) - ((pc / W) | 0)) !== (((nx / W) | 0) - ((c / W) | 0)); }
    if (corner) corners.push(cell); last = cell; }
  lane.path = [a.centre.slice(), ...corners.slice(0, 46), [last[0] + wrapDx(b.centre[0] - last[0], W), b.centre[1]]];
  lane.length = pathLen(lane.path); return true;
}
function sourceFor(plan, cells) {
  let best = -1, bd = 1e9;
  for (const i of plan.storage) { const n = plan.nodes[i]; let d = 1e9;
    for (const [x, y] of cells) d = Math.min(d, Math.max(0, Math.max(Math.abs(wrapDx(x + 0.5 - n.centre[0], plan.W)) - (n.max[0] - n.min[0]) / 2, Math.abs(y + 0.5 - n.centre[1]) - (n.max[1] - n.min[1]) / 2)));
    if (d < bd) { bd = d; best = i; } }
  return best;
}

// ---- The renderer's simulation (SurfaceTraffic) ------------------------------------------------------
export const P = { Wait: 0, Emerge: 1, Takeoff: 2, Cruise: 3, Land: 4, Dwell: 5, Submerge: 6, Climb: 7, Descend: 8, Work: 9, Hover: 10 };
export class Sim {
  constructor(world, quality = { maxV: 140, maxP: 420, maxConvoys: 10 }) {
    this.world = world; this.q = quality; this.W = world.W; this.H = world.H; this.rng = (2463534242 + (world.seed || 0) * 7919) >>> 0; this.veh = []; this.parts = []; this.convoys = []; this.clock = 0;
    this.plan = buildPlan(world); this.race = world.race; this.freightAlive = 0; this.nextId = 0;
    this.engine = hex(palettes[this.race][6]); this.lamp = LAMP[this.race];
    for (const l of this.plan.lanes) l.acc = this.rand();
    this.prewarm(); this.syncConvoys();
  }
  rand(a, b) { let r = this.rng >>> 0; r ^= r << 13; r >>>= 0; r ^= r >>> 17; r ^= r << 5; r >>>= 0; this.rng = r; const v = (r & 0xffffff) / 16777216; return a === undefined ? v : a + (b - a) * v; }
  get target() { return Math.min(Math.round(this.plan.density), this.q.maxV - 8); }
  tripSeconds(l) { const sp = speedOf(this.race, l.craft, l.onRoad); if (l.to < 0) return 5.5; return (l.roundTrip ? 2 : 1) * (l.length / sp + (l.ground ? 0.9 : 2)) + 1; }
  spawn(dt) { const t = this.target; if (t <= 0) return;
    for (const l of this.plan.lanes) { l.acc += dt * t * (l.weight / this.plan.totalWeight) / Math.max(0.5, this.tripSeconds(l)); if (l.acc < 1) continue; if (this.freightAlive >= t) { l.acc = 1; continue; } l.acc -= 1 + this.rand(-0.25, 0.25); this.launch(l, false); } }
  prewarm() { for (let n = 0; n < this.target; n++) { let pick = this.rand() * this.plan.totalWeight; for (let i = 0; i < this.plan.lanes.length; i++) { pick -= this.plan.lanes[i].weight; if (pick > 0 && i < this.plan.lanes.length - 1) continue; this.launch(this.plan.lanes[i], true); break; } } }
  alloc() { if (this.veh.length >= Math.min(160, this.q.maxV)) return null; const v = { id: this.nextId++, alive: true, legs: 0, back: false, fade: 0, bank: 0, puffT: this.rand() * 0.1, trailT: this.rand() * 0.1, blink: this.rand() * 10, drift: [0, 0], small: false, orbitOut: false, alt: 0, seg: 0, timer: 0, side: 0, s: 0, heading: 0 }; this.veh.push(v); return v; }
  free(v) { v.alive = false; if (!v.convoy) this.freightAlive--; }
  launch(l, midway) {
    const v = this.alloc(); if (!v) return; this.freightAlive++;
    Object.assign(v, { lane: l, kind: l.kind, craft: l.craft, label: l.label, cargo: l.cargo, roundTrip: l.roundTrip, ground: l.ground, onRoad: !!l.onRoad, skims: skims(this.race, l.craft) });
    v.loaded = l.cargo[3] > 0;
    v.small = l.craft === CR.Shuttle && [TK.Commute, TK.Data, TK.Civic, TK.Service].includes(l.kind);
    v.cruise = cruiseAlt(this.race, l.craft) * (v.small ? 0.7 : 1);
    v.baseSpeed = speedOf(this.race, l.craft, l.onRoad) * this.rand(0.85, 1.15) * (v.small ? 1.15 : 1); v.speed = v.baseSpeed;
    v.size = sizeOf(l.craft) * (v.small ? 0.8 : 1);
    v.path = l.path.map(p => p.slice());
    if (l.kind === TK.Commute && this.rand() < 0.5) { v.path.reverse(); v.label = l.labelBack; }
    this.measure(v);
    if (l.to < 0) {
      v.pos = [this.rand(l.padMin[0], l.padMax[0]), this.rand(l.padMin[1], l.padMax[1])]; v.park = v.pos.slice(); v.path[0] = v.pos.slice();
      const ang = this.rand() * Math.PI * 2; v.drift = [Math.sin(ang), Math.cos(ang)]; v.heading = ang; v.cruise = 1; v.size = sizeOf(CR.Shuttle);
      v.orbitOut = this.rand() < 0.5;
      if (v.orbitOut) this.enter(v, midway ? P.Climb : P.Emerge, midway ? this.rand(0, 1.5) : 0); else { v.alt = 4.5; this.enter(v, P.Descend, midway ? this.rand(0, 1.5) : 0); }
      return;
    }
    v.pos = v.path[0].slice(); v.heading = this.headingAt(v, 0);
    if (midway && v.len > 0.5) { if (v.roundTrip && this.rand() < 0.45) { v.loaded = false; v.back = true; v.legs = 1; } v.s = this.rand(0.1, 0.9) * v.len; v.alt = v.cruise; v.fade = 1; this.locate(v); v.heading = this.headingAt(v, v.seg); this.enter(v, P.Cruise, 0); return; }
    v.s = 0; this.enter(v, P.Emerge, 0);
  }
  measure(v) { v.cum = [0]; let l = 0; for (let i = 1; i < v.path.length; i++) { l += len2(v.path[i - 1], v.path[i]); v.cum.push(l); } v.len = l; }
  enter(v, p, t0) { v.phase = p; v.timer = t0; v.dur = p === P.Emerge || p === P.Submerge ? 0.45 : p === P.Takeoff || p === P.Land ? 0.95 : p === P.Dwell ? this.rand(0.7, 1.4) : p === P.Climb || p === P.Descend ? 2.4 : p === P.Hover ? this.rand(2.2, 3.2) : 0; }
  locate(v) { if (v.path.length < 2) { v.pos = v.path[0].slice(); return; } const s = Math.max(0, Math.min(v.len, v.s));
    while (v.seg < v.path.length - 2 && v.cum[v.seg + 1] < s) v.seg++; while (v.seg > 0 && v.cum[v.seg] > s) v.seg--;
    const a = v.cum[v.seg], b = v.cum[v.seg + 1], t = b > a ? (s - a) / (b - a) : 0; v.pos = [lerp(v.path[v.seg][0], v.path[v.seg + 1][0], t), lerp(v.path[v.seg][1], v.path[v.seg + 1][1], t)]; }
  headingAt(v, seg) { if (v.path.length < 2) return v.heading; seg = Math.max(0, Math.min(v.path.length - 2, seg)); let d = [v.path[seg + 1][0] - v.path[seg][0], v.path[seg + 1][1] - v.path[seg][1]]; if (v.back) d = [-d[0], -d[1]]; return d[0] * d[0] + d[1] * d[1] < 1e-6 ? v.heading : Math.atan2(d[0], d[1]); }
  end(v, far) { return (far !== v.back) ? v.path[v.path.length - 1] : v.path[0]; }
  turn(v, target, dt, rate) { let d = target - v.heading; while (d > Math.PI) d -= 2 * Math.PI; while (d < -Math.PI) d += 2 * Math.PI; v.heading += Math.max(-rate * dt, Math.min(rate * dt, d)); const bt = v.ground ? 0 : Math.max(-1, Math.min(1, d * 1.6)); v.bank = lerp(v.bank, bt, 1 - Math.exp(-dt * 5)); }
  step(v, dt) {
    v.timer += dt; v.blink += dt;
    if (v.convoy) return this.stepConvoy(v, dt);
    switch (v.phase) {
      case P.Emerge: v.fade = Math.min(1, v.timer / v.dur); v.pos = this.end(v, false).slice(); if (v.timer >= v.dur) this.enter(v, v.ground ? P.Cruise : P.Takeoff, 0); break;
      case P.Takeoff: { const k = Math.min(1, v.timer / v.dur); v.alt = Math.max(v.alt, smooth(k) * (v.lane && v.lane.to < 0 ? 1 : v.cruise)); this.turn(v, this.headingAt(v, v.back ? v.path.length - 2 : 0), dt, 2.5); this.downwash(v, dt);
        if (v.timer >= v.dur) this.enter(v, v.lane && v.lane.to < 0 ? P.Climb : P.Cruise, 0); break; }
      case P.Cruise: { let sp = v.speed; if (!v.ground) { const rem = v.back ? v.s : v.len - v.s, done = v.back ? v.len - v.s : v.s; sp *= lerp(0.45, 1, Math.min(1, Math.min(rem, done) / 0.6)); }
        v.s += (v.back ? -sp : sp) * dt; this.locate(v); this.turn(v, this.headingAt(v, v.seg), dt, v.ground ? 7 : 3.2);
        if (v.ground) v.alt = v.cruise + (v.skims ? Math.sin(v.blink * 6) * 0.02 : 0);
        if (v.ground && v.onRoad) v.side = Math.min(0.13, v.side + dt * 0.5);
        this.trail(v, dt);
        if (v.back ? v.s <= 0 : v.s >= v.len) { v.s = v.back ? 0 : v.len; this.locate(v); v.legs++; this.enter(v, v.ground ? P.Dwell : P.Land, 0); } break; }
      case P.Land: { const k = Math.min(1, v.timer / v.dur), service = v.kind === TK.Service && v.legs === 1; v.alt = lerp(v.cruise, service ? 0.35 : 0, smooth(k)); if (!service) this.downwash(v, dt); if (v.timer >= v.dur) this.enter(v, service ? P.Hover : P.Dwell, 0); break; }
      case P.Hover: { const a = v.timer * 1.6, c = this.end(v, !v.back); v.pos = [c[0] + Math.cos(a) * 0.22, c[1] + Math.sin(a) * 0.22]; v.heading = -a; if (this.rand() < dt * 9) this.spark([v.pos[0] + this.rand(-0.2, 0.2), v.pos[1] + this.rand(-0.25, 0.05)], false); if (v.timer >= v.dur) { v.pos = c.slice(); this.legDone(v); } break; }
      case P.Dwell: v.side = Math.max(0, v.side - dt * 0.5); if (v.loaded && v.legs === 1 && v.timer >= v.dur * 0.5) { v.loaded = false; this.puff(v.pos, [0, 0], 0.5, 0.1, 0.3, [v.cargo[0], v.cargo[1], v.cargo[2], 0.6], C.Dot, false); } if (v.timer >= v.dur) this.legDone(v); break;
      case P.Submerge: v.fade = 1 - Math.min(1, v.timer / v.dur); if (v.timer >= v.dur) this.free(v); break;
      case P.Climb: { const k = Math.min(1, v.timer / v.dur); v.alt = 1 + k * k * 3.5; v.pos = [v.pos[0] + v.drift[0] * (0.3 + k * 1.4) * dt, v.pos[1] + v.drift[1] * (0.3 + k * 1.4) * dt]; v.fade = 1 - Math.min(1, Math.max(0, (v.alt - 2.6) / 1.8)); this.contrail(v, dt); if (v.timer >= v.dur) this.free(v); break; }
      case P.Descend: { const k = Math.min(1, v.timer / v.dur), u = 1 - k; v.alt = 1 + u * u * 3.5; v.pos = [v.park[0] - v.drift[0] * u * u * 1.6, v.park[1] - v.drift[1] * u * u * 1.6]; v.heading = Math.atan2(v.drift[0], v.drift[1]); v.fade = 1 - Math.min(1, Math.max(0, (v.alt - 2.6) / 1.8)); this.contrail(v, dt); if (v.timer >= v.dur) { v.pos = v.park.slice(); v.cruise = 1; v.legs = 1; this.enter(v, P.Land, 0); } break; }
    }
  }
  legDone(v) { if (v.roundTrip && v.legs < 2) { v.back = !v.back; this.enter(v, v.ground ? P.Cruise : P.Takeoff, 0); } else this.enter(v, P.Submerge, 0); }
  syncConvoys() {
    for (const job of this.world.jobs) { if (job.type === 'Road' || this.convoys.some(c => c.job === job)) continue; if (this.convoys.filter(c => !c.done).length >= this.q.maxConvoys) break; this.newConvoy(job); }
  }
  newConvoy(job) {
    const W = this.W, c = { job, name: BT[job.type].name, crew: [], done: false };
    const x0 = job.cells[0][0]; let sx = 0, sy = 0, mn = [1e9, 1e9], mx = [-1e9, -1e9];
    for (const [x, y] of job.cells) { const cx = x0 + wrapDx(x - x0, W); sx += cx + 0.5; sy += y + 0.5; mn = [Math.min(mn[0], cx), Math.min(mn[1], y)]; mx = [Math.max(mx[0], cx + 1), Math.max(mx[1], y + 1)]; }
    c.site = [sx / job.cells.length, sy / job.cells.length]; c.min = mn; c.max = mx; this.convoys.push(c);
    const src = sourceFor(this.plan, job.cells), from = src >= 0 ? this.plan.nodes[src] : null; c.airdrop = !from; c.fromName = from ? from.name : 'orbit';
    const fromPos = from ? from.centre : c.site; const tiles = job.cells.length;
    const crawlers = Math.max(1, Math.min(3, 1 + Math.floor(tiles / 3))), lifter = tiles >= 4 || c.airdrop || this.race === 3 || this.race === 4;
    const o = 0.32, corners = [[c.min[0] - o, c.min[1] - o], [c.max[0] + o, c.min[1] - o], [c.max[0] + o, c.max[1] + o], [c.min[0] - o, c.max[1] + o]].sort((a, b) => len2(a, fromPos) - len2(b, fromPos));
    for (let k = 0; k < crawlers; k++) {
      const v = this.alloc(); if (!v) return; v.convoy = c; c.crew.push(v);
      Object.assign(v, { kind: TK.Construction, craft: CR.Crawler, cargo: [0.85, 0.75, 0.5, 1], loaded: true, roundTrip: true, size: sizeOf(CR.Crawler), park: corners[k] });
      if (c.airdrop) { v.path = [corners[k]]; v.craft = CR.Lifter; v.size = sizeOf(CR.Lifter) * 0.85; v.pos = corners[k].slice(); v.alt = 4.5; v.cruise = 0.5; const a = this.rand() * 6.283; v.drift = [Math.sin(a), Math.cos(a)]; v.ground = false; v.len = 0; this.enter(v, P.Descend, -k * 0.6); continue; }
      const tmp = { craft: CR.Crawler }; const site = { centre: corners[k], min: [corners[k][0] - 0.5, corners[k][1] - 0.5], max: [corners[k][0] + 0.5, corners[k][1] + 0.5] };
      const ground = routePath(this.plan, this.world, tmp, from, site);
      if (ground) { v.path = tmp.path.map(p => p.slice()); v.path[0] = fromPos.slice(); } else { airPath(this.plan, tmp, fromPos, corners[k], Math.round(corners[k][0] * 13 + corners[k][1] * 7)); v.path = tmp.path; v.craft = CR.Lifter; v.size = sizeOf(CR.Lifter) * 0.85; }
      v.ground = ground; v.skims = skims(this.race, v.craft); v.cruise = ground ? cruiseAlt(this.race, v.craft) : 0.55; v.onRoad = false; v.baseSpeed = speedOf(this.race, v.craft, false);
      this.measure(v); v.pos = v.path[0].slice(); v.heading = this.headingAt(v, 0); v.s = 0; this.enter(v, P.Wait, -k * 0.55);
    }
    if (lifter) {
      const v = this.alloc(); if (!v) return; v.convoy = c; c.crew.push(v);
      Object.assign(v, { kind: TK.Construction, craft: CR.Lifter, loaded: true, roundTrip: true, cargo: [0.85, 0.75, 0.5, 1], size: sizeOf(CR.Lifter), park: c.site.slice(), ground: false, cruise: 0.6, baseSpeed: speedOf(this.race, CR.Lifter, false) });
      if (c.airdrop) { v.path = [c.site.slice()]; v.len = 0; v.pos = c.site.slice(); v.alt = 4.5; const a = this.rand() * 6.283; v.drift = [Math.sin(a), Math.cos(a)]; this.enter(v, P.Descend, -0.3); }
      else { const tmp = {}; airPath(this.plan, tmp, fromPos, c.site, Math.round(c.site[0] * 13 + c.site[1] * 7)); v.path = tmp.path; this.measure(v); v.pos = v.path[0].slice(); v.heading = this.headingAt(v, 0); v.s = 0; this.enter(v, P.Wait, -0.25); }
    }
  }
  stepConvoy(v, dt) {
    const c = v.convoy, job = c.job, building = !c.done && !job.paused && job.deliveryLeft <= 0;
    switch (v.phase) {
      case P.Wait: if (v.timer >= 0) { v.fade = 0; this.enter(v, P.Emerge, 0); } break;
      case P.Emerge: v.fade = Math.min(1, v.timer / v.dur); if (v.timer >= v.dur) this.enter(v, v.ground ? P.Cruise : P.Takeoff, 0); break;
      case P.Takeoff: { const k = Math.min(1, v.timer / v.dur); v.alt = Math.max(v.alt, smooth(k) * v.cruise); this.downwash(v, dt); if (v.timer >= v.dur) this.enter(v, P.Cruise, 0); break; }
      case P.Cruise: { let sp = v.baseSpeed; if (!v.back && !c.done && job.deliveryLeft > 0) sp = Math.max(v.baseSpeed * 0.3, Math.min(v.baseSpeed * 1.6, (v.len - v.s) / Math.max(0.3, job.deliveryLeft)));
        v.s += (v.back ? -sp : sp) * dt; this.locate(v); this.turn(v, this.headingAt(v, v.seg), dt, v.ground ? 7 : 3.2); if (v.ground) v.alt = v.cruise; this.trail(v, dt);
        if (!v.back && v.s >= v.len) { v.s = v.len; this.locate(v); this.enter(v, v.ground ? P.Work : P.Hover, 0); } break; }
      case P.Descend: { if (v.timer < 0) { v.fade = 0; break; } const k = Math.min(1, v.timer / 2.4), u = 1 - k; v.alt = v.cruise + u * u * 4; v.pos = [v.park[0] - v.drift[0] * u * u * 1.6, v.park[1] - v.drift[1] * u * u * 1.6]; v.heading = Math.atan2(v.drift[0], v.drift[1]); v.fade = 1 - Math.min(1, Math.max(0, (v.alt - 2.6) / 1.8)); this.contrail(v, dt); if (k >= 1) { v.pos = v.park.slice(); this.enter(v, P.Hover, 0); } break; }
      case P.Work: { v.fade = 1; const face = Math.atan2(wrapDx(c.site[0] - v.park[0], this.W), c.site[1] - v.park[1]); this.turn(v, face, dt, 3);
        const nudge = building ? Math.max(0, Math.sin(v.blink * 1.7 + v.id)) * 0.12 : 0; v.pos = [v.park[0] + Math.sin(v.heading) * nudge, v.park[1] + Math.cos(v.heading) * nudge];
        if (building) { v.loaded = false; if (this.rand() < dt * 6) this.spark([lerp(v.pos[0], c.site[0], this.rand(0.3, 0.6)), lerp(v.pos[1], c.site[1], this.rand(0.3, 0.6))], false); if (nudge > 0.06 && this.rand() < dt * 5) this.dustPuff(v, 0.6); } break; }
      case P.Hover: { v.fade = 1; const a = v.blink * 0.7 + v.id; v.pos = [lerp(v.pos[0], v.park[0] + Math.cos(a) * 0.14, 1 - Math.exp(-dt * 2)), lerp(v.pos[1], v.park[1] + Math.sin(a) * 0.14, 1 - Math.exp(-dt * 2))]; v.heading += dt * 0.25; v.alt = lerp(v.alt, v.cruise + Math.sin(v.blink * 1.3) * 0.05, 1 - Math.exp(-dt * 3));
        if (building && this.rand() < dt * 3) this.spark([c.site[0] + this.rand(-0.3, 0.3), c.site[1] + this.rand(-0.3, 0.3)], false); break; }
    }
  }
  puff(at, vel, life, s0, s1, col, cell, air, rot = 0, spin = 0) { if (this.parts.length >= this.q.maxP) return; this.parts.push({ pos: at.slice(), vel: vel.slice(), life, s0, s1, col, a0: col[3], cell, air, rot, spin, age: 0 }); }
  stepParticles(dt) { this.parts = this.parts.filter(p => { p.age += dt; if (p.age >= p.life) return false; p.pos[0] += p.vel[0] * dt; p.pos[1] += p.vel[1] * dt; const f = 1 - Math.min(1, dt * 1.8); p.vel[0] *= f; p.vel[1] *= f; p.rot += p.spin * dt; return true; }); }
  overWater(g) { const x = ((Math.floor(g[0]) % this.W) + this.W) % this.W, y = Math.floor(g[1]); return y >= 0 && y < this.H && isWater(this.world.terrain[y][x]); }
  fwd(v) { return [Math.sin(v.heading), Math.cos(v.heading)]; }
  downwash(v, dt) { v.puffT -= dt; const low = 1 - Math.min(1, v.alt / Math.max(0.2, v.cruise)); if (v.puffT > 0 || low < 0.15) return; v.puffT = 0.06;
    const water = this.overWater(v.pos), dust = water ? [0.85, 0.95, 1, 0.6] : DUST(this.race);
    for (let k = 0; k < 2; k++) { const a = this.rand() * Math.PI * 2, d = [Math.cos(a), Math.sin(a)], sp = this.rand(0.9, 1.5) * low; this.puff([v.pos[0] + d[0] * 0.12, v.pos[1] + d[1] * 0.12], [d[0] * sp, d[1] * sp], this.rand(0.45, 0.7), 0.07, 0.26, [dust[0], dust[1], dust[2], dust[3] * low], C.Dot, false); }
    if (this.rand() < 0.25) this.puff(v.pos, [0, 0], 0.55, 0.15, 0.8, [1, 1, 1, 0.35 * low], C.Ring, false);
    if (this.race === 2) this.puff(v.pos, [this.rand(-0.2, 0.2), this.rand(0.1, 0.4)], 0.5, 0.05, 0.02, TRAIL[2], C.Dot, true);
    if (this.race === 4 && this.rand() < 0.4) this.leaf(v.pos); }
  dustPuff(v, s) { const f = this.fwd(v), back = [v.pos[0] - f[0] * v.size * 0.45, v.pos[1] - f[1] * v.size * 0.45], k = this.rand(-0.12, 0.12), side = [f[1] * k, -f[0] * k], c = DUST(this.race);
    this.puff([back[0] + side[0], back[1] + side[1]], [-f[0] * 0.3 + side[0], -f[1] * 0.3 + side[1]], this.rand(0.5, 0.8), 0.06, 0.24 * s + 0.05, [c[0], c[1], c[2], c[3] * s], C.Dot, false); }
  spark(at, air) { const a = this.rand() * Math.PI * 2, sp = this.rand(0.3, 0.9); this.puff(at, [Math.cos(a) * sp, Math.sin(a) * sp], this.rand(0.18, 0.35), 0.09, 0.02, [1, this.rand(0.75, 0.95), 0.45, 1], C.Glint, air); }
  leaf(at) { const t = this.rand(); this.puff(at, [this.rand(-0.3, 0.3), this.rand(-0.3, 0.1)], this.rand(0.9, 1.4), 0.13, 0.1, [lerp(0.55, 0.95, t), lerp(0.8, 0.85, t), 0.3, 0.95], C.Leaf, true, this.rand() * 6.28, this.rand(-3, 3)); }
  trail(v, dt) { v.trailT -= dt; if (v.trailT > 0) return; const f = this.fwd(v), tail = [v.pos[0] - f[0] * v.size * 0.5, v.pos[1] - f[1] * v.size * 0.5];
    if (v.ground) { const water = v.skims && this.overWater(v.pos);
      if (water) { v.trailT = 0.07; this.puff(tail, [-f[0] * 0.15, -f[1] * 0.15], 0.9, 0.14, 0.42, [0.85, 0.97, 1, 0.55], C.Streak, false, -v.heading + Math.PI / 2, 0); }
      else if (v.skims) { v.trailT = 0.12; this.puff(tail, [-f[0] * 0.2, -f[1] * 0.2], 0.5, 0.06, 0.16, this.race === 3 ? [0.9, 0.95, 1, 0.5] : [0.8, 0.95, 1, 0.35], C.Dot, false); }
      else { v.trailT = v.onRoad ? 0.3 : 0.11; this.dustPuff(v, v.onRoad ? 0.4 : 1); }
      if (this.race === 2 && this.rand() < 0.6) this.puff(tail, [this.rand(-0.15, 0.15), this.rand(0.2, 0.5)], this.rand(0.4, 0.7), 0.05, 0.015, TRAIL[2], C.Dot, true); return; }
    const r = this.race;
    if (r === 1) { v.trailT = 0.09; this.puff(tail, [-f[0] * 0.2, -f[1] * 0.2], 0.5, 0.05, 0.12, TRAIL[1], C.Dot, true); }
    else if (r === 2) { v.trailT = 0.05; this.puff(tail, [-f[0] * 0.25 + this.rand(-0.15, 0.15), -f[1] * 0.25 + this.rand(-0.15, 0.15)], this.rand(0.35, 0.6), 0.06, 0.015, TRAIL[2], C.Dot, true); }
    else if (r === 3) { v.trailT = 0.08; this.puff([tail[0] + this.rand(-0.1, 0.1), tail[1] + this.rand(-0.1, 0.1)], [-f[0] * 0.1, -f[1] * 0.1], this.rand(0.4, 0.6), 0.11, 0.02, TRAIL[3], C.Glint, true); }
    else if (r === 4) { v.trailT = 0.11; if (this.rand() < 0.45) this.leaf(tail); else this.puff(tail, [-f[0] * 0.15, -f[1] * 0.15], 0.8, 0.04, 0.08, TRAIL[4], C.Dot, true); }
    else { v.trailT = 0.08; this.puff(tail, [-f[0] * 0.2, -f[1] * 0.2], 0.45, 0.05, 0.13, TRAIL[0], C.Dot, true); } }
  contrail(v, dt) { v.trailT -= dt; if (v.trailT > 0 || v.fade < 0.05) return; v.trailT = 0.05; const c = this.race === 2 ? [1, 0.6, 0.25, 0.7] : [0.95, 0.96, 1, 0.5]; this.puff(v.pos, [0, 0], 0.9, 0.07 + v.alt * 0.03, 0.25, [c[0], c[1], c[2], c[3] * v.fade], C.Dot, true); }
  tick(dt) { this.clock += dt; this.spawn(dt); for (const v of this.veh) if (v.alive) this.step(v, dt); this.veh = this.veh.filter(v => v.alive); this.stepParticles(dt); }
}

// ---- Drawing (SurfaceTraffic.Emit) ---------------------------------------------------------------------
export function drawWorld(cv, world, tilePx, ox, oy, night) {
  const { W, H } = world;
  const tile = (x, y, inset, c) => cv.rect(ox + x * tilePx + inset, oy + y * tilePx + inset, ox + (x + 1) * tilePx - inset, oy + (y + 1) * tilePx - inset, c);
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) { const c = TCOL[world.terrain[y][x]], j = (hash(x, y, 3) - 0.5) * 0.06; tile(x, y, 0, [c[0] + j, c[1] + j, c[2] + j, 1]); }
  const rs = new Set(world.roads.map(([x, y]) => x + ',' + y)), road = [0.36, 0.36, 0.38, 1], r0 = tilePx * 0.15;
  for (const [x, y] of world.roads) { const x0 = ox + x * tilePx, y0 = oy + y * tilePx; cv.rect(x0 + r0, y0 + r0, x0 + tilePx - r0, y0 + tilePx - r0, road);
    if (rs.has((x + 1) + ',' + y)) cv.rect(x0 + tilePx / 2, y0 + r0, x0 + tilePx * 1.5, y0 + tilePx - r0, road);
    if (rs.has(x + ',' + (y + 1))) cv.rect(x0 + r0, y0 + tilePx / 2, x0 + tilePx - r0, y0 + tilePx * 1.5, road); }
  for (const b of world.buildings) { const col = BT[b.type].col; for (const [x, y] of b.cells) { tile(x, y, 0, [col[0] * 0.5, col[1] * 0.5, col[2] * 0.5, 1]); tile(x, y, 2, [...col, 1]); } }
  for (const j of world.jobs) for (const [x, y] of j.cells) { tile(x, y, 1, [0.95, 0.8, 0.35, 0.28]); const p = j.progress ?? 0; if (p > 0) cv.rect(ox + x * tilePx + 2, oy + y * tilePx + 2, ox + (x + 1) * tilePx - 2, oy + (y + p) * tilePx - 2, [...BT[j.type].col.slice(0, 3), 0.6]); }
  if (night) for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) { const n = night(x + 0.5, y + 0.5); if (n > 0) tile(x, y, 0, [0.02, 0.03, 0.08, 0.5 * n]); }
}

export function drawTraffic(cv, sim, tilePx, ox, oy, nightFn, hovered) {
  const Px = (t, m) => Math.max(m, t * tilePx);
  const Q = (cell, gx, gy, w, h, ang, col) => cv.quad(cell, ox + gx * tilePx, oy + gy * tilePx, w, h, ang, col);
  const night = g => nightFn ? nightFn(g[0], g[1]) : 0.35;
  const fx = tilePx >= 9;
  const drawP = p => { const k = p.age / p.life, s = Px(lerp(p.s0, p.s1, k), 1.5); let a = p.a0 * (1 - k) * (k < 0.15 ? k / 0.15 : 1); if (p.cell === C.Glint) a *= 0.6 + 0.4 * Math.sin(p.age * 40); Q(p.cell, p.pos[0], p.pos[1], s, p.cell === C.Streak ? s * 0.5 : s, p.rot, [p.col[0], p.col[1], p.col[2], a]); };
  const cell = v => v.craft + sim.race * 4;
  const dims = v => { const sc = 1 + 0.3 * Math.min(v.alt, 4.5), s = Px(v.size * (sim.race === 2 && v.ground ? 1.1 : 1), 5) * sc; return [s * (1 - 0.38 * Math.abs(v.bank)), s]; };
  const dpos = v => v.side === 0 ? v.pos : [v.pos[0] + Math.cos(v.heading) * v.side, v.pos[1] - Math.sin(v.heading) * v.side];
  const live = sim.veh.filter(v => v.alive && v.fade > 0 && v.phase !== P.Wait);
  if (fx) sim.parts.filter(p => !p.air).forEach(drawP);
  for (const v of live) { const p = dpos(v), [w, h] = dims(v), alt = Math.min(v.alt, 3), a = (v.ground ? 0.38 : lerp(0.34, 0.1, Math.min(1, alt / 2.5))) * v.fade, off = v.ground ? 0.05 : 0.06 + alt * 0.45, sh = 1 / (1 + 0.3 * Math.min(v.alt, 4.5)) * (1 + alt * 0.08);
    Q(cell(v), p[0] + off * 0.65, p[1] - off, w * sh, h * sh, v.heading, [0, 0, 0, a]); }
  const body = v => { const p = dpos(v), [w, h] = dims(v); Q(cell(v), p[0], p[1], w, h, v.heading, [1, 1, 1, v.fade]);
    if (v.loaded && v.cargo[3] > 0 && v.craft !== CR.Shuttle) { const f = sim.fwd(v), back = v.craft === CR.Hauler ? -0.12 : 0.02, cl = v.convoy && v.craft === CR.Crawler ? C.Girder : C.Cargo, cs = cl === C.Girder ? 0.75 : 0.85;
      Q(cl, p[0] + f[0] * back * v.size, p[1] + f[1] * back * v.size, w * cs, h * cs, v.heading, [v.cargo[0], v.cargo[1], v.cargo[2], v.fade]); } };
  live.filter(v => v.alt < 0.2).forEach(body);
  for (const v of live) if (v.convoy && v.phase === P.Hover && !v.convoy.done) { const c = v.convoy, building = !c.job.paused && c.job.deliveryLeft <= 0, drop = building ? 0.5 + 0.5 * Math.sin(v.blink * 0.9) : 0.15;
    const top = v.pos, load = [top[0] + 0.06 * Math.sin(v.blink * 2.1), top[1] - (0.05 + drop * 0.35)], mid = [(top[0] + load[0]) / 2, (top[1] + load[1]) / 2];
    Q(C.Solid, mid[0], mid[1], Math.max(1, tilePx * 0.025), Math.max(1, len2(top, load) * tilePx), Math.atan2(load[0] - top[0], load[1] - top[1]), [0.1, 0.1, 0.12, 0.8]);
    Q(C.Girder, load[0], load[1], Px(0.42, 6), Px(0.42, 6), 0, [0.95, 0.78, 0.35, 1]); }
  live.filter(v => v.alt >= 0.2 && v.alt < 0.8).forEach(body);
  live.filter(v => v.alt >= 0.8).forEach(body);
  if (fx) sim.parts.filter(p => p.air).forEach(drawP);
  const L = (at, sz, mn, c, a) => { const s = Px(sz, mn); Q(C.Dot, at[0], at[1], s, s, 0, [c[0], c[1], c[2], Math.max(0, Math.min(1, a))]); };
  const add = (p, k, q) => [p[0] + k[0] * q, p[1] + k[1] * q];
  for (const v of live) { if (v.fade <= 0.05) continue;
    const pos = dpos(v), n = night(pos), sc = 1 + 0.3 * Math.min(v.alt, 4.5), sz = v.size * sc, f = sim.fwd(v), r = [f[1], -f[0]], baseA = (0.45 + 0.55 * n) * v.fade, gm = 1 + n * 1.0;
    const vertical = v.phase === P.Takeoff || v.phase === P.Land || v.phase === P.Descend;
    if (n > 0.2) L(pos, 0.8 * sz, 5, v.ground ? [1, 0.9, 0.7] : sim.lamp, 0.3 * n * v.fade);
    if (v.ground) { const hl = 0.25 + 0.75 * n, nose = add(pos, f, sz * 0.48); L(add(nose, r, sz * 0.2), 0.1 * gm, 2, [1, 0.95, 0.75], hl * v.fade); L(add(nose, r, -sz * 0.2), 0.1 * gm, 2, [1, 0.95, 0.75], hl * v.fade);
      if (n > 0.3 && v.phase === P.Cruise) { const beam = add(pos, f, sz * 1.05); Q(C.Dot, beam[0], beam[1], Px(0.4, 4), Px(0.75, 6), v.heading, [1, 0.93, 0.7, 0.4 * n * v.fade]); }
      if (n > 0.25) { const tail = add(pos, f, -sz * 0.48); L(add(tail, r, sz * 0.22), 0.06, 1.5, [1, 0.15, 0.1], n * v.fade); L(add(tail, r, -sz * 0.22), 0.06, 1.5, [1, 0.15, 0.1], n * v.fade); } }
    else { const lt = add(add(pos, r, -sz * 0.46), f, -sz * 0.05), rt = add(add(pos, r, sz * 0.46), f, -sz * 0.05);
      if (sim.race === 0 || sim.race === 2) { const on = (v.blink % 1.1) < 0.16 ? 1 : 0.35; L(lt, 0.1 * gm, 2, [1, 0.2, 0.15], baseA * on); L(rt, 0.1 * gm, 2, [0.2, 1, 0.35], baseA * on); }
      else { const br = 0.55 + 0.45 * Math.sin(v.blink * 2.2); L(lt, 0.1 * gm, 2, sim.lamp, baseA * br); L(rt, 0.1 * gm, 2, sim.lamp, baseA * br); }
      L(add(pos, f, -sz * 0.5), 0.12 * gm, 2.5, sim.engine, (0.5 + 0.4 * n) * v.fade); }
    if (vertical) { const bl = 0.6 + 0.4 * Math.sin(v.blink * 14); L(add(pos, f, sz * 0.35), 0.14 * gm, 3, [1, 1, 0.92], (0.7 + 0.3 * n) * v.fade * bl);
      const alt = Math.min(v.alt, 3), off = 0.06 + alt * 0.45; L([pos[0] + off * 0.65, pos[1] - off], 0.55, 6, [1, 0.97, 0.85], (0.12 + 0.25 * n) * v.fade * Math.max(0, Math.min(1, 1.2 - alt * 0.4))); L(pos, 0.22, 4, sim.engine, 0.55 * v.fade); }
    if (v.kind === TK.Construction && (!v.convoy || !v.convoy.done || v.phase === P.Cruise)) { if (!(v.convoy && v.convoy.job.paused)) { const beacon = ((v.blink * 1.4) % 1) < 0.5 ? 1 : 0.25; L(add(pos, f, sz * 0.05), 0.13 * gm, 2.5, [1, 0.68, 0.12], beacon * v.fade); } }
    else if (v.kind === TK.Service) { const red = (v.blink % 0.5) < 0.25; L(pos, 0.12 * gm, 2.5, red ? [1, 0.2, 0.2] : [1, 1, 1], 0.9 * v.fade); }
  }
  if (hovered && hovered.alive) { const v = hovered, p = dpos(v), [w, h] = dims(v), ring = Math.max(w, h) * 1.4; Q(C.Ring, p[0], p[1], ring, ring, 0, [1, 0.92, 0.45, 0.9]);
    if (v.path.length >= 2) { const dir = v.back ? -1 : 1; let s = v.s + dir * 0.38 * 1.5, seg = v.seg, dots = 0;
      while (dots < 80 && s > 0 && s < v.len) { while (seg < v.path.length - 2 && v.cum[seg + 1] < s) seg++; while (seg > 0 && v.cum[seg] > s) seg--; const a = v.cum[seg], b = v.cum[seg + 1], t = b > a ? (s - a) / (b - a) : 0;
        Q(C.Dot, lerp(v.path[seg][0], v.path[seg + 1][0], t), lerp(v.path[seg][1], v.path[seg + 1][1], t), Px(0.13, 3), Px(0.13, 3), 0, [1, 0.92, 0.45, 0.75]); s += dir * 0.38; dots++; }
      const end = v.back ? v.path[0] : v.path[v.path.length - 1], er = Px(0.8, 10); Q(C.Ring, end[0], end[1], er, er, 0, [1, 0.92, 0.45, 0.6]); } }
}
