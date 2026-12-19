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

## Known gaps / next

- Real building models go in `SurfaceBuildings3D.Shape()`.
- Stage 11 (vehicles on roads, animated buildings) has not been started.
- Terrain height is not raised or sunk (the globe stays a smooth sphere). The grid is drawn flat with height shading only.
- Rings don't cast a shadow on their planet yet; that belongs in `PlanetSurface.shader`.
- Moons use the same globe and camera path but have not been tested on screen yet.
- The old window's Orbit and Terrain-editor tabs are reachable only through "Classic panel".
