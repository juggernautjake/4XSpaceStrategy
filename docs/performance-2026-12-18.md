# Performance pass, 2026-12-18: lazy visuals, generation on every core, per-frame waste

**Status:** built on a worktree branch. It compiles offline with 0 errors and has **not been run in Unity yet**. Every figure below is an estimate from reading the code, not a measurement. The "Measure in the Editor" section says how to get the real numbers.

**Brief:** find out where the time goes and build safe wins. The main theme is lazy loading: build a world's visual assets when they are first needed, not at load or generation time. Gameplay must never depend on those assets.

---

## 1. What the time was spent on (read from the code)

### Load: `Load.Apply.Visuals` (~1.0 s)

`GameManager.LoadGalaxy` runs `SystemVisualizer.VisualizeGalaxy` synchronously. That call:
1. instantiates every body and moon in silhouette (cheap), then
2. runs `PlanetAppearance.Apply` on **every revealed world in the galaxy** (`FacesStepped`).

Per world, `Apply` costs:

| Step | Cost per world | Notes |
|---|---|---|
| **Cloud map** (`CloudTexture`) | **384 × 192 texels × ~21–27 `Mathf.PerlinNoise` calls ≈ 1.6–2 M lookups, then a mip build. Probably tens of ms.** | Worlds with air ≥ 0.14 only. This was the biggest single item. |
| Grid texture (`BuildGrid`) | one `GridColor32` per cell (w × h) | cheap per cell, but 20k–200k cells |
| Globe textures (`GlobeSurface.Bind`) | splits + relief (the relief was built **twice**) + lens + marks, each w × h and uploaded | lens and marks were all zeros on almost every world |
| Lava map | one pass over the grid | volcanic worlds only |
| Atmosphere material | small | |
| Asteroid mesh | 2562-vertex mesh, cached per body | belts hold many asteroids |

Most of these worlds are in other star systems. Their objects are switched off at galaxy zoom (`GalaxyLOD.ApplyDetail`), and in system view they are below a pixel.

### Load: `Load.Apply.Background` (~0.3 s)

`SpaceBackground.Rebuild` makes the nebula texture (512² at Medium, ~16 Perlin lookups a texel ≈ 4.2 M) and the galaxy band, all on the main thread.

### New-game generation (~40–50 s)

`SolarSystemGenerator` builds every world's terrain with `PlanetTerrainGenerator.BuildStepped`. That function samples **one cell at a time on one core**, in 6 ms slices. `GameManager` drives about 8 ms of generation per frame. The parallel per-column sampler that loads use (`BuildParallel`) was never used here, so generation used one core out of 16–32.

### Per frame

- `ClickColliderScaler.LateUpdate` (on every body and star) wrote `SphereCollider.radius` every frame. Each write makes PhysX update that shape, even when the value has not changed.
- `GetComponent<T>()` calls that usually return null ran every frame per body in ZoomField, SurveyScanFx, GlobeSurface (`TerrainMorph`), TerraformRepaint and MapTierVisibility. In the Editor, a GetComponent that finds nothing allocates.
- GlobeSurface set three shader properties by string name every frame.
- The cloud shell was a 96-segment transparent sphere drawn at every distance (from lod-and-graphics.md).

---

## 2. What changed

