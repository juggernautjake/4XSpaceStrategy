// ============================================================================================
// SURFACE TRAFFIC PREVIEW SHEETS
//
//   node tools/surface-traffic-preview.mjs [outDir]          (default Art/_review/traffic)
//
// Renders, for every race, a busy capital (night falling across the east of the map), a small colony
// and a close-up, plus the atlas — using tools/surface-traffic-lib.mjs, the node port of
// Visual/SurfaceTraffic.cs + Systems/SurfaceTrafficRoutes.cs, whose sprite grids are parsed straight
// out of Visual/SurfaceTrafficArt.cs. The map under the traffic is a stand-in (flat terrain colours,
// building footprints as coloured blocks) — only the traffic layer is the game's. The darkened tiles on
// the capital sheet are the preview marking where the terminator is; the game's map has no night shading,
// only the traffic's lights respond to it.
// Prints each frame's census (craft by purpose) and a few hover lines.
// ============================================================================================
import fs from 'node:fs';
import path from 'node:path';
import { PROJ, Canvas, Sim, drawWorld, drawTraffic, makeTerrain, rect, AW, AH, P, TK } from './surface-traffic-lib.mjs';

const OUT = path.resolve(process.argv[2] || path.join(PROJ, 'Art', '_review', 'traffic'));
fs.mkdirSync(OUT, { recursive: true });
const RACES = ['terran', 'aquarii', 'pyrothian', 'cryithn', 'sylvan'];

// ---- The atlas -------------------------------------------------------------------------------------
{
  const cv = new Canvas(AW * 4, AH * 4); cv.fill([0.2, 0.25, 0.22, 1]);
  for (let cell = 0; cell < 32; cell++) { const cx = (cell % 8) * 32 + 16, cy = (3 - Math.floor(cell / 8)) * 32 + 16; cv.quad(cell, cx * 4, cy * 4, 128, 128, 0, [1, 1, 1, 1]); }
  cv.save(path.join(OUT, 'atlas.png'));
}

// ---- Worlds ------------------------------------------------------------------------------------------
function capital(race) {
  const W = 48, H = 24, B = (type, cells, extra = {}) => ({ type, cells, ...extra });
  const buildings = [
    B('PlanetCapitol', rect(22, 11, 2, 2)),
    B('CityBlock', rect(18, 10, 3, 4), { painted: true }), B('CityBlock', rect(25, 13, 3, 3), { painted: true }),
    B('CityCenter', rect(34, 17, 2, 2)), B('CityBlock', rect(36, 17, 2, 3), { painted: true }),
    B('Mine', rect(10, 3, 2, 2)), B('Mine', rect(37, 3, 2, 2)), B('Mine', rect(14, 19, 2, 1)),
    B('Refinery', rect(13, 4, 1, 2)), B('Factory', rect(16, 4, 3, 2)), B('Spaceport', rect(28, 3, 3, 3)),
    B('Farm', rect(7, 12, 2, 3), { painted: true }), B('Farm', rect(7, 16, 3, 2), { painted: true }), B('Farm', rect(40, 10, 2, 3), { painted: true }),
    B('ResearchOutpost', rect(28, 18, 1, 1)), B('ResearchCenter', rect(30, 19, 2, 2)),
    B('DesalinationPlant', rect(4, 8, 2, 2)), B('CombustionPlant', rect(20, 6, 2, 1)), B('FusionReactor', rect(33, 10, 2, 2), { health: 0.62 }),
    B('StorageFacility', rect(25, 7, 1, 1)), B('StorageFacility', rect(26, 7, 1, 1)), B('LogisticsHub', rect(12, 10, 1, 1)),
  ];
  const roads = [];
  for (let x = 8; x <= 39; x++) roads.push([x, 8]);
  for (let y = 3; y <= 17; y++) if (y !== 8) roads.push([24, y]);
  for (let y = 4; y <= 7; y++) roads.push([15, y]);
  for (let y = 9; y <= 18; y++) roads.push([32, y]);
  for (let x = 25; x <= 31; x++) roads.push([x, 17]);
  for (let x = 10; x <= 23; x++) roads.push([x, 15]);
  const occupied = new Set(buildings.flatMap(b => b.cells.map(c => c.join(','))));
  const filtered = roads.filter(c => !occupied.has(c.join(',')));
  const dry = (x, y) => x >= 7 && x <= 42 && y >= 2 && y <= 21;
  const jobs = [
    { type: 'Factory', cells: rect(36, 13, 2, 2), deliveryLeft: 2.5, paused: false, progress: 0 },
    { type: 'CityBlock', cells: rect(19, 16, 2, 2), deliveryLeft: 0, paused: false, progress: 0.45 },
  ];
  return { W, H, race, seed: race * 11 + 1, population: 300, trades: 1, terrain: makeTerrain(W, H, race, 5 + race, dry), buildings, roads: filtered, jobs };
}

