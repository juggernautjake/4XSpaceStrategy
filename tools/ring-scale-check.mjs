// ============================================================================================
// RINGS AND SCALE — what do rings, giant sizes and belt debris come out as? (2026-12-17)
//
//   node tools/ring-scale-check.mjs [--systems 2000] [--giant-scale 1.7] [--moon-cap 0.35]
//
// A Node port of the system layout (PlacementRings + MassRules + SolarSystemGenerator's ring loop, the
// same port as tools/system-composition-check.mjs, with its stale constants fixed) followed by
// RingRules: the ring roll (DebrisHash, ported with Math.imul so it is the same function), the fit into
// the room the layout leaves, and the star-belt debris width. Reports, per star class:
//
//   * how often a placement ring is SKIPPED because the previous body's reach swallowed it, and how
//     often the finished layout would need OrbitSafety to PUSH a body (bands overlapping) — the two
//     ways bigger worlds could change orbits; compare --giant-scale 1 (old) against the source value;
//   * ring incidence by kind (giant / ice giant / rocky), and fitted ring sizes in WORLD UNITS;
//   * star-belt debris band widths.
//
// Constants are read out of the C# so they cannot drift (a missing one fails loudly).
// docs/rings-and-scale.md quotes this tool's output.
// ============================================================================================
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const PROJ = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const argv = process.argv.slice(2);
const arg = (n, d) => { const i = argv.indexOf(n); return i >= 0 ? argv[i + 1] : d; };
const N = parseInt(arg('--systems', '4000'), 10);

const read = f => fs.readFileSync(path.join(PROJ, f), 'utf8');
const STAR = read('Assets/Scripts/Data/StarData.cs');
const MASS = read('Assets/Scripts/Generation/MassRules.cs');
const RINGS = read('Assets/Scripts/Generation/PlacementRings.cs');
const GEN = read('Assets/Scripts/Generation/SolarSystemGenerator.cs');
const CLASS = read('Assets/Scripts/Generation/WorldClassifier.cs');
const SAFE = read('Assets/Scripts/Systems/OrbitSafety.cs');

function num(src, re, what) {
  const m = new RegExp(re).exec(src);
  if (!m) { console.error(`FAIL  could not read ${what} — the constant moved or was renamed.`); process.exit(1); }
  return parseFloat(m[1]);
}

// ---- constants, straight from the source -----------------------------------------------------
const AU           = num(STAR, String.raw`public const float AU = ([\d.]+)f`, 'StarDatabase.AU');
const FLUX_MIN     = num(STAR, String.raw`FluxMin = ([\d.]+)f`, 'FluxMin');
const FLUX_MAX     = num(STAR, String.raw`FluxMax = ([\d.]+)f`, 'FluxMax');
const HZ_IN        = num(STAR, String.raw`HzInnerRel = ([\d.]+)f`, 'hzInner');
const HZ_OUT       = num(STAR, String.raw`HzOuterRel = ([\d.]+)f`, 'hzOuter');

const SSM          = num(MASS, String.raw`SsmPerSolarMass = ([\d.]+)f`, 'SsmPerSolarMass');
const BUDGET_MIN   = num(MASS, String.raw`BudgetMin = ([\d.]+)f`, 'BudgetMin');
const BUDGET_MAX   = num(MASS, String.raw`BudgetMax = ([\d.]+)f`, 'BudgetMax');
const TERR_MIN     = num(MASS, String.raw`TerrestrialMin = ([\d.]+)f`, 'TerrestrialMin');
const TERR_DEF     = num(MASS, String.raw`TerrestrialDefault = ([\d.]+)f`, 'TerrestrialDefault');
const TERR_MAX     = num(MASS, String.raw`TerrestrialMax = ([\d.]+)f`, 'TerrestrialMax');
const GIANT_MIN    = num(MASS, String.raw`GasGiantMin = ([\d.]+)f`, 'GasGiantMin');
const GIANT_MAX    = num(MASS, String.raw`GasGiantMax = ([\d.]+)f`, 'GasGiantMax');
const GIANT_STEP   = num(MASS, String.raw`GasGiantStep = ([\d.]+)f`, 'GasGiantStep');
const AST_MIN      = num(MASS, String.raw`AsteroidMin = ([\d.]+)f`, 'AsteroidMin');
const AST_MAX      = num(MASS, String.raw`AsteroidMax = ([\d.]+)f`, 'AsteroidMax');
const MOON_TERR    = num(MASS, String.raw`hostMass \* ([\d.]+)f;`, 'terrestrial moon share');

