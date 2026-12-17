# Rings, belts and scale (sphere-surface spec, stage 3)

**Status:** built 2026-12-17 on branch `worktree-agent-a9bf2983ee78237e8`, compiled offline (Unity's Roslyn against
the project's references, 0 errors). **Not yet run in Unity**: see TEST-PLAN.md §21.

**Spec:** `docs/sphere-surface-spec.md` §2 and §10 item 3: "realistic solar system scale updates (planet/moon
sizes, distances) plus variable planetary belts/rings sized for in-belt combat".

**Decisions used** (`docs/sphere-surface-questions.md`. The answers in that file are shifted down one question,
so each one sits under the next question's text. Read them by topic.)

- Rings on about 70% of gas giants, 35% of ice giants and 5% of rocky planets. Keep the star belts as well.
- In combat, rocks block shots and ships steer around them (decision (b)).
- Travel times stay the same: **no orbit distance moves**. If more room is needed, compress sizes, not distances.
- True relative sizes between bodies, with distances compressed.

---

## 1. What was built

| Piece | File | What it does |
|---|---|---|
| Ring data | `Data/PlanetRing.cs` | Inner and outer edge (in planet radii), density, tilt and node, colour, seed and style (faint / Saturn / wide). `Profile(u)` gives the banding, the gaps and the soft edges. `DebrisHash` is the one integer hash every ring, belt and rock is built from. |
| Ring rules | `Generation/RingRules.cs` | `Roll` decides who gets a ring and its size, deterministically from the body. `Fit` trims each ring into the room the layout already leaves. `DensityAt` is ring material at a world radius, including the **moon gaps**. Also the dock lane, the belt band widths and the belt banding. |
| Rock field | `Systems/RockField.cs` | Every ring and star belt as a zone with its own frame (centre, tilt, slow spin). Rocks per cell come from the hash. Provides `Blocks(from, to, out hit)` and `Nearest(pos, within, out away, out surface)`. No colliders and nothing stored. |
| Far view | `Visual/RingVisual.cs` + `Resources/Shaders/PlanetRing.shader` | A flat annulus with a 256×1 strip baked from `DensityAt`. It is lit by the star, the planet's shadow falls across it, and it casts **no** shadow (no ShadowCaster pass, renderer shadows off). It is its own GameObject, so it does not inherit the planet's spin or scale. |
| Near view | `Visual/DebrisRenderer.cs` | The 3D rocks in a window around the camera, drawn with `Graphics.RenderMeshInstanced` using 4 procedural rock meshes. They grow in at the edge of the window while the shader fades the sheet out, so nothing pops. |
| Saves | `SaveLoad/SaveData.cs`, `GameStateSerializer.cs` | `BodyDTO.hasRing` + `ring*` fields. Old saves read `hasRing = false`, so they load ringless. On load `RingRules.FitAll` trims rings to the current sizes. |
| Generation | `SolarSystemGenerator.cs`, `GalaxyGenerator.cs` | `RingRules.RollSystem` runs after `OrbitSafety.EnforceSystem` (orbits final). The home system is rolled again after the cradle is re-made. |
| Combat | `CombatManager.FireOne`, `ProjectileRenderer` | A beam or unguided round whose line meets a cover rock is fired **at the rock with no target**. It cannot hit, it reports a miss, and it glints on the stone. Guided rounds are not blocked. |
| Pilots | `CombatFlight.AvoidRocks` | Within 1.1 u of a cover rock's surface, the pilot gets a velocity away from it, up to 0.9 × top speed. A goal parked inside a rock is pushed out. |
| Sizes | `MassRules.GasGiantDiameterScale` 1 → **1.7**; `MassRules.MoonMaxOfHost` 0.3, applied in `OrbitSafety.Scale` | Gas giants clearly bigger. A moon is never drawn wider than 0.3 of its host. |
| Zoom field | `ZoomField.cs` | A planet's field holds its ring (outer edge × 1.06). The floor of 5 planet radii is capped at surface + 8 u, so the bigger giants' fields don't overlap their neighbours'. |
| Tool | `tools/ring-scale-check.mjs` | Node port of the layout, the ring roll and the fit. It produced every distribution below. |

Hooks: `GameBootstrap` creates `DebrisRenderer`. `SystemVisualizer.RenderSystem` calls `RingVisual.AttachAll`.
`BeginGalaxy`, `TerraformManager` (orbit migration) and `DevReset.FitOrbitsToStar` call `RockField.MarkDirty`, and
the last two also call `RingRules.Fit`.

**Shared quality dials** (`Systems/GraphicsQuality.cs`, owned by the LOD session):

- `beltDensity` scales the dust-rock count and the instance budget.
- `lodDistance` scales the rock window.

`DebrisRenderer` reads both every frame and subscribes to `GraphicsQuality.Changed`. *GraphicsQuality.cs is not
committed on this branch*: it was uncommitted work in the main checkout when this was built, and the branch only
compiles next to it.

---

## 2. The numbers

### 2.1 What combat needs (read from the code)

| Quantity | Value | Source |
|---|---|---|
| Hull length | 0.16 to ~0.4 u | `CombatAudio.ReportEngine` size classes |
| Hit radius of a round | 0.45 to 0.70 u | `Weaponry` |
| Weapon ranges | 9 (PD) / 18 to 30 (guns, beams) / 40 to 52 (missiles, torpedoes) | `Weaponry` |
| Where guns actually hit (75%) | ~12 u for a pulse laser, 15 at 70% | `CombatSpace.AccurateRange` |
| Contact scan | 46 u (62 for ambushers) | `CombatFlight.ContactMax` |
| Docked hulls | 0.8 to 2.0 u off the planet's surface | `CombatSpace.RestPos` |
| Vertical spread in a fight | ±1.6 u around the station | `CombatFlight.MaxAlt` |

So a fight around a world fills a disc about **12 to 15 u in radius** around the planet, and a few units thick. A
ring that holds a fight therefore needs an outer edge of about 15 to 25 u, and a slab a couple of units thick.

### 2.2 Planet sizes (step 5)

Rendered diameter = 1.24 × ∛mass (planets) or 0.44 × ∛mass (moons). Giants are multiplied by `GasGiantDiameterScale`.

| Body | Before (u) | Now (u) | × Earth now | Real × Earth |
|---|---|---|---|---|
| Earth (mass 1) | 1.24 | 1.24 | 1 | 1 |
| Super-Earth (4) | 1.97 | 1.97 | 1.6 | — |
| Ice giant (10) | 2.67 | **4.54** | 3.7 | Neptune 3.9 |
| Mid giant (25) | 3.63 | **6.16** | 5.0 | Saturn 9.4 |
| Big giant (40) | 4.24 | **7.21** | 5.8 | Jupiter 11.2 |
| Moon 0.25 of an Earth-mass host | 0.28 | 0.28 | 0.22 of host | Moon 0.27 |
| Moon 1.5 of a giant | 0.50 | 0.50 | 0.08 of host | Titan 0.044 |

- Ice giants are now true to scale.
- Saturn- and Jupiter-class giants are compressed to about **half** true size. That is the "compress sizes rather
  than stretch distances" decision: at true size, a giant plus its moons would no longer fit the existing orbital
  lanes.
- Moons were already realistic relative to their planets: the biggest legal moon of a terrestrial world is about
  0.22 of its diameter. `MoonMaxOfHost` (0.3) is a guard for edited bodies.

**Cost to the layout**, from `tools/ring-scale-check.mjs` with 2,000 systems per class (`--giant-scale 1` is the old
value):

| Star | Placement rings skipped per system, old → new | Layouts needing an OrbitSafety push per system, old → new |
|---|---|---|
| M | 0.56 → 0.54 | 0.33 → 0.34 |
| K | 0.24 → 0.24 | 0.12 → 0.12 |
| G | 0.06 → 0.06 | 0.077 → 0.079 |
| F and up | 0.00 | ≤ 0.01 |

- These are noise-level changes. The pushes already happened before this change; the port counts every overlap the
  backstop would fix.
- The giants live in the wide outer lanes (gaps of 30 to 60 u around a G star), so a bigger disc fits.
- The placement ladder, `StarDatabase.AU`, the habitable zone and the orbit speeds are untouched, so travel times
  are unchanged.
- **Old saves:** a giant that grew can now intersect its own innermost moon. In that case the existing load-time
  check (`OrbitSafety.Validate`, then `EnforceSystem`) re-spaces that system's moons, exactly as it did for the
  2026-10 size changes. It can move a moon, and in rare cases nudge a planet, in an old save. New games are
  unaffected.

### 2.3 Rings (steps 1 and 3)

**Roll** (planet radii; R = the rendered planet radius):

| Style | Giant / ice giant / rocky share | Inner | Outer | Density |
|---|---|---|---|---|
| Faint | 50% / 65% / 75% | 1.35 to 1.9 R | inner + 0.25 to 1.1 R | 0.12 to 0.38 |
| Saturn | 32% / 25% / 20% | 1.2 to 1.45 R | 2.6 to 4.4 R | 0.55 to 0.9 |
| Wide | 18% / 10% / 5% | 1.25 to 1.5 R | 4.5 to 8 R | 0.65 to 1.0 |

- **Tilt:** 1.5 to 10° (biased low), with a 15% chance of 14 to 28°.
- **Ice giant:** the blue `GasGiantPalette` variants (Methane, Cobalt).
- **Colour:** icy tan for ordinary giants, rust for Ember giants, dark grey-blue for ice giants (Uranian), dusty
  grey for rocky worlds.
- **Determinism:** from `body.id` and the body's natural terrain seed through `DebrisHash`. The shared
  `UnityEngine.Random` stream is never touched, so no other roll in the system changes.

**Fit, which never moves an orbit.** A ring is *not* added to OrbitSafety's band (`SystemReach`), so it cannot
push anything. Instead its outer edge is capped at

`reach + share × max(0, gap − LaneGap)`

on both sides, where:

- `gap` is the free space between this planet's band and the neighbouring band (or the star);
- `share` is 0.5 if the neighbour has debris of its own (a ring or a belt), and 0.8 otherwise.

A ring left narrower than 0.15 R is dropped. Two ringed neighbours can never overlap, and a ring never reaches a
neighbour's moons.

**Moons.** A ring may extend past moon orbits, as Saturn's do. Each moon clears a gap of `a(1−e) − disc − 0.35` to
`a(1+e) + disc + 0.35`, with soft edges. The gap applies to the texture and the rocks alike, so nothing is ever
placed on a moon's path.

**Dock lane.** No 3D rocks within surface + 1.6 to 2.3 u, where docked hulls sit (`RingRules.DockLane*`). The flat
sheet still covers that band and is not faded out there.

**Result** (2,000 systems per class, G star shown; the other classes are within a few percent):

- **Incidence:** gas giants 65 to 72%, ice giants 33 to 36%, rocky 3 to 5% (a few rocky rings are dropped for lack
  of room around dim stars).
- **Fitted sizes, all classes:**

| Style | Width p50 / p90 / max (u) | Outer edge p50 / p90 (u) | Trimmed by room |
|---|---|---|---|
| Faint | 1.6 / 3.0 / 3.8 | 6.4 / 8.2 | 1% |
| Saturn | 5.9 / 8.7 / 10.6 | 9.8 / 12.9 | 7% |
| **Wide** | **13.1 / 19.0 / 23.0** | **17.2 / 23.3** | 17% |

- **Wide rings are the combat rings.** A median one runs from about 4 u to 17 u from the planet, 13 u wide and
  about 107 u around at mid-radius. A fleet fighting at its 12 to 15 u accurate range around the planet is inside
  the debris for most of its manoeuvring.
- **Saturn-like rings** put the inner half of a fight in debris.
- **Faint rings** are scenery, though their rocks still exist.

### 2.4 Rocks, cover and spacing (step 4)

| Setting | Value |
|---|---|
| Cell size | 3 u |
| Cover rocks | 3 candidates a cell, kept with probability density × 1.2 / 3; radius 0.22 to 0.82 u (bigger than a hull) |
| Dust | 9 × `beltDensity` candidates a cell, kept with probability = density; radius 0.03 to 0.18 u; drawn only |
| Slab half-thickness | ring: clamp(0.08 × width, 0.6, 2.0) u; belt: clamp(0.08 × width, 0.8, 2.5) u |
| Blocking | a round is stopped if it passes within 0.85 × a cover rock's radius; hits within 0.4 u of the muzzle are ignored |

Cover rocks never depend on the graphics settings: what can hide you never depends on someone's GPU.

**Spacing and cover**, measured with a Monte Carlo of the same hash: shots of length L that start and end inside a
uniform slab.

| Density | Cover rocks per 100 u² | Typical spacing | Blocked, half-thickness 1.0 (L 8 / 12 / 20) | Blocked, half-thickness 1.5 (L 8 / 12 / 20) |
|---|---|---|---|---|
| 0.3 | 3.7 | 2.6 u | 8% / 12% / 20% | 6% / 9% / 15% |
| 0.6 | 8.0 | 1.8 u | 16% / 22% / 36% | 11% / 16% / 26% |
| 1.0 | 13.7 | 1.4 u | 25% / 36% / 51% | 18% / 27% / 38% |

- **Clearance for ships:** typical rock spacing is 1.4 to 2.6 u between centres for hulls of 0.2 to 0.4 u. Pilots
  get 1.1 u of clearance, so there is room to fly between them.
- **Effect on combat:** a fight deep in a dense wide ring loses roughly a quarter to a third of its unguided fire
  to cover. A thin ring costs about a tenth. Missiles and torpedoes are unaffected, which gives ring fights a
  reason to bring them.

**Cost**

- `Blocks` is run once per unguided shot. It reaches only zones whose bounding sphere the line touches, and only
  the cells within a rock radius of the line: about 15 to 25 cells × 3 candidates for a 15 u shot, all integer
  hashing.
- `Nearest` is run once or twice per pilot per frame, over at most 9 cells.
- Both are measured by **PerfProbe** sections `RockField.Blocks`, `RockField.Nearest` and `RockField.Frame`. Calls
  and cells per second are in `RockField.BlocksPerSecond`, `BlockedPerSecond`, `NearestPerSecond` and
  `CellsPerSecond`.
- Drawing is measured by `DebrisRenderer.LateUpdate`, with the rock count in `DebrisRenderer.LastDrawn`.

**Rock window by quality preset** (window = 18 × `lodDistance`; dust candidates = 9 × `beltDensity`; instance cap =
6000 × clamp(`beltDensity`, 0.3, 2)):

| Preset | Window (u) | Dust candidates per cell | Instance cap |
|---|---|---|---|
| Low | 10.8 | 4 | 2,400 |
| Medium | 18 | 9 | 6,000 |
| High | 25.2 | 14 | 9,000 |
| Ultra | 36 | 20 | 12,000 |

The flat sheet fades out between 0.35 and 0.85 × the window. The rocks grow from 0 at the window's edge to full
size at 0.7 × the window.

### 2.5 Star belts

- **Band width:** each asteroid lane gets a debris band of half-width `min(room, 0.06 × radius + 1.5)`, between 0.6
  and 12 u. Room is shared with neighbours the same way rings share it. Medians are 4.3 u (M) to 12 u (A and
  brighter).
- **Motion:** the band turns with the belt's own asteroids (its angle is read from the first member's transform),
  so the debris holds formation around them.
