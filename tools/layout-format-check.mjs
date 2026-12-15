// Ship Design v3 P0: layout-format round-trip check (docs/ship-design-v3.md §11).
//
// An offline mirror of ShipDesign.LayoutSnapshot / FromLayout's section handling and of the v3 DTO fields
// (Assets/Scripts/Data/ShipDesign.cs + ShipDesignV3.cs). Keep the two in step. It does NOT mirror Normalize
// or ConvertLegacy, so its samples are already-normalized canvas layouts; fixed-grid (no "|F") strings are
// only checked for a clean parse.
//
//   node tools/layout-format-check.mjs [designs.json ...]
//
// Optional args: JSON arrays of designs ({hull, role, size?, parts:[{x,y,id,group,primary,facing?}]}), e.g.
// the offline generator's defaults_*.json; each is snapshotted and must round-trip byte-identically.
// Exit 0 = all pass.
import fs from 'node:fs';

const CANVAS_W = 40, CANVAS_H = 28, SHAPE_MAX = 20, FINISH_MAX = 5;   // 2026-12-14: 17-20 lattice plate shapes (ShipPieces.cs)
// 2026-12-14 3D lattice designer: layers LAYER_MIN..LAYER_MAX (ShipDesign.LayerMin/LayerMax); part entries
// "id@x,y[,z]#g*/f[^r]" (z only when not 0, ^r = rotation 1..15 only when not 0); C / M take an optional 4th field z.
const LAYER_MIN = -6, LAYER_MAX = 6;
const inLayers = z => z >= LAYER_MIN && z <= LAYER_MAX;
const inCanvas = (x, y) => x >= 0 && y >= 0 && x < CANVAS_W && y < CANVAS_H;
const int = s => (/^-?\d+$/.test(s) ? parseInt(s, 10) : null);   // C# int.TryParse (plain digits)

// ---- reader (FromLayout + ReadLayoutSection) ----
export function parseLayout(text) {
  if (!text) return null;
  const f = text.split('|');
  if (f.length < 4 || int(f[2]) === null) return null;
  const freeform = f.length >= 5 && f[4] === 'F';
  const d = { hull: f[0], role: f[1], size: int(f[2]), species: -1, parts: [], mounts: [], attachments: [], freeform };
  if (f[3].length > 0)
    for (const item of f[3].split(';')) {
      const at = item.indexOf('@'); if (at <= 0) continue;
      let rest = item.slice(at + 1);
      let rot = 0;
      const caret = rest.indexOf('^');
      if (caret >= 0) { rot = int(rest.slice(caret + 1)); if (rot === null || rot < 0 || rot > 15) rot = 0; rest = rest.slice(0, caret); }
      let facing = 0;
      const slash = rest.indexOf('/');
      if (slash >= 0) { facing = int(rest.slice(slash + 1)); if (facing === null || facing < 0 || facing > 8) facing = 0; rest = rest.slice(0, slash); }
      const primary = rest.endsWith('*'); if (primary) rest = rest.slice(0, -1);
      let group = 0;
      const hash = rest.indexOf('#');
      if (hash >= 0) { group = int(rest.slice(hash + 1)) ?? 0; rest = rest.slice(0, hash); }
      const xy = rest.split(',');
      const z = xy.length === 3 ? int(xy[2]) : 0;
      if ((xy.length === 2 || (xy.length === 3 && z !== null && inLayers(z))) && int(xy[0]) !== null && int(xy[1]) !== null)
        d.parts.push({ id: item.slice(0, at), x: int(xy[0]), y: int(xy[1]), z, group, primary, facing, shape: 0, rot });
    }
  const at = (x, y, z = 0) => d.parts.find(p => p.x === x && p.y === y && (p.z | 0) === z) || null;
  for (let i = 5; i < f.length; i++) {
    const sec = f[i]; if (!sec) continue;
    const body = sec.slice(1);
    switch (sec[0]) {
      case 'S': { const s = int(body); if (s !== null && s >= 0 && s <= 4) d.species = s; break; }
      case 'C':
        if (!freeform || !body) break;
        for (const item of body.split(';')) {
          const t = item.split(','); if (t.length < 3) continue;
          const [x, y, s] = t.map(int); if (x === null || y === null || s === null || s <= 0 || s > SHAPE_MAX) continue;
          const cz = t.length >= 4 ? int(t[3]) : 0; if (cz === null) continue;
          const p = at(x, y, cz); if (p) p.shape = s;
        }
        break;
      case 'M':
        if (!freeform || !body) break;
        for (const item of body.split(';')) {
          const t = item.split(','); if (t.length < 3) continue;
          const [x, y, r] = t.map(int); if (x === null || y === null || r === null || !inCanvas(x, y) || r < 0 || r > 3) continue;
          const mz = t.length >= 4 ? (int(t[3]) ?? 0) : 0; if (!inLayers(mz)) continue;
          d.mounts.push(mz ? { x, y, rot: r, z: mz } : { x, y, rot: r });
        }
        break;
      case 'X':
        if (!freeform || !body) break;
        for (const item of body.split(';')) {
          const a = item.indexOf('@'); if (a <= 0) continue;
          const t = item.slice(a + 1).split(','); if (t.length < 10) continue;
          const n = [0, 1, 2, 3, 5, 6, 7, 8, 9].map(k => int(t[k])); if (n.some(v => v === null)) continue;
          const [x, y, side, size, dihedral, sweep, z, region, m] = n;
          if (!inCanvas(x, y) || side < 0 || side > 3) continue;
          d.attachments.push({ id: item.slice(0, a), x, y, side, size, design: t[4], dihedral, sweep, z, region, mirrored: m !== 0 });
        }
        break;
      default: break;   // 'V' and unknown tags
    }
  }
  d.mounts = d.mounts.filter(m => at(m.x, m.y, m.z | 0));   // Normalize → PruneMounts
  return d;
}

