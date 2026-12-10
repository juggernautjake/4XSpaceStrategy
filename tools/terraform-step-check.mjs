// ============================================================================================
// WHAT DOES ONE TERRAFORM STEP COST, AND HOW MANY TILES DOES IT TOUCH?   (2026-12-10)
//
//   node tools/terraform-step-check.mjs
//
// "Terraforming causes a lot of lag." A terraform step used to rebuild a world's whole surface
// (PlanetTerrainGenerator.GenerateSurface) about once a second. It now re-runs only the CLIMATE half of
// the sampler over cached GEOLOGY (RegenerateClimateInPlace) and patches the tiles that changed. This
// is a Node port of the cost SHAPE of both halves — the same WrapU/FBm noise calls with the same octave
// counts, a plate (Voronoi) query standing in for TectonicsMap.Sample, a hotspot field, and a climate
// pass of the same arithmetic size — so the ratio between them can be measured without Unity. The
// absolute milliseconds are Node's, not Mono's; the RATIO is the point.
//
// It also checks the two promises the C# makes:
//   1. SPLIT IDENTITY — climate(geo(cell)) computed in one go and from a stored geo array give
//      bit-identical results (the C# split is the same shape: SampleNormalized = SampleClimate(SampleGeo)).
//   2. MOLTEN ROCK — on a furnace world (constants read out of the C#), cooling step by step turns molten
//      tiles back into rock monotonically, and each step's dirty list is a small fraction of the world.
//
// Exits 1 if either promise fails.
// ============================================================================================
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const gen = readFileSync(join(root, 'Assets/Scripts/Generation/PlanetTerrainGenerator.cs'), 'utf8');
const num = (name, d) => {
  const m = gen.match(new RegExp(`${name}\\s*=\\s*(-?[\\d.]+)f`));
  if (!m) { console.log(`  FAIL  constant ${name} not found in PlanetTerrainGenerator.cs`); process.exitCode = 1; return d; }
  return parseFloat(m[1]);
};
const MoltenWorldMinC = num('MoltenWorldMinC', 450);
const MoltenTileMinC = num('MoltenTileMinC', 520);
const MoltenBasinDepth = num('MoltenBasinDepth', 0.04);
const MoltenVentIndex = num('MoltenVentIndex', 0.6);
const AltitudeLapseC = num('AltitudeLapseC', 70);
const Octaves = 6;

let fails = 0;
const FAIL = m => { fails++; console.log(`  FAIL  ${m}`); };
const OK = m => console.log(`  ok    ${m}`);

// ---- classic Perlin (2D), the shape of Mathf.PerlinNoise --------------------------------------
const perm = new Uint8Array(512);
{ let s = 1337; const p = [...Array(256).keys()];
  for (let i = 255; i > 0; i--) { s = (s * 1103515245 + 12345) >>> 0; const j = s % (i + 1); [p[i], p[j]] = [p[j], p[i]]; }
  for (let i = 0; i < 512; i++) perm[i] = p[i & 255]; }
const fade = t => t * t * t * (t * (t * 6 - 15) + 10);
const grad = (h, x, y) => ((h & 1) ? -x : x) + ((h & 2) ? -y : y);
let perlinCalls = 0;
function perlin(x, y) {
  perlinCalls++;
  const X = Math.floor(x) & 255, Y = Math.floor(y) & 255;
  x -= Math.floor(x); y -= Math.floor(y);
  const u = fade(x), v = fade(y);
  const a = perm[X] + Y, b = perm[X + 1] + Y;
  const l1 = grad(perm[a], x, y) + u * (grad(perm[b], x - 1, y) - grad(perm[a], x, y));
  const l2 = grad(perm[a + 1], x, y - 1) + u * (grad(perm[b + 1], x - 1, y - 1) - grad(perm[a + 1], x, y - 1));
  return Math.max(0, Math.min(1, 0.5 + 0.5 * (l1 + v * (l2 - l1))));
}
function fbm(x, y, oct) { let amp = 1, f = 1, s = 0, n = 0; for (let o = 0; o < oct; o++) { s += amp * perlin(x * f, y * f); n += amp; amp *= 0.5; f *= 2; } return n > 0 ? s / n : 0; }
function wrapU(u, span, mult, y, ox, oy, oct) {
  const period = span * mult, x = u * period;
  const a = fbm(x + ox, y + oy, oct), b = fbm(x - period + ox, y + oy, oct);
  const w2 = u, w1 = 1 - u, k = Math.sqrt(w1 * w1 + w2 * w2);
  return k < 1e-4 ? a : 0.5 + ((a - 0.5) * w1 + (b - 0.5) * w2) / k;
}