const RING_COUNT   = num(RINGS, String.raw`public const int Count = (\d+)`, 'PlacementRings.Count');
const INNER_REACH  = num(RINGS, String.raw`InnerBodyReach = ([\d.]+)f`, 'InnerBodyReach');
const MULTIPLES    = (() => {
  const m = /static readonly float\[\] Multiples = \{([^}]+)\}/.exec(RINGS);
  if (!m) { console.error('FAIL  could not read PlacementRings.Multiples'); process.exit(1); }
  return m[1].split(',').map(s => parseFloat(s)).filter(v => !Number.isNaN(v));
})();

const STAR_CLEAR   = num(SAFE, String.raw`StarClearance = ([\d.]+)f`, 'StarClearance');
const LANE_GAP     = num(SAFE, String.raw`LaneGap = ([\d.]+)f`, 'LaneGap');
const GIANT_FLOOR  = num(CLASS, String.raw`GasGiantMassFloor = ([\d.]+)f`, 'GasGiantMassFloor');
const FROST        = num(CLASS, String.raw`FrostLineRel = ([\d.]+)f`, 'FrostLineRel');
const HOT_REL = HZ_IN;
const TEMPERATE = HZ_OUT;
const HOT_GIANT    = num(CLASS, String.raw`HotGiantChance = ([\d.]+)f`, 'HotGiantChance');
const OUTER_GIANT  = num(GEN, String.raw`OuterGiantChance = ([\d.]+)f`, 'OuterGiantChance');
const GIANT_MOON_MAX = num(GEN, String.raw`GiantMoonMassMax = ([\d.]+)f`, 'GiantMoonMassMax');
const SPARSE_CHANCE  = num(GEN, String.raw`Random\.value < ([\d.]+)f\s*\n\s*\? Random\.Range\(1, 4\)`, 'sparse-system chance');
const MOONLESS = (() => {
  const m = /giantHost \? ([\d.]+)f : ([\d.]+)f\)\) moonPot = 0f/.exec(GEN);
  if (!m) { console.error('FAIL  could not read the moonless chances'); process.exit(1); }
  return { giant: parseFloat(m[1]), terr: parseFloat(m[2]) };
})();
const MOON_STOP    = num(GEN, String.raw`if \(m > 0 && Random\.value < ([\d.]+)f\) break;`, 'moon early-stop');
const RING_WEIGHT  = (() => {
  const m = /static readonly float\[\] RingWeight = \{([^}]+)\}/.exec(GEN);
  if (!m) { console.error('FAIL  could not read RingWeight'); process.exit(1); }
  return m[1].split(',').map(s => parseFloat(s)).filter(v => !Number.isNaN(v));
})();
const INCL_PLANET  = num(GEN, String.raw`float chance = isMoon \? [\d.]+f : ([\d.]+)f;`, 'planet inclination chance');
const INCL_MOON    = num(GEN, String.raw`float chance = isMoon \? ([\d.]+)f`, 'moon inclination chance');
const MAX_MOONS    = (() => {
  const m = /int maxMoons = giantHost \? (\d+) : (\d+);/.exec(GEN);
  if (!m) { console.error('FAIL  could not read maxMoons'); process.exit(1); }
  return { giant: +m[1], terr: +m[2] };
})();