- **Look:** the far dust band is faint (opacity 0.28), because the asteroids and the orbit line already mark the
  lane. Close up, its rocks and cover work exactly as a ring's do.

---

## 3. What remains

1. **Run it in Unity** (TEST-PLAN §21).
   - Nothing here has been seen on screen.
   - Most likely to need a tweak: the ring shader's brightness, and the rock material colour (URP Lit `_BaseColor`
     through a property block).
   - Also check whether `RenderParams.worldBounds` is generous enough at grazing camera angles.
2. **Ring shadow on the planet.** The ring casts nothing, so Saturn's ring shadow on its globe is missing. Doing it
   properly means a term in the planet shader (ray from the surface point toward the sun, against the ring plane,
   sample the strip). That belongs to the lead's globe shader, so it is not done here.
3. **Ships travelling (not fighting) pass through rocks.** Only pilots in a fight avoid them. Docked hulls are safe
   (dock lane). Avoidance for transit would belong in `UnitModelRenderer`'s flying.
4. **Collision damage** (decision (c)) was not asked for and not done.
5. **Ice giants are a palette, not a class.** "Ice giant" means the blue `GasGiantPalette` variants. If a real
   ice-giant class is added (by mass or distance), change `RingRules.IsIceGiant`.
6. **The rocky-ring docking overlap.** A rocky world's ring (1.35 to 2.9 R, so 0.8 to 1.8 u) sits entirely inside
   its dock lane. It is drawn as a sheet only, never as rocks. That is intended.
