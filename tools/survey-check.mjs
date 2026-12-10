// ============================================================================================
// HOW LONG DOES A BAND SURVEY TAKE?   node tools/survey-check.mjs
//
// A Node port of Survey.cs's band model (2026-12-10): the world is swept in bands of H grid rows,
// equator first then alternating above / below, each band left -> right across the whole map. Prints,
// across the grid sizes the game generates, the band count, the seconds per band and the total level-1
// and level-2 time for a catalogue scout, a catalogue research ship and the standard designed Science
// Ship, and checks the band order covers every row exactly once.
//
// Constants are read from Survey.cs / DesignBalance.cs; a parse failure is FATAL (a check that silently
// falls back to old numbers is worse than none).
// ============================================================================================
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const PROJ = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const SURVEY = fs.readFileSync(path.join(PROJ, 'Assets/Scripts/Systems/Survey.cs'), 'utf8');
const BAL = fs.readFileSync(path.join(PROJ, 'Assets/Scripts/Data/DesignBalance.cs'), 'utf8');

function must(src, re, what) {
  const m = new RegExp(re).exec(src);
  if (!m) { console.error(`FAIL  could not read ${what}`); process.exit(1); }
  return m[1];
}
const num = (src, re, what) => parseFloat(must(src, re, what));

const REF_SECS   = num(SURVEY, String.raw`ReferenceSurveySeconds = ([0-9.]+)f`, 'ReferenceSurveySeconds');
const GROUND_EXP = num(SURVEY, String.raw`GroundSizeExponent = ([0-9.]+)f`, 'GroundSizeExponent');
const SEC_CELL   = num(SURVEY, String.raw`SecondsPerCell = ([0-9.]+)f`, 'SecondsPerCell');
const DEEP_EXP   = num(SURVEY, String.raw`\bSizeExponent = ([0-9.]+)f`, 'SizeExponent');
const DEEP_SCALE = num(SURVEY, String.raw`DeepSecondsPerCellScale = ([0-9.]+)f`, 'DeepSecondsPerCellScale');
const DEEP_SWEEPS= num(SURVEY, String.raw`DeepSweepsPerIndex = ([0-9.]+)f`, 'DeepSweepsPerIndex');
const ROWS_TIER  = must(BAL, String.raw`surveyBandRowsByTier = \{([0-9 ,]+)\}`, 'surveyBandRowsByTier').split(',').map(Number);
const SCI        = num(BAL, String.raw`surveyScanScience = ([0-9.]+)f`, 'surveyScanScience');
const BASE       = num(BAL, String.raw`surveyScanBase = ([0-9.]+)f`, 'surveyScanBase');
const PER_TILE   = num(BAL, String.raw`surveyScanPerTile = ([0-9.]+)f`, 'surveyScanPerTile');
const PER_SURV   = num(BAL, String.raw`surveyScanPerSurvey = ([0-9.]+)f`, 'surveyScanPerSurvey');
const MIN_BAND   = num(BAL, String.raw`surveyMinBandSeconds = ([0-9.]+)f`, 'surveyMinBandSeconds');

const REF_CELLS = 20000;

function bands(h, H) {
  H = Math.min(Math.max(1, H), h);
  const c0 = Math.floor((h - H) / 2), up = h - c0 - H, down = c0;
  const nu = Math.ceil(up / H), nd = Math.ceil(down / H);
  const out = [[c0, H]];
  for (let k = 1; k <= Math.max(nu, nd); k++) {
    if (k <= nu) { const y0 = c0 + H + (k - 1) * H; out.push([y0, Math.min(H, h - y0)]); }
    if (k <= nd) { const top = c0 - (k - 1) * H, y0 = Math.max(0, top - H); out.push([y0, top - y0]); }
  }
  return out;
}

// ship: { scan, hull, research }  (scan = ScanRate, hull = UnitInfo.surveyRate)
function level1(w, h, H, ship) {
  const cells = w * h;
  const world = REF_SECS * Math.pow(cells / REF_CELLS, GROUND_EXP);
  const speed = ship.scan * (0.6 + 0.4 * ship.hull);
  const tile = world / (cells * speed);
  const bs = bands(h, H);
  let total = 0, full = 0;
  for (const [, r] of bs) {
    const t = Math.max(0.05, Math.max(MIN_BAND * r / Math.min(H, h), r * w * tile));
    total += t; if (r === Math.min(H, h)) full = t;
  }
  return { n: bs.length, band: full, total };
}