// ---- the star table, from StarData.Roll ------------------------------------------------------
const CLASSES = {
  O: { lum: 50000, scale: 8.0, mass: 20 }, B: { lum: 2000, scale: 6.1, mass: 8 },
  A: { lum: 20,    scale: 4.2, mass: 2.5 }, F: { lum: 4,   scale: 3.4, mass: 1.4 },
  G: { lum: 1,     scale: 2.9, mass: 1.0 }, K: { lum: 0.3, scale: 2.4, mass: 0.7 },
  M: { lum: 0.05,  scale: 1.9, mass: 0.3 },
};
// The visualScale multiplier in StarData.Roll — read so the x2 -> x4 change is picked up here too.
const STAR_SCALE_MUL = num(STAR, String.raw`s\.visualScale = baseScale \* ([\d.]+)f \* lumFactor`, 'star visualScale multiplier');

const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const rnd = () => Math.random();
const range = (a, b) => a + Math.random() * (b - a);
const bell = () => (rnd() + rnd()) * 0.5;
const fluxScale = lum => clamp(Math.pow(Math.max(0.02, lum), 0.30), FLUX_MIN, FLUX_MAX);

function rollStar(cls) {
  const c = CLASSES[cls];
  const lum = c.lum * range(0.45, 1.9);
  const mass = c.mass * range(0.65, 1.55);
  const lumFactor = Math.pow(Math.max(0.001, lum / c.lum), 0.12);
  const visualScale = c.scale * STAR_SCALE_MUL * lumFactor * range(0.85, 1.18);
  const reach = fluxScale(lum) * AU;
  return {
    cls, lum, mass, visualScale, reference: reach,
    hzInner: HZ_IN * reach, hzOuter: HZ_OUT * reach,
    hasZone: cls !== 'O' && cls !== 'B',
  };
}

// ---- PlacementRings ---------------------------------------------------------------------------
const INNER_RINGS = num(RINGS, 'InnerRings = ([0-9]+)', 'PlacementRings.InnerRings');
function ringRadii(star) {
  const r = Math.max(1, star.reference);
  const out = MULTIPLES.map(m => m * r);
  const need = star.visualScale * 0.5 + STAR_CLEAR + INNER_REACH;
  if (out[0] >= need) return out;

  const hi = (star.hasZone && star.hzInner > need) ? star.hzInner : out[INNER_RINGS];
  if (hi <= need) { const shift = need - out[0]; return out.map(v => v + shift); }
  for (let i = 0; i < INNER_RINGS; i++) out[i] = need + (hi - need) * ((i + 0.5) / INNER_RINGS);
  return out;
}

// ---- MassRules --------------------------------------------------------------------------------
const qTerr  = m => clamp(Math.round(m * 10) / 10, TERR_MIN, TERR_MAX);
const qGiant = m => clamp(Math.round(m / GIANT_STEP) * GIANT_STEP, GIANT_MIN, GIANT_MAX);
const qMoon  = m => Math.max(AST_MIN, Math.round(m * 10) / 10);