| # | Change | Files | Expected effect |
|---|---|---|---|
| 1 | **Deferred faces at load and rebuild.** `VisualizeGalaxyStepped` builds faces now only for the focused system and for any world already at least `BodyFog.FacePx` (0.5 px) on screen. Every other revealed world keeps its silhouette, with `BodyFog.DeferFace()` set. It builds its face the first time it reaches 0.5 px on screen, under BodyFog's existing limit of 2 reveals per frame. `GlobeSurface.Of(b)` calls `BodyFog.EnsureFace(b)`, so landing and the surface tools always get a globe. TerraformRepaint skips a world that is still a silhouette; its first full paint after the face goes on picks up any changes. Switch: `SystemVisualizer.DeferFaces`. | SystemVisualizer, BodyFog, GlobeSurface, TerraformRepaint | Load.Apply.Visuals drops to roughly one system's faces. A typical mid-game save should go from ~1.0 s to ~0.1–0.3 s. Worlds in systems the player never zooms into never pay for a face. |
| 2 | **Lazy cloud map + cloud-shell LOD (`CloudLod`).** On a world's map visual, AddClouds now creates the shell without a map, and the shell starts hidden. The map (`PlanetAppearance.CloudPixels`, a pure function) is built on a **worker thread** when the world reaches ~0.8 px. For the focused system it starts at once. It is uploaded on the main thread when ready. A world already ≥ 3 px on screen, or one being landed on, builds it synchronously, so it never pops in. The map is **kept across re-applies** when its inputs (`CloudKey`: seed, air, greenhouse) have not changed, so Dev toggles and reveals no longer rebuild it. The shell is drawn only while the world is ≥ ~3 px (biased screen fraction 0.003 on, 0.0024 off). Previews (Inspector, loading screen, menu) build synchronously as before. `Mathf.PerlinNoise` is `[FreeFunction(IsThreadSafe = true)]` in 6000.2; this was checked by reflection on UnityEngine.CoreModule.dll. Switch: `CloudLod.Enabled`. | CloudLod.cs (new), PlanetAppearance | Removes the largest per-world cost from loads, reveals and Dev toggles. It also removes one transparent 96-segment sphere per cloudy world below 3 px. |
| 3 | **GlobeSurface textures.** The relief map is built once in Bind, not twice. The lens and mark maps are now created on first use. Until then the shader reads one shared clear texel, which draws exactly what an all-zero map drew. | GlobeSurface | Per world: one fewer w × h relief pass and two fewer w × h texture allocations and uploads. Memory: 2 × w × h × 4 bytes CPU plus GPU per globe (~1.6 MB on a 640 × 320 world). Across a galaxy that can be tens to over a hundred MB. |
| 4 | **Generation samples terrain on every core.** `BuildStepped` now samples a run of columns per slice with `Parallel.For`, using the same per-cell code as `BuildParallel`. The run is sized to fill the 6 ms budget. The main thread waits inside its slice, so nothing else runs while workers read the world's caches, and `WarmForWorkers` re-warms those caches before every slice. If a slice fails or a cache won't hold, sampling falls back to serial from that column. The grid is identical: the same cells are sampled with the same code and inputs, and each writes only its own tile. Also covers the menu showcase world and `RederiveStepped`. | PlanetTerrainGenerator | The sampling share of generation runs about N times faster per frame of work, where N is the usable cores (realistically 6–12× on a 16-thread CPU). Despeckle, water/shores, ore, pipeline and the cinematic's own timing are unchanged. The overall new-game time falls by however much of it was sampling (measure this, see below). |
| 5 | **Nebula and galaxy band on every core.** The per-row noise loops in `GenerateNebula` and `GenerateBand` run on `Parallel.For`. Neither loop draws from `rng`, so the result is identical. Serial on WebGL or if a worker throws. | SpaceBackground | Load.Apply.Background ~0.3 s → ~0.05–0.1 s. Settings changes that rebuild the sky also get faster. |
| 6 | **ClickColliderScaler writes the radius only when it changes.** | ClickColliderScaler | With a still camera, no PhysX shape updates per frame. Before, there was one per body and star every frame. |
| 7 | **No-allocation component checks in per-frame loops.** `ConcealBinding.IsConcealed(go)` uses TryGetComponent. ZoomField, SurveyScanFx, MapTierVisibility, TerraformRepaint and GlobeSurface use TryGetComponent. GlobeSurface caches its property IDs. | Visibility.cs, ZoomField, SurveyScanFx, MapTierVisibility, TerraformRepaint, GlobeSurface | Less GC churn in the Editor, where GetComponent allocates when it finds nothing. Slightly less work in builds. |
| 8 | **Hull damage particles follow the quality dial.** In `ShipCombatFx`, the smoke, vent and spark intervals are divided by `max(0.4, particles)`. Medium (1.0) is unchanged. Low makes 40% as many puffs, High 1.3×, Ultra 1.6×. | ShipCombatFx | Cheaper big battles on Low. |
| 9 | **Timing sections for a world's face.** `Face.Apply` (inclusive), `.GridTexture`, `.Globe`, `.Lava`, `.Atmosphere`, `.Clouds`. They show in the perf overlay and the Unity Profiler, and any single call over 30 ms logs a `[Perf] spike` line. | PlanetAppearance | Measurement only. |

