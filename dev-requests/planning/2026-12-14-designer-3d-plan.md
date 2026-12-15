# Ship designer rebuilt as a true 3D lattice editor (2026-12-14)

Source: MASTER-OUTLINE.md §9 (Ship Design System (3D)), decision D6 in 2026-12-14-master-outline-gap-audit.md
("rebuild as a true 3D lattice"). Builds on the pass-1 designer work on `outline-pass1-2026-12-14`
(Shift / Construct Recenter / arrow nudge / forward arrow / flavoured name pools / big "+ New Design" /
View 3D MMB + WASD orbit), which all carry over. docs/ship-design-v3.md (P0 layout format: tagged
sections, shapes, mounts, attachments, skin) stays the layout foundation; this plan adds a third axis to it.

Out of scope here (a parallel agent owns it): the hull SIZE table and size thresholds in DesignBalance.

---

## 1. Today (what has to change)

- `ShipDesign` (Data/ShipDesign.cs) — parts painted freeform on a 40 × 28 canvas (`CanvasW`/`CanvasH`),
  `ShipDesignPart { x, y, id, group, primary, facing, shape }`. Every rule is 2D: `OutsideMap` floods open
  space from the canvas border, `Exterior` = a side touching open space, `OnBow` = nothing ahead in the row,
  `Pieces` / `Normalize` = 4-connected, `AutoFacing` from the four sides.
- Layout snapshot `hull|role|size|id@x,y#g*/f;...|F[|S..][|V3][|C..][|M..][|X..]` — what ships are built to,
  compared byte-for-byte by `UnitManager.Outdated`. DTO `ShipDesignDTO.parts` (JsonUtility).
- Consumers of x/y: `ShipDesignStats.Of` (per tile + `SystemExposed`), `ShipLayout.Analyse`
  (Data/ShipPerformance.cs: adjacency feed / fire control, mass moments, thrust line, armour coverage),
  `ShipDamage` (knock-out order by distance), the model generator (Visual/ShipModelGen, stage 0
  `ShipBlueprint.From` → silhouette / hull shell / module kit, deck heights inferred by `ShipHullLevels`
  from block style), thumbnails (same generator), `ShipBlockArt` (2D board art), the standard / race
  generators (`ShipDesignLibrary.Generate`, `ShapedLayout`, `RaceDesigns`), `FiringArcs` / `CombatManager`
  (facings and arcs, horizontal bearings), `ShipyardWindow` (a design signature), the designer window.

## 2. Data model

### 2.1 The lattice
- A cell is (x, y, z). x = stern → bow (+x = bow), y = port → starboard (+y = starboard, "down" on the
  old canvas), **z = layer, + = dorsal (up)**. The lattice is `CanvasW × CanvasH × LayerCount`
  = 40 × 28 × 13, with **z from `LayerMin` −6 to `LayerMax` +6**. Every existing design sits on **z = 0**,
  so it has room to grow up and down without moving.
- `ShipDesignPart` gains `z` (int, default 0) and `rot` (byte, default 0). JsonUtility fills both with 0
  for every old save, so **migration of every saved 2D design is automatic: it is layer z = 0**.
- `rot` = orientation of a DIRECTIONAL piece in 90° steps: bits 0–1 yaw (quarter turns about the vertical,
  clockwise seen from above, 0 = facing the bow), bits 2–3 pitch (quarter turns nose-up). No roll.
  `ShipDesign.IsDirectional(c, part)` decides who may carry one: drives (the manoeuvring/main thrusters)
  and shaped (wedge / corner, `shape != 0`) armour and frame cells. **Cubes are never rotated** — `rot` is
  forced to 0 on them by `Normalize`. Rotation is stored and drawn; no stat reads it yet (a drive still
  pushes along the keel when exposed). See §8 "choices".
- Mounts (`ShipMount`) and cell shapes (layout "C") gain an optional z (default 0). Attachments keep
  their own meaning of `z` (−1 ventral / 0 / +1 dorsal mount height) and still root on a z = 0 hull cell
  (P4 of ship-design-v3 will revisit). The skin's finish / paint maps stay plan-view (x, y).

### 2.2 Rules in 3D (flat designs behave EXACTLY as before)
- **Open space** is flooded PER LAYER from that layer's canvas border (each layer is a deck plan): an
  empty cell in layer z enclosed by layer-z hull is a pocket. `Outside(x, y, z)`, `OutsideMap(z)`.
- **Exterior** (`Exterior(x, y, z)`): a side face in its own layer on open space — the 2D rule — OR, only
  once the design spans two or more layers (`IsLayered`), a top / bottom face on an empty cell that is
  open space in ITS layer (or off the lattice). A one-layer design has no dorsal/ventral exposure: it keeps
  the old meaning (a plan with implied deck plating), so every old design's exposure, auto facings, stats
  and Problems are unchanged.