// ---- writer (LayoutSnapshot + AppendV3Sections) ----
const safe = s => (s ? s.replace(/[|;,@]/g, '_') : '');
export const usesV3 = d => d.mounts.length > 0 || d.attachments.length > 0 || d.parts.some(p => p.shape);
export const usesLattice = d => d.parts.some(p => p.z || p.rot) || d.mounts.some(m => m.z);
const layoutVersion = d => (usesLattice(d) ? 4 : usesV3(d) ? 3 : 0);
export function writeLayout(d) {
  let s = `${d.hull}|${d.role ?? ''}|${d.size}|`;
  s += d.parts.map(p => {
    let t = `${p.id}@${p.x},${p.y}`;
    if (p.z) t += `,${p.z}`;
    if (p.group > 0) t += `#${p.group}`;
    if (p.primary) t += '*';
    if (p.primary && p.facing > 0) t += `/${p.facing}`;
    if (p.rot) t += `^${p.rot}`;
    return t;
  }).join(';');
  s += '|F';
  if (d.species >= 0) s += `|S${d.species}`;
  if (usesV3(d)) {
    s += '|V3';
    const sh = d.parts.filter(p => p.shape).map(p => `${p.x},${p.y},${p.shape}${p.z ? ',' + p.z : ''}`);
    if (sh.length) s += '|C' + sh.join(';');
    if (d.mounts.length) s += '|M' + d.mounts.map(m => `${m.x},${m.y},${m.rot}${m.z ? ',' + m.z : ''}`).join(';');
    if (d.attachments.length) s += '|X' + d.attachments.map(a =>
      `${safe(a.id)}@${a.x},${a.y},${a.side},${a.size},${safe(a.design)},${a.dihedral},${a.sweep},${a.z},${a.region},${a.mirrored ? 1 : 0}`).join(';');
  }
  return s;
}

// What a pre-v3 build reads (f[0..4] + positional f[5] as S): it must not choke on a v3 string.
function oldBuildRead(text) {
  const f = text.split('|');
  const d = parseLayout(f.slice(0, 5).join('|'));
  if (d && f.length >= 6 && f[5].length > 1 && f[5][0] === 'S') { const s = int(f[5].slice(1)); if (s !== null && s >= 0 && s <= 4) d.species = s; }
  return d;
}

