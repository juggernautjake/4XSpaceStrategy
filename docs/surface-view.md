# Surface view on the globe (2026-12-17)

What was built from `docs/sphere-surface-spec.md` (decisions in `docs/sphere-surface-questions.md`).
Sister notes: `docs/lod-and-graphics.md` (stages 4 and 12) and `docs/rings-and-scale.md` (stage 3).

## Stages

| Stage | What | State |
|---|---|---|
| 1 | Spherical grid (lat/long on the sphere, polar caps, split cells) | built, tested |
| 2 | Terrain from 3D noise on the sphere | built; biome shares within ~2 points of the flat generator over 21 worlds |
| 3 | Realistic sizes, rings, belts, combat debris | built by the rings pass; see rings-and-scale.md |
| 4, 12 | LOD framework, Low/Medium/High/Ultra/Custom graphics | built by the LOD pass; see lod-and-graphics.md |
| 5 | Zoom from orbit onto the globe | built, tested |
| 6 | Surface camera (pan, turn, tilt, leave) | built, tested |
| 7 | Grid and terrain drawn on the globe | built, tested |
| 8 | Left-docked surface tools (Build / Lens / World / Terraform) | built; placement tested by script |
| 9 | 3D buildings and overlays (lens) | procedural models (see Building models); lens built |
| 10 | Old 2D window retired, new Minerals icon | window kept behind a switch (as decided); crystal icon done |
| 11 | Animations and vehicles | not started |

## Decisions taken without Jacob or Raptok

- Lat/long grid kept: footprints, roads, power, saves and all build logic work unchanged.
- Polar caps are about 6% of rows at each pole (at least 1 row). They are drawn hatched and can't be built on.
- Cut corners (the smoothed biome edges, below) are worked out from the neighbouring cells and never saved; gameplay reads the cell's main type.
- The planet keeps spinning while you're on it. The camera rides in the planet's frame, so nothing appears to move.
- On the surface, the night side is lifted enough to build on. From orbit the real day/night look stays.
- Buildings were coloured blocks by category (Industry orange, Electrical yellow, Civil blue, Science purple, Military red, Agriculture green). They are now real models; the category colours live on as the edge of each building's ground pad (see Building models).

## Cut corners: smooth biome edges (2026-12-18)

Raptok's play-test: the "wedge tiles" made coastlines and biome edges look like saw teeth. The old rule cut a cell corner to corner wherever two neighbours at a corner were the same other biome. It fired on both sides of an edge, so on a diagonal coast the land lost its outer corners and the sea gained its inner corners one cell further on. The result was a row of alternating triangles.

**The rule now** is marching squares on the cell corners (`SphereGrid` "CUT CORNERS"):

- Each grid corner point is shared by four cells, or three at a cube vertex. At each of its corners, a cell looks at the two cells across that corner's edges and the cell diagonally across.
- If both edge cells are the same other biome X, the cell's corner is cut to X.
- The cut is the triangle beyond the line through the midpoints of the corner's two edges. In-cell, that is `|fx - 0.5| + |fy - 0.5| > 0.5`. A cell can have up to four cut corners, each with its own biome.
- **Checkerboard corner** (the diagonal cell has the same biome as the cell itself): only one pair can join across the corner. Water joins first, then the lower `TerrainType`. The other pair's corners are cut.

**What it looks like:**

- A straight edge stays straight, with no cuts.
- A 45° staircase becomes one straight diagonal through the midpoints of its steps.
- Shallower slopes alternate short straight runs and diagonals, joined end to end.
- Convex corners are chamfered and concave corners filled, by the same rule from either side.
- A lone cell becomes a diamond, and a one-cell bump becomes a small roof.
- The centre of every cell always shows its own biome, so the tile a player clicks keeps its look. Gameplay reads only `type`.

**Where it lives:**

- `TerrainTile.cuts` (bitmask), with `CutType(c)` giving the biome.
- `SphereGrid.ComputeSplits` and `TypeAtPoint`. Ground battlefields lay out terrain through `TypeAtPoint`.
- `GlobeSurface.RebuildSplits` writes `_SplitTex` at 2 × 2 texels per cell, one per corner. Each texel holds the cut's colour, the mean of the two cells across the edges, and a flag.
- `PlanetSurface.shader` draws the cut and, once the grid shows, a faint line along it.

