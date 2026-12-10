# Ship Design v3: hard-surface looks, shaped cells, wings, paint, gun sizes, research ships, race styles

Design brief for the next round of ship-designer work. It is based on the code on 2026-12-10 (after
`531f053 Shaped standard warships`) and builds on two earlier docs:
- `docs/ship-building-v2.md`: physics, synergies, exotic materials, and the generated-model pipeline (M1–M6).
- `docs/tech-tree-v2.md` §2.8: block tiers by tech and race. Phases B1 and B2 are done; B3, B4 and B5 are still open.

**Scope.** This doc designs the work only; no game code changes with it. Two things are being built separately and are only referenced here:
- **Design→model fidelity fixes and the Dev Mode "Design as" any-race designer.** `ShipDesign.species` and the `|S<n>` layout section are uncommitted in `ShipDesign.cs` today.
- **Combat animations, sounds and damage effects.**

**What the owner asked for.** The numbers are the section that answers each point.
- Gun, hull, armour and weapon types (§6, §9).
- Building blocks that work together (§8).
- Gun sizes, plus attachments with their own stats (§6).
- Really big, unique guns behind tech (§6.4).
- Research ships with lots of research blocks (§7).
- Multipurpose ships (§7.3).
- More visual control in 3D (§1, §3).
- Rounded or angular parts (§3).
- Wings and fins, with a choice of designs (§4).
- Hull paint and patterns (§5).
- Triangle hull parts that puzzle together (§2).
- Ships that stop looking "blown up with air" (§1).

The coordinator added two follow-up requests:
- Every block should look different for each race, with animations (§9).
- The standard ships should follow each race's style (§10).

**Offline prototype.** All files are in `C:\Users\jacob\AppData\Local\Temp\claude\s\877676160472\scratchpad\v3\`. This is a scratch folder, so copy the PNGs somewhere durable if they need to outlive the session.

**Code** (not part of the build):
- `hardsurf.py`: the hard-surface hull, modules, wings, livery patterns, and a numpy ray-marcher with shadows, AO, specular and bloom.
- `recipes.py`: the per-race layout recipes.
- Sheet scripts: `before_after.py`, `races.py`, `features.py`, `shapes_demo.py`.

**Rendered sheets:**
- `v3_before_after.png`: four default designs, today's pipeline (left) against the v3 prototype (right).
- `v3_races.png`: one destroyer recipe per race, in top and 3/4 views.
- `v3_wings.png`: six wing designs.
- `v3_paint.png`: eight paint patterns on one destroyer.
- `v3_shapes_top.png` / `v3_shapes_3d.png`: cell shapes and triangle puzzles.

---

## 0. Where things stand (what this plan relies on)

**Done:**
- Freeform canvas, 40×28 cells.
- Systems: `group`, `primary`, `facing`.
- `LayoutSnapshot`: `hull|role|size|id@x,y#g*/f;...|F` and, uncommitted, `|S<species>`.
- Control Rooms; the Ion Cannon.
- Shaped standard warships (`ShipDesignLibrary.ShapedLayout`: section plan E/N/M/S/P, mirrored).
- Tech-tree B1 and B2: `ComponentDef.mark/species/upgradeFamily`, 30 new blocks, and `ShipBlockStyle.tier/civ` with `ForOwner`.
- 2D connected block art (`ShipBlockArt`, `TileKey`).
- ShipModelGen M1–M3 and the designer's View 3D.

**Planned but not built:**
- Everything in ship-building-v2 §1–§6: `ShipLayoutAnalysis`, heat, handling, coverage, `ShipSynergies`, radiators/conduits/targeting/magazine, exotic materials, crits.
- Tech-tree A5 secret techs and `TechDiscovery`.
- B3 (2D tier art), B4 (3D tier kit), B5 (species flavour stats).

v3 assumes **ship-building-v2 Phase 1–3** (analysis, heat, synergy engine) lands before §6–§8 go live. §1–§5 (looks) do not depend on it.

---

## 1. Diagnosis: why ships look "blown up with air", and the hard-surface fix

### 1.1 Causes, traced to the code

The current hull is a height field built in `ShipSilhouette.Build` / `ShipHullMesher.MeshHull`; `CivShipStyle` holds the numbers. Each item below adds to the "pillow" look:

1. **Height rises with distance from the outline.** `top = base × heightScale + bulk × (1 − e^(−d/falloff))` (profile 0, "swell").
   - Every hull is lowest at its rim and domes toward the middle, like a cushion.
   - Bigger hulls dome higher, because d grows with size.
   - Even the "terraces" profile (Terran, Pyrothian) is the same swell, quantised; its steps follow distance contours, not systems.
2. **The keel mirrors the deck.** `−top × keelRatio` (0.5–0.85) gives a lens cross-section, so the ship is fat in the middle and thin at every edge. Real hulls are slabs, with thickness set by what is inside.
3. **Side walls are only `rim` tall (0.10–0.22).** Almost the whole side of the ship is the gentle slope of the swell. There is no crisp vertical face and no deck edge.
4. **Soft normals everywhere.** Non-faceted civs (Terran, Aquarii, Sylvan) average face normals over the whole deck, so creases between levels shade as soft rolls. Faceted civs go the other way: every triangle is lit differently, so the hull looks crumpled.
5. **Blurred inputs.**
   - The base heights are box-blurred twice (`b2` smoothing), so a reactor next to armour becomes a bump, not a block.
   - Aquarii and Sylvan also blur the occupancy field twice (`blur = 2`) and grow it (`bias −0.15/−0.1`).
   - Every notch, step and corner melts.
6. **Marching squares on a 2× supersample.** A one-cell notch becomes a soft dent, and a corner always gets a 45° crossing. There is no way to say "this corner is sharp" or "this edge is diagonal on purpose".
7. **Nothing reads as manufactured.**
   - The panel texture is a 256² code pattern box-projected at 0.25 UV per tile, unrelated to the geometry. Seams don't follow decks or plates.
   - There are no panel lines at level changes, no greebles on bare decks (only on 2×2 bare blocks and the rim), and no windows on the hull.
   - The material is one uniform smoothness (0.45 Terran) with no metal/roughness variation, edge wear or cavity darkening.
8. **Modules sit on the swell.** Plinths follow the curved deck, so turrets lean and float. Nothing sits on a flat machined surface.
9. **Thickness is uniform by role.** Armour belts, engine blocks and the bridge differ by 0.1–0.4 at most, and the blur eats even that.

### 1.2 The fix: stepped decks with hard edges

The model must still be built from the layout (same pipeline, same cache, same hardpoints). Only the hull stage and the materials change.

**A. Deck levels, not a swell.** Each cell gets a deck top and keel bottom from its role. The superstructure then steps up by whole levels, using the cell's integer depth from the outline (BFS in cells, not a distance field).

| Role | Top | Bottom | Note |
|---|---|---|---|
| Frame | 0.26 | −0.20 | thinnest |
| Armour | 0.36 | −0.30 | **armour belt thicker** |
| Weapon / PD / sensor / shield / command | 0.30 | −0.24 | modules sit on a flat deck |
| Reactor | 0.34 | −0.30 | |
| Bay / hangar / FTL | 0.32 | −0.28 | |
| Thruster | 0.46 | −0.40 | **engine block taller**; never stepped |

Rules on top of the table:
- **Superstructure step** = `step × min(maxSteps, depth − 1)`. `step` is per race (Terran 0.22, Aquarii 0.15, Pyrothian 0.24, Cryithn 0.26, Sylvan 0.16) and `maxSteps` = 3.
- **Keel spine:** cells within 0.6 of the mirror axis get −0.12 bottom, and inner cells −0.05 per depth step (≤ 2).
- Heights are flat per cell, with no blur.

**B. Hard edges per level.** For each distinct top height h (ascending), the region R_h = cells with top ≥ h is extruded as a vertical wall, then a **chamfer** (Angular/Plated) or **fillet** (Smooth) of width c at the top edge.
- The *first* (outer) level uses a big bevel: `outer` 0.30 Angular / 0.40 Smooth / 0.22 Plated, and a 0.45–0.55 keel bevel. This gives sloped armour and a chine line.
- Inner levels use a small bevel (0.08 / 0.22 / 0.05).
- The C# mesher builds this from **polygons**, not a sampled field (§2.6):
  1. outline polygon of R_h;
  2. inset by c (mitre offset; c clamped to 0.45 × the narrowest width so 1-cell bridges survive);
  3. cap = triangulated inset polygon;
  4. bevel band = quad strip between the inset at h and the outline at h − c (a fillet has 3 segments);
  5. wall = quad strip from the previous level's height up to h − c.
- **Hard vertex normals:** every face keeps its own vertices (split normals) at angles above `smoothAngle` (Angular 30°, Plated 20°, Smooth 75°). Only fillet bands share normals.

**C. Plan bevels.** A lone convex corner of a full Frame or Armour cell (both edge neighbours and the diagonal empty) is clipped by 0.14 in plan. These are small hard-edge "cut corners" that keep the grid from reading as Lego. With §2, players can instead place triangles for big diagonals.

**D. Panel lines and plating.**
- **UVs** are planar per face, in tile units and aligned to the cell grid. Caps use (x, y); walls use (run length along the wall, height).
- **Plates:**
  - hull: 1 × 1 tiles, with every third tile split into 0.5 plates;
  - armour: 1 × 1 tiles with heavier seams and rivet rows;
  - plate rows staggered by half a plate.
- **Plate tone jitter** of ±3.5% comes from a plate-id hash, written into vertex colour R.
- **Seams** are a darkened groove in a code-generated per-civ panel atlas (512², 4 plate variants). A matching **normal map** carries seam grooves, rivets, vents and hatches (URP/Lit `_BumpMap`; generated once per civ).
- **Edge wear** is vertex colour G = 1 on bevel bands: lightened, rougher, less paint.

**E. Greebles (kit-bash detail).**
- A `ShipGreebleKit` holds 12 low-poly pieces per race shape language (§9): vent grilles, boxes, pipe runs, hatches, sensor blisters, antenna stubs, conduit trays.
- Pieces are placed deterministically (`CellRng`, mirrored) on bare Frame caps (race `greeble` density: Terran 1.0, Pyrothian 0.8, Cryithn 0.35, Aquarii 0.25, Sylvan 0.2), along walls (pipe runs at mid-height on walls ≥ 2 long), and at level steps.
- They are the first thing cut to stay under the triangle budget.

**F. Thickness by system.** The table in A, plus:
- **Citadel (v2 S6)** adds +0.06 over the vital system.
- **Layered plating (S7)** adds +0.03 per extra layer.
- **Neutronium plating** adds +0.05.

**G. PBR materials.** The hull slot uses URP/Lit with a mask map per civ: metal from `CivShipStyle.metallic`, smoothness from 1 − `rough`, AO from the per-vertex cavity term. Module metal and dark gunmetal are separate slots, with gunmetal metal 0.8 / rough 0.35 for barrels and nozzles. The existing glow and marks slots are kept, so `HullMaterials.PrepareGenerated` keeps working: 5 slots instead of 4.

**H. Emissive windows and running lights.**
- Walls of superstructure levels ≥ 2 and bridge towers get window strips: emissive texels in the wall UV band at 0.45 duty, warm white for Terran, the race glow for others.
- Running lights are small emissive quads at the extremities: port red, starboard green, stern white, wingtips.
- They blink through the existing `ShipLights` nav-light code: Terran and Cryithn have lamps, the others breathe.

