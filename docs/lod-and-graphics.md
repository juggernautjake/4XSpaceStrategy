# LOD framework and graphics quality (spec stages 4 and 12)

**Status:** built 2026-12-17 on a worktree branch. It compiles offline with 0 errors and has not yet been run in Unity (see "Check in Unity" below).
**Spec:** `docs/sphere-surface-spec.md` §3 (LOD at every scale, graphics settings), stage 4 (core LOD framework plus quality settings) and stage 12 (background galaxy with its own LOD).
**Decisions used:** `docs/sphere-surface-questions.md` Q12: Low/Medium/High/Ultra presets plus Advanced sliders. Q13 (revised by Jacob 2026-12-17): High must run smoothly on Raptok's machine (Ryzen 7950X3D, RTX 3060 Ti; the best GPU in the group). The low end to support is about an RTX 2060 with 16 GB RAM, without the game using all of that memory. Low no longer has to run on a laptop iGPU. Q14: ships go model → simple mesh → icon.

---

## Performance targets (Q13, 2026-12-17)

| Preset | Must run smoothly on |
|---|---|
| High | Raptok's PC: Ryzen 7950X3D, RTX 3060 Ti |
| Medium / Low | about an RTX 2060 with 16 GB RAM (the minimum); keep the game's memory well under 16 GB |
| Ultra | headroom above Raptok's machine; not a target |

The presets themselves haven't been re-tuned to these targets yet. That needs a timed run on Raptok's machine (High) and on an RTX 2060-class card (Low/Medium).

## 1. The quality settings

`Assets/Scripts/Systems/GraphicsQuality.cs` is the one place every LOD system reads its budget from. A preset fills every dial. Moving any dial by hand in Settings → Graphics → "Show advanced settings" switches the preset to **Custom**, unless the result still matches a preset exactly. Settings are saved in PlayerPrefs (`gfx.preset`, `gfx.dials`), and `GraphicsQuality.Changed` fires after every change.

**Medium is the game as it looked before this work.** A player who never opens Settings sees the same game, apart from the new close-up detail (star surfaces and the sky), which is meant to be visible.

| Dial | What it does | Read by | Low | Medium | High | Ultra |
|---|---|---|---|---|---|---|
| `lodDistance` | Multiplies every LOD switch distance; bigger keeps detail further out | `LodBand.Biased`, `QualitySettings.lodBias` (ship LODGroups), ShipMarkers (gentler, √) | 0.6 | 1 | 1.4 | 2 |
| `globeTexelsPerCell` | Texels per surface cell on a globe texture | the lead's globe texture | 2 | 4 | 6 | 8 |
| `maxGlobeTexture` | Longest edge of a globe texture | the lead's globe texture | 1024 | 2048 | 4096 | 8192 |
| `sphereSegments` | Planet sphere segments at the closest LOD | the lead / rings agent | 32 | 64 | 128 | 192 |
| `surfaceGridDetail` | 0 off, 1 close only, 2 also from orbit | the lead's surface grid | 1 | 1 | 2 | 2 |
| `atmosphereQuality` | 0 glow ring, 1 limb shell, 2 shell + inner haze + terminator | `AtmosphereLod` | 0 | 1 | 2 | 2 |
| `beltDensity` | Rocks a ring/belt spawns near the camera | the rings agent | 0.4 | 1 | 1.5 | 2.2 |
| `particles` | Multiplies particle counts | `GraphicsQuality.Particles(n)` → ExplosionRenderer sparks/chunks | 0.4 | 1 | 1.3 | 1.6 |
| `shaderComplexity` | 0 simple, 1 standard, 2 full | StarLod, BlackHoleLod, bloom cost, sky veil | 0 | 1 | 2 | 2 |
| `backgroundDetail` | Background star / nebula / galaxy counts and nebula resolution | `SpaceBackground` | 0.5 | 1 | 1.4 | 2 |
| `msaa` *(new)* | MSAA samples 1/2/4/8 | `GraphicsRuntime` → URP asset | 1 | 1 | 2 | 4 |
| `renderScale` *(new)* | URP render scale | `GraphicsRuntime` → URP asset | 0.85 | 1 | 1 | 1 |
| `shadowDistance` *(new)* | URP shadow distance | `GraphicsRuntime` → URP asset | 25 | 50 | 80 | 120 |
| `bloomOff` *(new)* | Bloom off (false = on) | `PostFxController.ApplyQuality` | on | on | on | on |
| `clouds` *(2026-12-18)* | Planet cloud layers: 1 Off, 2 Light (192×96 map, 48-segment shell), 3 Standard (384×192, 96), 4 Full (512×256, 128) | `CloudLod`, `PlanetAppearance.AddClouds` | Light | Standard | Full | Full |