**What did not change:** gameplay data, the surface grid, saves, and what a world looks like once its face is on. The intentional LOD changes are: the cloud shell hidden below ~3 px; worlds that are revealed but under 0.5 px on screen showing their silhouette (the same dot); and particle rates at Low, High and Ultra.

---

## 3. Measure in the Editor

Turn the perf overlay on (`PerfProbe.Enabled`), or record with the Unity Profiler. Timings are logged as `[Perf]` lines.

1. **Load time:** load the same cube-world save three times, before and after this branch. Compare `Load.Apply`, `Load.Apply.Visuals` and `Load.Apply.Background`. For an A/B in one build, set `SystemVisualizer.DeferFaces = false`, `CloudLod.Enabled = false` and `SpaceBackground` serial (comment out ForRows' parallel branch) through an eval.
2. **Face cost per world:** in the Profiler, after a load, read `Face.Apply.*`. Then fly to another explored system. The faces now build there, at most two per frame, and `Face.Apply.Clouds` should be close to zero, because the map comes from the worker.
3. **No pop:** load, then zoom from galaxy view into an explored system that is not home. Watch for silhouettes or cloudless worlds that you can see changing. Worlds under a pixel are expected to change; anything larger changing is a bug. Also land on a remote explored world straight from the object panel (the `GlobeSurface.Of` → `EnsureFace` path).
4. **Generation:** start a new game and compare the total time with the old ~40–50 s, plus the `GenProfiler` per-system lines. Check that the loading screen still animates smoothly (each slice is still about 6 ms). If the cinematic's own pacing (`GenesisSequence.Tick` caps) now sets the length, the remaining time is the film, not generation.
5. **Identical terrain:** for a few worlds, run `PlanetTerrainGenerator.CompareParallelToSerial(body)` through unity-pipeline eval; it must return 0. For BuildStepped specifically: generate a galaxy with a fixed seed with `ParallelBuild = true`, save it, regenerate with `false`, and diff the stored terrain (the saves should match).
6. **Clouds:** Dev-toggle a cloudy world's reveal several times. Its clouds should come back instantly and look the same (the map is reused). Zoom a cloudy world down to a few pixels: the shell should drop out at about 3 px with no visible change.
7. **Memory:** the Memory Profiler's Texture2D total after a load should be lower (no lens and mark maps, no cloud maps for unseen worlds).

---

## 3b. Load-time check, second pass (2026-12-18, Raptok: "lazy planet visuals: do it, as long as it looks good")

Read from the code; not measured.

**Already lazy (changes 1–3 above):** a revealed world outside the focused system keeps its silhouette until
it is 0.5 px on screen; cloud maps build on a worker when a world nears 0.8 px; lens and mark maps on first use.
So at load the only faces built are the focused system's worlds (planets, moons and belt asteroids) and any
world already on screen.

**What still runs at load for every body in the galaxy** (all cheap per body):
- the silhouette: one material instance and a `FogRim` rim shell (`CreatePrimitive` sphere + rim material);
- the orbit ring LineRenderer and click collider; ring/belt dust (`RingVisual`: a 160-segment mesh and a
  1-pixel-high profile texture per ring);
- per system: `SystemGridVisual` and `DetectionRingVisual` objects (their meshes build lazily when shown).
On a 30-system galaxy with ~15 bodies each, that is ~450 silhouettes at roughly 0.05–0.15 ms each:
about 25–70 ms in all. Deferring these would change what a far system looks like (the rim and orbit line are
what make it readable), so they stay.

**Changed in this pass:**
- **The sky is not rebuilt when it is already right.** `SpaceBackground.RebuildIfStale` (called by
  `GameStateSerializer.Apply`) skips the nebula, galaxy band and star textures when the seed and the
  background-quality key match the sky already built: reloading a save, or loading a second save of the same
  game in one session. Saves the whole `Load.Apply.Background` section in that case (~0.05–0.1 s after change
  5; ~0.3 s before it). Identical output: the same seed and quality produce the same sky.
- **Cloud maps on Low are a quarter of the work** (the clouds dial, `docs/lod-and-graphics.md` §7b): 192 × 96
  instead of 384 × 192, so each focused-system cloudy world costs ~0.5 M Perlin lookups instead of ~2 M when
  its map is built.

**Left alone, and why:**
- **Ship models for every ship** (`UnitModelRenderer.Rebuild` instantiates a model for each ship at load,
  including rival garrisons in systems far from the camera). A generated hull is cached per design
  (`ShipModelCache`), so the cost is one generation per distinct design plus one instantiate per ship. Making
  these lazy would touch hardpoints, running lights and the combat effects that hang off the model, so a ship
  could appear without its lights or muzzle points for a frame. Worth measuring first: `Load.Apply.Restore`
  contains `ImportUnitDTOs`; if it is large on a late-game save, build models lazily per system.
- **Belt asteroids in the focused system** still get their face at load (a 2562-vertex mesh each, 3–7 per belt).
  They could use the 0.5 px rule like everything else, but the camera is not yet framing the focused system
  when the visuals are built, so the test would misjudge them and they would pop in during the first frames.

**Measure in the Editor:** load the same save twice in one session. The second `Load.Apply.Background`
should be near 0 ms. On Low, `Face.Apply.Clouds` and the worker's map build are about a quarter of Medium's.

## 4. Further opportunities (not done)

| Idea | Where | Why not now |
|---|---|---|
| **Build the grid texture and relief off the main thread.** `FillGrid` and `RebuildRelief` are pure per-cell loops that could be prepared on workers, leaving only the upload on the main thread. Then deferred faces cost almost nothing when they appear. | `SurfaceTextureRenderer.FillGrid`, `GlobeSurface.RebuildRelief`/`RebuildSplits` | `GridColor32` reads `MacroNoise.For` (a single static memo) and `GasGiantPalette`. Each needs a thread-safety read like the terrain sampler had. |
| **Defer faces in `RefreshFog` (Dev Mode toggle)** the same way as at load. | `SystemVisualizer.RefreshFog` | A Dev-only path. It is still synchronous for every revealed world. |
| **Generation: parallelise despeckle and the other neighbour passes.** | `DespeckleStepped`, `ApplyWaterAndShores`, `ForestFoothills` | These read neighbours, so they need a double buffer to stay identical, and the flood fill is inherently serial. Measure first. |
| **Generation: build the other systems' worlds concurrently** (several BuildStepped at once, one per worker). | `GameManager.GenerateGalaxyBody` | `SolarSystemGenerator` keeps per-system state on the component, and UnityEngine.Random order would change. That means a larger rewrite and different galaxies. |
| **Cube-sphere load:** `Load.Apply.Surfaces` is already parallel. The serial tail per world (despeckle, shores, splits) is what remains; see the generation row above. | `PlanetTerrainGenerator.BuildParallel` | |
| **IMGUI `OnGUI` on always-on objects:** CameraController and FreeFlyCamera both have `OnGUI`. FreeFlyCamera returns at once when inactive, but any active `OnGUI` makes Unity run the IMGUI event loop every frame. Moving the fly-mode HUD into a small component that is enabled only in fly mode would help once CameraController's is gone too. | `FreeFlyCamera.OnGUI`, `CameraController.OnGUI` | CameraController is being changed by another session (picking). |
| **Nameplates and labels:** NameplateManager and ObjectLabelManager call `GetComponent<ConcealBinding>()` per body per frame. Switch them to `ConcealBinding.IsConcealed`. | `UI/NameplateManager.cs`, `UI/ObjectLabelManager.cs` | They are part of the selection visuals another session is changing. |
| **Asteroid belts:** each belt asteroid's face (2562-vertex mesh + textures) is now deferred. A belt could also share one LOD0 rock mesh per variant until close. | `AsteroidMesh.For` | A look change; needs Jacob's eye. |
| **OrbitController** writes the orbit ring's transform every frame even when the parent does not move (a star pivot never does). | `OrbitController.UpdatePosition` | Small. The ring follows moving parents (moons), so it needs care. |