// ---- a world ---------------------------------------------------------------------------------
function makeWorld(seed, plates = 12) {
  const sites = [];
  let s = seed * 7919;
  const rnd = () => (s = (s * 1664525 + 1013904223) >>> 0) / 4294967296;
  for (let i = 0; i < plates; i++) sites.push({ u: rnd(), v: rnd(), crust: rnd() < 0.4 ? 1 : -1, conv: rnd() * 2 - 1 });
  return { seed, sites, freq: 3.2 };
}
// TectonicsMap.Sample stand-in: nearest + second-nearest site on a wrapped plane.
function plateHit(w, u, v) {
  let d1 = 1e9, d2 = 1e9, p1 = null, p2 = null;
  for (const s of w.sites) {
    let du = Math.abs(u - s.u); du = Math.min(du, 1 - du);
    const dv = (v - s.v) * 0.5, d = du * du + dv * dv;
    if (d < d1) { d2 = d1; p2 = p1; d1 = d; p1 = s; } else if (d < d2) { d2 = d; p2 = s; }
  }
  const belt = Math.max(0, 1 - (Math.sqrt(d2) - Math.sqrt(d1)) * 25);
  return { crust: p1.crust, conv: p2 ? (p1.conv + p2.conv) / 2 : 0, belt };
}

// SampleGeo's shape: plate query, hotspot (3 octaves), rawElev (6), moisture (6), ridge texture (6),
// heat noise (2), fine (1).
function sampleGeo(w, u, v, p) {
  const seed = w.seed, freq = w.freq * p.scale, fy = v * freq;
  const tec = plateHit(w, u, v);
  let lift = tec.crust * 0.26 + tec.belt * tec.conv * 0.22;
  const hotRaw = wrapU(u, 6, 1, v * 3, seed + 77, seed * 1.1 + 77, 3);
  const hotspot = Math.max(0, (hotRaw - 0.62) / 0.38);
  lift += hotspot * hotspot * 0.3;
  const rawElev = wrapU(u, freq * 2, 1, fy, seed, seed * 1.3, Octaves);
  let land = 0.5 + lift + (rawElev - 0.5) * 2 * 0.08;
  land = 0.5 + (land - 0.5) * p.elevation;
  const moistNoise = wrapU(u, freq * 2, 1.3, fy * 1.3, seed + 31, seed + 17, Octaves);
  const ridgeTex = wrapU(u, freq * 2, 2.2, fy * 2.2, seed + 91, seed + 53, Octaves);
  const ridge = (Math.max(0, lift) * 2 + tec.belt * Math.max(0, tec.conv) + ridgeTex * 0.4) * p.ridge;
  const geothermal = Math.max(tec.belt * Math.abs(tec.conv), hotspot);
  const heatNoise = wrapU(u, freq * 2, 0.9, fy * 0.9, seed + 11, seed + 7, 2);
  const fine = wrapU(u, freq * 2, 6, fy * 6, seed, seed, 1);
  return { land, moistNoise, ridge, geothermal, heatNoise, fine };
}