function giantCeiling(cap) {
  const c = Math.floor(cap / GIANT_STEP) * GIANT_STEP;
  return c < GIANT_MIN ? 0 : Math.min(c, GIANT_MAX);
}
function rollGiant(cap) {
  const ceil = giantCeiling(cap);
  if (ceil <= 0) return 0;
  return Math.min(qGiant(GIANT_MIN + (GIANT_MAX - GIANT_MIN) * bell()), ceil);
}
function rollTerrestrial(bandMax, cap) {
  const hi = clamp(Math.min(bandMax, cap), TERR_MIN, TERR_MAX);
  if (hi <= TERR_MIN) return TERR_MIN;
  const t = bell() * 2 - 1;
  const m = t < 0 ? TERR_DEF + t * (TERR_DEF - TERR_MIN) : TERR_DEF + t * (hi - TERR_DEF);
  return clamp(qTerr(m), TERR_MIN, hi);
}
function rollAsteroid(cap) {
  const hi = clamp(cap, AST_MIN, AST_MAX);
  return clamp(clamp(Math.round(range(AST_MIN, AST_MAX) * 10) / 10, AST_MIN, AST_MAX), AST_MIN, hi);
}
function rollMoon(remaining) {
  if (remaining < AST_MIN) return 0;
  let r = rnd(); r *= r;
  const m = qMoon(AST_MIN + (remaining - AST_MIN) * r);
  return m > remaining ? qMoon(remaining) : m;
}
const moonBudget = h => h <= 0 ? 0 : (h >= GIANT_FLOOR ? h / 10 : h * MOON_TERR);
const GIANT_VIS_SRC = num(MASS, 'GasGiantDiameterScale = ([0-9.]+)f', 'GasGiantDiameterScale');
const GIANT_VIS = parseFloat(arg('--giant-scale', String(GIANT_VIS_SRC)));
const PLANET_K = num(MASS, String.raw`PlanetDiameterPerCubeRootMass = ([\d.]+)f`, 'PlanetDiameterPerCubeRootMass');
const MOON_K = num(MASS, String.raw`MoonDiameterPerCubeRootMass = ([\d.]+)f`, 'MoonDiameterPerCubeRootMass');
const MOON_CAP = parseFloat(arg('--moon-cap', '0'));   // 0 = read MoonMaxOfHost from the source
const visualDiameter = (mass, isMoon, hostDia = 0) => {
  let d = Math.pow(Math.max(mass, 0.0001), 1 / 3) * (isMoon ? MOON_K : PLANET_K);
  if (!isMoon && mass >= GIANT_FLOOR) d *= GIANT_VIS;
  d = Math.max(isMoon ? 0.10 : 0.18, d);
  if (isMoon && hostDia > 0 && MOON_CAP_K > 0) d = Math.min(d, Math.max(0.10, hostDia * MOON_CAP_K));
  return d;
};

// ---- the ring loop ----------------------------------------------------------------------------
function terrestrialBandMax(rel) {
  if (rel < HOT_REL) return 1.4;
  if (rel <= TEMPERATE) return 2.6;
  return TERR_MAX;
}
// A belt needs three planets already down, and a system-wide cap. See SolarSystemGenerator.
const BELT_MIN_PLANETS = 3;
const BELT_CAP_MAX = 4;

function rollBeltCap() {
  const r = rnd();
  if (r < 0.62) return 1;
  if (r < 0.87) return 2;
  if (r < 0.97) return 3;
  return BELT_CAP_MAX;
}

function chooseLane(rel, budgetLeft, beltsAllowed, giantsPlaced) {
  const beyondFrost = rel >= FROST;
  if (giantCeiling(budgetLeft * 0.92) > 0) {
    if (rnd() < (beyondFrost ? OUTER_GIANT : HOT_GIANT)) return 'giant';
  }
  // Inside the third planet, or the cap is spent: a refused belt is a terrestrial, NOT an empty ring.
  if (!beltsAllowed) return 'terrestrial';

  let belt = 0.10;
  if (rel > FROST * 0.75 && rel < FROST * 1.45) belt = 0.28;
  if (budgetLeft < TERR_MAX) belt = 0.50;
  if (budgetLeft < TERR_MIN * 2) return 'belt';
  if (beyondFrost && giantsPlaced === 0) belt *= 1.5;
  return rnd() < belt ? 'belt' : 'terrestrial';
}

function chooseFilledRings(habitableRing) {
  const fill = new Array(RING_COUNT).fill(false);
  const target = rnd() < SPARSE_CHANCE
    ? 1 + Math.floor(rnd() * 3)
    : clamp(1 + Math.round(bell() * 8), 1, RING_COUNT);

  let chosen = 0;
  if (habitableRing >= 0) { fill[habitableRing] = true; chosen = 1; }

  while (chosen < target) {
    let total = 0;
    for (let i = 0; i < RING_COUNT; i++) if (!fill[i]) total += RING_WEIGHT[i];
    if (total <= 0) break;
    let r = rnd() * total;
    for (let i = 0; i < RING_COUNT; i++) {
      if (fill[i]) continue;
      r -= RING_WEIGHT[i];
      if (r > 0) continue;
      fill[i] = true; chosen++; break;
    }
  }
  return fill;
}