**I. Keep from today:** module placement per system, hardpoint output, LOD/budget machinery, the cache, async build, civ decoration hooks, and mirror-seeded randomness.

### 1.3 Prototype results (looked at and iterated)

**`v3_before_after.png`** (Corvette Light Escort, Destroyer Hunter, Cruiser Line Combatant, Battleship Firepower, as Terran, Terran, Aquarii and Pyrothian):
- **Before:** soft pillow hulls and lumpy Aquarii blobs.
- **After:** flat stepped decks with chamfered edges, a sloped outer armour belt, clear system blocks, a bridge with lit windows, a nozzle bank on a taller engine block, and seams that follow plates.

What changed over the iterations:
- **First pass:** the hull read as a flat tiled floor. The fixes were a bigger superstructure step (0.13 → 0.22), the large outer bevel (B), larger and mixed plate sizes, softer seams (0.35 → 0.28), and dimmer reactor vents.
- **Second pass:** per-race seam strength (Pyrothian seams glow orange), per-race turret recipes (Aquarii and Sylvan bulb turrets, Cryithn crystal lens), per-race greeble density, and tighter framing.

Known limits of the prototype:
- The height-field ray-marcher has one solid span per column, so undercuts are not shown.
- Cylinders alias at 20 samples per tile.

The C# version builds real polygons (B) and has neither problem.

**Triangle budget.** The hull is about 2× today's deck triangles (caps are coarse; bevel bands add 2–4 triangles per outline edge per level). A Destroyer hull is about 3–4k triangles, inside its 8k budget. Greebles are cut first, as now.

---

## 2. Cell shapes: triangles and rounded corners

### 2.1 Shapes

Each part gets a `shape` byte. Corner c names the cell's *solid* corner. The grid has +x = bow and +y = starboard.