- **Pieces / systems** join face to face in 3D (6-neighbours). A system is one connected run in 3D.
- **Spinal** (`OnBow`): nothing of the ship ahead in its row AND layer.
- **Facings / arcs** stay horizontal (bearing from the bow, 8 steps). `AutoFacing` reads the four side
  faces in the cell's layer; a tile exposed only dorsally/ventrally faces ahead (its auto fallback).
- **Interior, mass, control, power**: per tile as before — a cell is a cell on any layer.

### 2.3 Layout string and save versioning
- Part entry: `id@x,y[,z]#g*/f[^r]` — `,z` only when z ≠ 0, `^r` only when rot ≠ 0. A flat design writes
  exactly today's text (**no "outdated" flood**, no model-cache churn). Readers accept 2 or 3 coordinates.
- C (shapes) `x,y,s[,z]`, M (mounts) `x,y,r[,z]`: the trailing z is written only when non-zero (older
  readers already ignore extra trailing fields in M).
- `ShipDesignDTO.layoutVersion`: 0 pre-v3, 3 v3 data, **4 = lattice** (a part with z ≠ 0 or rot ≠ 0).
  Informational (nothing branches on it); `canvas` stays 1.
- `tools/layout-format-check.mjs` mirrors the new grammar and round-trips lattice samples.

## 3. Consumers — how each changes

| Consumer | Change | Flat design |
|---|---|---|
| `ShipDesign` rules (At, CanPlace, Paint, Remove, MovePrimary, SystemAt, Exposed, InteriorWith, Normalize, Pieces, Problems, FixPrimary/BestPrimary, Shift/CanShift, Bounds) | take z; Key is (x, y, z) with z = 0 giving the old key; 2-arg overloads kept for z = 0 callers (generators) | identical |
| Stats `ShipDesignStats.Of` | unchanged (per tile + SystemExposed, now 3D) | identical |
| Validation / exposure / Problems | as §2.2; problem text names the layer when ≠ 0 | identical |
| `ShipLayout.Analyse` | 6-neighbour adjacency (feed, fire control, fabrication); mass moments include z; thrust offset = √(dy² + dz²); coverage rays per (row, layer) | identical (z terms 0) |
| Firing arcs / combat (`FiringArcs`, `CombatManager`) | none: arcs stay horizontal, mounts map to systems by weapon order | identical |
| `ShipDamage` | key includes z; distance includes z | identical |
| Model generator (`ShipBlueprint.From`) | P1: a layered design is generated from its **plan projection** (`ShipDesign.PlanView()`: per column the topmost cell) so it never breaks; later phase: per-layer decks fed to `ShipHullLevels` as real heights | identical (PlanView returns the design itself) |
| Thumbnails (`ShipThumbnails`) | through the generator | identical |
| `ShipBlockArt` (2D tile art) | draws one layer slice (`LayerSlice(z)`) — used by the Plan board | identical |
| Standard / race / AI generators | unchanged — they build flat (z = 0) designs; a later pass can add dorsal decks / towers | identical |
| Outdated comparison | unchanged (snapshot text); flat snapshots are byte-identical | identical |
| `ShipyardWindow` design signature | appends z / rot when set | identical |
| Interior / capacity | per tile, any layer | identical |

## 4. The editor

Layout (outline): components LEFT, live stats RIGHT, the 3D viewport in the middle.

- **Viewport (P2)**: the "Build 3D" view replaces the 2D board as the default middle view. A disabled
  perspective camera on an off-world stage renders into a RenderTexture (the View 3D technique). Each cell
  is a cube coloured by its component (ShipComponentArt hue), primaries brighter, unexposed systems red,
  the active layer opaque and other layers dimmed. The camera **orbits the lattice centre**: middle-drag or
  W/A/S/D rotate (yaw + clamped pitch, never roll), wheel zooms, Q/E step the layer.
- **Layered build mode** (default axis = horizontal, Z): the active slice is a plane of cells; the
  pointer is ray-cast onto that plane to pick the cell. **X / Y / Z axis toggle** switches the slice to a
  vertical side slice (fixed x: a frame across the ship; fixed y: a profile along the keel) or back to
  horizontal. **Layer step** buttons `−` / `+` (and PageDown / PageUp) move the slice. Left-drag paints
  systems exactly as on the 2D board (a press on an empty cell starts a system, inside one grows it),
  right-drag erases, Ctrl+click picks, wheel over a weapon turns its arc (Shift+wheel), R rotates a
  directional piece in 90° steps.
- **Plan (2D)**: the old 2D board stays one click away as the top-down view of the active layer (it is
  the fastest way to paint big decks and keeps every 2D readout). See §8.
