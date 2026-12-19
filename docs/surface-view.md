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
| 11 | Animations and vehicles | buildings animate; vehicles, shuttles, trains, boats and aircraft on the landed globe (2026-12-19, below) |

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

## Precision: the render origin (2026-12-18)

Raptok's play-test: heavy jitter at full zoom, the hovered cell flipping between neighbours with the mouse still,
city placement and selection squares finicky, worse at high game speed.

**Cause.** Worlds are about 1 unit wide but sit 2,000-3,500 units from the scene origin, where a float resolves
about 0.00024 units. At full zoom the camera is only ~0.006 units above the ground, so the camera, the globe's
vertices (the GPU multiplies them by an object-to-world matrix in float) and the mouse ray each rounded by ~4% of
the camera's height, differently every frame as the world orbits and spins.

**Fix (`Managers/RenderOrigin.cs`).** While the surface view is up, the main camera's render, and nothing else,
happens in a frame with the focused world at (0, 0, 0):

- `LateUpdate` (execution order -32000): `Offset` = the focused world's true position this frame.
- `beginCameraRendering` (main camera only): every scene root (all loaded scenes and the DontDestroyOnLoad scene;
  not the camera's own root, not roots holding screen-space canvases or the EventSystem) moves by `-Offset`. The
  camera is placed at the world's render position plus its offset from the world's centre
  (`SurfaceCamera.RenderRelative`), so its pose has no large number in it. Material vectors holding world
  positions on the focused system's renderers (`_SunPos`, `_PlanetPos`, `_GlobeCentre`) move with it.
  World-space LineRenderers, TrailRenderers and world-space particle systems (their vertices ignore their
  transform) are hidden for that render with `forceRenderingOff`.
- `endCameraRendering`: every root, the camera, and the material vectors go back to their SAVED values, exactly
  (never "+Offset", so no float drift can build up). `FixedUpdate`/`Update`/`LateUpdate` also undo a shift if a
  render ever failed to.

So Update, FixedUpdate, LateUpdate, physics, fleet and ship data, OrbitController's maths and saves only ever see
true coordinates. Things drawn straight through `Graphics.RenderMeshInstanced` in LateUpdate convert their
matrices with `RenderOrigin.ToRender`: `SurfaceBuildings3D` (buildings, plus `_GlobeCentre`/`_SunPos` in its
property block) and `DebrisRenderer` (ring and belt rocks). Other `Graphics.*` users with world matrices
(SpaceFx engine glows, SelectionHighlight rings) are simply off-screen in the surface view.

**Camera.** `SurfaceCamera` works the pose out in the globe's mesh space (`LocalPose`, radius 0.5, the world's own
rotation) and keeps it as an offset from the world's centre (`camRel`, `camRot`). The true-space transform is
still set each LateUpdate for code that reads the camera (LOD, audio, labels); the drawn frame re-places it from
`camRel`. Planet spin and orbit at any game speed therefore cannot add jitter.

**Picking.** `SurfaceCamera.PickCell` casts the mouse ray in the same mesh space, from the pose that was last
drawn, so a still mouse always gets the same cell; and it keeps the previous cell until the cursor is 0.12 of a
cell past its edge (hysteresis). `SurfaceToolsUI.Interact` uses it instead of a world-space ray. It answers
nothing during a grid preview or over the camera's own on-screen card.

**A/B switch.** Ctrl + `` ` `` in the surface view turns the render origin off and on (`RenderOrigin.Enabled`).

## The dive (2026-12-18)

Raptok: "zooming in on planets is not smooth". The orbit camera used to hold for 0.9 s, then count three more
notches at the closest framing with the camera standing still, then cut to a glide that lerped from a fixed world
point (left behind by a moving world) to a north-up pose (a turn of up to 180 degrees).

Now: the lock-on hold is 0.35 s; the notch that would go past the closest framing starts the dive at once;
`SurfaceCamera.Begin` reads the look point, altitude and heading from the orbit camera's own pose, so the dive's
first frame is the last orbit frame; the glide (1.1 s, SmoothStep) eases the altitude down in log space, slides the
look point to the cursor's spot, and blends the pose RELATIVE TO THE WORLD along an arc (direction slerp, distance
in log space). Extra notches during the glide set the altitude it settles at. The climb out does the same in
reverse and hands the orbit camera the yaw the player was facing.

## Camera controls (2026-12-18)

The full list for every view is in `docs/camera.md`. On the surface: WASD / arrows pan with momentum (easing
off toward the poles), right-drag grabs the ground, the wheel zooms toward the cursor, Q / E (eased) or
middle-drag turn and tilt, double-click a cell glides there, N swings back to north, Esc climbs out keeping
your heading. Camera speed, zoom speed, invert drag, edge pan and double-click fly are in Settings > Gameplay.
The render origin now also serves the orbit camera's close follow of a ship (see camera.md, "Precision").

## Choosing a starting world

Zooming in on a candidate world (the cradle included) during the opening now lands on its globe like any other
world (it used to go through `PlanetClick.Select`, whose choose-world branch opens the classic 2D preview). The
surface camera draws the card itself: "Make X your starting world?" with Settle here (the naming dialog, then
Claim) and Keep looking (climb out and frame the system). A plain click on a candidate still opens the classic
preview with its card.

## Grid-type preview (`` ` ``)

