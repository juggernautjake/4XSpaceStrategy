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
| 9 | 3D buildings and overlays (lens) | placeholder blocks; lens built |
| 10 | Old 2D window retired, new Minerals icon | window kept behind a switch (as decided); crystal icon done |
| 11 | Animations and vehicles | not started |

## Decisions taken without Jacob or Raptok

- Lat/long grid kept: footprints, roads, power, saves and all build logic work unchanged.
- Polar caps are about 6% of rows at each pole (at least 1 row). They are drawn hatched and can't be built on.
- Cut corners (the smoothed biome edges, below) are worked out from the neighbouring cells and never saved; gameplay reads the cell's main type.
- The planet keeps spinning while you're on it. The camera rides in the planet's frame, so nothing appears to move.
- On the surface, the night side is lifted enough to build on. From orbit the real day/night look stays.
- Buildings are coloured blocks sized by footprint: Industry orange, Electrical yellow, Civil blue, Science purple, Military red, Agriculture green.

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

- Real building models go in `SurfaceBuildings3D.Shape()`.
- Stage 11 (vehicles on roads, animated buildings) has not been started.
- Terrain height is not raised or sunk (the globe stays a smooth sphere). The grid is drawn flat with height shading only.
- Rings don't cast a shadow on their planet yet; that belongs in `PlanetSurface.shader`.
- Moons use the same globe and camera path but have not been tested on screen yet.
- The old window's Orbit and Terrain-editor tabs are reachable only through "Classic panel".