function colony(race) {
  const W = 32, H = 16, B = (type, cells, extra = {}) => ({ type, cells, ...extra });
  const buildings = [B('ColonyShipBase', rect(15, 7, 2, 2)), B('Farm', rect(11, 6, 2, 3), { painted: true }), B('Mine', rect(19, 10, 2, 1)), B('Habitat', rect(15, 10, 1, 1), { painted: true })];
  const jobs = [{ type: 'Habitat', cells: rect(19, 6, 1, 1), deliveryLeft: 1.5, paused: false, progress: 0 }];
  const dry = (x, y) => x >= 8 && x <= 24 && y >= 3 && y <= 13;
  return { W, H, race, seed: race * 17 + 3, population: 3, terrain: makeTerrain(W, H, race, 40 + race, dry), buildings, roads: [], jobs };
}

// Night: the east third of the capital in darkness (the same smooth terminator as SurfaceTraffic.NightAt).
const nightFor = (W, H, sunLon) => (gx, gy) => { const lon = (gx / W - 0.5) * Math.PI * 2, lat = (gy / H - 0.5) * Math.PI, cosZ = Math.cos(lat) * Math.cos(lon - sunLon); return Math.max(0, Math.min(1, 0.5 - cosZ * 3)); };

function run(world, seconds) {
  const sim = new Sim(world);
  const dt = 1 / 30;
  for (let t = 0; t < seconds; t += dt) {
    // The jobs move on like the game's: the haul counts down, then the build runs.
    for (const j of world.jobs) { if (j.deliveryLeft > 0) j.deliveryLeft = Math.max(0, j.deliveryLeft - dt); else j.progress = Math.min(0.95, (j.progress || 0) + dt * 0.02); }
    sim.tick(dt);
  }
  return sim;
}

function census(sim) {
  const by = {}; for (const v of sim.veh) { const k = Object.keys(TK).find(n => TK[n] === v.kind); by[k] = (by[k] || 0) + 1; }
  return `${sim.veh.length} craft (target ${sim.target}, density ${sim.plan.density.toFixed(1)}): ` + Object.entries(by).map(([k, n]) => `${k} ${n}`).join(', ') + `; particles ${sim.parts.length}`;
}

function describe(sim, v) {
  if (v.convoy) { const c = v.convoy; return c.done ? `Construction crew returning to ${c.fromName}` : `${c.airdrop ? 'Landing crew' : 'Construction crew'} → ${c.name}` + (c.job.deliveryLeft > 0 ? ` (hauling materials from ${c.fromName}, ~${Math.ceil(c.job.deliveryLeft)} days)` : ` (building ${Math.round((c.job.progress || 0) * 100)}%)`); }
  if (v.lane && v.lane.to < 0) return v.orbitOut ? v.lane.label : v.lane.labelBack;
  return v.label + (v.roundTrip && v.cargo[3] > 0 && !v.loaded ? (v.legs >= 1 ? ' (returning empty)' : ' (unloading)') : '');
}

for (let race = 0; race < 5; race++) {
  const name = RACES[race];
  // Busy capital, dusk in the east.
  {
    const world = capital(race); const sim = run(world, 14);
    const tile = 22, cv = new Canvas(world.W * tile, world.H * tile);
    const night = nightFor(world.W, world.H, -1.1);
    drawWorld(cv, world, tile, 0, 0, night);
    const hov = sim.veh.find(v => v.kind === TK.Ore && v.phase === P.Cruise) || sim.veh[0];
    drawTraffic(cv, sim, tile, 0, 0, night, hov);
    cv.save(path.join(OUT, `${name}-capital.png`));
    console.log(`${name} capital: ${census(sim)}`);
    console.log(`  hover: "${describe(sim, hov)}"`);
    const seen = new Set(); for (const v of sim.veh) { const d = describe(sim, v); if (seen.size < 6 && !seen.has(d)) { seen.add(d); console.log(`    · ${d}`); } }

    // Close-up of the capitol, the factory job and the spaceport (zoomed in, by day).
    const z = 56, x0 = 14, y0 = 8, zw = 18, zh = 11, zc = new Canvas(zw * z, zh * z);
    drawWorld(zc, world, z, -x0 * z, -y0 * z, null);
    drawTraffic(zc, sim, z, -x0 * z, -y0 * z, null, null);
    zc.save(path.join(OUT, `${name}-closeup.png`));

    // The same, after dark: the east of the capital (the spaceport, the fusion plant's repair crew).
    const nx0 = 26, ny0 = 2, nw = 18, nh = 11, nc = new Canvas(nw * z, nh * z), dark = () => 1;
    drawWorld(nc, world, z, -nx0 * z, -ny0 * z, dark);
    drawTraffic(nc, sim, z, -nx0 * z, -ny0 * z, dark, null);
    nc.save(path.join(OUT, `${name}-night.png`));
  }
  // Small colony.
  {
    const world = colony(race); const sim = run(world, 9);
    const tile = 26, cv = new Canvas(world.W * tile, world.H * tile);
    drawWorld(cv, world, tile, 0, 0, null);
    drawTraffic(cv, sim, tile, 0, 0, null, null);
    cv.save(path.join(OUT, `${name}-colony.png`));
    console.log(`${name} colony: ${census(sim)}`);
  }
}
console.log(`sheets → ${OUT}`);