Corners on cube seams and at cube vertices are found with `Step`. Every cell sharing a corner therefore decides it the same way.

**Cost and 2D map:** the 2D map (`SurfaceTextureRenderer`) draws plain squares and has never drawn cuts. Cost: 7 ms for a 192 × 128 world outside Unity, against 31 ms for the old rule. Most corners take a plain-offset fast path.

**Self-check:** `SphereGrid.SelfTest()` needs no scene. It bakes straight, 45°, 2:1, convex/concave corner, seam-crossing and random three-biome boundaries, on a cube grid and on lat/long. It counts:

- **teeth:** cut regions that touch their own biome only at a point or not at all;
- cuts along a straight edge;
- samples off the ideal 45° line.

All must be 0. Result on 2026-12-18: PASS, with 0 everywhere. The old rule had 41 teeth on the 45° case.

## Build panel, planet income bar, tutorial (2026-12-18, decisions-2026-12-18b)

- **Build tab cards** (`SurfaceToolsUI.BuildCard`): each structure is one clickable card — picture slot (category-coloured
  frame, the building's colour, its footprint; swap in art later in `CardPicture`), name, one line from the description,
  then *Makes* (green `+N`), *Takes* (red `-N` upkeep) and *Build* (red price, Labor, time). Figures come from
  `BuildCardInfo`, which the 2D tray now uses too. A coloured strip (ALL + each category) filters the list; ALL is the old
  headed list. Dimmed + red line when it can't be built; hover has the full description. Cards rebuild only when
  something on them changes (`BuildSignature`, checked twice a second).
- **Planet income bar** (`PlanetIncomeBar`): the HUD income strip's twin, just under it, only while the surface view is on
  one of your worlds with a city. Stock/storage and net per day for that world; click for a row per city (its district's
  output) plus the world-wide upkeep no city owns. Refreshed twice a second. The moon/planet hop row moved down to make room.
- **Tutorial**: the banner button, the step notifications and the claim go through `HomeworldOnboarding.OpenStep` →
  `SurfaceToolsUI.OpenBuildFor`: land on the world, Build tab on the step's category, its card framed and flagged (the
  capitol goes straight into your hand). On the world the button reads "Show me". Category names in the instructions come
  from the data, and a step whose building is retired, not offered or tech-locked is skipped rather than waited on.

## Known gaps / next

- Stage 11: buildings animate (rotors, steam, smoke, pulsing glows; see Building models). Vehicles on roads have not been started on the globe.
- Terrain height is not raised or sunk (the globe stays a smooth sphere). The grid is drawn flat with height shading only.
- Rings don't cast a shadow on their planet yet; that belongs in `PlanetSurface.shader`.
- Moons use the same globe and camera path but have not been tested on screen yet.
- The old window's Orbit and Terrain-editor tabs are reachable only through "Classic panel".

## Building models

Every structure is a procedural mesh from one library, used by the globe and the battlefield alike:
`Assets/Scripts/Visual/BuildingKit.cs` (primitives, vertex data, ruins, animation channels),
`BuildingModels.cs` (type table, cache, palette), `BuildingModelsLanguage.cs` (the visual language below),
`BuildingModelsCivil.cs`, `BuildingModelsUtility.cs`, `BuildingModelsIndustry.cs` (the generators), drawn
with `Assets/Resources/Shaders/BuildingLit.shader`. A building covers several cells; each cell gets one
model by its role: the ANCHOR cell (nearest the middle) carries the landmark, FILL cells the rest, a
one-cell building a SINGLE model with the essentials. Level 1-3 grows it. Damage breaks it under a ragged
collapse line.

### Visual language

The surface camera sees buildings small, from above, at an angle. A model says what it is three ways:

1. **Ground (category apron).** On the globe each cell stands on a pad edged in its build-menu colour:
   power dark gravel with a yellow edge; industry a brown yard with an orange edge; science a pale plaza
   with a violet edge that glows faintly; military dark concrete with a red edge; civil asphalt streets
   with an edge in the owner's colour, whose street lights come on at night. Farms, water works,
   settlements, habitats, the colony base and species buildings stand on their own ground. Wind turbines
   and pylons get a small round pad. The battlefield paints its own ground and draws no apron.