- **Mirrors (P3)**: three toggles, X red (fore-aft), Y green (port-starboard, today's gold line), Z blue
  (dorsal-ventral). Each is drawn as a semi-transparent plane with **draggable corner tabs** (drag moves
  the plane half a cell at a time: an even position sum = through cell centres, odd = between cells).
  Strokes stay on their starting side of every active plane and every enabled mirror copies the brush
  (up to 8 copies). Fore-back (X) mirroring included.
- **Blueprint Box (P4)**: a toggle that draws a box around the design with WHITE ORTHOGRAPHIC OUTLINES of
  the placed parts on all six inner faces (floor = top-down plan, ceiling, port/starboard sides, bow,
  stern), each edge drawn as a DOUBLE line (blueprint look). Rebuilt only on place / move / delete (the
  layout snapshot changes), never per frame.
- **Lattice (P4)**: toggle; a transparent grid of the active slice that fades out when idle; while
  placing, dots on the valid cells (where a click would place). **Magnetic snap strength** (0–3): how many
  cells the cursor will jump to the nearest valid placement point when the hovered cell is invalid.
- **Fine nudge**: arrow keys move the whole design one cell (pass 1), PageUp/PageDown + Shift moves it a
  layer; **Construct Recenter** centres in x, y AND z. **Forward arrow** in the 3D view (ships only, on by
  default; same pref as pass 1). **Firing arcs**: hovered (or all, "Arcs") weapon arcs drawn as flat fans
  at the mount's layer.
- **Sections (P5)**: the design list becomes three sections — **Military** (faded red), **Civilian**
  (faded blue: `CivilianPayload` hulls — Science, Construction, Cargo), **Station** (faded green: hulls
  whose id names a station/starbase; none ship yet, so it shows "no station hulls yet"). Each section has
  a big **+ New Design**. Flow: pick section → pick hull (hull chips in that section) → place → save. The
  rule "at least one design always remains per hull" is the library's (unchanged).

## 5. Phases

| Phase | Content | Done when |
|---|---|---|
| P1 | data model (z, rot), layout/DTO versioning, 3D rules, every consumer reading the lattice, plan projection for the generator, layout-format-check mirror | flat designs byte-identical; check passes |
| P2 | 3D build viewport (cubes, orbit camera, slice ray-cast placement, axis toggle, layer step), Plan board = active layer slice, layer-aware nudge / recenter | build from scratch in 3D |
| P3 | X / Y / Z mirror planes, coloured, draggable corner tabs, centre / between-cell | |
| P4 | Blueprint Box, lattice + fade + valid dots, magnetic snap, forward arrow + arcs in 3D | |
| P5 | Military / Civilian / Station sections with + New Design, section → hull → place → save | |
| later | per-layer hull mesher (real deck heights in the generated model), dorsal decks in standard designs, rotation-aware drives (manoeuvring thrust), attachments on any layer | |

## 6. Risks

- **No compiler here.** Unity is not installed; every API is checked against existing usage in this repo
  and tools/Check-Scripts.ps1 is the only tripwire. The 3D viewport is the largest untested piece — first
  run in the editor may need small fixes (UI raycast mapping, material shader choice).
- **Exposure discontinuity**: adding the first cell on a second layer turns on dorsal/ventral exposure
  for the whole design (by design: a one-layer plan keeps the old implied-plating meaning). A design can
  then gain thrust / guns it did not have — only ever in the player's favour, and visible in the stats.
- **Generator fidelity**: until the per-layer mesher lands, a layered design's generated model and
  thumbnail show its plan projection (correct outline and parts, not its height profile). The editor's
  own cube view is exact.
- **Performance**: open-space is per layer (13 small floods, cached on the shape signature); the cube
  mesh is rebuilt only on layout change.
- **Save compatibility**: old saves load unchanged (z = rot = 0). A save with lattice designs opened by an
  older build reads the 3-coordinate entries as unparseable and drops those cells (old builds only).

## 7. Testing without Unity

- `node tools/layout-format-check.mjs` — round-trip incl. z / rot samples; flat samples byte-identical.
- `powershell -File tools/Check-Scripts.ps1` after every commit (4 known CapitalRange CS0136 hits).

## 8. Choices for Jacob to review

1. **Dorsal/ventral exposure only on layered designs** (§2.2) — keeps every old design identical; the
   alternative (always count top/bottom faces) would make every buried gun on a flat design "exposed".
2. **Open space is per layer** (deck plans), not a true 3D flood: an empty cell boxed in on its own deck is
   a pocket even if the deck above is open. Simpler to read in a layered editor; vertical exposure covers
   the "open above" case.
3. **Rotation is cosmetic for now** (stored, drawn, in the layout) — no stat reads it yet.
4. **The 2D board is kept as "Plan"** (top-down of the active layer) rather than deleted.
5. **Generated model = plan projection** for layered designs until the layered mesher.
6. **Lattice is 40 × 28 × 13** (z −6..+6) — every old design on the middle layer.
