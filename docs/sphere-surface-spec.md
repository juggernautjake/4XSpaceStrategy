# Spec: planet surface on the sphere, full LOD, realistic solar-system scale

**Status:** saved 2026-12-16. **Not started.** Jacob said "remember all of these instructions and save this for the next time."
Below is Jacob's request, verbatim.

**Notes for whoever picks this up:**
- Work in stages. Compile, play-test and push each stage to `main` for Raptok.
- Start with priorities 1 and 2: the spherical grid, then terrain generated on it.
- A first exploration pass was started and then stopped, with no findings kept. Re-map these first:
  - the surface data model: PlanetSurface tiles[x,y], PlanetTerrainGenerator, the save format;
  - the 3D planet look: PlanetAppearance, TerraformRepaint;
  - the existing scroll-dive to the surface;
  - CameraController and PlanetViewWindow;
  - the existing LOD pieces: GalaxyLOD, ZoomFieldRenderer, BodyFog, ShipMarkers, SpaceBackground, MenuBackdrop, BlackHole;
  - SolarSystemGenerator scale, and habitable zones (R = clamp(L^0.30)*40) that depend on orbit distance;
  - combat ranges, plus belts and rings.
- Open design choice, to recommend to Jacob: the spec allows a "spherical/UV or geodesic approach".
  - Recommended: keep the lat-long (UV) grid as the one data grid, rendered on the sphere, with unbuildable polar caps. This keeps every gameplay system working (footprints, roads, city limits, indexes, water).
  - Terrain is then sampled from 3D noise at each cell's position on the sphere, so it is seamless, with no pole seams.
  - A cube-sphere would also work, but it means rewriting all rectangular-grid code.

---

Prompt Instructions for Rebuilding Planet Surface View + Full LOD System + Realistic Solar System Scale

Replace the current full-screen 2D rectangular color-grid planet surface menu with a seamless in-world zoom onto the actual planet sphere. The player must remain in world space at all times. Keep and adapt the existing building system and highlight overlay systems from 2D to 3D.

Additionally, implement a comprehensive Level of Detail (LOD) system that applies at every zoom level and for every object focus. Detail must load and unload seamlessly as the camera moves from black holes and stars down to planets, planet surfaces, and individual ships. The result should look beautiful and semi-realistic at all scales, with graphics settings from low to high (and intermediate steps).

Also update solar system generation for greater realism (almost space-engine sandbox style): more accurate planet and moon sizes and orbital distances, variable planetary belts/rings, and scales large enough that space battles can occur inside belt debris. Work incrementally and preserve other solar-system functionality.

Critical note on terrain generation: The current planet surface terrain generation was built primarily for the old 2D rectangular grid. This must be adapted so that it generates and applies correctly to the new spherical grid. Stress this during implementation — do not leave terrain generation tied to the 2D system. The spherical grid must become the single source of truth for terrain, biomes, and surface data.

## 1. Core Goal
Eliminate the separate 2D planet surface window entirely. When the player zooms in on a planet in the solar system view, the camera moves onto the sphere surface. At close zoom the player can pan across the surface, see a clear grid of terrain/biomes, place and inspect buildings directly on that grid, and still have limited supporting UI. The planet must show defined terrain and biome regions even at normal solar-system distances, with reduced blockiness from orbit.

## 2. Realistic Solar System Generation & Scale
Update planet, moon, and belt generation toward greater realism while remaining playable:
- Planet and moon sizes, and the distances between them, should be more accurate relative to each other (semi-realistic solar system generation, approaching space-engine sandbox style).
- Some planets must generate belts/rings of different sizes and densities. Example: a Saturn-like planet can have a very large, prominent belt, while others have smaller or no belts. Belts are not uniform across all planets.
- Overall scale must allow space battles to take place inside the rocks/debris of a planet's belt. Belt debris needs to be large enough and spaced such that ships can maneuver and fight among the individual rocks or clusters.
- These scale and belt changes must work with the LOD system (detailed rocks and atmosphere when close, simplified when far) and with the spherical surface grid on the planets themselves.
- Preserve existing gameplay constraints (fleet movement, combat, building, etc.) while improving visual and spatial realism.