function generate(cls) {
  const star = rollStar(cls);
  let budget = clamp(SSM * Math.max(0.05, star.mass), BUDGET_MIN, BUDGET_MAX);
  const radii = ringRadii(star);

  const inZone = radii.map(r => star.hasZone && r >= star.hzInner && r <= star.hzOuter);
  let habitableRing = -1;
  for (let i = 0; i < RING_COUNT; i++) if (inZone[i]) { habitableRing = i; break; }
  if (habitableRing < 0 && star.hasZone) {
    let bd = Infinity;
    const c = (star.hzInner + star.hzOuter) / 2;
    for (let i = 0; i < RING_COUNT; i++) { const d = Math.abs(radii[i] - c); if (d < bd) { bd = d; habitableRing = i; } }
  }

  const fill = chooseFilledRings(habitableRing);
  const out = { slots: 0, bodies: 0, planets: 0, giants: 0, belts: 0, moons: 0,
                moonless: 0, hosts: 0, inZone: 0, inclined: 0, ring1Filled: 0,
                budget, spent: 0, maxRadius: 0, skipped: 0, list: [], star, ringsInZone: inZone.filter(Boolean).length,
                innerRingsInZone: (inZone[0] ? 1 : 0) + (inZone[1] ? 1 : 0) + (inZone[2] ? 1 : 0) };
  let clearedTo = 0, inclinedAlready = false;
  let planetsPlaced = 0, beltsPlaced = 0, giantsPlaced = 0;
  const beltCap = rollBeltCap();
  out.beltCap = beltCap;
  out.firstBeltAfter = 99;

  for (let ring = 0; ring < RING_COUNT; ring++) {
    if (!fill[ring]) continue;
    const radius = radii[ring];
    if (radius < clearedTo && ring !== habitableRing) { out.skipped++; continue; }

    const reserve = (habitableRing >= 0 && ring < habitableRing) ? TERR_MIN : 0;
    let spendable = Math.max(0, budget - reserve);
    if (spendable < AST_MIN) { if (!(habitableRing >= 0 && ring <= habitableRing)) break; continue; }

    const rel = radius / Math.max(0.5, star.reference);
    const beltsAllowed = planetsPlaced >= BELT_MIN_PLANETS && beltsPlaced < beltCap;
    const kind = ring === habitableRing
      ? 'terrestrial'
      : chooseLane(rel, spendable, beltsAllowed, giantsPlaced);
    if (kind === 'belt') out.firstBeltAfter = Math.min(out.firstBeltAfter, planetsPlaced);
    let laneReach = 0;

    if (kind === 'belt') {
      const wanted = 3 + Math.floor(rnd() * 5);
      let placedRocks = 0;
      for (let a = 0; a < wanted; a++) {
        if (spendable < AST_MIN) break;
        const m = rollAsteroid(spendable);
        budget -= m; spendable -= m; out.bodies++; placedRocks++;
        laneReach = Math.max(laneReach, visualDiameter(m, false) / 2);
      }
      if (placedRocks) { out.belts++; out.slots++; beltsPlaced++; out.list.push({ kind: 'belt', r: radius, reach: laneReach, belt: beltsPlaced }); }
      if (placedRocks === 0) break;
    } else {
      let mass;
      if (kind === 'giant') {
        const g = rollGiant(spendable * 0.92);
        mass = g > 0 ? g : rollTerrestrial(terrestrialBandMax(rel), spendable);
      } else mass = rollTerrestrial(terrestrialBandMax(rel), spendable);
      budget -= mass; spendable -= mass;
      out.bodies++; out.planets++; out.slots++;
      planetsPlaced++;
      if (mass >= GIANT_FLOOR) { out.giants++; giantsPlaced++; }
      if (star.hasZone && radius >= star.hzInner && radius <= star.hzOuter) out.inZone++;
      if (ring === 0) out.ring1Filled++;

      if (rnd() < INCL_PLANET && !inclinedAlready) { inclinedAlready = true; out.inclined++; }

      // moons
      const giantHost = mass >= GIANT_FLOOR;
      let pot = Math.min(moonBudget(mass), spendable);
      if (rnd() < (giantHost ? MOONLESS.giant : MOONLESS.terr)) pot = 0;
      const maxM = giantHost ? MAX_MOONS.giant : MAX_MOONS.terr;
      let planetRadius = visualDiameter(mass, false) / 2;
      let moonR = planetRadius + 0.4 + 0.9, mine = 0, reach = planetRadius; const moonList = [];

      for (let m = 0; m < maxM; m++) {
        if (pot < AST_MIN) break;
        if (m > 0 && rnd() < MOON_STOP) break;
        const cap = giantHost ? Math.min(pot, GIANT_MOON_MAX) : pot;
        const mm = rollMoon(cap);
        if (mm < AST_MIN) break;
        pot -= mm; budget -= mm; spendable -= mm; out.bodies++; out.moons++; mine++;
        if (rnd() < INCL_MOON && !inclinedAlready) { inclinedAlready = true; out.inclined++; }
        const md = visualDiameter(mm, true, planetRadius * 2) / 2;
        moonList.push({ a: moonR, md, e: range(0, 0.2) });
        reach = Math.max(reach, moonR + md);
        moonR += 0.4 * 2 + range(1.6, 2.6);
      }
      out.hosts++;
      if (mine === 0) out.moonless++;
      laneReach = reach;
      out.list.push({ kind: 'planet', r: radius, mass, giant: mass >= GIANT_FLOOR, R: planetRadius, reach, moons: moonList,
                      id: (Math.random() * 1e6) | 0, seed: Math.random() * 10000 });
    }
    clearedTo = radius + laneReach + LANE_GAP;
    out.maxRadius = Math.max(out.maxRadius, radius);
  }

  out.spent = out.budget - budget;
  return out;
}