// ---- hashes (ShipDesign.StableHash / StatsHash / SkinGeomHash / LookHash) ----
export function stableHash(s) {
  if (!s) return 0;
  let h = 2166136261 >>> 0;
  for (let i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619) >>> 0; }
  return h >>> 0;
}
const statsHash = d => stableHash(writeLayout(d));
const skinGeomHash = d => (!d.skin || (!d.skin.finishDefault && !d.skin.finishMap)) ? 0 : stableHash(`g${d.skin.finishDefault}|${d.skin.finishMap ?? ''}`);
const lookHash = d => (d.skin ? stableHash(JSON.stringify(d.skin)) : 0);
function finishGrid(d) {
  const g = new Uint8Array(CANVAS_W * CANVAS_H);
  if (!d.skin) return g;
  const def = Math.max(0, Math.min(FINISH_MAX, d.skin.finishDefault | 0));
  if (def) g.fill(def);
  for (const item of (d.skin.finishMap || '').split(';')) {
    const [x, y, v] = item.split(',').map(int);
    if (x !== null && y !== null && v !== null && v !== undefined && inCanvas(x, y) && v >= 0 && v <= FINISH_MAX) g[y * CANVAS_W + x] = v;
  }
  return g;
}

// ---- DTO (ShipDesignLibrary.ToDTO / FromDTO, v3 fields) ----
function toDTO(d) {
  return { name: d.name ?? '', hull: d.hull, role: d.role, size: d.size, isDefault: false, canvas: 1, speciesPlus1: d.species >= 0 ? d.species + 1 : 0,
    parts: d.parts.map(p => ({ x: p.x, y: p.y, id: p.id, group: p.group, primary: p.primary, facing: p.facing, shape: p.shape, z: p.z | 0, rot: p.rot | 0 })), layoutVersion: layoutVersion(d), mounts: d.mounts.map(m => ({ ...m })),
    attachments: d.attachments.map(a => ({ ...a })), skin: d.skin ? JSON.stringify(d.skin) : '' };
}
function fromDTO(o) {   // JsonUtility semantics: a missing field keeps its initializer
  const dto = { canvas: 0, speciesPlus1: 0, parts: [], layoutVersion: 0, mounts: [], attachments: [], skin: '', ...o };
  const d = { name: dto.name, hull: dto.hull, role: dto.role, size: dto.size, species: dto.speciesPlus1 >= 1 && dto.speciesPlus1 <= 5 ? dto.speciesPlus1 - 1 : -1,
    parts: dto.parts.map(p => { const q = { group: 0, primary: false, facing: 0, shape: 0, z: 0, rot: 0, ...p }; if (q.shape > SHAPE_MAX) q.shape = 0; return q; }), mounts: [], attachments: [], freeform: dto.canvas >= 1,
    skin: dto.skin ? JSON.parse(dto.skin) : null };
  if (dto.canvas >= 1) {
    d.mounts = dto.mounts.filter(m => inCanvas(m.x, m.y) && m.rot >= 0 && m.rot <= 3).map(m => ({ ...m }));
    d.attachments = dto.attachments.filter(a => a.id && inCanvas(a.x, a.y) && a.side >= 0 && a.side <= 3).map(a => ({ ...a }));
  }
  d.mounts = d.mounts.filter(m => d.parts.some(p => p.x === m.x && p.y === m.y && (p.z | 0) === (m.z | 0)));
  return d;
}

// ---- tests ----
let pass = 0, fail = 0;
function check(name, ok, detail = '') {
  if (ok) pass++; else { fail++; console.log(`FAIL ${name}${detail ? `\n     ${detail}` : ''}`); }
}
const roundTrip = (name, s) => { const d = parseLayout(s); const w = d && writeLayout(d); check(`round-trip ${name}`, w === s, `in : ${s}\n     out: ${w}`); return d; };