`` ` `` in the surface view cycles the focused world's globe between its own grid and the other layout
(cube-sphere / lat-long; `SphereGrid` has no other variants). `Visual/SurfaceGridPreview.cs`. VISUAL ONLY: the
other layout is generated for this world (same seed and climate) into a separate surface and only the globe's
textures are rebuilt from it (`body.surface` points at the preview for that one synchronous call). Buildings,
saves and every other reader keep the real grid; building is off while a preview shows (the notice says so).
Terraforming that repaints the globe ends the preview by itself; so do leaving and hopping worlds. A terraformed
world's preview shows the generated terrain, not the terraformed one.

## Terrain relief (2026-12-19)

While the surface camera is on a world (from the start of the dive until the climb out), its globe wears a
DISPLACED mesh instead of the smooth sphere: `Visual/GlobeRelief.cs`, driven by `GlobeSurface.TickRelief`.
From orbit, and on every other world, nothing changes.

**Height field** (`ReliefField.Height`, cells above the sea sphere):
- Per cell: a height from the tile's elevation above the world's sea level (the lowest dry ground, as the
  relief texture uses) plus its type. Mountains +0.2 cells, volcanoes +0.22, cryovolcanoes +0.16, highlands
  +0.09, hills +0.055, glaciers +0.04; beaches, swamps and salt flats lie almost at sea level; canyons and
  craters are sunk. Each type also has a roughness (ridged noise amplitude; mountains 0.15 cells, plains none).
  (2026-12-19 second pass: mountains +0.36, volcanoes +0.4, cryovolcanoes +0.28, highlands +0.17, hills +0.11,
  lowland 0.03 + 0.15 × elevation; the first values read as flat at close zoom.)
- Per cell corner: the mean of the cells meeting there (`SphereGrid.CornerCells`, so face seams and cube
  vertices agree), except that a corner touching water takes the lowest water level there. So the shore is
  exactly at the water's level and every water cell is FLAT: seas at 0, lakes and rivers a little below the
  dry ground beside them. Ocean depth stays a colour (the depth shading), not geometry.
- Inside a cell: bilinear between the corners plus a bump toward the cell's own value (zero on every edge),
  so the ground is continuous across cells and seams. Coasts run down to the water as shelves.
- Ridged 3D noise by direction (seamless), times the roughness, faded out near the shore.
- **Building pads:** every footprint cell (placed or queued) is flattened to its building's mean ground
  height, blending back to the raw terrain only along the building's outer edges and outside corners.
  `SurfaceBuildings3D` stands each model at exactly that height (`GlobeSurface.CellRise`), so nothing floats
  or sinks. The building signature includes `GlobeSurface.ReliefVersion`, so models re-place themselves when
  the relief switches on, off or is rebuilt.
- **Cap: 0.65 cells** (`ReliefField.MaxRiseCells`, about the cloud deck on a typical world; clouds fade out
  while landed). `SurfaceCamera` climbs along its view line whenever the ground under it
  (`GlobeSurface.GroundRise`) comes within a quarter cell, so it never enters a hill.

**Mesh:** a cube-sphere grid with the same face table as `SphereGrid` (on cube worlds the vertices fall on the
cell edges), 2 vertices per cell edge on Low, 3 on Medium, 4 on High/Ultra (`GraphicsQuality.sphereSegments`),
at most 320 per face side. A 183 × 122 world at Medium is 6 × 184² ≈ 203,000 vertices, 400,000 triangles, one
draw. Normals come from central differences over a one-vertex border taken on the neighbouring faces, so there
is no lighting seam. Built on a worker thread from a snapshot of the tiles (about 0.1-0.3 s outside Unity;
expect 2-3× in the Editor's Mono). The smooth sphere stays until it is ready. Rebuilt when a building is
placed or removed, a job is queued, terraforming repaints (`TerrainChanged`) or the quality changes; checked
twice a second.

**Shader (`PlanetSurface.shader`, `_Displaced`):** the vertices only move along their own direction, so the
cell lookup, grid lines, marks, hover and cut corners are unchanged and sit on the relief. With the relief
on, the mesh normal is the terrain's slope, the terminator and water use the sphere's own normal, the per-pixel
bump (cell relief + fine noise: the hill shading and ground mottling of the smooth globe) is added on top at full
strength, and steep slopes show bare rock. (The first pass cut the bump to a third; landed worlds then read as
flat, single-colour cells.) Off the surface view `_Displaced` is 0 and the shader runs exactly as before.

**API for others** (all in the globe's mesh space, radius 0.5): `GlobeSurface.GroundRise(body, dir)`,
`CellRise(body, x, y)`, `MaxRise(body)`, `RayGround(body, origin, dir, out hit)`, `ReliefVersion(body)`.
`CellWorld` includes the rise.

**Camera:** `SurfaceCamera.PickLocal` casts against the relief (`GlobeSurface.RayGround`, 85e8063) and the
Surface phase climbs clear of the ground under the camera (2026-12-19).

## Ring shadow (2026-12-19)

A ringed world's globe gets the ring's shadow: in `PlanetSurface.shader` a ray from the pixel toward the star
is cut with the ring plane; where it crosses the ring, the star's light (and the water glint) is dimmed by the
density of the band it crosses (`_RingTex` = RingVisual's density strip, `_RingN` the plane normal, `_RingR`
the inner/outer edge and strength 0.85). `GlobeSurface.SetRingShadow` feeds it every frame from
`RingVisual.ShadowFor`. The planet's shadow on the ring was already in `PlanetRing.shader`.

## Vehicles (stage 11, 2026-12-19)

`Visual/GlobeTraffic.cs` draws the globe's traffic while the surface camera is on a world. The trips are the
2D Planet View's (`SurfaceTrafficRoutes`), so each vehicle has a real reason:
- **Cars** (commuters, civic, data runs) and **trucks** (ore, metal, goods, food, water, fuel, repair,
  construction) drive their lane's path keeping right, pause at each end and drive back. Headlights and tail
  lights come on at night.
- **Hover-freight:** a freight lane that runs mostly along Interstate cells is a four-car hover train with
  glowing strips.
- **Drones** fly the air lanes (lifters) a little above the ground with blinking nav lights.
- **Cargo shuttles** on the orbit lanes drop onto a pad of the port's footprint, sit, lift off and climb out of
  sight (at most 6).
- **Aircraft** circle the capitol, cities, city centres, arcologies, the administration and the spaceport,
  banked (at most 6).
- **Boats** potter between open-water cells near any port, city, town, settlement, desalination plant or
  tidal generator on a coast, checking the way stays on water (at most 8).

Positions are directions on the ball plus a height: the ground's (`GroundRise`, so they ride the relief) plus a
cruise height. Paths from the atlas are turned into directions once per rebuild, so nothing hops across a
cube seam. Models are `BuildingKit` boxes drawn with the building material (star light, the world's night
side, owner tint). Lamps use a new BuildingLit channel: a night glow of 2 or more is a lamp in the part's own
colour, full at night and faint by day.

Cost: 7 meshes, one `Graphics.RenderMeshInstanced` per kind, matrices through `RenderOrigin.ToRender`, no
per-frame allocation. Counts follow Settings > "Surface traffic" (Off draws nothing; High allows 140). Nothing
is drawn while a cell is under 8 px; vehicles over the horizon are skipped. Vehicles are drawn 1.5× life size
close in, growing to 5× as the camera climbs so they still read. The set is rebuilt (vehicles re-placed) when
the route signature changes, checked twice a second.

## Build tab category strip (2026-12-19)

The strip is two rows with the same number of slots (ALL + 6 categories = 4 + 3 and an empty slot), so every
tab is the same width. AGRICULTURE reads "AGRI" on its tab (tooltip and headings keep the full name);
ELECTRICAL stays whole because the tutorial names it. Smallest label size 8 pt.

## Known gaps / next

- Stage 11: building animation and vehicles are in; no hover tooltips on 3D vehicles yet (the 2D view has
  them), and construction convoys and real CityFreight shipments are not drawn on the globe yet (the 2D view
  only).
- Terrain relief: the seafloor is not modelled (water is opaque; depth is a colour). Clouds are not drawn
  while landed (SurfaceCamera fades them below 0.5 radii, as before).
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