// ---- RingRules, ported --------------------------------------------------------------------------
const RR = read('Assets/Scripts/Generation/RingRules.cs');
const MOON_CAP_SRC = (() => { const m = /MoonMaxOfHost = ([\d.]+)f/.exec(MASS); return m ? parseFloat(m[1]) : 0; })();
const MOON_CAP_K = MOON_CAP > 0 ? MOON_CAP : MOON_CAP_SRC;
const GIANT_CH = num(RR, String.raw`GiantChance = ([\d.]+)f`, 'GiantChance');
const ICE_CH = num(RR, String.raw`IceGiantChance = ([\d.]+)f`, 'IceGiantChance');
const ROCKY_CH = num(RR, String.raw`RockyChance = ([\d.]+)f`, 'RockyChance');
const SHARE_DEBRIS = num(RR, String.raw`ShareWithDebris = ([\d.]+)f`, 'ShareWithDebris');
const SHARE_CLEAR = num(RR, String.raw`ShareClear = ([\d.]+)f`, 'ShareClear');
const MIN_W = num(RR, String.raw`MinWidthRadii = ([\d.]+)f`, 'MinWidthRadii');
const DOCK_OUT = num(RR, String.raw`DockLaneOuter = ([\d.]+)f`, 'DockLaneOuter');

const mix = h => { h >>>= 0; h ^= h >>> 16; h = Math.imul(h, 0x7FEB352D) >>> 0; h ^= h >>> 15; h = Math.imul(h, 0x846CA68B) >>> 0; h ^= h >>> 16; return h >>> 0; };
function u01(st) { st.s = (Math.imul(st.s, 1664525) + 1013904223) >>> 0; return (mix(st.s) >>> 8) / 16777216; }
const lerp = (a, b, t) => a + (b - a) * t;

function paletteR(b) {   // GasGiantPalette.Of
  let n = (Math.imul(b.id, 73856093) ^ Math.round(b.seed * 131)) >>> 0;
  n = Math.imul((n ^ (n >>> 13)) >>> 0, 1274126177) >>> 0;
  return ((n ^ (n >>> 16)) & 0xFFFFFF) / 0x1000000;
}
const isIce = b => b.giant && (() => { const r = paletteR(b); return r >= 0.50 && r < 0.88; })();