## 3. Level of Detail (LOD) System — All Scales
Implement seamless LOD that responds to camera distance and object focus across the entire scene:
- Black holes, stars, and large stellar objects: High-detail volumetric or shader-based effects when close; simplified billboards or low-poly versions when far. Smooth transitions.
- Planets: Detailed mesh + surface grid/biome data when close; simplified mesh and aggregated biome colors when farther out. Atmosphere shells must be visible on planets that have them, with their own LOD (volumetric or layered shaders up close, simpler glow or particle approximations at distance).
- Planet belts/rings: Individual or clustered debris rocks when the camera is close enough for combat; simplified or aggregated representations at distance. Different belt sizes must be supported.
- Planet surfaces: Full spherical grid (including angled/sloped cells), individual building models, and terrain detail when zoomed in; reduced or culled detail as the camera pulls back.
- Ships and small objects: Full 3D models (or current ship representations) when close; simplified or icon/billboard versions when orbiting at distance or when the camera is far away.
- LOD changes must be smooth and non-popping where possible (use distance thresholds, cross-fading, or progressive mesh/shader swaps).
- Background galaxy must also receive LOD treatment so it looks beautiful at all zoom levels (detailed star fields and nebulae when relevant, optimized distant representation otherwise).
- Provide graphics settings (Low / Medium / High, plus intermediate steps if practical) that control LOD distances, atmosphere quality, belt debris density, grid density, particle counts, and shader complexity. Settings should affect both performance and visual fidelity.
- The system must handle the full range: black hole → star → planet (with optional variable belts) → planet surface → tiny ship orbiting a planet or fighting inside a belt, with atmospheres included on relevant planets.

## 4. Camera & Navigation
- Zooming in on a planet transitions the camera from solar-system orbit into a close surface view without opening any full-screen menu or leaving world space.
- At maximum zoom the player can pan across the sphere surface. Pan speed must be slower when fully zoomed in (scale pan speed with zoom level).
- Support free orbit/rotation around the planet at intermediate zoom levels, then lock or constrain movement to surface-relative panning once close enough.
- Some UI remains visible in the surface view (see section 8). Do not cover the entire screen.
- Smooth camera transitions between solar-system view and surface view.
- LOD must update continuously during all camera movement and zoom, including when focusing on belts or ships inside them.

## 5. Spherical Grid
- Apply a grid to the planet sphere. The grid defines discrete cells that correspond to terrain/biome tiles and building placement locations.
- The same grid must be visible (or at least clearly readable) at normal solar-system zoom so the planet looks more detailed with defined terrain and biomes. Grid density itself should respect LOD (fewer or aggregated cells at distance).
- Grid cells must map cleanly onto the sphere (use an appropriate spherical/UV or geodesic approach that works with the existing planet mesh).
- Store cell data (biome, elevation, occupied building, etc.) so it can drive both visual appearance and gameplay.
- Terrain generation must be updated to output directly onto this spherical grid. Review the existing terrain generation code (originally written for the 2D surface) and adapt or rewrite it so biomes, elevation, and other surface features are generated and stored on the spherical cells. The 2D grid path must no longer be the source of terrain data.
- Angled / sloped grid cells: Terrain grids must support angles so that Grid Groups can have sloped corners. Individual tiles can be split corner-to-corner into two halves, each with its own terrain type. This reduces the blocky appearance of terrain when viewed from orbit. Sloped cells must still function for building placement, highlights, and data storage.

