# Cube-sphere grid: build plan (2026-12-18)

Jacob chose a cube-sphere grid on 2026-12-17 (Q1 b in `docs/sphere-surface-questions.md`). It replaces the
lat/long grid built on 2026-12-17. This file is the plan and the rules for the migration.

## The layout

`Assets/Scripts/Data/SphereGrid.cs` is the only file that knows the grid's shape. A world's tile array
`PlanetSurface.tiles[x, y]` (W x H) is one of two layouts, told apart by its dimensions:

- **Lat/long** (W = 2H): the old grid. Longitude wraps east-west; latitude stops at the poles; polar caps
  can't be built on.
- **Cube-sphere** (W = 3N, H = 2N): six N x N faces in a 3 x 2 atlas. Row 0 is faces 0 (+X), 1 (+Z) and
  2 (-X); row 1 is faces 3 (-Z), 4 (+Y, top) and 5 (-Y, bottom). Faces 0-3 run east round the equator with
  local y pointing north. Each atlas edge other than 0|1 and 1|2 is a **seam**: the cell across it is on
  another face, which may be turned. Cells are close to equal in size, and there are no poles or caps.

`SphereGrid.CubeWorlds` turns cube worlds on for newly built surfaces. `MapMetrics.SurfW/SurfH` give the
atlas dimensions when it is on.

## The API (use these, never raw arithmetic)

| Need | Call |
|---|---|
| Which layout | `SphereGrid.IsCube(s)` / `IsCube(w, h)` |
| Cell is on the map | `SphereGrid.Valid(s, x, y)` |
| One edge neighbour (k: 0 = +x, 1 = +y, 2 = -x, 3 = -y, in the cell's own frame) | `SphereGrid.Step(s, x, y, k, out nx, out ny)`; the `out turn` overload gives the frame rotation across a seam |
| A cell (dx, dy) away, or the 8 around a cell | `SphereGrid.Offset(s, x, y, dx, dy, out nx, out ny)`, `Neighbours8(w, h, x, y, list)` |
| All cells within r cells (great circle) | `SphereGrid.Disc(s, x, y, r, list)` |
| Distance between two cells, in cells | `SphereGrid.CellDistance(s, a, b)` |
| Cell to 3D direction, and back | `CellDir`, `CellAt`, `GridPos`, `InCell` |
| Lat/long map coordinate of a cell centre (noise and texture sampling) | `SphereGrid.CellUV(w, h, x, y)` |
| Latitude (climate, ice caps, temperature) | `SphereGrid.CellSinLat(w, h, x, y)` (sin of latitude, -1..1); never `y / h` |
| A footprint fits without crossing a seam or a pole | `SphereGrid.FootprintFits(w, h, x, y, fw, fh)` |
| Wrapping an arbitrary x | `SphereGrid.WrapX(w, h, x)`; on a cube it leaves x unchanged |

## Rules for the migration

1. Never assume that `x +/- 1` or `y +/- 1` is a neighbour, that x wraps with `% w`, or that y is latitude.
   Every neighbour, flood fill, ring, circle, line and distance goes through the API above.
2. Lat/long behaviour must stay the same. The API reproduces the old wrap and pole rules exactly on a
   lat/long grid.
3. On a cube, a rectangular footprint must stay on one face (`FootprintFits`). Placement refuses with
   "can't build across a face edge".
4. Square rings and boxes ("within 3 tiles", `dx, dy` loops) become `Disc` or `Offset` walks. Circles
   measured with `dx*dx + dy*dy` become `CellDistance` or `Disc`.
5. Hot paths: `Step` costs almost nothing inside a face, and only does trig on a seam. `Offset` walks
   cell by cell only when it leaves the face. Don't call `Disc` per frame: cache what it returns.
6. The 2D Planet View map shows the atlas as it is (six squares) on a cube. Don't wrap it east-west there.
7. Check with `sh tools/offline-compile.sh <your worktree root>`. It must report 0 errors.

## Work split (2026-12-18)

- **A, generation:** `PlanetTerrainGenerator`, `TectonicsMap`, `OreGenerator`, `POIGenerator`,
  `GeothermalMap`, `PlanetTemperature`, `SurfaceIndex`, `GasGiantStorms`, `TerraformField`, and the rest of
  `Generation/`.
- **B, gameplay:** `Systems/` (`SurfaceBuildManager`, `BuildPlacement`, `CapitalRange`, `PowerGrid`,
  `WaterSupply`, `CityGrowth`, `SupportBuildings`, `CityFreight`, `AutoRoads`, `RaceResources`,
  `PlanetHealth`, `PlanetProfile`, `SurfaceTrafficRoutes`, `SurfaceLens` and others).
- **C, globe and visuals:** `Visual/` (`GlobeSurface`, `SurfaceBuildings3D`, `SurfaceTextureRenderer`,
  `PlanetGridVisualizer`, `TerrainDevelopment`, `PlanetAppearance`, `SurfaceTraffic`, `TerraformRepaint`),
  `Managers/SurfaceCamera.cs`, and `Resources/Shaders/PlanetSurface.shader`.
- **D, UI:** `UI/` (`PlanetViewWindow` and its partials, `SurfaceToolsUI`, `SurfaceFx`, `PowerGridBadges`,
  `BuildingAnimator`, overlays and markers).
- **Claude (lead):** `SphereGrid`, `MapMetrics`, `PlanetSurface`, save conversion in
  `GameStateSerializer` (old lat/long saves are converted by sampling the old grid at each cube cell's
  direction, per Q22), then integration and play-testing in Unity.