// 1. Pre-v3 canvas layouts: byte-identical.
const OLD = {
  'systems':          'Corvette|Raider|2|thr_chem@15,13#1;thr_chem@15,14#1*;laser@17,13#2*;arm_composite@16,13#3*;control_room@16,14#4*|F',
  'facings':          'Destroyer|Line|4|laser@20,10#1*/3;laser@20,11#1;pd_flak@21,14#2*/8;thr_ion@14,12#3*;reactor_fission@17,12#4*|F',
  'design-as S2':     'Cruiser|Line|5|railgun@22,12#1*/1;thr_chem@14,12#2*;hull_frame@18,12#3*|F|S2',
  'design-as S0':     'Scout|Survey|1|sensor@18,13#1*;thr_chem@17,13#2*|F|S0',
  'empty role':       'Fighter||1|laser@20,14#1*;thr_chem@19,14#2*|F',
  'no parts':         'Corvette|Raider|2||F',
};
for (const [n, s] of Object.entries(OLD)) {
  const d = roundTrip(`old ${n}`, s);
  check(`old ${n} has no v3 data`, d && !usesV3(d));
}
// Fixed-grid (pre-canvas) and pre-systems strings: parse cleanly (C# then ConvertLegacy/Normalize them).
for (const s of ['Corvette|Raider|2|laser@0,0;thr_chem@1,0', 'Corvette|Raider|2|laser@3,1#1*;thr_chem@0,1#2*', 'Fighter|Strike|1|laser@0,0|F']) {
  const d = parseLayout(s);
  check(`legacy parse ${s}`, d && d.parts.length >= 1 && d.mounts.length === 0);
}
check('bad size → null', parseLayout('Corvette|Raider|x|laser@1,1|F') === null);
check('too short → null', parseLayout('Corvette|Raider') === null);

// 2. v3 layouts: byte-identical.
const base = 'Destroyer|Line|4|arm_composite@16,10#1*;arm_composite@17,10#1;laser_m@20,12#2*/1;laser_m@21,12#2;thr_ion@14,12#3*;control_room@17,12#4*|F';
const NEW = {
  'shapes':           `${base}|V3|C16,10,2;17,10,6`,
  'lattice shapes':   `${base}|V3|C16,10,17;17,10,20`,   // 2026-12-14 slope + inner corner (ShipPieces.cs)
  'mounts':           `${base}|V3|M20,12,0`,
  'attachments':      `${base}|V3|Xwing_struct@16,10,2,1,swept,8,0,0,0,1;fin_dorsal@14,12,0,2,shark,0,-10,1,3,0`,
  'all + species':    `${base}|S3|V3|C16,10,2|M20,12,1|Xwing_struct@17,10,2,0,delta,-20,30,-1,2,1`,
  'empty design tok': `${base}|V3|Xantenna@17,10,3,0,,0,0,1,0,1`,
};
for (const [n, s] of Object.entries(NEW)) roundTrip(`v3 ${n}`, s);