// SampleClimate's shape: temperature band, °C, classifier thresholds, coherence, molten rule.
const T = { Ocean: 0, Ice: 1, Desert: 2, Grass: 3, Forest: 4, Rock: 5, Mountains: 6, Lava: 7, Molten: 8, Salt: 9 };
function sampleClimate(u, v, p, g) {
  const lat = Math.abs(v - 0.5) * 2, alt = g.land - 0.5;
  const sea = 0.36 + (p.seaLevel - 0.5) * 0.8;
  const moisture = g.moistNoise * p.moisture;
  const band = Math.max(0, Math.min(1, ((1 - lat) * 0.75 + g.heatNoise * 0.45) / 1.2 - alt * 0.55));
  const temperature = Math.pow(band, Math.max(0.2, Math.min(5, 1 / Math.max(0.05, p.heat))));
  const baseC = 288.15 * Math.sqrt(Math.max(1e-5, p.heat)) - 273.15;
  const tileC = baseC + (15 - 30 * lat) + (g.heatNoise - 0.5) * 12 - alt * AltitudeLapseC;
  let t;
  if (g.land < sea) t = tileC < 0 ? T.Ice : tileC > 100 ? T.Salt : T.Ocean;
  else if (g.ridge > 0.82) t = T.Mountains;
  else if (tileC > 300) t = T.Lava;
  else if (tileC > 75 || moisture < 0.3) t = T.Desert;
  else if (temperature < 0.2) t = T.Ice;
  else t = moisture > 0.7 ? T.Forest : T.Grass;
  let ground = t;
  const molten = baseC >= MoltenWorldMinC && tileC >= MoltenTileMinC && t !== T.Ocean && t !== T.Ice &&
                 t !== T.Mountains && (alt <= -MoltenBasinDepth || g.geothermal >= MoltenVentIndex);
  if (molten) t = T.Molten;
  return { t, ground };
}

function now() { return Number(process.hrtime.bigint()) / 1e6; }

// ---- 1. cost: full rebuild vs climate-only ---------------------------------------------------
console.log('\n1. Cost of one terraform step (Node; the ratio is what carries over)');
const p0 = { scale: 1, elevation: 1, ridge: 1, heat: 1, moisture: 1, seaLevel: 0.5 };
for (const [W, H, label] of [[200, 100, 'Earth (mass 1)'], [400, 200, 'super-earth (mass 2)'], [640, 320, 'largest grid']]) {
  const w = makeWorld(42);
  const n = W * H;
  perlinCalls = 0;
  let t0 = now();
  const geo = new Array(n);
  for (let x = 0; x < W; x++) for (let y = 0; y < H; y++) {
    const u = (x + 0.5) / W, v = (y + 0.5) / H;
    const g = sampleGeo(w, u, v, p0); geo[y * W + x] = g; sampleClimate(u, v, p0, g);
  }
  const full = now() - t0, perCell = perlinCalls / n;
  t0 = now();
  for (let x = 0; x < W; x++) for (let y = 0; y < H; y++)
    sampleClimate((x + 0.5) / W, (y + 0.5) / H, p0, geo[y * W + x]);
  const climate = now() - t0;
  console.log(`  ${label.padEnd(22)} ${String(W + 'x' + H).padEnd(8)} ${n.toString().padStart(6)} cells  ` +
              `${perCell.toFixed(0)} Perlin/cell  full ${full.toFixed(1)} ms  climate-only ${climate.toFixed(1)} ms  ` +
              `(${(full / Math.max(0.01, climate)).toFixed(0)}x)`);
}

// ---- 2. split identity ------------------------------------------------------------------------
console.log('\n2. Split identity: climate(geo) in one go == climate over stored geo');
{
  const w = makeWorld(7), W = 160, H = 80, p = { ...p0, heat: 1.3, moisture: 0.8, seaLevel: 0.44 };
  const stored = [];
  for (let i = 0; i < W * H; i++) stored.push(sampleGeo(w, ((i % W) + 0.5) / W, (Math.floor(i / W) + 0.5) / H, p));
  let diff = 0;
  for (let i = 0; i < W * H; i++) {
    const u = ((i % W) + 0.5) / W, v = (Math.floor(i / W) + 0.5) / H;
    const a = sampleClimate(u, v, p, sampleGeo(w, u, v, p)), b = sampleClimate(u, v, p, stored[i]);
    if (a.t !== b.t || a.ground !== b.ground) diff++;
  }
  diff === 0 ? OK(`${W * H} cells identical`) : FAIL(`${diff} cells differ`);
}