## 6. Building System (adapted from existing 2D)
- Keep the current building logic, costs, requirements, and effects, but move placement and visualization onto the 3D spherical grid.
- Buildings are placed directly on grid cells by selecting a cell while zoomed into the surface.
- Each building requires a 3D model. Initially use simple colored cubes, squares, or rectangles as placeholders. These must sit correctly on the sphere surface and scale appropriately (including on angled/sloped cells). Building models themselves must participate in LOD (full detail when close, simplified or culled when farther).
- Convert existing 2D building animations and little vehicles into 3D equivalents (or simple animated placeholders at first).
- Support selection, inspection, and removal of buildings on the sphere.
- Multi-cell buildings (if any exist) must occupy the correct contiguous cells on the sphere.

## 7. Highlight Overlay System (adapted from existing 2D)
- Keep the existing highlight overlay functionality but convert it to 3D.
- Consolidate and simplify the overlays for ease of use. Reduce the number of simultaneous highlight modes if the current set is cluttered.
- Highlights must appear on the spherical grid cells (biome tinting, validity coloring for placement, selection outlines, resource indicators, etc.), including on angled/sloped halves.
- Overlays must remain readable both at close surface zoom and at normal solar-system distances where relevant, and should respect LOD.

## 8. UI While in Surface View
- When zoomed into planet surface view, a UI button appears in the top-left of the screen. Clicking it opens a panel docked to the left side of the screen.
- This left-docked panel contains Build mode and the other planet surface tools.
- Keep a surface-view UI toggle always visible so the player can close the left panel at any time and view the planet with minimal UI.
- Additional limited supporting UI may appear (selected building info, basic planet stats, zoom-out control, etc.) but must not cover the entire screen. Prefer side or contextual elements that leave the majority of the sphere visible.
- Clear way to zoom back out to the solar system view.

## 9. Visual & Data Migration
- Remove or disable the old 2D rectangular grid menu and all code paths that open it.
- Most current pixel art will need to be replaced with 3D equivalents or simple placeholders. Resource icons can remain the same except for Minerals (the primary building material). Replace the Minerals icon with a new simple, recognizable symbol.
- Migrate any existing planet surface data (buildings already placed, biome data, etc.) into the new spherical grid format where possible.
- Ensure the planet's visual appearance at distance uses the grid/biome data so terrain regions are clearly defined and less blocky (subject to LOD and angled cells).
- Placeholder 3D models (colored primitives) are acceptable until final art is ready. Document where models will later be swapped.
- Explicitly update or replace the terrain generation pipeline so it feeds the spherical grid rather than the old 2D surface.
- Background galaxy visuals must be upgraded for beauty at all zoom levels and integrated with the LOD system.
- Belt/ring generation must support variable sizes and densities, with debris scaled for in-belt combat.

## 10. Implementation Priority
1. Spherical grid generation and cell data storage on the planet (including support for angled/sloped cells with corner-to-corner terrain splits).
2. Adapt existing terrain generation code to generate and apply terrain/biomes directly onto the spherical grid (stress this step — do not leave it on the 2D system). Include generation of sloped Grid Groups so terrain looks less blocky from orbit.
3. Realistic solar system scale updates (planet/moon sizes, distances) plus variable planetary belts/rings sized for in-belt combat.
4. Core LOD framework that works across all object scales (black hole → star → planet with optional belts → surface → ship), including atmosphere LOD, belt debris LOD, and graphics quality settings.
5. Camera zoom-to-surface and surface-relative panning (with speed scaling), with continuous LOD updates.
6. Visual display of the grid and biomes on the sphere (both close and far, LOD-aware, with angled cells reducing blockiness).
7. Adapt building placement, selection, and visualization to the 3D grid (placeholders first, LOD-aware, supporting sloped cells).
8. Convert highlight overlays to 3D and simplify them.
9. Surface-view UI: top-left button that opens/closes the left-docked tools panel, plus remaining limited UI and clean zoom-out path.
10. Remove the old 2D surface menu, migrate any remaining data, and replace most pixel art (including a new Minerals icon).
11. Placeholder 3D versions of former 2D animations/vehicles.
12. Beautiful background galaxy with its own LOD.