// 3. Order-free reading; the writer is canonical (S, V3, C, M, X).
{
  const scrambled = `${base}|Xwing_struct@16,10,2,1,swept,8,0,0,0,1|M20,12,0|C16,10,2|S1|V3`;
  const canon = `${base}|S1|V3|C16,10,2|M20,12,0|Xwing_struct@16,10,2,1,swept,8,0,0,0,1`;
  check('order-free → canonical', writeLayout(parseLayout(scrambled)) === canon, writeLayout(parseLayout(scrambled)));
}
// 4. Unknown tags and malformed entries are skipped, the rest still reads.
{
  const d = parseLayout(`${base}|Zfuture,stuff|V3|C16,10,2;bad;99,99,3;17,10,40|M20,12,9;20,12,0,extra|Qx`);
  check('unknown tags ignored', d && d.parts.find(p => p.x === 16 && p.y === 10).shape === 2);
  check('bad C entries dropped', d.parts.filter(p => p.shape).length === 1);
  check('bad rot dropped, extra fields tolerated', d.mounts.length === 1 && d.mounts[0].rot === 0);
  check('mount on an empty cell pruned', parseLayout(`${base}|V3|M5,5,0`).mounts.length === 0);
  check('V3 alone writes nothing new', writeLayout(parseLayout(`${base}|V3`)) === base);
  check('fixed grid ignores v3 sections', parseLayout('Corvette|Raider|2|laser@0,0|X|C0,0,2').parts[0].shape === 0);
}
// 5. An old build reading a v3 string gets the square-cell ship, no crash.
{
  const s = NEW['all + species'];
  const o = oldBuildRead(s);
  check('old build reads v3 as square cells', o && o.parts.length === 6 && !usesV3(o) && o.species === 3);
}
// 6. Stripping every v3 feature gives back the pre-v3 string exactly (no "outdated" flood).
{
  const d = parseLayout(NEW['all + species']);
  d.parts.forEach(p => p.shape = 0); d.mounts = []; d.attachments = [];
  check('strip v3 → pre-v3 bytes', writeLayout(d) === `${base}|S3`, writeLayout(d));
}
// 7. Stats vs look: repainting never changes the layout or StatsHash.
{
  const d = parseLayout(NEW['shapes']);
  const layout0 = writeLayout(d), stats0 = statsHash(d), geom0 = skinGeomHash(d), look0 = lookHash(d);
  check('no skin: geom/look hash 0', geom0 === 0 && look0 === 0);
  d.skin = { v: 1, inherit: false, primary: { r: 200, g: 40, b: 40, a: 255 }, pattern: 4, finishDefault: 0, finishMap: '' };
  check('paint: layout unchanged', writeLayout(d) === layout0);
  check('paint: StatsHash unchanged', statsHash(d) === stats0);
  check('paint: SkinGeomHash still 0', skinGeomHash(d) === 0);
  const look1 = lookHash(d);
  check('paint: LookHash changes', look1 !== 0 && look1 !== look0);
  d.skin.finishMap = '16,10,2;17,10,1'; d.skin.finishDefault = 3;
  check('finish: StatsHash unchanged', statsHash(d) === stats0 && writeLayout(d) === layout0);
  check('finish: SkinGeomHash set', skinGeomHash(d) !== 0);
  const g = finishGrid(d);
  check('finish grid', g[10 * CANVAS_W + 16] === 2 && g[10 * CANVAS_W + 17] === 1 && g[0] === 3);
  d.parts[0].shape = 3;
  check('shape edit changes StatsHash', statsHash(d) !== stats0);
}
// 8. DTO save/load: v3 design byte-stable; an old DTO (no v3 fields) loads with defaults.
for (const [n, s] of Object.entries({ ...OLD, ...NEW })) {
  const d = parseLayout(s); if (!d.freeform) continue;
  if (n === 'shapes') d.skin = { v: 1, inherit: true, finishDefault: 2, finishMap: '16,10,4' };
  const j1 = JSON.stringify(toDTO(d));
  const d2 = fromDTO(JSON.parse(j1));
  check(`DTO round-trip ${n}`, JSON.stringify(toDTO(d2)) === j1 && writeLayout(d2) === s);
  check(`DTO layoutVersion ${n}`, JSON.parse(j1).layoutVersion === layoutVersion(d));
}
// 8b. 2026-12-14 3D lattice: z / rot entries round-trip; flat designs keep their bytes; an old DTO is layer 0.
{
  const LAT = {
    'layered':        'Cruiser|Line|5|hull_frame@18,12#1*;hull_frame@18,12,1#1;laser@19,12,1#2*/1;thr_chem@14,12#3*^1;arm_composite@15,12,-1#4*|F',
    'layered + v3':   'Cruiser|Line|5|hull_frame@18,12#1*;arm_composite@19,12,2#2*|F|V3|C19,12,3,2|M18,12,0',
    'mount on layer': 'Cruiser|Line|5|laser_m@20,12,1#1*;laser_m@21,12,1#1|F|V3|M20,12,1,1',
  };
  for (const [n, s] of Object.entries(LAT)) {
    const d = roundTrip(`lattice ${n}`, s);
    check(`lattice ${n} uses lattice`, d && usesLattice(d));
    const j = JSON.stringify(toDTO(d));
    check(`lattice DTO ${n}`, writeLayout(fromDTO(JSON.parse(j))) === s && JSON.parse(j).layoutVersion === 4);
  }
  const d = parseLayout(LAT['layered']);
  check('lattice z read', d.parts[1].z === 1 && d.parts[4].z === -1 && d.parts[3].rot === 1 && d.parts[0].z === 0);
  check('out-of-lattice layer dropped', parseLayout('Cruiser|Line|5|hull_frame@18,12,9#1*|F').parts.length === 0);
  check('bad rot ignored', parseLayout('Cruiser|Line|5|thr_chem@14,12#3*^99|F').parts[0].rot === 0);
  check('shape on another layer misses layer 0', parseLayout('Cruiser|Line|5|hull_frame@18,12#1*|F|V3|C18,12,3,1').parts[0].shape === 0);
  // Flatten (every z = 0, rot = 0): exactly the flat layout text.
  const flat = parseLayout(OLD['facings']);
  check('flat layout has no lattice data', !usesLattice(flat) && writeLayout(flat) === OLD['facings']);
  // An old build reading a lattice string: the 3-coordinate entries don't parse there (documented loss, old builds only).
}
{
  const old = { name: 'Old', hull: 'Corvette', role: 'Raider', size: 2, isDefault: false, canvas: 1, speciesPlus1: 0,
    parts: [{ x: 15, y: 14, id: 'thr_chem', group: 1, primary: true, facing: 0 }] };
  const d = fromDTO(old);
  check('old DTO → defaults', d.parts[0].shape === 0 && d.mounts.length === 0 && d.attachments.length === 0 && d.skin === null);
  check('old DTO → pre-v3 layout', writeLayout(d) === 'Corvette|Raider|2|thr_chem@15,14#1*|F');
  const grid = fromDTO({ ...old, canvas: 0, mounts: [{ x: 15, y: 14, rot: 0 }] });
  check('fixed-grid DTO drops mounts', grid.mounts.length === 0);
  // A hand-edited DTO the layout reader would reject must be rejected on load too (library == built layout).
  const bad = fromDTO({ ...old, parts: [{ ...old.parts[0], shape: 40 }],
    attachments: [{ id: '', x: 15, y: 14, side: 2, size: 0, design: '', dihedral: 0, sweep: 0, z: 0, region: 0, mirrored: true },
                  { id: 'fin', x: 15, y: 14, side: 7, size: 0, design: '', dihedral: 0, sweep: 0, z: 0, region: 0, mirrored: true }] });
  const bl = writeLayout(bad);
  check('bad DTO data dropped like the layout reader', bl === writeLayout(parseLayout(bl)) && bl === 'Corvette|Raider|2|thr_chem@15,14#1*|F', bl);
}
// 9. Hash mirror: FNV-1a 32 test vectors.
check('FNV-1a ""', stableHash('') === 0);
check('FNV-1a "a"', stableHash('a') === 0xe40c292c);
check('FNV-1a "foobar"', stableHash('foobar') === 0xbf9cf968);

