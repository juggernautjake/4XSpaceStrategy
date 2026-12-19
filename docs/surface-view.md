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
- Split cells are worked out from the neighbouring cells and never saved; gameplay reads the cell's main type.
- The planet keeps spinning while you're on it. The camera rides in the planet's frame, so nothing appears to move.
- On the surface, the night side is lifted enough to build on. From orbit the real day/night look stays.
- Buildings are coloured blocks sized by footprint: Industry orange, Electrical yellow, Civil blue, Science purple, Military red, Agriculture green.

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