function level2(w, h, H, ship, classScan, indexes = 5) {
  const cells = w * h;
  const charged = REF_CELLS * Math.pow(cells / REF_CELLS, DEEP_EXP);
  const rate = ship.hull * (ship.scan / classScan) * (1 + ship.research / 24);
  const sweep = charged * SEC_CELL * DEEP_SCALE / rate;
  const n = bands(h, H).length;
  return Math.max(sweep * DEEP_SWEEPS * indexes, n * MIN_BAND);
}

let fails = 0;
for (const h of [5, 25, 50, 100, 200, 320]) for (const H of [...new Set(ROWS_TIER)]) {
  const seen = new Array(h).fill(0);
  for (const [y0, r] of bands(h, H)) for (let y = y0; y < y0 + r; y++) seen[y]++;
  if (seen.some(c => c !== 1)) { console.log(`FAIL  h=${h} H=${H}: band order does not cover every row once`); fails++; }
}

const scout = { scan: 1, hull: 1, research: 0 };
const research = { scan: SCI, hull: 1.8, research: 10 };
// Standard Science design: 2 Survey Scopes (survey 0.25) + 1 Sensor Suite, Surveyor role (+15% sensors).
const designed = { scan: (BASE + PER_TILE * 3 + PER_SURV * 0.5) * 1.15, hull: 1.8, research: 10 };
const fmt = s => s >= 90 ? `${(s / 60).toFixed(1)}m` : `${s.toFixed(1)}s`;

const H = ROWS_TIER[1];
console.log(`Band height at Sensors I: ${H} rows (by tier: ${ROWS_TIER.join(', ')}). Designed Science scan x${designed.scan.toFixed(2)}.`);
// The pre-band (block survey) totals at the same settings, for the before/after columns. Large worlds
// are held to within +/-20% of these (the band rework first doubled them; 2026-12-10 exponent 0.35).
const BEFORE = { '10x5': [8, 3], '50x25': [136, 47], '100x50': [193, 67], '200x100': [273, 94], '400x200': [386, 133], '640x320': [488, 168] };
console.log('grid      bands  scout/band  scout total  (before)  research/band  research total  (before)  designed total  deep (research)');
let prevBand = -1;
for (const [w, h] of [[10, 5], [50, 25], [100, 50], [200, 100], [400, 200], [640, 320]]) {
  const a = level1(w, h, H, scout), b = level1(w, h, H, research), c = level1(w, h, H, designed);
  const d = level2(w, h, H, research, SCI);
  const [bs, br] = BEFORE[`${w}x${h}`];
  console.log(`${`${w}x${h}`.padEnd(9)} ${String(a.n).padStart(5)}  ${fmt(a.band).padStart(10)}  ${fmt(a.total).padStart(11)}  ${fmt(bs).padStart(8)}  ${fmt(b.band).padStart(13)}  ${fmt(b.total).padStart(14)}  ${fmt(br).padStart(8)}  ${fmt(c.total).padStart(14)}  ${fmt(d).padStart(15)}`);
  if (!(a.total > b.total)) { console.log(`FAIL  ${w}x${h}: the scout is not slower than the research ship`); fails++; }
  // Owner rule: a band on a wider world takes longer; and the biggest worlds stay under 1.7x the old totals.
  if (prevBand >= 0 && !(a.band >= prevBand)) { console.log(`FAIL  ${w}x${h}: band time ${fmt(a.band)} is shorter than on the smaller world`); fails++; }
  prevBand = a.band;
  if (w >= 200) for (const [now, was, who] of [[a.total, bs, 'scout'], [b.total, br, 'research ship']])
    if (now > was * 1.7) { console.log(`FAIL  ${w}x${h}: ${who} total ${fmt(now)} is over 1.7x ${fmt(was)}`); fails++; }
}
console.log(fails ? `${fails} failure(s)` : 'OK');
process.exit(fails ? 1 : 0);