function roll(b) {       // RingRules.Roll
  const st = { s: mix(((Math.imul(b.id, 2654435761 | 0) >>> 0) ^ (Math.round(b.seed * 977) >>> 0) ^ 0xA5A5F00D) >>> 0) };
  const ice = isIce(b);
  const chance = b.giant ? (ice ? ICE_CH : GIANT_CH) : ROCKY_CH;
  if (u01(st) >= chance) return null;
  const s = u01(st);
  let style;
  if (b.giant && !ice) style = s < 0.50 ? 0 : s < 0.82 ? 1 : 2;
  else if (ice) style = s < 0.65 ? 0 : s < 0.90 ? 1 : 2;
  else style = s < 0.75 ? 0 : s < 0.95 ? 1 : 2;
  const a = u01(st), w = u01(st), d = u01(st);
  const r = { style };
  if (style === 0) { r.inner = lerp(1.35, 1.9, a); r.outer = r.inner + lerp(0.25, 1.1, w); r.density = lerp(0.12, 0.38, d); }
  else if (style === 1) { r.inner = lerp(1.2, 1.45, a); r.outer = lerp(2.6, 4.4, w); r.density = lerp(0.55, 0.9, d); }
  else { r.inner = lerp(1.25, 1.5, a); r.outer = lerp(4.5, 8, w); r.density = lerp(0.65, 1, d); }
  r.wanted = r.outer;
  return r;
}

const starRadius = star => star.visualScale * 0.5;
function room(list, b, star) {  // RingRules.Room
  const myIn = b.r - b.reach, myOut = b.r + b.reach;
  let gapIn = myIn - (starRadius(star) + STAR_CLEAR), dIn = false, gapOut = Infinity, dOut = false;
  for (const o of list) {
    if (o === b) continue;
    const deb = o.kind === 'belt' || !!o.ring;
    if (o.r < b.r) { const g = myIn - (o.r + o.reach); if (g < gapIn) { gapIn = g; dIn = deb; } }
    else { const g = (o.r - o.reach) - myOut; if (g < gapOut) { gapOut = g; dOut = deb; } }
  }
  const rin = b.reach + Math.max(0, gapIn - LANE_GAP) * (dIn ? SHARE_DEBRIS : SHARE_CLEAR);
  const rout = gapOut === Infinity ? Infinity : b.reach + Math.max(0, gapOut - LANE_GAP) * (dOut ? SHARE_DEBRIS : SHARE_CLEAR);
  return Math.min(rin, rout);
}
function beltHalf(list, belt, star) {  // RingRules.BeltHalfWidth
  const radius = belt.r, reach = belt.reach;
  let gapIn = (radius - reach) - (starRadius(star) + STAR_CLEAR), gapOut = Infinity, dIn = false, dOut = false;
  for (const o of list) {
    if (o === belt) continue;
    const edge = Math.max(o.reach, o.ring ? o.ring.outer * o.R : 0);
    const deb = o.kind === 'belt' || !!o.ring;
    if (o.r < radius) { const g = (radius - reach) - (o.r + edge); if (g < gapIn) { gapIn = g; dIn = deb; } }
    else { const g = (o.r - edge) - (radius + reach); if (g < gapOut) { gapOut = g; dOut = deb; } }
  }
  const hIn = reach + Math.max(0, gapIn - LANE_GAP) * (dIn ? SHARE_DEBRIS : SHARE_CLEAR);
  const hOut = gapOut === Infinity ? Infinity : reach + Math.max(0, gapOut - LANE_GAP) * (dOut ? SHARE_DEBRIS : SHARE_CLEAR);
  return clamp(Math.min(hIn, hOut, 0.06 * radius + 1.5), 0.6, 12);
}
function overlaps(list, star) {   // OrbitSafety.Validate, bands only
  const s = [...list].sort((a, b) => a.r - b.r);
  let n = 0;
  if (s.length && s[0].r - s[0].reach < starRadius(star) + STAR_CLEAR - 1e-4) n++;
  for (let i = 1; i < s.length; i++) {
    if (s[i].kind === 'belt' && s[i - 1].kind === 'belt' && s[i].belt === s[i - 1].belt) continue;
    if (s[i].r - s[i].reach < s[i - 1].r + s[i - 1].reach - 1e-4) n++;
  }
  return n;
}