2. **Silhouette.** One shape per building, never shared:
   - Power: fission = hyperboloid cooling towers + white containment dome + banded stack; fusion = white
     torus with a blue plasma line, glass dome, injector spire and four glowing coil pylons; wind = tall
     three-bladed rotors (two smaller ones on fill cells, so a farm reads as a field of rotors); solar =
     rows of tilted dark-blue panels (receiver tower at level 3); hydro = curved dam, reservoir, spillway
     with mist; geothermal = wide steaming stacks, pipe runs with expansion loops, a steaming turquoise
     fumarole; combustion = red-and-white chimneys over a boiler house and coal heaps; steam turbine =
     brick boiler house with twin stacks, exhaust duct, fan-topped cooling cells (no hyperboloid: that is
     fission's); capacitor = rows of steel cylinders with cyan rings; power node = lattice pylon with cables
     to the cell edges; distribution = transformer yard under busbar gantries, fenced.
   - Cities, by growth: settlement = pitched-roof houses among trees; town = 2-4 storey streets, red roofs,
     a clock tower; city block = flat-roofed mid-rise round courtyards; city = setback towers, the anchor
     cell a crowned supertall with a lit spire; city centre = glass tower with a sloped crown over a plaza;
     arcology = stepped glass ziggurat with garden terraces. Seats: Planet Capitol = colonnaded hall under a
     gold-spired setback tower (or drum and gold dome), owner-coloured banner, ring of light; Planetary
     Administration = great rotunda between long wings with a comms mast.
   - Storage = barrel-roofed warehouses and a container yard; logistics hub = container stacks under a
     yellow gantry crane; habitat = joined pressure domes with an owner-coloured band; colony ship base =
     the landed ship on its legs, prefab modules, greenhouse dome, radar mast.
   - Farms = crop rows, red barn, domed silos, centre-pivot irrigation, greenhouses (L2), vertical farm (L3);
     mines = headframe, spoil terraces, haul trucks; refinery = fractionating columns, spherical tanks,
     flare; factory = sawtooth halls with smoking chimneys; research centre = glass campus, observatory,
     big dish.
3. **Motion** (vertex shader, free on the CPU): rotors, cooling fans, radars, sheave wheels and the drill
   table turn; steam and smoke billow from every tower and stack; fusion plasma, capacitor rings (a
   charging wave), the accelerator ring, mass-driver coils, forge vents and flares pulse; dishes and the
   construction crane slew; aviation beacons blink. Windows light up across the night side. Owner colour
   tints roofs, trims, flags and the civil apron edge. Ruins never move.

### Animation channels

Only meshes that move carry them (`BuildingKit.Anim` ... `EndAnim`): uv1 = (pivot, mode + phase),
uv2 = (axis or rise vector, speed). Modes: 2 spin, 3 billow, 4 pulse, 5 rock. Phase is also offset per
instance from its position, so neighbours never move in step. The shadow and depth passes move the same.

### LOD and cost

- Far: the globe LOD (small parts dropped, curved parts at half the segments, towers as one block, window
  bands collapsed). Near: when a building's cell covers 120 px or more (scaled by the graphics LOD
  setting), that instance switches to the full model; full models are built lazily, at most 3 a frame.
  Instances over the globe's horizon are skipped.
- One draw call per distinct model per LOD (GPU instanced, `Graphics.RenderMeshInstanced`); a world uses
  two variants per type on the globe.
- Extra cost of this pass per model: a plume is 2-3 spheres (about 100 vertices each full, 35 globe), the
  apron 5 boxes (120 vertices); animation adds 32 bytes a vertex only to meshes that move.

### Looking at them

- Sandbox window: "Building grid L3 (screenshot)" / "Building grid, globe LOD" (every type once on its
  real footprint and apron, grouped by category, framed from the surface camera's angle; P saves a PNG
  to `Screenshots/`), "Building gallery (every type × level)" (every level, role, ruin and LOD in rows),
  "Stamp showcase town at selected world".
- From code in Play mode: `BuildingShowcase.Grid(3, false, true)` then `BuildingShowcase.Shot()`;
  `BuildingShowcase.View(yaw, pitch, dist, x, z)` to frame; `BuildingShowcase.SetHour(22)` for night;
  `BuildingShowcase.Close()`.