// 10. Optional design files.
for (const file of process.argv.slice(2)) {
  let list;
  try { list = JSON.parse(fs.readFileSync(file, 'utf8')); } catch (e) { check(`read ${file}`, false, e.message); continue; }
  if (!Array.isArray(list)) list = list.designs || [];
  let n = 0;
  for (const x of list) {
    const d = { hull: x.hull, role: x.role ?? '', size: x.size ?? 1, species: -1, mounts: [], attachments: [],
      parts: (x.parts || []).map(p => ({ id: p.id, x: p.x, y: p.y, group: p.group | 0, primary: !!p.primary, facing: p.primary ? (p.facing | 0) : 0, shape: 0 })) };
    const s = writeLayout(d);
    roundTrip(`${file}#${n} (${x.hull})`, s);
    // and the same design with v3 data on it
    const arm = d.parts.find(p => p.id.startsWith('arm_')) || d.parts[0];
    if (arm) {
      d.parts.forEach(p => p.shape = 0); arm.shape = 1; d.mounts = [{ x: arm.x, y: arm.y, rot: 2 }];
      d.attachments = [{ id: 'wing_struct', x: arm.x, y: arm.y, side: 2, size: 1, design: 'swept', dihedral: 5, sweep: 0, z: 0, region: 1, mirrored: true }];
      roundTrip(`${file}#${n} +v3`, writeLayout(d));
    }
    n++;
  }
  console.log(`  ${file}: ${n} designs`);
}

console.log(`layout-format-check: ${pass} passed, ${fail} failed`);
process.exit(fail ? 1 : 0);
