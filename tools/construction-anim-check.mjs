// ============================================================================================
// CONSTRUCTION ANIMATION CHECK — every building is built by a recipe (2026-12-10)
//
//   node tools/construction-anim-check.mjs
//
// Reads SurfaceBuildingType from Data/SurfaceBuilding.cs and ConstructionFx.TryCategory's switch from
// Visual/ConstructionFx.cs, and FAILS (exit 1) when:
//   * a building type has no `case` (it would be drawn with the fallback recipe, i.e. it was forgotten),
//   * a type is mapped twice, or a case names a type that does not exist,
//   * a ConstructionCategory has no recipe in ConstructionAnim.DrawSite (UI/ConstructionAnimRecipes.cs),
//   * the JS preview mirror (tools/construction-anim-preview.mjs) lacks a recipe for a category.
// Prints the building → category table on success.
// ============================================================================================
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = p => fs.readFileSync(path.join(ROOT, p), 'utf8');
const stripComments = s => s.replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/.*$/gm, '');

const errors = [];

// ---- the enum ----
const sb = stripComments(read('Assets/Scripts/Data/SurfaceBuilding.cs'));
const em = sb.match(/enum\s+SurfaceBuildingType\s*\{([\s\S]*?)\}/);
if (!em) { console.error('construction-anim-check: SurfaceBuildingType enum not found'); process.exit(1); }
const types = em[1].split(',').map(s => s.trim().replace(/\s*=.*$/, '')).filter(Boolean);

// ---- the mapping ----
const fxSrc = read('Assets/Scripts/Visual/ConstructionFx.cs');
const fx = stripComments(fxSrc);
const tryStart = fx.indexOf('public static bool TryCategory');
const tryEnd = fx.indexOf('public static ConstructionCategory CategoryOf');
if (tryStart < 0 || tryEnd < 0) { console.error('construction-anim-check: ConstructionFx.TryCategory not found'); process.exit(1); }
const body = fx.slice(tryStart, tryEnd);
const map = new Map();
for (const m of body.matchAll(/case\s+SurfaceBuildingType\.(\w+)\s*:\s*cat\s*=\s*ConstructionCategory\.(\w+)\s*;(?:\s*sub\s*=\s*([\w.]+)\s*;)?/g)) {
  const [, t, cat, sub] = m;
  if (map.has(t)) errors.push(`${t} is mapped twice`);
  map.set(t, { cat, sub: sub || '0' });
}
const caseCount = (body.match(/case\s+SurfaceBuildingType\./g) || []).length;
if (caseCount !== map.size) errors.push(`${caseCount} cases but ${map.size} parsed — a case does not assign cat (and sub) in the expected form`);
for (const t of map.keys()) if (!types.includes(t)) errors.push(`case for unknown type SurfaceBuildingType.${t}`);
const unmapped = types.filter(t => !map.has(t));
for (const t of unmapped) errors.push(`UNMAPPED: SurfaceBuildingType.${t} has no case in ConstructionFx.TryCategory`);

// ---- every category has a recipe ----
const catEnum = fx.match(/enum\s+ConstructionCategory\s*\{([^}]*)\}/);
const cats = catEnum ? catEnum[1].split(',').map(s => s.trim()).filter(Boolean) : [];
if (!cats.length) errors.push('ConstructionCategory enum not found');
const rec = stripComments(read('Assets/Scripts/UI/ConstructionAnimRecipes.cs'));
const ds = rec.slice(rec.indexOf('void DrawSite('), rec.indexOf('static bool OwnGround'));
for (const c of cats) {
  if (!new RegExp(`case\\s+ConstructionCategory\\.${c}\\s*:\\s*\\w+Recipe\\(\\)`).test(ds)) errors.push(`category ${c} has no recipe in ConstructionAnim.DrawSite`);
  if (![...map.values()].some(v => v.cat === c)) errors.push(`category ${c} is used by no building`);
}
const js = read('tools/construction-anim-preview.mjs');
const jsRec = js.match(/const RECIPES = \[([^\]]*)\]/);
const jsCount = jsRec ? jsRec[1].split(',').map(s => s.trim()).filter(Boolean).length : 0;
if (jsCount !== cats.length) errors.push(`the JS preview has ${jsCount} recipes for ${cats.length} categories`);

// ---- report ----
if (errors.length) {
  console.error(`construction-anim-check: ${errors.length} problem(s)`);
  for (const e of errors) console.error('  ' + e);
  process.exit(1);
}
const byCat = new Map(cats.map(c => [c, []]));
for (const [t, v] of map) byCat.get(v.cat).push(v.sub !== '0' ? `${t} (${v.sub.replace(/^\w+\./, '')})` : t);
console.log(`construction-anim-check: all ${types.length} building types map to one of ${cats.length} construction categories`);
for (const [c, list] of byCat) console.log(`  ${c.padEnd(10)} ${list.join(', ')}`);