| Code | Shape | Area | Notes |
|---|---|---|---|
| 0 | Full square | 1 | Today's cells |
| 1–4 | Right triangle, solid corner c0 (stern-port), c1 (bow-port), c2 (bow-starboard), c3 (stern-starboard) | 0.5 | 45° hypotenuse |
| 5–8 | Quarter-round (convex quarter disc about corner c0..c3) | 0.785 | Rounded noses and sponson ends |
| 9–16 | **Wedge halves** of a 2:1 triangle: tip (9–12) and base (13–16), oriented by corner, long axis along x | 0.25 / 0.75 | Optional sub-phase C2b, for 26.6° slopes (the "stair" in the prototype's Sylvan and Terran profiles) |

**Rotation** steps c → c+1 (90° clockwise in plan).

**Mirror across the keel** maps c0↔c3 and c1↔c2 (`MirrorShape`), and the same for rounds and wedges. `MirrorPaint` applies it, so mirrored strokes stay symmetric.

### 2.2 How triangles puzzle together

Each cell edge is **Full** (the shape covers the whole edge: a triangle's two legs) or **Open** (a triangle's two cut sides, and a quarter-round's two outer sides).

Combining rules:
- Two triangles sharing a **leg** (a full edge) are joined, like squares.
- Two triangles with solid corners c0 and c1 side by side make an **arrowhead** (2 wide × 1 tall, both hypotenuses facing out).
- Four make a **diamond**.
- Triangle + square + triangle make a **trapezoid prow**.
- Quarter-rounds on the four corners of a block make an **octagonal pod**.

`v3_shapes_*.png` shows all shapes, a diamond, a chevron arrow and a rounded pod.

**Edge-matching in the designer:**
- Joins (connectivity, `Pieces`, systems, mirror) count only through edges that are Full on *both* sides.
- A triangle that touches the ship only through Open edges or a corner is flagged like a detached tile: amber, plus the Problem "a shaped tile only touches the hull at a point".

**Split cells are deferred.** "Two triangles = a square" in *one* cell (e.g. armour half + frame half on one diagonal) is not in v3. `ShipDesign.At(x,y)`, the cell dictionaries, systems and Normalize all assume one part per cell, and the visual gain is small. It is listed as a later stretch (C4).

### 2.3 Rules for partial cells
- **Which blocks may be shaped:** only armour-class blocks (`IsArmour`: Hull Frame, every armour, conduit, Vael frame). Systems (weapons, drives, reactors, bays, sensors, shields, command, research) **need full cells**. Their modules and hardpoints need the full tile, and this keeps the stat rules simple. The palette greys out the shape picker for system blocks.
- **Interior:** shaped cells use none (armour-class already uses none).
- **Mass, HP, armour value, cost:** × area (`ShapeArea`). A triangle of composite armour is half a tile of composite. For exotic materials, per-tile costs are rounded up per design.
- **Exterior and open space:**
  - The open-space flood treats a shaped cell as solid for connectivity.
  - A neighbour that meets a shaped cell through one of its Open edges counts that edge as **open space** if the shaped cell is itself exterior. This is the geometry: a gun behind a triangle's cut side looks out past the slope.
  - `SystemExposed` and `PrimaryOk` use the per-edge test.
- **Armour coverage (v2 §1.6).** A face ray that meets a shaped armour cell is covered. If it hits a hypotenuse at 45° it counts as **sloped armour**: that ray's coverage weight is 1.15, capped so `coverage[face]` ≤ 1.10.
  - This is the one stat reason to use triangles on a warship, and it matches real sloped armour.
  - It only applies once v2 Phase 2 (coverage) exists. Until then shapes are mass/HP/armour × area only.
- **Mirror symmetry check** (stage 4 decoration seeding) compares id **and** mirrored shape.

### 2.4 Designer controls
- **Shape picker** in the tool row (Paint mode): Square · Triangle · Round · (Wedge) · **Auto**. It applies to armour-class blocks only.
- **Rotation:**
  - **R** rotates the brush shape (Shift+R reverses).
  - Over an *already placed* shaped cell in Paint mode, the **mouse wheel** rotates it. The wheel already turns a weapon system's facing; the rule is "the wheel turns whatever is under the cursor": a weapon system → facing, a shaped cell → shape. Hover text says which.
  - Ctrl+click (eyedropper) picks up the shape too.
- **Auto brush (auto-taper).** Painting with Auto on outline cells chooses the triangle from the neighbours: a cell at a step where the hull narrows toward the bow gets its solid corner toward stern + keel, and the reverse where it widens. This is exactly how `recipes.py` makes every race's diagonal edges. A second click on an auto cell cycles to round, then square.
- **Hover readout:** "Composite Armour ◣ (half tile: armour 5, HP 9) — sloped: +15% coverage on the port face".

### 2.5 2D art (`ShipBlockArt`)
- `TileKey` gains `shape` (0–16). The cache key already holds style, edges, corners, primary and facing.
- **Casing mask** = shape mask. The ink outline and 2 px bevel run along the hypotenuse or arc, anti-aliased (one coverage-blended pixel). The hypotenuse highlight follows the top-left light rule: lit if it faces up or left, dark otherwise.
- Edge states for Open edges = `Space`. A neighbour sees `Space` on that side, so its outline and bevel are drawn as at the hull edge.
- **Plates motif** draws stripes parallel to the hypotenuse on triangles and concentric arcs on rounds. Frame decks keep their grid.
- The board's per-cell re-key (changed cells + 8 neighbours) still holds. Neighbours' edge states change when a shape changes.

### 2.6 3D: true diagonal and curved edges
`ShipSilhouette` stops sampling occupancy for the outline:
1. Each cell emits its boundary as edges:
   - a square: 4 edges;
   - a triangle: 2 legs + 1 hypotenuse;
   - a round: 2 legs + an arc of 3/4/6 segments (lo/mid/hi);
   - a wedge: its polygon.
2. Opposite, identical full edges shared by two cells cancel (edge-key dictionary).
3. The remaining edges chain into closed loops (outer + holes). Pockets stay holes and become recessed wells, as today.
4. Per level (§1.2 B), the same edge-cancel runs over the cells with top ≥ h, which gives the level outlines.
5. Inset, cap triangulation (ear clipping with hole bridging) and the bevel band are as described in §1.2 B.

The field (`TopAt`, `DistAt`) is kept only for module placement (deck height at a point) and decoration. It becomes the exact per-cell deck height, not a blurred swell.

---

## 3. Surface finish per part

### 3.1 Finishes

A **finish** is cosmetic, so it lives in the skin (§5), not the layout. Its value is per cell; 0 = the civ default.

| Id | Finish | Outer bevel / inner | Profile | smoothAngle | Turret/module facets | Cap detail |
|---|---|---|---|---|---|---|
| 0 | Civ default | (per race: Terran 1, Aquarii 2, Pyrothian 3, Cryithn 4, Sylvan 5) | | | | |
| 1 | **Angular** | 0.30 / 0.08 | chamfer (1 segment, 45°) | 30° | 8 sides | panel seams |
| 2 | **Smooth** | 0.40 / 0.22 | fillet (3 segments, quarter-round) | 75° | 16 sides | soft seams (×0.3) |
| 3 | **Plated** | 0.22 / 0.05 | chamfer, plus **shingled plates**: caps split into the plate grid, each plate +0.015 above the previous with a 0.02 lip | 20° | 6 sides | heavy seams, rivets |
| 4 | **Faceted** (crystal) | 0.30 / 0.12 | chamfer 60°, plus caps split into 2–4 facets by a ridge along the region's long axis (+0.06) | 10° | 5 sides | none (facet glints) |
| 5 | **Organic** | 0.45 / 0.25 | fillet 4 segments, plus ±0.02 low-frequency noise displacement on caps (seeded, mirrored) | 85° | 12 sides | grain lines |

Organic is the one finish that may bend a cap, by 0.02 at most. Ships stay ship-like because the deck levels are still flat steps.

### 3.2 Brush and how the mesher honours it
- **Finish brush** (a "Finish" tool in the tool row; its picker shows the 6 finishes as swatches) paints cells. Shift+drag fills a whole system or connected armour run.
- The **"Ship default"** dropdown in the Paint panel sets the base for unpainted cells.
- **Mesher:**
  - Each outline edge takes the finish of the cell on its inside. A level cap takes the majority finish of its cells.
  - At a finish change along a loop, the bevel width/profile blends over one vertex, so a smooth nose can run into an angular belt without a crack.
  - Modules read the finish of their primary cell for facet count and housing bevel. A Smooth turret is a bulb; an Angular one is an octagon.
- **Cache:** the finish changes geometry, so the **model cache key gains `skinGeomHash`**. It hashes only the geometry-affecting skin fields (finish map, default finish); colours and patterns are not in it (§5.4).

---

## 4. Wings, fins and exterior attachments

### 4.1 Category and data

This is a new part category: **exterior attachments**. They are not cells. They live outside the hull, on its outline.

```csharp
public enum AttachKind { Wing, Fin, Radiator, Antenna, Spine, Pylon, Crest, Sail }
public sealed class AttachmentDef {        // Data/ShipAttachments.cs (static table, like ShipComponents)
  public string id, name, tech; public AttachKind kind; public int species = -1;   // -1 = everyone
  public int metal, energy; public float mass;
  public float handling, evasion, heatShed, sensor, stealth, thrustAlignTol, command;  // per attachment (pair = 2)
  public string[] designs;                 // profile ids the player can pick (cosmetic)
  public Vector2 sizeS, sizeM, sizeL;      // chord × span in tiles per size
}
public sealed class ShipAttachment {       // on ShipDesign.attachments
  public string id; public int x, y, side; // the hull cell it roots on, and which edge (0 astern,1 bow,2 port,3 starboard)
  public int size;                         // 0 S, 1 M, 2 L
  public string design;                    // profile, e.g. "swept"
  public sbyte dihedral, sweep, z;         // degrees (−20..30), extra sweep (−30..30), mount height (−1 ventral, 0 mid, 1 dorsal)
  public byte region;                      // paint region 0..3 (hull/secondary/accent/trim)
  public bool mirrored = true;             // the twin is implied (not stored) when mirrored
}
```

### 4.2 The catalogue

All attachments use 0 interior space. Each costs mass, metal and control: 0 control, except Pylon and Antenna, which are 1 per pair because they hold systems.

| Id | Kind | Tech | Sizes S/M/L (chord×span) | Per pair: stats | Designs (pickers) |
|---|---|---|---|---|---|
| `wing_struct` | Wing | EN_HULL1 | 2×1.5 / 3×2.5 / 4×4 | handling +0.03/+0.05/+0.08 (RCS on wingtips, v2 handling), heat shed +0.5/+1/+1.5, mass 0.2/0.4/0.7 | swept, delta, forward-swept, blade, organic leaf, crystal shard, straight, cranked, gull, ring-wing |
| `fin_dorsal` | Fin (on the keel line, single, not a pair) | EN_HULL1 | 1.5×0.4 / 2.5×0.6 / 4×0.9 | thrustAlign tolerance +0.25 tile (v2 §1.3), heat +0.5/+0.8/+1.2 | shark, swept, stepped, sail, spine-comb |
| `fin_ventral` | Fin | EN_HULL1 | as dorsal | as dorsal | as dorsal |
| `fin_stab` | Fin (pair at the stern quarter) | EN_HULL2 | 1×0.8 / 1.5×1.2 / 2×1.6 | handling +0.02/+0.03/+0.05, thrustAlign tol +0.15 | canted, twin-tail, X-tail |
| `rad_fin` | Radiator | PH_PWR_FISSION (as v2 `radiator`) | 1×1.2 / 1.5×2 / 2×3 | heat shed +2/+3.5/+5; **glows when hot** (heatVent) | louvre stack, single panel, folding array |
| `antenna` | Antenna | PH_SENS1 | 0.3×1 / 0.4×1.6 / 0.5×2.4 | sensor +4/+8/+12; survey +2%/+4%/+6% | whip, mast + dish, phased spike |
| `spine_armour` | Spine (on a dorsal edge run) | EN_ARMOR2 | per 2/3/4 tiles of length | coverage +5% on the face it sits on, HP +10/+20/+30 | ridge, blades, plates |
| `pylon_nacelle` | Pylon | PH_THR_ION | 2×1.5 / 3×2 / 4×3 | **holds one drive pod**: the pod is a Thruster system of 1/2/3 tiles drawn as a nacelle; it counts as exposed, gets +0.1 handling and is off the thrust line if not mirrored | strut, swept pylon, ring-pylon |
| `crest_*` | Crest (ornamental) | Civ tech (§9) | 1×0.5 / 1.5×0.8 / 2×1.2 | command +0.25/+0.5/+1 (flagships only), otherwise cosmetic | Terran antenna crown, Aquarii fin-crest, Pyrothian horn, Cryithn halo shard, Sylvan frond |
| `sail_photon` | Sail | SY_SAIL (Sylvan) | 2×2 / 3×3 / 4×5 | thrust +1/+2/+3 with no power, evasion −0.01 (big target) | leaf sail, petal, web |

Design rules:
- **Space realism.** Wings here are radiators, RCS booms and structure, not aerofoils. Their stats are handling (wingtip thrusters), heat shed and a little evasion, never "lift". The blurb says so.
- **Designs are cosmetic.** Every profile in a kind has the same stats. The choice is pure look, which is the owner's "choose different designs". Every race may use every design (full control). §10 gives each race's default.

### 4.3 Placement rules
- **Root:** an exterior edge of a hull cell (`Exterior` side that faces open space), on a Full edge. Shaped cells' hypotenuses are allowed for wings and fins; the root runs along the hypotenuse.
- **Mirrored by default.** The twin is implied on the mirror edge, and the designer refuses a placement whose twin edge is not exterior.
  - With Mirror off, a single attachment is allowed. An asymmetric wing shifts COM, and handling picks it up through v2's analysis.
- **Footprint:** the profile is rasterised onto canvas cells outside the hull. Those cells are **reserved**: no hull cell may be painted there, and no other attachment may overlap.
- **Open space is unchanged:** the flood ignores attachments.
- **Root edges are taken.** A weapon, PD or drive tile cannot use an edge occupied by an attachment root as its "open side", and `SystemExposed` skips those edges. Wings at the stern therefore can't hide nozzles, and guns can't be buried under a wing root.
- **Limits by hull:**

  | Hull | Attachment pairs |
  |---|---|
  | Fighter / Bomber | 1 |
  | Scout / Corvette / Science / Construction | 2 |
  | Missile Boat / Gunship / Cargo | 3 |
  | Destroyer | 4 |
  | Cruiser | 5 |
  | Battleship | 6 |
  | Dreadnought | 7 |
  | Titan | 8 |

  Dorsal and ventral fins count as half a pair.
- **Firing arcs:** a wing does not block arcs. Fleet-scale combat has no per-tile occlusion, and v2 left it out as well.

### 4.4 Designer representation
- An **"Exterior" palette tab** lists attachment kinds. Each shows its designs as 2D silhouette thumbnails, drawn by `ShipAttachmentArt` from the same profile points as 3D.
- **Choosing:**
  - click a design;
  - pick size S/M/L (stepper);
  - set the dihedral, sweep and height sliders;
  - set the region swatch.
- **Placing:** hover a hull edge. The edge highlights and a ghost profile is drawn outside the outline, with its mirrored twin. A click places it.
- **Editing:**
  - drag a placed wing along the edge to move it;
  - wheel over a wing changes its size;
  - R cycles its design;
  - Delete or right-click removes it.
- **Board drawing:** attachments draw on a layer *under* the cell art, outside the hull outline. They use the hull casing colour with a 1 px ink outline and a lighter leading edge, and pass a light panel-line pattern along the chord. Radiators draw as louvres. Reserved cells are outlined faintly.
- **Stats panel:** an "Exterior" line, e.g. "Wings ×2 (M): handling +0.05, heat shed +1.0".

### 4.5 3D generation (`ShipAttachmentMesher`, pure arrays)
- **Wing:**
  - the profile polygon (points in chord/span units, × size, + sweep shear) is extruded with root thickness 0.07 × size, tapering to 35% at the tip;
  - leading edge chamfered (half thickness), trailing edge thin;
  - the root is set into the hull wall at `z` (dorsal: top − 0.05; mid: 0.4 × top; ventral: keel + 0.05);
  - the whole wing is rotated about the root line by the dihedral;
  - mirror for the twin.
- **Wing details:** a panel-line UV along the chord, a tip running light (port red / starboard green) and an optional tip pod (blade/shard designs: emissive tip).
- **Fin:** a vertical plate profile (swept/shark/sail), thickness 0.05, root along the keel line.
- **Radiator:** n thin plates (0.04) with gaps, on the glow slot so `heatVent` lights them.
- **Antenna:** a cylinder plus a dish or spike.
- **Pylon:** a strut box from the hull to a nacelle (cylinder + bell + glow disc); the nozzle hardpoint goes to `ShipHardpoints`.
- **Crest:** the race recipe (§9).
- **LOD:** hi = everything; mid = wings and fins as flat plates without bevel, antennas dropped; lo = wings as a single quad pair. The triangle cost per wing is about 60–120 (hi).
- **Hardpoints:** wingtip lights (nav), pylon nozzles (plumes), radiator vents (`heatVent` puffs).

---

## 5. Paint, patterns and decals (livery editor)

### 5.1 Data: `ShipSkin` (cosmetic, per design)

```csharp
[Serializable] public class ShipSkin {
  public int v = 1;
  public bool inherit = true;                 // true = use the empire's fleet default (CivLivery.FleetSkin)
  public Color32 primary, secondary, accent, trim;        // 4 paint regions
  public byte pattern; public float pScale = 1.5f, pRot, pOffX, pOffY;  // pattern id + transform (tiles, degrees)
  public byte patA = 1, patB = 2;             // which region each pattern channel uses (1 = secondary, 2 = accent)
  public float weather, grime;                // 0..1
  public byte finishDefault;                  // §3 (0 = civ default)
  public string finishMap;                    // RLE "x,y,f;..." of painted finishes (geometry: in skinGeomHash)
  public string paintMap;                     // RLE "x,y,r[,p];..." per-cell region override (r 0..3), p = pattern off
  public string emblem; public Vector2 emblemPos; public float emblemSize = 1.5f, emblemRot; public bool emblemBoth = true;
  public string hullText; public Vector2 textPos; public float textSize = 0.6f; public byte textFont; // "NCC-1701", the name, …
}
```

**Patterns** (id: name; channels used):

| Id | Name | Channels |
|---|---|---|
| 0 | None | |
| 1 | Stripes | A |
| 2 | Chevrons | A |
| 3 | Hazard | A |
| 4 | Camo | A + B |
| 5 | Digital camo | A + B |
| 6 | Hex | A |
| 7 | Gradient (bow→stern) | A |
| 8 | Racing stripes | A + B trim |
| 9 | Splinter | A + B |
| 10 | Organic veins | B |
| 11 | Crystal facets | A |
| 12 | Wave bands (Aquarii) | A |
| 13 | Lava seams (Pyrothian, emissive) | B |
| 14 | Bark grain (Sylvan) | A |

The prototype has 1–6 and 8–11 (`hardsurf.pattern`); `v3_paint.png` shows eight on one destroyer.

### 5.2 Livery editor (designer)
A **"Paint" mode** in the tool row (beside Design and View 3D). The board switches to a painted top view, and the 3D preview stays live in the side pane. Controls:
- **Region swatches:** 4 colours, each opening the existing `CivLivery.Palette` drawer.
- **Pattern:** a pattern grid with thumbnails, plus scale, rotation and offset sliders. Clicking the board moves the offset to the clicked point.
- **Weathering and grime sliders.**
- **Emblem:** pick from the empire emblem set (`CivLivery` emblem). Drag it on the board to place, wheel to resize, R to rotate. "Both sides" mirrors it to port and starboard.
- **Hull text:** a text field with the hull number or name (default: a design prefix plus the build number, e.g. "DD-07"), font (3 stencil fonts), drag to place.
- **Per-part paint:** a paint brush with the region and "pattern on/off" paints cells. Shift+drag fills the system or armour run under the cursor.
- **Finish brush (§3).**
- **"Use fleet default" toggle** (`inherit`), and **"Set as fleet default"**, which writes `CivLivery.FleetSkin` (saved with the livery). Every design with `inherit` repaints.
- **"Apply to built ships"** is implicit. Paint is cosmetic: built ships read the *design's* skin live, not a frozen copy, so repainting is free and instant, and never marks a ship "outdated".
  - Exception: finish geometry changes regenerate the cached model. That is still free and still not "outdated".

### 5.3 Rendering (URP)
- **One shader for generated hulls:** `GenShipHull`, a Shader Graph on URP/Lit with a custom function node. Its inputs:
  - **UV0** = panel UV (tile units, per face, §1.2 D);
  - **UV1** = plan-space canvas coordinates (x, y in tiles), used for patterns and decals so a pattern flows across levels and wings;
  - **vertex colour:** R plate tone, G edge wear, B paint region + pattern-off flag (region × 0.25 + 0.125 encoding), A animation channel (§9.4).
- **Patterns are procedural in the shader:** a `ShipPattern(id, uv1, xf)` function with a few dozen ALU per pattern, branchless by id via a small switch. The camo and veins patterns sample one shared 256² tiling noise texture. The same functions are **mirrored in C#** (`Data/ShipPattern.cs`) for the 2D board's Paint view and for thumbnails, and checked by a unit test that compares both at 64 sample points per pattern.
- **Weathering:** wear = G × weather (paint chips to bare metal, higher roughness); grime = (1 − cavity AO) × grime + noise. Both are computed in the shader.
- **Emblem and text:**
  - A **per-design decal atlas** (256×128 RGBA, CPU-built: the emblem sprite plus text blitted from a 3-font atlas) is projected top-down in UV1 space onto faces with `normal.y > 0.5` (deck), and mirrored on the keel for "both sides".
  - Atlas rect and transform are material properties.
  - Cached by skin hash (refcount, LRU 32, about 4 MB).
- **Materials and cache:**
  - The geometry cache key = layout + civ + `RulesVersion` + **`skinGeomHash`** (finish only).
  - The paint is **not** in the mesh key. `HullMaterials.PrepareGenerated` takes the skin and returns a shared material per (civ, skin colour hash, owner tint). This extends today's (source, tint, civ, livery) sharing, so ships of one design share one material and the SRP Batcher still batches them.
  - The per-ship glow pulse stays on the per-renderer `MaterialPropertyBlock` (`ShipLights`), as now.
  - `CivLivery.OnChanged` and design-skin edits invalidate the material cache entries and `ShipThumbnails` for that design.
- **Budget:**
  - about +40 ALU per pixel on hull pixels;
  - one 256² noise texture;
  - decal atlases: 128 KB each, 32 cached;
  - materials: one per (design skin × civ × tint) in view, typically under 20.
- **Rivals:** each rival faction gets a deterministic fleet skin from its owner colour, species and seed: pattern by species default (§10) and owner tint as primary. They never need an editor.

### 5.4 Save
- `ShipDesignDTO.skin` (string, JSON of `ShipSkin`; "" = inherit).
- `CivLivery` saves `FleetSkin`.
- `Unit` stores **no** skin. It resolves the skin by design name, falling back to the fleet skin when the design was deleted. To keep a deleted design's look, `Unit.designSkin` (string, default "") is written only when a design is deleted while ships of it exist.

---

## 6. Weapon sizes, attachments and big guns

### 6.1 Size classes

| Class | Footprint | Allowed on (min hull) | Max per design | Control | Arc | Notes |
|---|---|---|---|---|---|---|
| **S** Small | 1×1 | all | — | 1 per system (as today) | as the family (turret 270) | Today's blocks; ids unchanged |
| **M** Medium | 2×1 (rotatable) | Corvette+ (not Fighter/Scout) | — | 1 per system | turret 240 | Primary tile must be exterior; the other may be inside |
| **L** Large | 2×2 | Gunship / Destroyer+ | 6 | 2 | 180 | One exposed edge (≥ 1 tile exterior) |
| **H** Huge | 3×3 | Battleship+ | Battleship 1, Dreadnought 2, Titan 3 | 3 | 120 (heavy) | Centre tile may be enclosed; needs 2 exterior tiles |
| **Spinal line** | 1×N, N = 3..12, along a row, ending on the bow | Cruiser+ | 1 (shared with today's spinal) | 2 | 30 (spinal) | Damage scales with N; today's 1-tile spinals stay as **legacy spinal** (N = 1 rules) |

**Stat scaling from the family's Small block** (all in `DesignBalance.sizeClass[]`, tunable):

| Class | Damage | Fire rate | Accuracy | Tracking | Range | Power | Metal | Heat | Penetration | Per-tile DPS |
|---|---|---|---|---|---|---|---|---|---|---|
| S | ×1 | ×1 | +0 | ×1 | ×1 | ×1 | ×1 | ×1 | ×1 | 1.00 |
| M | ×2.6 | ×0.8 | +0.02 | ×0.7 | ×1.25 | ×2.2 | ×2.3 | ×2.0 | ×1.15 | 1.04 |
| L | ×6.0 | ×0.6 | +0.03 | ×0.45 | ×1.5 | ×4.5 | ×4.6 | ×4.0 | ×1.3 | 0.90 |
| H | ×14 | ×0.45 | +0.05 | ×0.25 | ×1.8 | ×9 | ×10 | ×8 | ×1.6 | 0.70 |
| Spinal N | ×(5 + 2.5N) | ×0.5 | +0.08 | ×0.05 | ×(1.6 + 0.08N) | ×(2 + N) | ×(3 + 2N) | 3 + 0.5N | ×2 | ~0.8 |

Why the big classes are worth it:
- Bigger guns are **less DPS per tile** but outrange, punch through armour (penetration multiplies the armour factor in `DesignDefence`, as v2's Gravity Lance), and beat regenerating shields with alpha damage.
- Their low tracking makes them poor against fighters and corvettes.
- Small guns stay the anti-escort choice. Medium is the sweet spot for most line ships.

The weapon-system bonus (+10% damage / +3% accuracy per extra tile, today) becomes **per extra mount** in the system, with the same caps, so a 2×1 mount doesn't double-dip.

**Size variants of existing families are new ComponentDefs.** Their ids are `<family>_m`, `_l`, `_h`, e.g. `laser_m`, `laser_l`, `autocannon_m`, `railgun_l`, `missile_m` (a VLS block), `torpedo_l` (heavy tube), `pd_flak_m`. Each uses the Small block's tech plus a size tech:

| Size tech | Gates |
|---|---|
| `EN_MOUNT_M` | "Medium Mounts", Eng tier 1 |
| `EN_MOUNT_L` | "Heavy Turrets", Eng tier 2, needs EN_HULL4 |
| `EN_MOUNT_H` | "Capital Batteries", Eng tier 3, needs EN_HULL5 |
| `EN_SPINAL_LINE` | "Spinal Keels", Eng tier 3 |

They are added to TechContent by phase A2 as ordinary techs. Generated ComponentDefs come from one table (`ShipComponents.SizeVariants`) applying the scaling, so balance changes are one row.

**Multi-tile mechanics:**
- Every covered tile is a `ShipDesignPart` with the mount's id and group, so interior, mass, adjacency and save all work per tile as today.
- The `M` layout section (§11) records each mount: anchor tile, footprint rotation, and the mount's tiles.
- `Normalize` keeps a mount's tiles in one system and never splits a mount.
- Painting stamps the whole footprint, which must fit and be free. Erasing any tile removes the mount.
- The primary = the mount's anchor. A system's mount count = its gun count (`WeaponClusterStats.guns`).

**3D:**
- Size classes scale the turret recipe: M is a double house with twin long barrels; L is a big turret with a 3-barrel or twin-lens head and barbette; H is a casemate with 3 heavy barrels or a capital lens on a raised barbette.
- A spinal line is a keel trench with coil rings along N tiles and a bow muzzle.
- Recoil and traverse animations are covered in §9.4.

### 6.2 Weapon attachments (mods)
A **mod** is a 1-tile system block (interior 1) placed **edge-adjacent to a weapon mount**.
- It applies to every mount of that weapon system it touches, once per mount.
- **Slots per mount:** S 1, M 2, L 3, H 4, spinal 3.
- Mods are `ComponentKind.Special` with `modFor` (family mask) and `mod` (enum), in `Data/ShipComponentsMods.cs` (partial).
- A mod adjacent to two weapon systems applies to both at half effect. Its art draws a link stub toward each.

| Id | Mod | Families | Effect on the system | Cost / side effect | Tech |
|---|---|---|---|---|---|
| `mod_targeting` | Targeting Computer (the v2 `targeting` block, which doubles as a mod) | all | +6% accuracy, +0.10 tracking (v2 S9 Fire Control when within 3; as a mod it is adjacent and full strength) | power 1 | PH_SENS1 |
| `mod_capacitor` | Capacitor Bank | Energy, Ion | +25% damage per shot, −10% fire rate (alpha) | power 2, volatile (A1) | PH_SHIELD2 |
| `mod_cooling` | Cooling Jacket | all | −35% weapon heat, +10% fire rate when heat ratio < 1 | power 1 | PH_PWR_FISSION |
| `mod_barrel` | Extended Barrel | Kinetic, Energy | +20% range, +5% accuracy, −10% tracking | — | EN_RAILGUN |
| `mod_feeder` | Magazine Feeder | Kinetic, Explosive | +20% fire rate, +25% magazine (v2 S15) | volatile | EN_MISSILE |
| `mod_gimbal` | Gimbal Mount | all but spinal | +60° arc, +0.15 tracking, −5% damage | — | EN_HULL2 |
| `mod_lens` | Focusing Lens | Energy | +15% damage, +10% range; beam colour shifts (§9) | power 1 | PH_LASER2 |
| `mod_autoloader` | Auto-Loader | Kinetic, Explosive | +30% fire rate, −5% accuracy | heat +20% | EN_KINETIC2 |
| `mod_phase` | Phase Modulator | Energy | vsShields +0.3 | power 2 | PH_SHIELD3 |
| `mod_guidance` | Guidance Uplink | Explosive, Hangar | +0.15 tracking, +10% range; hangar: +15% squadron accuracy | power 1 | EN_SWARM |

**Synergy rules for mods** (in the v2 rule table, `SynTrigger.Adjacent`, new ids M1–M5):
- **M1 Sniper Suite:** Extended Barrel + Targeting Computer on the same system → +10% range more.
- **M2 Thermal Balance:** Capacitor + Cooling Jacket → no heat penalty from the capacitor; the capacitor's fire-rate loss halves.
- **M3 Rapid Feed:** Feeder + Auto-Loader → combined fire-rate bonus capped at +40%, not +50%. This is the anti-stack cap; it is written as a positive rule so players see the cap.
- **M4 Overfocus (anti):** two Focusing Lenses on one mount → the second does nothing, with fix text "one lens per mount".
- **M5 Fire Control Net:** a Targeting Computer adjacent to two weapon systems → both get the full bonus. This is the one exception to the half rule, and it rewards a central fire-control block.

### 6.3 Where weapons can go (hull limits)
- **Hull limits:**
  - `HullBalance.maxSizeClass` (new): Fighter/Bomber S; Scout S; Corvette M; Missile Boat/Gunship L; Destroyer L; Cruiser L; Battleship H; Dreadnought H; Titan H.
  - Spinal line by `HullBalance.spinalMaxLen` (Cruiser 5, Battleship 7, Dreadnought 9, Titan 12).
- **Problems:** "Huge mounts need a Battleship hull or larger"; "Spinal keel is 9 tiles; this hull allows 7".

### 6.4 Big unique guns (late techs)
All are `uniquePerDesign` unless noted, with heat and control as in §6.1.

| Id | Name | Footprint | Tech (new id, pool / tier) | Stats | Unique mechanic | Look (3D / VFX) |
|---|---|---|---|---|---|---|
| `mass_driver` | Mass Driver | Spinal line 1×(5–9) | EN_MASSDRIVER (Eng 4), needs EN_SPINAL_LINE + EN_GAUSS | dmg 60 + 30/tile, rate 0.35, acc 0.82, tracking 0.03, range 95, pen ×2.2 | Knockback: target speed −25% and turn −50% for 2 days | Keel trench with coil rings that light in sequence (charge), then a white-blue streak and a shockwave ring |
| `cracker_beam` | Planet Cracker Beam | Spinal line 1×(8–12) | EN_PLANETBUSTER + EN_SPINAL_LINE | dmg 400 + 40/tile vs planets ×3, rate 0.2 | Replaces `planetcracker` for new designs (old id stays); bombardment ×3; ships ×0.6 | Long glowing spine, red core column, ground-scar beam |
| `nova_lance` | Nova Lance | Spinal line 1×(6–10) | PH_NOVA (Phy 4), needs PH_PLASMA + PH_PWR_AM | 6-second sustained beam, 90 dmg/s × N/6, rate 0.15 | Charges 3 days (capacitor; v2 S3/S22 apply); burns 30% of the target's armour for 5 days | Star-white beam with a violet halo; the hull's emissive seams brighten as it charges |
| `grav_hammer` | Graviton Hammer | L 2×2 | PH_GRAVHAMMER (Phy 4), needs PH_THR_GRAV | dmg 55, rate 0.8, range 45, ignores 50% of shields | Pulls: target −30% speed for 3 days; stacks with Ion | Violet distortion sphere (screen-space refraction) that collapses on hit |
| `swarm_hive` | Swarm Hive | L 2×2 | EN_SWARMHIVE (Eng 4), needs EN_SWARM + EN_HANGAR2 | 24 micro-missiles per salvo × 4 dmg, tracking 0.95, range 60, rate 0.5 | Overwhelms PD: each salvo uses up 50% of the target's PD intercepts | Hexagonal lid hive; lids flip open in a wave; a cloud of tiny trails |
| `quantum_torp` | Quantum Torpedo | M 2×1 | EN_QTORP (Eng 4), needs W5 (torpedo_am) + PH_SHIELD3 | dmg 140, rate 0.3, tracking 0.7, range 60 | 50% of damage phases past shields | Flush tube with a cyan iris; the torpedo blinks in and out (dither) in flight |
| `ion_storm` | Ion Storm Projector | H 3×3 | PH_IONSTORM (Phy 4), needs PH_ION + PH_SHIELD3 | dmg 10 area, radius 8, rate 0.4 | Applies 2 ion stacks to every enemy in the radius (`Ionization`) | Ring emitter dish; crackling pale-blue storm cloud |
| `flak_curtain` | Flak Curtain | L 2×2 (PD) | EN_FLAKWALL (Eng 3), needs pd_flak | PD 4× flak, covering the whole fleet within 6 | Fleet PD aura (escort role) | Quad flak turret; a burst carpet of grey puffs |
| `siege_mortar` | Plasma Siege Mortar | L 2×2 | PH_SIEGE (Phy 3), needs PH_PLASMA | dmg 80, rate 0.4, range 70, tracking 0.05 | ×2 vs stations and planets; arcing, can't be point-defended | Stubby wide mortar; slow glowing arcing shells |
| `disruptor` | Disruptor Array | H 3×3 | PH_DISRUPT (Phy 4), needs PH_LASER3 | 6 beams × 12 dmg, rate 2, tracking 0.6 | Splits fire across up to 6 targets (anti-swarm capital gun) | Six-lens cluster that tracks independently |
| `tachyon_rail` | Tachyon Rail | Spinal line 1×(4–7) | PH_TACHYON (Phy 4), needs EN_GAUSS + PH_SENS4 | dmg 40 + 20/tile, accuracy 1.0, ignores evasion | Hits at once (no projectile flight) | Thin violet line; no visible slug; time-ripple at the muzzle |
| `bastion_battery` | Bastion Battery | H 3×3 | EN_BASTION (Eng 4), needs EN_MOUNT_H + EN_KINETIC3 | triple 3-barrel kinetic: dmg 30 × 9, rate 0.5, range 70 | Not unique (up to the H limit) | Battleship triple turret with three barrels per gun |

**Per-race uniques** (civ techs, tech-tree §2.4 style; `species` set; one per race; not unique-per-design unless noted):

| Race | Id | Name | Footprint | Tech | Stats / mechanic | Look |
|---|---|---|---|---|---|---|
| Terran | `tr_mac` | MAC Battery | Spinal line 1×(4–8) | TR_MAC (Eng 3, needs TR_COILGUN) | dmg 50 + 25/tile, rate 0.5, acc 0.85; **two shots per volley** (double tap) | Squared keel housing with breech blocks, a blue coil glow sweeping forward, a heavy muzzle flash |
| Aquarii | `aq_pressure` | Pressure Lance | L 2×2 | AQ_PRESSURE (Phy 3, needs AQ_FILM) | dmg 45, rate 1, pen ×2 (water-jet plasma cuts armour), target −15% speed | Bulb emitter with a teal fluid ring; a rippling aqua beam with droplet sparks |
| Pyrothian | `py_magma` | Magma Cannon | L 2×2 | PY_MAGMACANNON (Eng 3, needs PY_MAGMA) | dmg 35, rate 1.2; **burn**: target armour −20% for 4 days (stacks ×2) | Forged hex barrel with glowing seams and a lava drip; molten slugs with a smoke trail |
| Cryithn | `cr_prism` | Prism Array | M 2×1 | CR_PRISM (Phy 3, needs CR_ICELASER) | dmg 14 ×3 targets, acc 0.98; **refraction**: +10% damage per other Cryithn ship in the fleet with a prism (cap +30%) | Crystal prism that rotates; a beam that splits into three violet rays |
| Sylvan | `sy_thorn` | Thorn Seeder | M 2×1 | SY_THORN (Eng 3, needs SY_SEEDPOD) | dmg 8 ×6 seeds, tracking 0.85, no power; **regrows ammo**: no magazine limit | Seed pod that unfurls petals to fire; green spore trails; seeds burst into thorns |

The exotic big guns of ship-building-v2 §4.4 (Gravity Lance) stay as specified there. None of the above duplicates them.

---

## 7. Research ships and multipurpose ships

### 7.1 Research block family

Existing blocks: `science_lab` (Survey Scopes, T1, PH_SCIENCE) and `scope_drone` (Survey Drone Bay, T2, E5). New blocks are Sensor or Bay kind, carry the `lab` flag (v2 selectors) and use 1 interior tile per cell unless noted.

| Id | Block | Tech | Stats | What it does |
|---|---|---|---|---|
| `science_lab` | Survey Scopes (T1) | PH_SCIENCE | survey 0.25, anomaly 0.02 | As now: survey speed, anomaly chance |
| `scope_drone` | Survey Drone Bay (T2) | E5 | survey 0.45, anomaly 0.04 | As now; 3D: drones orbit the ship while surveying |
| `scope_array` | Deep Survey Array (T3) | PH_SENS_ARRAY | survey 0.7, deepSurvey +30% | `Survey.SweepSeconds` deep branch (v2 S18 target) |
| `lab_sample` | Sample Lab | PH_SCIENCE + EN_CONBAY | `debrisStudy` +35%, `cometStudy` +35% | `DebrisManager` / `CometManager.Study` time ×1/(1 + x); +10% insight on debris (`AddInsight`) |
| `lab_xeno` | Xenobiology Lab | X14 (biosphere) | `bioStudy` | Deep survey of high-Biosphere worlds: +1 roll for Symbiont (v2 §4.2); POIs kind Bloom/Cavern: study 40% faster |
| `obs_stellar` | Stellar Observatory | PH_SENS3 | sensor +10, `starStudy` | Parked in a system: 0.2 RP/day × star class factor (O/B 2, black hole 3, neutron/pulsar 2.5); hyperlane scan speed +25% (FTL hyperlane discovery) |
| `scan_anomaly` | Anomaly Scanner | PH_SENS2 | anomaly 0.06 | +1 re-survey find chance (`AnomalyResurvey.AddFind` roll +10%); reveals Mystery-POI kind before study |
| `drill_core` | Deep-Core Sampler | EN_DEEPCORE | `coreSample` | Deep survey reveals tier 4–5 ores 2× faster (ores, v2 §4.2) and yields exotic sample units at 25% of a mine's rate once |
| `relay_data` | Data Relay | PH_SENS2 + SO_LOGI1 | `relay` | All research blocks in the same fleet +15%; field-study RP is not lost to range (see §7.2) |
| `drone_research` | Research Drone Bay | E5 + EN_HANGAR | hangar-like, 1 control extra | Sends drones to study *one adjacent-system* POI remotely at 50% speed (the ship needn't travel) |

All new blocks get 2D motifs (Scope, Dish, Lab flask (new motif `Lab`), Drill, Pods) and 3D recipes (domes with antennae, telescopes, drill arms, drone racks; §9 per race).

### 7.2 Field study and discovery hooks
- **Field study.** A ship with any research block, ordered to **Study** (a new order, or automation, §7.4) and parked at a point of interest, generates research points and insight per day:
  - POI: unstudied ruins, mystery, derelict, comet, debris field, black hole, nebula, anomaly star;
  - RP/day = `Σ lab RP × site factor × (1 + relay)`. Lab RP: scopes 0.1, sample 0.15, xeno 0.15, observatory 0.2, scanner 0.1, core sampler 0.1. Site factor 1–3.
  - Points go to the current research.
  - **Insight** goes to the site's linked tech: a mystery/secret tech if the site has a `discoveryKey`, otherwise a random tech in the site's pool. It caps at 90% as `AddInsight` does today.
  - Diminishing returns: per site, the total RP is capped at 40 × site factor, so parking forever doesn't farm.
  - Save: per-site studied total in `CoreSystemsDTO` (list of site key / amount).
- **Discovery chances feed `TechDiscovery`** (tech-tree-v2 §2.3 / phase A5). This needs A5's `TechDiscovery.Fire` to exist.
  - Research blocks raise the chance or speed of the *existing* keys: `derelict:*` (sample lab: study 35% faster), `poi:Monolith|Signal|Bloom|Unidentified Ore` (xeno lab for Bloom/Cavern, anomaly scanner for Signal/Monolith, core sampler for Unidentified Ore), `comet:Technology` (sample lab).
  - The observatory adds **new keys**: `observe:blackhole` (counts toward SEC_HORIZON's insight +25%), `observe:star:O` and `observe:star:B` (new secret "Stellar Forge Physics" candidate, left to A5's owner), `observe:pulsar`.
  - Each block's tooltip lists which discoveries it helps, without naming hidden techs: "helps study black holes and derelicts".

### 7.3 Multipurpose ships: roles from the block mix
- **Capability scores** come from `ShipDesignStats`, each normalised by the hull's interior budget:

  | Capability | Source |
  |---|---|
  | Combat | DPS |
  | Defence | EHP + PD |
  | Survey | survey + anomaly |
  | Science | lab RP |
  | Construction | labour |
  | Mining | mining |
  | Cargo | cargo |
  | Carrier | hangar |
  | Command | command / control spare |
  | Stealth | stealth |
  | Support | repair, supply source (v2 S16) |

- **Role tags:** a capability is a **tag** if its interior share ≥ 15% *and* its score ≥ the threshold for the hull (`DesignBalance.roleTagMin`). The highest tag is the **primary role**. Examples:
  - "Warship · Survey": a destroyer with scopes;
  - "Carrier · Transport";
  - "Construction · Defence".
- **Shown:** tag chips under the design name, coloured by stat family (red combat, blue defence, cyan science/survey, amber industry, green support). Hovering a chip shows its share and score.
- **Efficiency:**
  - **Focus bonus:** if the primary role holds ≥ 70% of the system tiles (not frame or armour), that capability gets +10% ("Dedicated").
  - **Mixed penalty:** each tag beyond the second costs −5% to every tag's output (cap −15%) and +1 control. That is the "jack of all trades" cost.
  - Synergies (v2 S17, S18, S19, §7.1) reward clustered blocks of one kind, so focused ships are better per tile, and a well-arranged 2-tag ship loses little.
  - Shown in the stats panel as "Multi-role: −5% (3 roles)" or "Dedicated: +10% survey".
- **Flies as:** `UnitType` stays the hull mapping (Science → ResearchShip etc.). The tags add abilities: a Destroyer with a Survey tag can survey (`Survey` reads `BuiltStats.survey > 0`); a Construction tag lends labour (`ShipBays.LaborAt`) on any hull. Most of these paths already read `BuiltStats` or bays, so this is mostly removing hull checks.

### 7.4 Automation and AI per tag

| Tag | Automation option (fleet / ship order "Auto") | Rival AI use |
|---|---|---|
| Survey | Auto-survey the nearest unsurveyed body in range; retreat from hostiles | Explorer fleets |
| Science | Auto-study: go to the best field-study site (§7.2), stay until capped | Rivals: off by default (the AI doesn't design) |
| Construction | Auto-build: help the nearest queued project | — |
| Cargo | Auto-supply: shuttle supply to fleets out of range | — |
| Carrier | Escort a fleet, launch on contact | — |
| Warship | Guard system / patrol lane | — |
| Multi (e.g. Warship · Survey) | "Armed explorer": survey, but engage weaker hostiles | — |

Automation lives in a new `Systems/ShipAutomation.cs`. It ticks per ship with an `auto` flag (`UnitDTO.auto`, default 0, saved) and reuses the existing survey/move/study orders.

---

## 8. How the blocks work together (consolidated rules)

The v2 synergy engine (`ShipSynergies`, 24 rules, caps and soft caps) is the single place. v3 adds:

| # | Rule | Trigger | Effect | Cap |
|---|---|---|---|---|
| M1–M5 | Weapon-mod rules | §6.2 | as listed | per rule |
| W1 | **Radiator Wing** | Attachment: wing or radiator on an edge of a Power/Weapon system tile | That system's heat −15% (v2 heat) | −30% per system |
| W2 | **Wingtip Jets** | Wings + an exposed thruster within 2 of the wing root | Handling +0.03 more | once |
| W3 | **Sensor Mast** | Antenna attachment on a Sensor/Scope system tile edge | +10% survey, +5 sensor | +30% |
| W4 | **Engine Pod Line** | Mirrored pylon nacelles | No thrust-line offset from the pods; +5% thrust | once |
| R1 | **Lab Cluster** | Cluster ≥ 3 lab-flag tiles (any research blocks) | +8% science per tile beyond 2 | +40% |
| R2 | **Observatory Mast** | `obs_stellar` adjacent to a Sensor | Observatory RP +25% | once |
| R3 | **Data Spine** | `relay_data` adjacent to ≥ 2 different lab blocks | Relay bonus applies at full strength in the fleet | once |
| R4 | **Lab Noise** *(anti)* | Lab adjacent to a Thruster or Energy weapon | −15% that lab | — |
| G1 | **Big Gun Feed** | L/H/spinal mount with ≥ 2 Power tiles adjacent (any side) | +8% fire rate, power-distance loss 0 (extends S1/S2/S22) | +16% |
| G2 | **Recoil Mass** *(anti)* | H mount or spinal line on a hull whose mass < 6 × the mount's tiles | −10% accuracy ("too light for this gun") | — |
| G3 | **Sloped Glacis** | ≥ 3 triangle armour cells on one face | +5% coverage on that face (stacks with §2.3) | +10% |
| P1 | **Focus** | §7.3 | +10% primary capability | once |
| P2 | **Jack of all trades** *(anti)* | §7.3 | −5% per tag beyond 2 | −15% |

**Power, heat and control with the new parts:**
- Mounts and mods draw power per tile like any block. L/H mounts use one BFS distance from the mount's primary.
- Heat per mount comes from the size table.
- Control is per system (+1 for L, +2 for H/spinal).
- Attachments add heat shed and no control, except Pylon and Antenna.
- Research blocks: power 1–2, control 1 per system.

**Designer feedback** (v2 §3.1 machinery, extended):
- Link lines draw from a mod to its mount, in the mount colour with a small plug glyph.
- Wing/radiator rules draw from the attachment root to the system.
- Lab clusters draw cyan hull-tint glows.
- **"Will apply" ghost lines** appear while hovering a mod or attachment before placing.
- The **mount slot ring:** hovering a weapon mount shows its free mod slots as small sockets on the adjacent free tiles (S1/M2/L3/H4), filled sockets for used ones.
- The **Overlay** cycle gains **Roles** (tiles tinted by capability) and **Heat** now includes attachment shed.

---

## 9. Race × family: how every block looks and moves per race

### 9.1 The five shape languages
From `CivShipStyle` (names and colours as in code), made explicit:

| Race | Language | Hull finish | Silhouette rules | Palette (hull / accent / glow) |
|---|---|---|---|---|
| **Terran** | Modular / industrial: boxes, octagons, bolted plates, struts | Angular | Rectangles, hammer sponsons, flat sterns, chamfered prows | steel grey / cobalt blue / pale blue-white |
| **Aquarii** | Smooth / organic-hydro: bulbs, swells, fluid rings, droplet domes | Smooth | Wide rounded bodies, manta wings, quarter-round corners | sea teal / amber / aqua |
| **Pyrothian** | Heavy / forged: hexes, slabs, spikes, glowing seams, vents | Plated | Arrowheads, rams, triangle flanks, horns | char-black / ember red / lava orange |
| **Cryithn** | Crystalline / faceted: prisms, shards, lenses, halos | Faceted | Diamonds and rhombi made of triangles, shard wings | pale lilac / violet / lavender |
| **Sylvan** | Grown: bark, ribs, leaves, pods, petals | Organic | Leaf and seed shapes, thin stems, leaf wings, dorsal fronds | moss green / orchid / lime |

**Coherence rule (every race):** each race uses its **barrel shape, housing shape, emissive colour and greeble kit on every family**. An Aquarii ship's guns, reactor, sensors and armour are all bulbs and swells with teal rings, so a mixed loadout still reads as one ship. Per-family recipes below only choose *which* of the race's primitives to use.

Implementation:
- `ShipModuleKit` gets a `RaceKit` per civ: primitive set, barrel/housing/lens/vent builders, greeble list, animation set. `Guns/Reactors/...` call `kit.Housing(...)` and `kit.Barrel(...)` instead of fixed primitives.
- Tier tells (tech-tree §2.8: T2 accent band, T3 emissive +40%, T4 extra sub-part, T5 animated emissive) apply on top, in the race's own primitives.

**Degree of difference:** **S** = slight (palette, detail, trim; silhouette kept) · **V** = very different (whole silhouette and primitives differ).

### 9.2 Matrix

The table gives the 3D recipe, then the 2D look (palette/motif tweak in `ShipBlockArt`'s race skin pass). Animations and VFX are in §9.3.

| Family (sizes) | Terran | Aquarii | Pyrothian | Cryithn | Sylvan | Degree |
|---|---|---|---|---|---|---|
| **Kinetic S/M/L/H** | Octagonal turret, square twin barrels, muzzle brakes; L/H triple barrels on a barbette. 2D: square barrels, rivets | Bulb turret, single rounded barrel in a sleeve; L = twin sleeves. 2D: rounded casing, bubble highlight | Hex turret, short thick barrels with jagged muzzles; L/H stacked slabs. 2D: dark casing, red seam | Pentagonal prism, barrel = crystal rod in a collar. 2D: faceted bevel, violet glint | Pod turret, barrel = thorn spike. 2D: bark grain, leaf-vein accent | V |
| **Energy S/M/L/H** | Box emitter, lens ring, cooling fins | Bulb with a glowing fluid ring lens | Forged block with a magma lens and slit vents | Floating crystal lens over a prism base | Flower-bud emitter; petals frame the lens | V |
| **Explosive (missile, torpedo, swarm)** | Cell-grid VLS box with square lids | Rounded "egg-sac" lids in a swell | Hex cells with flame-rim lids | Shard cluster that splits open | Seed pods (sy_seedpod) in clusters | V |
| **Hangar** | Rectangular door with deck lights | Oval iris door | Slab door with a glowing seam | Triangular crystal aperture | Petal door that opens like a bud | V |
| **Spinal line** | Square keel trench with coil boxes | Smooth channel with fluid rings | Forged channel with glowing bands | Crystal rods in a row of prisms | Living rib channel | V |
| **PD** | Ball turret, twin guns | Small dome with a nub | Hex turret with a spike | Small faceted orb | Bud with a stamen | S (silhouette similar, primitive swapped) |
| **Armour** | Bolted plates, rivet rows, chamfers | Smooth swelling plates, seamless | Thick slag slabs, glowing cracks | Prism-shard plates, facet ridges | Bark ridges, grain lines | V (finish + greeble) |
| **Shields** | Dish emitter with rings | Droplet dome | Spiked crown emitter | Halo ring with floating shards | Glowing seed dome | V |
| **Reactors** | Boxed vents, round core window | Bulb core, slow-breathing glow | Exposed lava core in a forged cage | Faceted prism core | Seed-pod core, veined | V |
| **Drives** | Bell nozzles in boxy housings | Fluted round jets in a smooth cowl | Wide flared bells with heat-scored rims | Prism nozzles (triangular) | Petal vents (soft-edged) | V |
| **Sensors / scopes / research** | Mast + dish, telescope tubes | Droplet blister, sonar ring | Spike antenna, blast-shielded dish | Lens stack, refracting prisms | Frond antennae, flower dish | V |
| **FTL** | Coil column, blue field ring | Fluid ring core | Molten core column | Crystal resonator spire | Spiral vine coil | V |
| **Bays (cargo, construction, mining, factory)** | Container stacks, gantry arms | Pods in a swell, soft arms | Slab crates, claw arms | Crystal crates, prism arms | Seed pods, root arms | S |
| **Control rooms / bridge** | Stepped tower with window rows, antenna crown | Low dome with a window band | Fortified slit-window bunker | Crystal spire with a lit core | Tree-like spire with a leaf canopy | V |
| **Wings / fins (default designs)** | straight, swept, cranked; fins: twin-tail | manta, swept, gull; fins: shark | forward-swept, blade, horn crest | shard, delta, halo crest | leaf, petal sail, frond crest | V |

**2D summary:** in all cases the 2D change is the race skin pass already specified in tech-tree §2.8 (Terran rivets, Aquarii rounded casing, Pyrothian red seams, Cryithn facets, Sylvan grain). The motif silhouettes are redrawn where the 3D differs:
- barrels: square, round, short-thick, rod, thorn;
- nozzles: bell, fluted, flared, prism, petal;
- domes: dish, droplet, crown, halo, seed.

That gives one `ShipBlockArt` motif variant per race for **Barrels, NozzleBell, DomeArc, Dish, HangarDoor, RingCore**; **other motifs only recolour**.

### 9.3 Animation and VFX per race

| Race | Turrets / guns | Reactors, FTL, shields | Drives | Weapon VFX colour and shape |
|---|---|---|---|---|
| Terran | Traverse snap with ease-out; barrel recoil 0.08 and return; radar dish spins at 0.25 rev/s | Core window steady glow; FTL coils light in sequence before a jump | Steady plume; nav lamps blink | Kinetic: yellow-white tracers, brass flashes. Energy: blue-white beams with a hard core |
| Aquarii | Smooth slow traverse with overshoot; the sleeve "breathes" (scale 1→1.04) after firing | Bulb pulses slowly (2-beat); shield droplet ripples | Plume with a ripple wobble | Aqua beams with ripple distortion, bubble sparks; projectiles are teal droplets |
| Pyrothian | Heavy traverse; vents flare and **exhale** smoke after each shot | Lava core throbs (2-beat pulse, gutter flicker as now); seams brighten under load | Plume with ember sparks | Orange-red molten slugs and flame-edged beams; heavy smoke |
| Cryithn | Lenses **refract and pulse** before firing (emissive ramp 0.3 s); shards hover and rotate slowly | Prism core shimmer; halo shield rotates | Prism plume with sparkles | Violet-white split beams with prism sparkles; crystal shard projectiles |
| Sylvan | Turrets **unfurl** (petals open 0.4 s) before a volley and close after; pods sway | Seed core breathes (slow); spore puffs; fronds sway | Soft plume with pollen motes | Green spore trails, thorn seeds; beams are vine-like, soft-edged |

### 9.4 How animation is built (cheap)
- **Rigid parts:** the generator emits turret heads, barrels, dishes, petals and lids as separate small meshes with a pivot, axis and `AnimKind`, in a new `ShipGenOut.anim` list. The hi LOD only; mid/lo bake them into the hull.
- **`ShipModuleAnimator`** (one component per ship, no per-part MonoBehaviours) drives them:
  - aim (traverse/elevate toward the mount's target, from `CombatManager` through `FiringArcs` mount→group);
  - recoil on `ShipLights.FlashMuzzle`;
  - open/close (petals, lids, iris) on fire events;
  - idle spin/sway.
  - At most 24 animated parts per ship. Beyond LOD0 or off-screen it stops (`Renderer.isVisible`).
- **Emissive pulses** use vertex colour A as the anim channel: 0 none, 1 core pulse, 2 seam glow, 3 lens charge, 4 radiator heat. They are driven by the existing `ShipLights` MPB glow plus per-channel parameters (`_ChannelPulse[4]`). No per-vertex CPU work.
- **Weapon VFX:** `RaceVfx` gains `projectileShape` (tracer, droplet, slug, shard, seed), `beamStyle` (hard, ripple, flame, split, vine) and `muzzleStyle`. `ProjectileRenderer` and the beam renderer read them. Combat VFX implementation belongs to the separate combat-animation work; this table is its spec.

---

## 10. Race-styled standard designs

**Today:** `ShipDesignLibrary.ShapedLayout` gives every species the same Plan (sections E/N/M/S/P) per hull and role (`shipdefaults3d.png`).

**Proposal: a `SpeciesRecipe` layer.** `Plan(hullId, style)` stays the "what the role needs" part, and the recipe reshapes it:

```csharp
sealed class SpeciesRecipe {
  public float widthMul = 1, lengthMul = 1;       // aspect (Aquarii wider, Cryithn/Sylvan longer-thinner stern)
  public int[] profileBias;                        // per section kind E/N/M/S/P: +/- half-width
  public bool rearTaper, prowTaper, stem;          // Sylvan stem, Cryithn diamond (taper both ways)
  public EdgeRule edges;                           // None, Prow, Triangles, Rounds (§2.4 auto rule)
  public string wingDesign, finDesign, crest; public int wingAt;  // §4 defaults, section to root the wings on
  public byte finish, pattern;                     // skin defaults (§3, §5)
  public string[] preferBlocks;                    // race-exclusive ids to use when unlocked (tech §2.8)
}
```

### 10.1 Recipes (prototyped in `recipes.py` → `v3_races.png`)

| Race | Silhouette | Cells | Wings / fins | Finish / pattern | Exclusive blocks used when unlocked |
|---|---|---|---|---|---|
| Terran | Long rectangle, hammer sponsons at mid (S), flat stern, narrow prow with chamfer | Triangles only at the prow taper | Radiator fins at the stern quarter; antenna crown on flagships | Angular / racing stripe (cobalt) | `arm_tr_modular`, `rail_tr_coil` for kinetic batteries, `command_tr_cic` |
| Aquarii | Broad manta body (widthMul 1.25), rounded everywhere, short neck | Quarter-rounds at every step | Swept manta wings at the forward engine section (slight anhedral); shark dorsal fin on Cruiser+ | Smooth / chevron (white on teal) | `arm_aq_hydraulic`, `shield_aq_film`, `sensor_aq_sonar`, `hangar_aq_brood` on carriers |
| Pyrothian | Arrowhead ram: widest just behind mid, straight 45° flanks to the bow | Triangles on every step (diagonal flanks) | Forward-swept blades with glowing tips; horn crest | Plated / splinter (char + ember), lava seams | `arm_py_slag` belts, `arm_py_carapace` on Bulwark, `pwr_py_magma`, `py_resonance` batteries |
| Cryithn | Diamond / rhombus: tapers both to stern and bow (rearTaper + prowTaper), thin drive stalk | Triangles everywhere (diamond) | Shard wings at the widest point, upturned (+10°); halo crest | Faceted / crystal facets (lilac) | `laser_cr_ice`, `sensor_cr_lens`, `pwr_cr_supercool` |
| Sylvan | Seed / leaf: thin stem stern (stem), broad leaf body, pointed tip | Triangles (or wedges, C2b) along the leaf edge | Leaf wings at the stem root; frond dorsal fin | Organic / veins (orchid on moss) | `arm_sy_bark`, `thr_sy_sail` drives, `sy_seedpod` batteries |

**Prototype observations** (`v3_races.png`):
- All five read as different peoples at a glance, both in plan and in 3/4 view, while carrying the same destroyer payload (drives, FTL, Control Room, reactors, guns, shield, sensor).
- Two things need tuning in the real recipe:
  - Sylvan's 1-cell-per-2-columns taper shows sawtooth steps. Use wedges (C2b), or step the half-width every column.
  - Pyrothian splinter is loud at default scale. Use a lower-contrast secondary.

### 10.2 Rules
- Recipes are applied in `ShapedLayout.Run` before placement: they transform `hw[]`, `kind[]` and `gw[]`. All placement rules (drives on stern-facing tiles, batteries by role, Control Room, reactors, armour, frame) and the fallback (`GenerateSlab` when Problems or FTL fail) are unchanged, so every race's defaults stay legal.
- The species is chosen by owner: the player's species, `FactionAI` species for rivals, or `ShipDesign.species` in Dev Mode "Design as".
- **Payload parity:** a test asserts that for each hull/role, the five species' defaults are within ±10% interior use and ±10% DPS of each other. Race identity must not become a balance edge; exclusive blocks give their documented flavour only.
- **Old saves:** standard designs are regenerated only where they are already regenerated today (`Import` over-budget, Regenerate). Existing campaigns keep their saved standard designs; a "Restyle standard designs" button in the designer regenerates the standard (`isDefault`) designs for the owner's species.

### 10.3 When
Two passes:
- **R1, with today's square cells, right after phase P0** (§12). The silhouettes (aspect, profile bias, stem and diamond tapers), exclusive-block preference and per-race finish defaults (Angular, Smooth, …) already give most of the identity. Smooth and Plated need the P1 mesher to show, but the *layouts* are valid now. This is useful at once, because every new campaign's starting fleet then looks racial.
- **R2, after cell shapes (P3) and wings (P4):** adds triangle/round edges, default wings, fins and crests, and default paint (P5).

---

## 11. Save compatibility and data format

### 11.1 Layout string (versioned, tagged sections)
Today the layout is `hull|role|size|parts|F`, plus (uncommitted) `|S<n>` in position 5. v3 makes the sections after `F` **tagged and order-free**:

```
hull|role|size|id@x,y#g*/f;...|F[|S<species>][|V3][|C<x,y,s;...>][|M<x,y,r;...>][|X<att;...>]
```

| Tag | Meaning | Grammar | Example |
|---|---|---|---|
| `S` | Dev Mode species (exists) | `S` int | `S2` |
| `V3` | Layout schema version (present iff any v3 section is) | literal | `V3` |
| `C` | Cell shapes (only non-zero) | `x,y,shape` separated by `;` | `C12,9,3;12,15,2` |
| `M` | Multi-tile mounts | `x,y,rot` (anchor tile, footprint rotation 0..3); tiles derived from the id's footprint | `M14,8,0;20,12,1` |
| `X` | Exterior attachments | `id@x,y,side,size,design,dihedral,sweep,z,region,m` (`m` = mirrored 0/1) | `Xwing_struct@9,7,2,1,swept,8,0,0,0,1` |

**Reader rules:**
- `FromLayout` scans `f[5..]`: a section's first character picks its parser; unknown tags are ignored, so later versions can add sections safely.
- The existing species read (positional `f[5]`) becomes the `S` tag parser.
- Old builds read only `f[0..4]` (+ `f[5]` as `S`), so a v3 layout loads in an old build as its square cells, without mounts or wings. Unknown size-variant ids are skipped, as with any unknown id. No crash.

**Writer rules:**
- Sections are written in the fixed order S, V3, C, M, X, and only when non-empty. **A design that uses nothing new snapshots byte-for-byte as before**, so no "outdated" flood (`UnitManager.Outdated` compares snapshots).
- Changing shapes, mounts or attachments *is* a real layout change and marks ships outdated. That is correct: they affect stats.

**Cosmetics are not in the layout.** Finish, paint and decals live in `ShipSkin` (§5.4), so repainting never outdates ships.

### 11.2 Data structures
- `ShipDesignPart`: + `public byte shape;` (JsonUtility default 0 = square for old saves).
- `ShipDesign`: + `List<ShipMount> mounts`, `List<ShipAttachment> attachments`, `ShipSkin skin` (in the DTO as `skin` string).
- `ShipDesignDTO`: + `int layoutVersion` (0 = pre-v3; 3 when any v3 field is used), `List<ShipMount> mounts`, `List<ShipAttachment> attachments`, `string skin`. Parts carry `shape` already through `ShipDesignPart` serialisation.
- `ComponentDef`: + `sizeClass` (enum S/M/L/H/Spinal), `footprint` (Vector2Int), `mod` (enum), `modFor` (family mask), `labRp`, `debrisStudy`, `cometStudy`, `bioStudy`, `starStudy`, `coreSample`, `relay`, `uniquePerDesign` (v2), `penetration`, `special` (v2 enum, new values: Knockback, Burn, Refract, AreaIon, Pull, PhaseShields, SplitFire, Instant).
- `HullBalance`: + `maxSizeClass`, `spinalMaxLen`, `attachPairs`.
- `DesignBalance`: + `sizeClass[]` scaling rows, `roleTagMin`, `focusBonus`, `mixedPenalty`, `fieldStudy*`. These fall back to defaults when missing from sandbox files, so no Version bump is needed unless a default changes meaning.
- `UnitDTO`: + `auto` (int), `designSkin` (string).
- `CoreSystemsDTO`: + `fieldStudyKeys/Amounts`.
- `CivLivery`: + `FleetSkin` (string JSON).

### 11.3 Migration
- **Existing designs** load unchanged: shape 0, no mounts, no attachments, inherit skin.
- **Existing built ships** keep their layout strings; `BuiltStats` recomputes with the new rules (as v2 accepts). `designRules` / `RulesVersion` (v2 §5) stops an "outdated" flood when only rules change.
- **Legacy 1-tile spinal** (`spinal_rail`, `spinal_lance`, `planetcracker`) stays valid as Spinal N = 1. New spinal-line ids are separate.
- **Sandbox `ship-defaults.json`** with old designs loads as-is; "Restyle standard designs" (§10.2) is opt-in.
- **Thumbnails and the model cache** key on layout + civ + `RulesVersion` + `skinGeomHash` (+ tier/civ from B4). The cache is never saved, so there is nothing to migrate.

---

## 12. Implementation phases

The shared, conflict-prone files are `Data/ShipDesign.cs`, `Data/ShipComponents.cs`, `UI/ShipDesignerWindow.cs`, `UI/ShipBlockArt.cs` and `Visual/ShipModelGen/*`.
- **Rule 1:** each phase owns a **partial file** for its new code and touches the shared file only at listed call sites.
- **Rule 2:** phases that edit the same shared file run **sequentially**. The table says which can run in parallel.

**Before v3:**
- The in-flight Dev Mode "Design as" change (`ShipDesign.species`, `|S`) and the fidelity fixes must be committed first.
- ship-building-v2 Phases 1–3 (analysis, physics, synergy engine) must land before P6–P9's stat parts. P1–P5 and R1 do not need them.

| Phase | Scope | Files (new / touched) | Size | Depends on | Parallel with | Risks / checks |
|---|---|---|---|---|---|---|
| **P0 Format and data** | Tagged layout sections (S, V3, C, M, X parsers/writers; byte-identical snapshots for old designs); `ShipDesignPart.shape`; `ShipMount`, `ShipAttachment`, `ShipSkin` classes; DTO fields; `ComponentDef`/`HullBalance`/`DesignBalance` fields (no behaviour) | new `Data/ShipDesignV3.cs` (partial: parsers, classes); touched `ShipDesign.cs` (LayoutSnapshot, FromLayout, DTO), `ShipComponents.cs` (fields), `DesignBalance.cs` | S–M | Design-as committed | P1 | Unit test: every default and every saved layout in `preview/*.json` round-trips byte-identically |
| **P1 Hard-surface mesher** (§1) | Level regions, polygon outlines, inset + chamfer/fillet + walls, split normals, plan bevels, keel spine, panel UVs, vertex colours (tone, wear, region, anim), per-civ panel/normal atlas, 5 material slots, windows, running lights, `ShipGreebleKit` | `Visual/ShipModelGen/ShipSilhouette.cs` (outline), `ShipHullMesher.cs` (rewrite), new `ShipHullLevels.cs`, `ShipGreebleKit.cs`; `CivShipStyle.cs` (step, finish, greeble, panel fields); `ShipModelGenerator.cs` (slots); `RaceVfx.cs` `HullMaterials.PrepareGenerated` (5 slots) | L | — | P0, R1 | Budgets (§1.3); 1-cell bridges and pockets (unit test shapes from v2 risks); mirror determinism; perf: under 15 ms Titan on the worker |
| **R1 Race recipes, pass 1** (§10, square cells) | `SpeciesRecipe` table; `ShapedLayout.Run` profile transforms; exclusive-block preference; finish/pattern defaults stored for later; "Restyle standard designs" button; payload-parity test | `ShipDesign.cs` (ShapedLayout only), new `Data/SpeciesRecipes.cs`; designer button (1 call site) | M | P0 (ShipDesign.cs sequencing) | P1 | All defaults must pass Problems + FTL for all 5 species × all hulls/roles × start/late tech (extend `gen2.mjs` / audit) |
| **P2 Tier art and kit (tech-tree B3 + B4 folded)** | B3: `TileKey` tier + civ, tier tells, race skin pass; B4: `BlueprintSystem.tier/civ`, module tier tells; the **RaceKit** (§9) module recipes per family and race; cache key + tier/civ | `UI/ShipBlockArt.cs`, `Visual/ShipModelGen/ShipModuleKit.cs` (+ new `ShipRaceKit.cs`), `ShipBlueprint.cs`, `ShipModelCache.cs` | L | P1 (housing primitives sit on flat decks) | P3-data | Cache size grows ×tiers×civs (key only by what is drawn); 2D/3D agree (same `ShipBlockStyle`) |
| **P3 Cell shapes** (§2) | Shape rules (area stats, per-edge exterior, connectivity), Problems, mirror shapes; designer shape picker, R/wheel, Auto brush; 2D shape masks; 3D outline from edges (+ C2b wedges as an optional sub-phase) | `ShipDesign.cs` (Exterior/SystemExposed/Pieces/Normalize hooks, stats × area), new `Data/ShipCellShapes.cs`; `ShipDesignerWindow.cs` (+ new partial `ShipDesignerWindow.Shapes.cs`); `ShipBlockArt.cs` (shape key); `ShipSilhouette.cs` | M–L | P0, P1 | P2 (different methods of `ShipBlockArt`; merge carefully) | Open-space rules with diagonal edges; armour coverage rays need v2 Phase 1 (until then: area stats only) |
| **P4 Exterior attachments** (§4) | `ShipAttachments` table, placement/reservation rules, stats in `Of`, Exterior palette tab, board layer, `ShipAttachmentArt`, `ShipAttachmentMesher` (wings/fins/radiators/antenna/pylon/crest), hardpoints (tip lights, pylon nozzles) | new `Data/ShipAttachments.cs`, `UI/ShipDesignerWindow.Exterior.cs`, `UI/ShipAttachmentArt.cs`, `Visual/ShipModelGen/ShipAttachmentMesher.cs`; touched `ShipDesign.cs` (Of + Problems call sites), `ShipModelGenerator.cs` (1 call) | L | P3 (edges/hypotenuse roots) | P5 | Reserved cells vs painting; mirror twin validity; stats need v2 handling/heat for full effect (until then: evasion + sensor only) |
| **P5 Paint, finish and decals** (§3, §5) | `ShipSkin`, Paint mode, finish brush, pattern grid, emblem/text, fleet default; `GenShipHull` shader + C# `ShipPattern` mirror; decal atlas; material cache by skin; skinGeomHash in the model key | new `Data/ShipSkin.cs`, `Data/ShipPattern.cs`, `UI/ShipDesignerWindow.Paint.cs`, `Visual/ShipModelGen/ShipDecals.cs`, `Resources/Shaders/GenShipHull.shadergraph`; touched `RaceVfx.cs` (HullMaterials), `CivLivery`, `ShipModelCache.cs` (key) | L | P1 (UV1 + vertex colours) | P4 | Shader/C# pattern parity test; SRP Batcher (shared material per skin); thumbnails invalidate on skin edit |
| **P6 Gun sizes and mods** (§6.1–6.3) + **tech-tree B5** | Size-class table and generated variant defs; mounts in Paint/Erase/Normalize; mount count = guns; mods and slots; M1–M5 rules; hull limits; B5: `SpeciesBlockFlavour`, per-owner FamilyTechMult, massMult/repair/selfRepair reads | `ShipComponents.cs` (+ new partial `ShipComponentsSizes.cs`, `ShipComponentsMods.cs`), `ShipDesign.cs` (Of, Normalize, Problems), `ShipDesignerWindow.cs` (stamp painting, slot rings: new partial `.Mounts.cs`), `Weaponry` (loadout from mounts), `FiringArcs` | L | P0; v2 Phase 3 for M-rules | P5, P7-art | `Weaponry.ParseDesignLoadout` mount matching; DPS audit (v2 audit tool) |
| **P7 Big guns and race uniques** (§6.4) | 12 + 5 blocks, specials (Knockback, Burn, Refract, AreaIon, Pull, PhaseShields, SplitFire, Instant), techs (TechContent + TechContentSpecies, 1 line each), 3D recipes and VFX spec handoff | new `Data/ShipComponentsBigGuns.cs`, `Systems/WeaponSpecials.cs`; `CombatManager` (ResolveHit hooks), `TechContent*.cs` | L | P6; tech-tree A1/A4 (ids) | P8 | Balance: unique-per-design and hull limits; AI rivals don't design (v2 Phase 8 parity multiplier) |
| **P8 Research and multipurpose** (§7) | 8 new research blocks; field-study order + site caps; TechDiscovery hooks (needs tech-tree A5); role tags, focus/mixed rules, tag chips; `ShipAutomation` | new `Data/ShipComponentsResearch.cs`, `Systems/FieldStudy.cs`, `Systems/ShipAutomation.cs`, `UI/ShipDesignerWindow.Roles.cs`; touched `ShipDesign.cs` (stats fields), `UnitManager` (order), `CoreSystems` (save) | L | P6 (stat plumbing); A5 for discovery keys | P7 | Exploit: parking farms (capped per site); hull checks removed carefully (survey on warships) |
| **P9 Synergy consolidation and feedback** (§8) | W/R/G/P rules in the v2 table; link lines for mods and attachments; ghost lines; Roles overlay | `Data/ShipSynergies.cs` (v2), `UI/ShipDesignerWindow.Synergy.cs` (v2) | M | v2 Phase 3, P4, P6, P8 | — | Caps; audit ratios (≤ 1.35 optimised/naive) |
| **P10 Animation hookup** (§9.4) | `ShipGenOut.anim` parts, `ShipModuleAnimator`, vertex-colour anim channels, `RaceVfx` projectile/beam/muzzle styles | `Visual/ShipModelGen/*` (emit), new `Visual/ShipModuleAnimator.cs`; `ShipLights.cs` (fire events), `RaceVfx.cs` | M | P2; the separate combat-animation work for VFX | P9 | Perf: ≤ 24 parts per ship, LOD0 and visible only |
| **R2 Race recipes, pass 2** (§10) | Triangle/round edge rules, default wings/fins/crests, default skins per race | `Data/SpeciesRecipes.cs`, `ShapedLayout` (1 call) | S | P3, P4, P5 | P9, P10 | Re-run the parity test and all-legal test |

**Suggested agent order:**
- **Stream A (data/designer):** P0 → R1 → P3 → P4 → P6 → P7 → P8 → P9.
- **Stream B (visual):** P1 → P2 → P5 → P10.
- **R2** after P3 + P4 + P5.

**Parallel pairs:**
- P0 ∥ P1;
- R1 ∥ P1;
- P2 ∥ P3 (shared `ShipBlockArt.cs`: P2 does the tier/race skin pass, P3 the shape mask; agree on `TileKey` field order first);
- P4 ∥ P5;
- P7 ∥ P8.

**Never in parallel:** two phases editing `ShipDesign.cs` (P0, R1, P3, P4, P6, P8 touch it), or two phases editing `ShipDesignerWindow.cs` itself (each adds a partial file and only call sites).

**Sizes:** S ≈ ½ day of agent work, M ≈ 1 day, L ≈ 2 days.

**Acceptance per phase:**
- compiles;
- the offline preview (`v3/hardsurf.py` for looks, `preview/gen2.mjs` for layouts) is updated to mirror the C#, and a contact sheet is rendered and reviewed;
- the layout round-trip test passes;
- every default design for all 5 species passes `Problems()` and the FTL check.