The four renderer dials were added on 2026-12-17. A Custom set saved before then has zeros in them, and `FillMissing` gives it Medium's values. Every original member and meaning is unchanged.

**Bloom cost by `shaderComplexity`:** 0 = quarter-resolution bloom, 1 = half resolution (URP's default, so Medium is unchanged), 2 = half resolution with high-quality filtering.

**Helpers:** `GraphicsQuality.Particles(n, min)` and `Background(n, min)` scale a count. `AtmosphereName`, `ShaderName`, `GridName` and `PresetName` give the words the Settings readouts use.

## 2. The LOD framework: `Assets/Scripts/Systems/LodBand.cs`

- **One unit: screen fraction.** This is the object's bounding-sphere diameter as a fraction of viewport height, the same unit Unity's LODGroup uses. 0.01 ≈ 11 px at 1080p. `LodBand.ScreenFraction(pos, radius)` gives the raw value. `LodBand.Size(pos, radius)` gives the value with the dial applied, and that is what every threshold is compared against. Camera.main and tan(fov/2) are cached once per frame.
- **Cross-fade:** `Ramp(x, from, to)` is a smoothstep weight across a band. `Linear` is the same band without smoothing (the ShipMarkers fade). `BandBlend(h, boundary, frac)` is GalaxyLOD's height blend.
- **Hysteresis:** `LodSwitch.Update(value, on, off)`.
- **Time smoothing:** `LodFade.Step(target, dt, seconds)` uses unscaled time. Its first tick snaps, so new objects appear at the right detail without fading in.
- **Gentle pixel thresholds:** `LodBand.SoftPx(px)` = px / √lodDistance.
- **Registry:** a component implements `LodBand.IClient`, registers in `OnEnable` and unregisters in `OnDisable`. `GraphicsRuntime` ticks every client in one `LateUpdate`. Its execution order is 1000, so it runs after CameraController moves the camera, and all clients share one PerfProbe section, **`LodBand.Tick`**. A client under an inactive system (galaxy view) is disabled with that system and costs nothing.

`Assets/Scripts/Systems/GraphicsRuntime.cs` pushes the dials into the renderer:
- the URP asset's MSAA, render scale and shadow distance. In the Editor, the asset's original values are captured on start and written back on quit, so play mode never changes `PC_RPAsset.asset`.
- `QualitySettings.lodBias` = the shipped bias (2 on the PC tier) × `lodDistance`. Every ship LODGroup (ShipLOD) reads this live, so no hull needs rebuilding.
- bloom, through PostFxController.
- the global `_SpaceTime` (unscaled time) for the new shaders, so the sky and the stars keep moving while the game is paused.

It is created by GameBootstrap next to PostFxController, and also on demand by `LodBand.Register`.

**Rules every LOD component follows** (these keep it out of concealment's way):
- Children are created lazily, the first time they are wanted, and shown or hidden with `SetActive`. A LOD component never sets `Renderer.enabled`, because that belongs to `ConcealBinding`.
- If the base renderer is disabled (concealed, undiscovered), the extras are hidden too.
- Nothing runs during the genesis film.

## 3. What uses it

| System | Far | Close | Thresholds (biased screen fraction) |
|---|---|---|---|
| **Stars** (`StarLod`, attached in `SystemVisualizer.CreateStarVisual`) | the emissive sphere + Corona billboard, as before | `StarSurface` shell (Space/StarSurface: animated granulation, limb darkening, extra octave and active regions at Full) + `CoronaFx` billboard (Space/Corona: turning coronal streamers, kept inside `CoronaScale` so it never reaches ring 1) | surface 0.05→0.12, corona 0.03→0.08; off at shaderComplexity 0 |
| **Black holes** (`BlackHoleLod`, `SystemVisualizer.CreateBlackHole`) | one warm `FarGlow` billboard; the disc's LineRenderers and their per-frame beaming are switched off | the full BlackHoleVisual, plus a `LensGlow` billboard (Space/Corona ring mode: photon band with a moving swirl) | detail 0.012→0.03 of the whole disc; lens 0.08→0.2 (shaderComplexity ≥ 1) |
| **Atmospheres** (`AtmosphereLod`, bound by `PlanetAppearance.AddAtmosphere`) | `AtmoGlow` billboard carrying the limb shader's own profile baked into a texture; dropped below ~2 px | the Planet/Atmosphere shell as before. At quality 2 it also gets `_InnerHaze` and a warm `_TermStrength` sunset band | shell 0.006→0.014; haze/terminator 0.05→0.15; quality 0 = glow ring only |
| **Ship hulls** (ShipLOD) | Unity LODGroup thresholds unchanged | through `QualitySettings.lodBias` × dial | n/a |
| **Ship markers** (designed ships: designer outline + size-class symbol, `ShipOutlines`; catalogue ships: role glyph) | `raw.alpha` through `LodBand.Linear`, with px thresholds through `SoftPx` | n/a | 22→44 px at Medium |
| **GalaxyLOD** | `Blend` → `LodBand.BandBlend` (same maths) | n/a | Tier boundaries are **not** scaled by the dial. They decide what the map picker and the camera treat as system view, which is interaction, not detail. |
| **BodyFog** | `AtmosphereLod` stands down on an unidentified world (BodyFog component or FogRim child present), so the silhouette keeps the shell hidden | n/a | n/a |

The atmosphere LOD only acts on a body's **real map visual** (`body.visualObject == the planet`). Preview globes (the Inspector, the loading screen, the menu showcase) use their own cameras and keep the shell as built.

**PlanetAtmosphere.shader** gained `_Fade`, `_InnerHaze`, `_TermColor` and `_TermStrength`. Their defaults (1, 0, -, 0) reproduce the old output exactly, so the BodyFog rim and previews are unchanged.

## 4. The background galaxy: `SpaceBackground` (stage 12)

- **Layered star fields with parallax.** The far layer keeps its baked texture. The mid and near layers are now **one mesh each** (`Space/Starfield`: hundreds of stars in one draw call, with twinkle done in the vertex shader from per-star phase and speed). These replace 90 separate quads, each with its own Update. Counts: mid 420 and near 240 × `backgroundDetail`. Sizes follow a power law, and colours come from the same blackbody ramp as the suns. If the shader is missing, the old TwinkleStar quads come back.
- **The galaxy band:** our own disc seen from inside it. It is a meandering gaussian band with clumped brightness, a ridged dark dust lane and a dense star speckle (`GenerateBand`, 256×64 or 512×128).
- **Nebulae at `backgroundDetail`:** nebula texture 256 / 512 / 768 (capped at 768 to avoid a long main-thread hitch), gas clouds 7 ×, distant galaxies 9 ×. Full shaders at detail ≥ 1.2 add a faint foreground veil of gas on the near layer, which drifts at a different parallax from the far field.
- **Detail swaps with zoom** (GalaxyLOD's continuous `ProxyAlpha` / `DeepAlpha`):
  - In system view everything is shown.
  - As the galaxy overview comes in, everything dims as before, and the band eases back to 55%.
  - In the deep view the band fades to nothing, because you are outside the disc you are looking at. Distant galaxies stay near full brightness, because they are now the sky. The near stars thin out a further 50%.
- New layers roll from their own random stream (`Seed ^ 0x5bd1e995`), so the nebula hues, clouds and galaxies of a given seed are unchanged.
- The sky rebuilds, debounced by 0.5 s, when `backgroundDetail` or `shaderComplexity` changes. A PerfProbe section, **`SpaceBackground.LateUpdate`**, is new.
- **Cost at Low:** two star meshes (2 draw calls, ~330 stars), a 256² nebula, 4 galaxies, 3 clouds and a 256×64 band.

## 5. Settings UI

Settings → Graphics now starts with **QUALITY**:
- a row of four preset buttons, with the current one lit
- a one-line description of the preset (or "Custom")
- **Show advanced settings**, which opens one control per dial. Each has a readout in words (Glow/Limb/Full, Off/2x/4x/8x, x1.00 …) and a tooltip. The last controls are the RENDERER group: MSAA, render scale, shadow distance and a Bloom toggle.

Every control writes through `SetPreset` / `SetDials`. The rest of the Graphics tab is unchanged. The globe and belt dials apply as worlds are redrawn, which is up to their owners.

## 6. Files

New:
- `Systems/LodBand.cs`
- `Systems/GraphicsRuntime.cs`
- `Visual/SpaceShaders.cs` (shader lookup: Resources first, then Shader.Find, then null with the old look kept; the baked limb-profile and hole-glow textures; `Billboard`)
- `Visual/StarLod.cs` (StarLod + BlackHoleLod)
- `Visual/AtmosphereLod.cs`
- `Resources/Shaders/StarSurface.shader`
- `Resources/Shaders/StarCorona.shader`
- `Resources/Shaders/Starfield.shader`

Changed:
- `Systems/GraphicsQuality.cs` (renderer dials and helpers)
- `UI/SettingsWindow.cs`
- `UI/GameBootstrap.cs` (one line)
- `Visual/PostFxController.cs`
- `Visual/PlanetAppearance.cs` (one call at the end of `AddAtmosphere`, nothing else)
- `Visual/SystemVisualizer.cs` (two Attach calls)
- `Visual/SpaceBackground.cs`
- `Visual/ShipMarkers.cs` (one line)
- `Visual/GalaxyLOD.cs` (`Blend`)
- `Visual/ShipLOD.cs` (comment)
- `Visual/ExplosionRenderer.cs` (counts through `Particles`)
- `Resources/Shaders/PlanetAtmosphere.shader`

## 7. What remains

- **Belt/ring debris LOD**, which the rings agent owns. They read `beltDensity` and should use `LodBand.Size` / `Ramp` / an `IClient` for their rock clusters.
- **Planet mesh LOD and surface grid LOD**, which the lead owns. `sphereSegments` and `surfaceGridDetail` are in place. A globe can become a client and swap meshes on `LodBand.Size`.
- **Cloud shell:** done 2026-12-18 (`CloudLod`, see `docs/performance-2026-12-18.md`). The shell is hidden below about 3 px, and its map is built lazily on a worker thread. Cloud shadows at `atmosphereQuality` 2 are still not built.
- **BodyFog's FogRim shell** has no far stand-in. It is one sphere per unidentified world, which is cheap, but it could get the same glow treatment.
- **ZoomFieldRenderer** still uses its own NearRatio/FarRatio. Its fade is a look, not a detail budget, so it was left alone.
- **Particles:** ExplosionRenderer's spark and chunk counts follow the dial, and since 2026-12-18 so does the hull damage smoke, venting and sparks (`ShipCombatFx`: the interval is divided by the dial, floored at 0.4, so Medium is unchanged). GenesisFx dust (the cinematic's look) still does not.

## 7b. Clouds and particles follow the preset (2026-12-18)

Raptok: "Graphics settings (clouds/particles follow quality): implement" (`docs/decisions-2026-12-18b.md`, Ideas list).

- **Clouds dial** (`clouds`, Settings → Graphics → Advanced → **Clouds**: Off / Light / Standard / Full). Medium is
  Standard, which is exactly the old 384 × 192 map on a 96-segment shell. Low is Light: a quarter of the texels
  (a quarter of the ~2 M Perlin lookups per world) and a 48-segment shell. High and Ultra are Full. Off hides
  every cloud shell on the map (previews in the Inspector and menus keep theirs).
  **Live:** on `GraphicsQuality.Changed` each `CloudLod` swaps its shell mesh at once and builds the new map on the
  worker thread while the old map stays on screen, so a change never blinks the clouds. A Custom set saved
  before the dial existed reads 0 and gets Medium's value (`FillMissing`). The map size is part of `CloudKey`,
  so a kept map is never reused at the wrong size.
- **Combat effects follow the preset.** The "Combat effects" button (`CombatFx`) has a new default, **Auto**, which
  follows the particles dial: below 0.7 → Low (the Low preset), below 1.0 → Medium, 1.0 and up → High (Medium,
  High and Ultra, so a Medium player sees what the old default, High, drew). Every budget behind it follows:
  beams drawn at once, race extras, turret animation, fires, flying debris, breaking hulls, combat voices and
  audio loops, SpaceFx quads/scars/arcs/pods, and ConstructionFx sites/particles. A level picked by hand before
  is kept; the button now cycles Auto → High → Medium → Low → Auto, and reads e.g. "Combat effects: Auto (Low)".
- **Planet View building effects** (`UI/SurfaceFx`): smoke, steam, sparks, twinkles and water flow emit at the
  particles dial's rate (interval ÷ max(0.4, dial)) and the live-particle cap is 260 × the dial (at least 60).
- **Already following the dials before this:** ExplosionRenderer, SpaceFx counts and rates, ShipCombatFx hull
  damage, DebrisRenderer (belt density and LOD distance, rebuilt on change), BeltSpeckle, ProjectileRenderer.
- **Low now stacks two cuts on hull damage smoke** (Combat effects Low's breach rate 0.4 × particles 0.4), so a
  burning hull on Low puffs about a sixth as often as on Medium. If damage reads too faintly on Low, raise
  `CombatFx.BreachRate`'s Low value.
- **Check in Unity:** switch Low → Medium → High with a cloudy world on screen: the shell must not blink and
  the cloud detail should change within a second. Settings → Ships should read "Combat effects: Auto (Low)" on
  Low and "Auto (High)" on Medium. A battle on Low should draw visibly fewer beams, sparks and debris.
- **MenuBackdrop** (title screen) and the deep-view spiral (`GalaxySpiralVisual`) are untouched.
- **Ultra** does not supersample (render scale stays 1). The Advanced slider allows up to 1.5.

## 8. Check in Unity

The checklist is in TEST-PLAN.md → "20. LOD and graphics quality".