7. **True-ratio distances (follow-up, not done; travel times were kept).** To go to true ratios:
   - Multiply `StarDatabase.AU` (40 u). For fully true ratios Earth would sit about 11,700 Earth-widths out:
     1.24 × 11,700 ≈ 14,500 u instead of 40, a factor of about **360**. That is unplayable, which is why the
     decision compressed distances, so a realistic target is a factor of 2 to 3.
   - Scale `OrbitalMechanics.AngularSpeedDeg` (or ship speeds and `FtlRules`) by the same factor to keep travel
     times.
   - Scale `SystemPresence.DetectionRadius`, `GalaxyLOD.SystemReach` swap heights and the camera's far clip and zoom
     limits, which all key off orbit radii.
   - Habitable zones follow automatically: everything is in multiples of `ReferenceDistance`.
   - Rings and belts would then be limited only by their roll, not by `RingRules.Fit`. The wide class could go to
     Saturn's true E-ring extent (~8 R).
   - The cheapest intermediate step is ×2 on AU with ×2 orbit speed, which roughly doubles every lane gap and so
     the room for rings.
8. **Dev tools.** There is no UI to add, remove or edit a ring. `PlanetRing` is a plain serialisable class, so an
   OrbitControlPanel section (style, inner, outer, density, tilt, seed then `Invalidate()`) would be about 40 lines.
   For A/B tests there are two static switches: `RockField.Enabled` (cover and steering) and
   `DebrisRenderer.Enabled` (rocks drawn).