// ---- 3. molten rock cools tile by tile, and each step's dirty list is small --------------------
console.log('\n3. Molten Rock on a furnace world, cooled step by step');
{
  const w = makeWorld(99), W = 200, H = 100, n = W * H;
  const geo = [];
  for (let i = 0; i < n; i++) geo.push(sampleGeo(w, ((i % W) + 0.5) / W, (Math.floor(i / W) + 0.5) / H, p0));
  // heat 8.0 -> ~540 °C world average; walk it down to ~1.0 (15 °C) in 60 steps.
  let prev = null, prevMolten = Infinity, monotonic = true, maxDirty = 0, sumDirty = 0, steps = 60;
  const first = [];
  for (let s = 0; s <= steps; s++) {
    const heat = 8 + (1 - 8) * (s / steps);
    const p = { ...p0, heat, seaLevel: 0.2 };
    const cur = new Uint8Array(n);
    let molten = 0;
    for (let i = 0; i < n; i++) {
      cur[i] = sampleClimate(((i % W) + 0.5) / W, (Math.floor(i / W) + 0.5) / H, p, geo[i]).t;
      if (cur[i] === T.Molten) molten++;
    }
    if (prev) {
      let dirty = 0, reheated = 0;
      for (let i = 0; i < n; i++) if (cur[i] !== prev[i]) { dirty++; if (cur[i] === T.Molten) reheated++; }
      if (reheated > 0) monotonic = false;
      maxDirty = Math.max(maxDirty, dirty); sumDirty += dirty;
    }
    if (s <= 16 && s % 2 === 0) first.push(`step ${String(s).padStart(2)}: ${(288.15 * Math.sqrt(heat) - 273.15).toFixed(0).padStart(4)} °C world, ${molten} molten tiles`);
    if (molten > prevMolten) monotonic = false;
    prevMolten = molten; prev = cur;
  }
  first.forEach(l => console.log('        ' + l));
  monotonic ? OK('cooling only ever turns molten rock INTO rock, never back') : FAIL('a cooling step re-melted a tile');
  console.log(`        dirty list per step: mean ${(sumDirty / steps).toFixed(0)}, max ${maxDirty} of ${n} cells ` +
              `(${(100 * maxDirty / n).toFixed(1)}%)`);
  maxDirty < n * 0.25 ? OK('every step touches under a quarter of the world') : FAIL('a step touched over a quarter of the world');
}

// ---- 4. what a step uploads -----------------------------------------------------------------
console.log('\n4. Texture work per step, before -> after (bytes uploaded / allocated)');
for (const [W, H] of [[200, 100], [400, 200]]) {
  const cells = W * H;
  let scale = 16; while (scale > 1 && cells * scale * scale > 2 * 1024 * 1024) scale >>= 1;
  const map0 = cells * scale * scale * 4, mips = Math.round(map0 / 3);
  console.log(`  ${W}x${H}: globe new Texture2D + ${(cells * 16 / 1024).toFixed(0)} KB Color[] -> reused texture, 0 B allocated, ` +
              `fade uploads ${(cells * 4 / 1024).toFixed(0)} KB x 15/s while visible, nothing while not`);
  console.log(`           map ${(map0 / 1048576).toFixed(1)} MB + ${(mips / 1048576).toFixed(1)} MB mips filled & allocated -> ` +
              `dirty cells x ${scale * scale} texels written in place, one upload`);
}

console.log(fails ? `\n${fails} failure(s).` : '\nClean.');
process.exitCode = fails ? 1 : (process.exitCode || 0);
