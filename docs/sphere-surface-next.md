# Sphere surface: next session pickup (written 2026-12-17)

# Status 2026-12-18 (mainpc) — read this first

On `main` now (484980c):
- The WIP branch is merged and play-tested (tabs, all four lenses, moon/planet hops; the terraform console
  now follows a hop).
- **Q1 cube-sphere grid: all code is in, switched OFF.** `SphereGrid.CubeWorlds = false`. The topology layer
  (`Data/SphereGrid.cs`, self-tested: every seam step reversible), generation, globe shader, UI, gameplay
  systems and old-save conversion (`SaveLoad/CubeSaveConvert.cs`) all handle both layouts. Plan and API:
  `docs/cube-sphere-plan.md`. With the switch off the game plays exactly as before.
  Next: turn it on, play-test (seams, placement near seams, roads/power, atlas map, old-save load), then fix
  the follow-ups the agents left: `ConnectedPieces` / `WouldSplitInto` still step raw x±1; PlanetViewWindow
  calls the old `NodeChain`; POI u,v and `TectonicsMap.ArrowOnMap` are lat/long u,v that the UI must convert on
  a cube; freight/traffic paths hop across atlas seams on the 2D map.
- **Q10:** design draft in `docs/combat-instance-design.md` (six questions in it for Jacob and Raptok).
- **Q13:** graphics targets written into `docs/lod-and-graphics.md`.
- **Q7:** measured: a speed-1 ship crosses the home system in about 72 s at x1 (travel = distance /
  (speed x 6), clamped 3..120 s), so "never minutes in-system" already holds. Propulsion tech review still open.
- **Look pass (Jacob 12-18: planets, atmospheres, asteroids, stars):** light-scattering air shells, star-lit
  cloud decks, relief shading, dark night sides with city lights, ocean glint, rock-shaped asteroids
  (`Visual/AsteroidMesh.cs`, `Debris/AsteroidRock` shader), boiling star surfaces with spots, crisp star points.
  Screenshot tooling is local in `AgentScripts/look.sh` (git-excluded).
- Still open from the list below: Q19 text rename, Q14 ship markers, Q9 belt check.


Jacob answered the 25 questions on 2026-12-17. The answers are in `docs/sphere-surface-questions.md` (marked
[Jacob]). He said to stop and build it all out next session. This file lists what each answer changes compared with
what is already on `main` (6bbbb05; see `docs/surface-view.md`).

**Untested code from the stopped session** is on branch `sphere-answers-wip-2026-12-17`. It has not been compiled
or run in Unity. Merge it into main and test it first:
- ring odds for gas giants set to 60%;
- surface tabs renamed to Build / Survey / Overview / Terraform;
- the moon/planet hop button, with generic icons (`UI/BodyIcons.cs`) and a `SurfaceCamera` hop path that keeps the
  orbit camera's saved clip and fade values;
- one "Power Infrastructure" lens replacing the separate Power and City-limits lenses.

## Work by answer, biggest first

1. **Q1 cube-sphere grid (replaces the lat/long grid that was built).** 6 square faces with even cells and no
   poles (Q2 drops). Plan:
   - Keep one 2D tile array, with the faces laid out in an atlas (for example 3×2 faces of N×N).
   - Send every neighbour, offset and wrap through one topology helper. Today `SphereGrid.WrapX` and direct
     `x±1` / `y±1` in footprints, roads, power, CapitalRange circles, water, AI searches and terraform do this.
   - Footprints may not cross a face seam at first.
   - Replace `SphereGrid` CellDir/CellAt/CellUV and the shader's cell lookup (direction → face → cell).
   - Remove the polar caps.
   - Convert old saves by sampling the old lat/long type grid at each cube cell's direction (Q22: always convert).
   - Grep `WrapX`, `surface.width`, `tiles[` to size the job. This is the biggest piece.
2. **Q10 combat as its own instance.**
   - Player-controlled space and ground battles pause the 4X game, save its state, load a combat scene built
     from the local area, then reload the 4X state with the results.
   - Coop (later): every player agrees to join, or the game stays paused while anyone is in a battle.
   - No collision damage, except ramming by a much faster ship (possible ramming tactics).
   - Needs a design doc before any code.
3. **Q7 travel pacing and propulsion.** Fleets should never take minutes to cross a system. The early game is
   slow, and propulsion tech (upgrades plus new drive types) speeds up in-system and between-system travel.
   Review the current speeds against the drive techs.
4. **Q19 Power Infrastructure.** City support range and power are one system. In code this has been true since
   2026-12-09 (`CapitalRange`: the city limits are the grid's circles). What's left:
   - rename the player-facing text "city limits" to Power Infrastructure (building descriptions in
     `SurfaceBuilding.cs`, `CapitalRange` warnings, `PowerGrid` link text, the `TechContent` +1 tile text,
     `SandboxWindow`);
   - decide with Jacob whether building outside the range stays allowed at a falling output (today: 80/50/10/0%
     at 1–4 tiles), or is refused ("the city can only support a building within its power range").
5. **Q14 ship markers.** Far ships show their outline from the designer, plus a size-class symbol for each class
   from corvette to battleship and up.
6. **Q9 belts.** The belt visual should show asteroids throughout the whole belt; only the largest (today's
   asteroid bodies) have buildable surfaces. Check that the rings pass's belt dust and `DebrisRenderer` already
   read this way.
7. **Q11.** Ring sizes already vary per planet (Faint / Saturn / Wide). Odds go to 60% (on the WIP branch).
8. **Q13 targets.** High should run smoothly on Raptok's machine (the best GPU in the group). The low end is about
   an RTX 2060, with 16 GB RAM minimum and not all of it used. Update `docs/lod-and-graphics.md` and tune the
   presets to match. The old note said "Low on a laptop iGPU"; that's no longer the target.
9. **Q16 spin.** Already OK for coop: the world keeps turning for everyone, and the landed camera rides with it.
10. **Q17 hop button.** On the WIP branch.
11. **Q18 tabs.** On the WIP branch. Sandbox tools stay out of normal play. There is no Sandbox Mode yet, only Dev
    Mode, which already hides the Terrain tab.
12. **Q24.** Push every stage to main; Jacob and Raptok tune as they go.

Still open from before: stage 11 (vehicles and animations), real building models, terrain relief, ring shadow on
planets, and the hand play-test lists in TEST-PLAN §20–22. Gas giants are 1.7× wider; Jacob hasn't confirmed that.