const pctl = (a, p) => { if (!a.length) return 0; const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(p * s.length))]; };
const pc = (n, d) => d ? (100 * n / d).toFixed(0) + '%' : '-';

console.log(`giant diameter scale ${GIANT_VIS} (source ${GIANT_VIS_SRC}), planet k ${PLANET_K}, moon k ${MOON_K}, moon cap ${MOON_CAP_K || 'none'} x host`);
console.log(`Earth dia ${visualDiameter(1, false).toFixed(2)}; giant 10/25/40 dia ${[10, 25, 40].map(m => visualDiameter(m, false).toFixed(2)).join(' / ')}`);
console.log('');
const H = ['star', 'skip/sys', 'push/sys', 'giants', 'G ring', 'iceG ring', 'rocky ring', 'dropped', 'ringOut p50', 'p90', 'width p50', 'p90', '>=10u', '>=15u', 'belt hw p50'];
console.log(H.map((h, i) => h.padEnd(i === 0 ? 6 : 12)).join(''));
const all = { widths: [], styleW: [[], [], []], styleO: [[], [], []], styleT: [0, 0, 0] };
for (const cls of ['M', 'K', 'G', 'F', 'A', 'B', 'O']) {
  let skipped = 0, pushes = 0, giants = 0, gR = 0, ice = 0, iceR = 0, rocky = 0, rockyR = 0, dropped = 0;
  const outs = [], widths = [], belts = [];
  for (let i = 0; i < N; i++) {
    const sys = generate(cls);
    skipped += sys.skipped;
    pushes += overlaps(sys.list, sys.star);
    for (const b of sys.list) if (b.kind === 'planet') b.ring = roll(b);
    for (const b of sys.list) {
      if (!b.ring) continue;
      const rm = room(sys.list, b, sys.star);
      if (b.ring.outer * b.R > rm) b.ring.outer = rm / b.R;
      if (b.ring.outer - b.ring.inner < MIN_W) { b.ring = null; dropped++; }
    }
    for (const b of sys.list) {
      if (b.kind === 'belt') { belts.push(beltHalf(sys.list, b, sys.star)); continue; }
      if (b.giant) { if (isIce(b)) { ice++; if (b.ring) iceR++; } else { giants++; if (b.ring) gR++; } }
      else { rocky++; if (b.ring) rockyR++; }
      if (b.ring) {
        const w = (b.ring.outer - b.ring.inner) * b.R;
        outs.push(b.ring.outer * b.R); widths.push(w); all.widths.push(w); all.styleW[b.ring.style].push(w); all.styleO[b.ring.style].push(b.ring.outer * b.R); if (b.ring.outer < b.ring.wanted - 1e-3) all.styleT[b.ring.style]++;
      }
    }
  }
  console.log([cls, (skipped / N).toFixed(2), (pushes / N).toFixed(3), ((giants + ice) / N).toFixed(2), pc(gR, giants), pc(iceR, ice), pc(rockyR, rocky),
    dropped, pctl(outs, 0.5).toFixed(1), pctl(outs, 0.9).toFixed(1), pctl(widths, 0.5).toFixed(1), pctl(widths, 0.9).toFixed(1),
    pc(widths.filter(w => w >= 10).length, widths.length), pc(widths.filter(w => w >= 15).length, widths.length), pctl(belts, 0.5).toFixed(1)]
    .map((v, i) => String(v).padEnd(i === 0 ? 6 : 12)).join(''));
}
console.log('');
for (const [i, name] of ['faint', 'Saturn', 'wide'].entries()) {
  const w = all.styleW[i];
  console.log(`${name.padEnd(7)} rings: ${w.length} | width world units p10 ${pctl(w, 0.1).toFixed(1)}  p50 ${pctl(w, 0.5).toFixed(1)}  p90 ${pctl(w, 0.9).toFixed(1)}  max ${pctl(w, 0.999).toFixed(1)} | outer edge p50 ${pctl(all.styleO[i], 0.5).toFixed(1)}  p90 ${pctl(all.styleO[i], 0.9).toFixed(1)} | trimmed by room ${pc(all.styleT[i], w.length)}`);
}
