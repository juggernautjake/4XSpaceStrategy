# 🛠️ Codebase Guide — 4X Space Strategy

A per-file, per-function map of the whole game so you can find and change anything fast.
Grouped by folder under `Assets/Scripts/`. **Bold** = the important entry points.

> Architecture in one paragraph: A **data model** (bodies, tiles, ores, stars, species) is produced
> by the **generators**, made physical by the **visual** layer, and edited/inspected through a
> **runtime-built UI** that self-assembles via `GameBootstrap` (no Inspector wiring needed for the
> new features). `SystemContext` is the global handle to the current system; `SpeciesManager`,
> `ResearchManager` and `SaveSystem` hold cross-cutting state.

---

## Data (`Assets/Scripts/Data/`)

### CelestialTypes.cs
Enums: `CelestialBodyType` (Asteroid, Moon, RockyPlanet, IcePlanet, VolcanicPlanet, GasGiant,
BarrenPlanet, OceanPlanet), `StarType` (G,F,K,M,A,B,O), `ResourceType` (Metal, Energy, Water).

### TerrainTypes.cs
Enum `TerrainType` — ~40 biomes (core + temperate + cold + hot + volcanic + exotic). Every value
must have a colour in `TerrainColorMap`. Append-only (saves store the number). **`MoltenRock`**
(2026-12-10, last) is a COVER like a sea: pooled melt over the rock in `ground` — see PlanetTerrainGenerator.

### CelestialBody.cs
The core runtime model for a planet/moon/star-body.
- Fields: `id, name, type, resources, **mass**, surfaceSize, surface`, `moons`, terrain identity
  (`terrainSeed, continentFrequency`), `pointsOfInterest`, orbit params
  (`orbitRadius, orbitSpeed, orbitPhase, orbitDirection, inclination, eccentricity, verticalOffset,
  spinSpeed, rotationDirection, beltId, showRing`), habitability
  (`distanceFromStar, habitability, isHabitable`), and non-serialized `visualObject`, `parentBody`.
- **`mass` is in EARTHS** (default 1) and is the thing everything else derives from: grid size, visual
  size, atmosphere ceiling, tectonics odds, size class.
- **`spinSpeed` is a RATE and is always positive**; `rotationDirection` carries prograde/retrograde
  separately, because the dynamo that gives a world its magnetic field cares how fast the core is
  stirred and not which way. A signed spin would have made "turns backwards" and "has no magnetosphere"
  the same fact.
- **`beltId`** — which asteroid belt this body shares an orbital lane with, 0 for none. See `OrbitSafety`.
- `CelestialBody(type)` — ctor, sets defaults.

### PlanetRing.cs  *(a planet's ring, 2026-12-17 — docs/rings-and-scale.md)*
`CelestialBody.ring` (null = none; `showRing` is the ORBIT LINE, unrelated). Inner/outer in PLANET RADII, density,
tilt + node, colour, seed, style (Faint / Saturn / Wide). `Profile(u)` = banding + gaps + soft edges, `Tint(u)`.
`DebrisHash` — the one integer hash for rings, belts and every rock (ported in `tools/ring-scale-check.mjs`).
Saved as `BodyDTO.hasRing` + `ring*` (old saves: no ring).

### TerrainTile.cs  *(note: lives in Scripts root — see below)*
One surface cell. Beyond `type / occupied / ore / oreRichness / shade` it now carries:
- **`ground`** — the biome UNDER any water, sea ice, snow or glacier. Those are COVERS, not biomes:
  elevation is decided by geology alone and no terraforming moves it, so draining a sea really would
  uncover exactly this. `HasCover` is `ground != type`, and the tile readout says "Ocean over Steppe".
- **`elevation`** — the ground's own height, 0..1. Stored rather than re-derived because the hover
  readout wants it every frame and re-deriving means re-running the whole noise field for one cell.

### OreTypes.cs
Enum `OreType` (None + 14 ores from Ferralite → Xenocryst).

### OreDatabase.cs
- `class OreInfo` — one ore's data (name, tier, value, description, uses, refining, researchCost, color).
- **`OreDatabase.Get(type)`** — returns the `OreInfo` (builds the DB lazily).
- **`OreDatabase.All()`** — enumerates all ores (skips None).
- `Build()` — defines all 14 ores.

### PointOfInterest.cs
- Enum `POIType` (AncientRuins, Settlement, SpecialResource, Mystery).
- `class PointOfInterest` — type, normalized `u,v`, title/description, `explored`, `relatedOre`,
  mystery `revealTitle/revealText`.
- **`HoverText()`** — tooltip string; hides mystery details until explored.

### StarData.cs
- `class StarData` — `temperatureK, luminosity, lightIntensity, color, visualScale`,
  `hasHabitableZone, hzInner, hzOuter`; helpers `HzCenter`, `HzWidth`.
- **`StarDatabase.Get(type)`** — builds a `StarData` from spectral class; computes light + base
  habitable zone; O/B stars get no zone.
- **`AU = 40`** maps astronomical units → game units, and it is the number the whole layout hangs off.
  It was 14, which made a Sun-like star's rendered radius 0.21 AU against the real Sun's 0.005 — so
  `OrbitSafety`'s clearance swallowed the entire inner system and no planet could physically orbit
  inside the habitable zone. That is the "green habitable zone is far too close to the star" report,
  and its root cause was the ruler rather than the zone. See the header in the file.
- Star render size is `baseScale * 4` (was `* 2`), and `RefScale` doubled with it so every density
  readout in the Dev editor keeps meaning what it meant.

### Habitability.cs  *(species-aware)*
- **`GetZone(star, species, out inner, out outer)`** — ONE RULE for every species and star (2026-10-11):
  the orbits where a world of the species' OWN kind (its cradle's type and air — `CradleAtmospheres` —
  plus a volcanic homeworld's venting, `PlanetTemperature.HomeworldVentingC`) sits within
  `ZoneTolerance` × Rate's temperature width of `IdealCelsius`. Found by inverting
  `InsolationRules.KelvinAt` (`ZoneRel`), so it is the same interval in multiples of R around every star:
  Pyrothians ~0.53-0.99R (ring 3), Sylvans 0.85-1.21, Terrans 0.89-1.10, Aquarii 0.90-1.15 (ring 4),
  Cryithn 0.91-1.55 (ring 5). It used to be the star's band shifted ±25% by idealTemp — positional, no
  temperature in it, so a Terran band reached ring 5 (−20 °C) and no Pyrothian band held 360 °C.
  `tools/habitability-audit.mjs` tabulates every species × star class, before and after.
- **`CradleZone`** — where a cradle / second starting option may orbit: `GetZone`, intersected with the
  star's band for liquid-water life. **`InCradleZone`** is what `WorldConsistency` checks options against.
- **`InZone(star, species, distance)`** — is a body physically inside that band.
- **`Rate(star, species, body)`** — 0..100 from the world AS IT IS (2026-10-04): average °C against the
  species' `IdealCelsius` (smooth falloff, width from tolerance), air (`AtmosphereSuitability`), liquid
  water (if `NeedsWater`), a biosphere (if `NeedsBiosphere`), gravity, and body-type affinity as a modest
  weight. It used to be orbital position × affinity, which let a 500 °C airless world outrate a living one.
  The `(star, species, type, distance)` overload is the old positional what-if, kept for `IsHabitable`.
- **`PlacementZone`** — overlap of the species' band and the star's physical band, for placing homeworlds
  and the guaranteed habitable world so they always sit inside the green ring.
- **The drawn green band is the STAR'S liquid-water band** (`star.hzInner/hzOuter`, `StarDatabase.ApplyZone`),
  not a species' band. Multi-star systems take it from their HOTTEST sun (`StarDatabase.Recombine`), and
  star physics are saved (`StarPhysicsDTO`) so a reload no longer re-rolls the star and moves the zone.
- `Label(rating, inZone)` — "Habitable/Marginal/Hostile/Uninhabitable".
- **`ScoreColor(rating)` / `ScoreColorHex(rating)`** — red→yellow→green gradient for the score number.

### Species.cs
- `class Species` — name, signature, description, **biology/habitat/strengths/weaknesses**,
  attributes (`iq, longevity, fertility, durability, adaptability`), `idealTemp`, `tolerance`,
  per-body-type `Affinity`. `AttributeLine()` formats the stats.
- **`SpeciesDatabase.All` / `Get(index)`** — the 5 species (Terrans, Aquarii, Pyrothians, Cryithn, Sylvans).
- **`waterNeed`** (2026-12-09, Terrans 1, everyone else 0) — the species DRINKS from the empire's water stockpile
  (× `DesignBalance.waterPerPop` per population unit per day) and must found cities near water. See WaterSupply.cs.
- **`aquatic`** (2026-10-11, Aquarii only) — the species builds on water: `SurfaceBuildManager.WaterAllowed` lets
  every class flagged `SurfaceBuildingInfo.aquaticWater` (capitol, housing and grown settlements, depots, labs,
  factory/refinery, spaceport/shipyard, grid relays/banks/reactors, steam turbine, geothermal, farm) stand on water
  tiles; `SurfaceIndex` reads open water as Fertile for them (kelp beds, `KelpFertile`). Mines, combustion,
  solar, wind and hydro still need land, and every other species still needs dry ground. The builder is always
  `SpeciesManager.Current` (only the player places structures); `SpeciesManager.Select` invalidates the index
  caches. Their cradle is a true ocean world (`GalaxyGenerator.SettleOceanCradle`: water level 0.86-0.93, the
  baked map 85%+ sea with a few percent of islands for the mines), named "ocean world" by `WorldClassifier`
  (the Ocean class is "ocean world" from 85%, its physics line) and explained by `WorldExplanation.AquaticNote`.
  Placement says so: card note, cursor/confirm "Underwater · Aquarii can build on water", and a sea-blue wash
  on art standing on water (`PlanetViewWindow.AddBuildingArt`).
- **Race identity (2026-12-14, "techs and mechanics fit each race; differentiate the visuals")** — audit result:
  every civ tech (TechContentSpecies), species-unique building and species ship block was traced to a reader and
  works; the attributes are all read (iq → EmpireTech level 11, fertility → birth rate, longevity → Population,
  durability / adaptability → Carrying). Gaps fixed: (1) only the Sylvans had a SpeciesEconomy profile, so the
  other four produced identically — **`Systems/RaceWays.cs`** adds small profiles (output multipliers, a few
  names and description blurbs; numbers in DesignBalance "The other four races' ways"): Terrans Science ×1.10 and
  water works ×1.25; Aquarii farms (Kelp Beds) ×1.20, Hydro ×1.25, mines ×0.85; Pyrothians mines ×1.20,
  Geothermal ×1.25, Combustion ×1.15, Hydro ×0.75; Cryithn mines ×1.15, Science ×1.05, Solar ×0.75, Geothermal
  ×0.85. Rivals get their race's numbers (OfWorld). (2) The Sylvans had 7 civ techs: **SY_CHLORO Chloroplast
  Lattices** (Leaf Arrays +20%). (3) Aquarii codex said "short-lived" at longevity 5 — text fixed. (4)
  `SurfaceBuildingInfo.description` cached its blurb across species switches — now keyed on the blurb too.
  `SpeciesEconomy.TraitLine(species)` lists a race's leanings; the codex (SpeciesWindow) shows it plus a "Look:"
  line, a race-coloured edge and band on every card.
- **Race resources (2026-12-14)** — which ground, ores and worlds each race values, the live ground yield,
  ore study costs, rival colonisation scoring and the UI tags: see "Race resources" under Systems (RaceResources.cs).
- **`Data/Index2.cs`** (2026-12-14, Master Outline §7 "Index 2.0") — every ground index read as a MULTIPLIER
  ×0.75–×1.25 in 0.05 steps, ×1.00 = base output. `SurfaceIndex.Get` still gives the 0..1 score (world
  generation is unchanged). `Index2.Mult(kind, score)` maps the index's floor..1 linearly onto ×0.75..×1.25 and
  snaps it (a footprint averages its scores first, then snaps). `BaseYield` = the middle of the old usable band
  (Mineral 0.85, Solar 0.60, the rest 0.70) × `DesignBalance.index2YieldScale`, so mid-band ground makes what it
  always did. `PlacedBuilding.OutputMult` uses `Index2.SitingYield(index, efficiency)`. `efficiency` still stores
  the footprint's average score, so the save format is unchanged. `Exists(b, k)` (Present and best ≥ floor) is the
  one "does this world have this index" test: IndexIconBar.Has, `SurfaceBuildManager.CanPlaceType` (an absent
  index's buildings come off the menu, with `AbsentText`) and `Reread`, where a lost index produces 0.
  Re-checked against terraforming: `SurfaceIndex.InvalidateStats` → `MarkDirty`, and a world stamp (air,
  biosphere, lock, modifiers, surface) → `Recheck(b)`, run from ColonyManager's 1 s step for every world (3 s per
  world, one world per frame). UI helpers: `Format` ("×1.15"), `ColorOf`/`HexOf` (white at 1, greener above,
  yellow → orange → red below), `Rich`, `Label`, `Sited(p)`, `SiteText` (the placement lines: index ×, then the
  RaceResources ground as a SEPARATE line, then both multiplied; the race factor still applies at the consumers,
  never inside OutputMult). The overlay bands are the 11 steps (`SurfaceIndex.Steps/Band`). While a building is
  held, its `BestSpot` tiles (≥ `index2BestSpot`, ×1.15) are ringed green (PlanetViewWindow `bestSpotKind`). The
  Tectonic Plates view is `IndexToggles.PlatesOn/TogglePlatesSystem` + `PlanetViewWindow.PaintPlatesInto`: a
  per-plate tint, and boundaries red/blue/violet for pressure/rift/shear from `TectonicsMap.Sample`.
- **`Data/RacePalette.cs`** (2026-12-14) — THE per-race colour table: `RacePalette.For(species)` →
  `RaceColours { hull, accent, emissive, station, panel, ui, uiDim }` (no allocation; -1 = neutral). Read by
  CivShipStyle's defaults (generated hulls), OrbitalStructureVisuals (station hull + panels per race, rivals by
  `SpeciesOfFaction`), GameHUD (a 2 px race stripe under the bar, the status strip's outline and the race name in
  its colour, re-tinted on OnSpeciesChanged) and SpeciesWindow. `ui` IS `Species.color`. Cryithn UI colour moved
  from icy blue (too close to Terran blue) to ice-lilac, their ship hull icier; the Sylvan livery is bark instead
  of violet. Ship designer / model code should read this for any per-race tint rather than new literals.
- **`SpeciesManager`** — `Current`, `CurrentIndex`, event `OnSpeciesChanged`.
  - **`Select(index)`** — switch species, recompute the world, fire the event.
  - **`RecomputeWorld()`** — re-score every body's habitability for the current species + refresh the zone.

---

## Generation (`Assets/Scripts/Generation/`)

### MassRules.cs  *(the scale everything else is measured against)*
**1 Mass is 1 Earth.** Terrestrial worlds 0.6–4 to one decimal, gas giants 10–40 in multiples of five,
anything at or under 0.5 not orbiting a planet is an asteroid. `SurfaceSize = mass × 6` (so an Earth is
6, the same size class every downstream threshold was tuned against back when Earth was mass 2).
- **`SystemBudget(stars)`** — the SOLAR SYSTEM MASS allowance: **70 per solar mass**, clamped 32–280. This
  replaced the New Game menu's "average planets per system" slider entirely. A system is built by
  SPENDING it outward — planets, their moons and every asteroid out of one pot — and stops when it can
  no longer afford anything. A binary really is richer than a red dwarf, by arithmetic rather than by
  a setting.
- **`RollGasGiant / RollTerrestrial / RollAsteroid / RollMoon`**, `MoonBudget(hostMass)` (**a quarter**
  of a terrestrial's mass, a tenth of a giant's), and the `Quantize*` family.
- **`GasGiantDiameterScale`** — a giant renders at twice what the cube root alone gives it. The cube
  root is physically right and puts a mass-30 giant at only 3.1 Earth diameters, where Jupiter is
  eleven; the flat factor brings the class back to reading as a giant beside the rocky worlds.
- **`VisualDiameter`** is a CUBE root now, not a square root: mass is a volume, and the square root put a
  40-mass giant far enough across that OrbitSafety pushed every outer orbit off the screen.
- Measured distributions and per-star-class system census are recorded in the file.

### RingRules.cs  *(who gets a ring, how big, how much room — 2026-12-17)*
`Roll` (giants 70%, blue "ice" giants 35%, rocky 5%; from the body's hash, never `Random`), `RollSystem` (after
`OrbitSafety.EnforceSystem`), **`Fit`** — trims each ring into the room the layout already leaves (a share of the
free gap to each neighbour; rings are NOT in `SystemReach`, so they never move an orbit), `FitAll` on load.
`DensityAt(body, r)` = profile × density × `MoonClear` (every moon clears a gap over its whole radial excursion).
`DockClear` (no rocks in the docking orbits), `BeltHalfWidth` / `BeltDensity` / `BeltSeed` for star belts.
**`GasGiantDiameterScale` is 1.7 since 2026-12-17** (MassRules) and moons are capped at `MoonMaxOfHost` (0.3) of
their host's diameter in `OrbitSafety.Scale`.

### PlacementRings.cs  *(where a system is allowed to put things)*
Nine fixed radii per star, quoted as multiples of `StarDatabase.ReferenceDistance`, and the generator's
only decision per ring is fill it or skip it. This replaced an outward WALK, which had two failures the
ladder does not: a five-body system piled up against the star (a walk has no concept of a gap), and
whether any lane fell in the habitable zone was luck. The ladder is anchored so **rings 1–3 sit inside
the zone, 4 and 5 are in it, 6–9 are beyond** — Mercury and Venus inside, Earth and Mars within, which
is the arrangement the request asked for. Around a dim star the inner three are COMPRESSED into the
room between the star and the zone rather than the whole ladder being shifted, because shifting pushed
ring 3 into the zone and put the Earthlike world third from its sun.
- **`RingForHeat(star, radii, inner, outer, heat)`** (2026-10-10) — the ring in a range whose starlight
  band holds a wanted heat. It is how the species' cradle is placed: ring 4, the Earth ring, for a Terran,
  where its ideal climate is simply what its sun gives it (it used to go on ring 5 and be painted 45 °C
  warmer than its orbit).
- **`Radii(star, into)` / `InZone` / `HabitableRing`**. Generation-time only — nothing at runtime snaps
  to a ring, so the Dev orbit slider and terraforming's orbit-moving are unaffected.

### GasGiantStorms.cs  *(the Great Red Spot)*
0–3 storm cells per giant, deterministic from the body's seed, snapped to the centre of a `Storm` belt
(only belts actually on the disc, offset by the band-edge jitter's mean so the spot is centred in the
belt as drawn). **A storm is a swelling of its belt, not a shape cut into it** (2026-10-04, replacing a
pointed lens in a pale collar that read as a football with a clean slice round it). `Swell(spot, u, v)`
returns how far to move the latitude the band test reads: inside the oval the belt's half-height is
stretched to the storm's, and the first `FlowReach` × swell of ground outside is eased back so the pale
zones and next belts bow around it. The storm's edge is the belt's own edge, so it is as ragged as every
band edge (`MoistJitter`), and the belt flows into it through rounded shoulders. Great-Red-Spot
proportions (aspect 1.3–1.7), a slight lean (`SkewMax`), radius clamped so the oval never crosses the
equator or a pole.
- **`Spots(b, out spots)` / `Swell` / `BeltHalfHeight` / `Invalidate`**. `tools/gas-giant-check.mjs` draws
  twelve and asserts every storm's centre is storm and every storm out-swells its belt.

### GenProfiler.cs  *(which part of generation ate the frame)*
`Watch(label, iterator)` times every unyielded span in a generation coroutine and logs any over 50 ms;
`Section(label, work)` brackets straight-line work. Added for a reported 84-second single frame that
the loading screen could report the total of but not attribute.

### RotationRules.cs  *(rotation, and the magnetic field it drives)*
A magnetic field is a CONSEQUENCE of spin now, not a coin flip: **`GeneratesField(type, mass, spin)`**
gates on `MagneticFieldSpin` (12°/s). `Roll` draws from two populations — spun-up and tidally braked —
weighted by mass, so bigger worlds still usually have fields but you can see why. `RotationPeriodDays`,
`Describe`. **Spin direction FOLLOWS the orbit** ("prograde orbit, prograde rotation"): the generator sets
`rotationDirection = orbitDirection` once the orbit is rolled, for planets, belt rocks, moons (whose
"prograde" is their host's spin), the guaranteed world and the cradle. `RollDirection` survives only as
the pipeline's placeholder before an orbit exists. And `OrbitController` now NEGATES the spin it applies:
the orbit advances counter-clockwise from above, but a positive `Rotate` about +Y in left-handed Unity is
clockwise, so every world used to turn against its own orbit.

### InsolationRules.cs  *(how hot a world is because of where it orbits)*
The distance→heat law, **anchored on the habitable zone**. Inside the zone (`StarDatabase.HzInnerRel`
0.80 .. `HzOuterRel` 1.55 — one pair of constants now, shared by the green rings, `WorldClassifier`'s
bands, `AtmosphereRules`' inner-orbit cut and this) it is the plain T ∝ d^-½ law, unchanged. Inside the
inner edge it is a **runaway greenhouse**: the gradient times `RunawayGain` with a floor of `InnerFloorC`
(120 °C, over every boiling point once the world's greenhouse is added), so ring 3 sits at 120 °C, ring 2
near 240, ring 1 near 440. Beyond the outer edge it is a **snowball**: `SnowballGain` and a ceiling of
`OuterCeilingC` (−66 °C, so the warmest tile under the thickest air is still frozen). `BiasHeat`'s old
0.45..1.85 clamp — the reason a world a ring inside the zone had a 55 °C archipelago — is gone; heat
now runs ~0.08..6 and `PlanetTemperature.HeatForKelvin` is the inverse it is stored through.
- **A black hole gives no starlight** (2026-10-11): `RollHeat` returns `BlackHoleKelvin` (40 K, accretion glow) ±jitter.
- **`KelvinAt(rel)` / `KelvinAt(star, distance)`** (pure) and **`RollHeat(star, distance)`** (±5% jitter,
  guarantee re-imposed).
- **`HeatBand(rel)` / `ClampToOrbit` / `OrbitMismatch` / `RelOf`** (2026-10-10, pure) — the range of heat
  `RollHeat` can give at an orbit. Every heat a world is generated with must be inside it: a world chosen
  FOR its climate (the cradle, a second starting option) has its climate solved for and then clamped into
  it, and `WorldConsistency` checks every world against it. `WorldClassifier.AmplifyBiome(b, rel)` keeps
  its desert/tundra heat nudges inside it too (the desert lift was a flat 36 °C even on the cool edge). `TerraformVisuals.Compose` caps heat at `max(2.2, natural)` so a furnace world
  is not cooled by three hundred degrees the moment it is surveyed.

### GeothermalMap.cs  *(the merged Heat Index + Tectonics field)*
One 0..1 field per surface point, from two sources, whichever is stronger:
- **FAULTS** — a plate margin reads 40%, up to 100% head-on, radiating up to 3 tiles and never under
  70% inside that band (all four figures measured and recorded in the file).
- **HOTSPOTS** — focused mantle plumes: a small 90%+ core, an 80%+ ring, a 70%+ skirt, and a vent at
  95%+ IS a volcano. Present with or without plates, so a plate-less world can be covered in volcanoes.
- **PLUMES** (2026-10-09) — every world with hotspot activity also gets 4–8 seeded round plumes sized to
  its grid, capped at 92% except a rolled VENT core (97%) at the centre of the larger ones. On a frozen
  world a vent reading `CryoVolcanoIndex` (93%) becomes `TerrainType.CryoVolcano` instead of a volcano.
  The index is described to the player as subsurface PRESSURE, not ambient heat.
- **`At / HotspotAt / FaultActivity / WorldIntensity / Active / Label`**, `Invalidate`.
- Read by FOUR systems, which is the point: the survey overlay, the terrain generator's elevation, the
  earthquakes, and `PlanetTemperature`'s internal-heat term. They cannot disagree.

### PlanetTerrainGenerator.cs  *(resolution-independent, deterministic)*
- `struct NoiseParams` / `struct Sample` (now carries `ground` — what is under any water/ice/snow).
- **`GenerateSurface(body)`** / **`BuildStepped(...)`** — the tile grid; stepped version time-slices.
- **`SampleNormalized(body, u, v, params, octaves)`** — THE shared sampler.
- **ELEVATION IS GEOLOGY-FIRST.** A world starts FLAT. Its plates draw its continents (continental
  crust rides high, oceanic sits low — this is the Voronoi continent generation); convergent margins
  fold mountains up and rifts drop troughs; volcanic hotspots pile domes; and only THEN a small noise
  pass adds variation. The Elevation slider scales deviation from sea level, so it accentuates what is
  there and cannot invent a peak where the ground was flat.
- **`RidgeFromRelief`** — "how broken is this ground" is DERIVED from how the geology raised it, not a
  separate noise field. That field is what used to put mountains in the middle of plains and on the sea
  floor. Computed from the PRE-slider height, so turning Elevation up makes peaks taller without
  manufacturing new ones.
- `ElevationBand / ElevationMetres` — the words Hills/Highlands used to be, as a separate fact.
- `IsWater(type)`, `IsCover(type)` (sea/ice/snow are modifiers over real ground), `FBm`, `WorldNoise`,
  and per-type biome classifiers (`Terran, OceanWorld, Ice, Volcanic, Barren, Airless, GasGiant`).
- **THE SAMPLER IS TWO HALVES (2026-12-10)**: `SampleNormalized = SampleClimate(SampleGeo(...))`. `SampleGeo`
  (`GeoSample`: landHeight, moisture field, ridge, geothermal, heat noise, shade jitter, remodel mask) reads
  the seed, grid, plates, hotspots and `p.scale/elevation/ridge` ONLY — everything noise. `SampleClimate`
  reads heat, moisture, sea level, air, life and the remodel, and is a few dozen float ops; its per-world
  figures (baseC, swing, liquid window, internal heat) go through `ClimateFigures` / an optional
  `ClimateMemo`. The split moves no arithmetic — same functions, same inputs.
- **`RegenerateClimateInPlace(body, TerrainDelta)`** — the terraform step. Keeps a per-world
  `TerraformField` (cached `GeoSample[]`, a reusable scratch grid + inland buffer; ≤ 6 worlds, keyed on
  seed / grid / scale / elevation / ridge / continentFrequency / type / tectonics / remodelling / the
  `TectonicsMap.Layout` reference, re-baked when any moves), re-runs only the climate half + Despeckle +
  ApplyWaterAndShores + ForestFoothills into the scratch grid, then COPIES onto the live grid only the
  tiles that differ (keeps `occupied`) and records them in `TerrainDelta.cells` (y*w+x) with per-modifier
  counts (`water` cover / `biosphere` / `molten` / `other`). Produces exactly `GenerateSurface`'s grid; a
  missing or wrong-size grid falls back to it (`delta.full`). `SampleForIndex` is SurfaceIndex's per-cell
  sample through the same cache (its own 4-octave geology), SampleNormalized elsewhere.
  `DropTerraformFields()` runs from `SurfaceIndex.InvalidateAll` (new game / load). `IsLiving(t)`.
- **MOLTEN ROCK (2026-12-10)** — `MoltenHere`: world average ≥ `MoltenWorldMinC` (450 °C) and tile
  ≥ `MoltenTileMinC` (520 °C), on a basin (`altDelta ≤ −MoltenBasinDepth`) or over geothermal ≥
  `MoltenVentIndex`; never on a cover, MagmaField, vents, Mountains or gas. `IsCover` includes it, so
  `ground` keeps the rock and cooling uncovers it tile by tile. Old saves: the saved grid wins on load, so a
  world only grows molten rock when its surface is next regenerated (terraform step, remodel, Dev).
- `ClimateCoherence(t, tileC, freezeC, boilC)` — the liquid-water window is the WORLD'S OWN and depends
  on its pressure (1 atm → 1–100 °C, 4 atm → 0–144 °C); above boiling a sea leaves salt flats, at
  650 °C+ the ground itself is magma.
- **`ForestFoothills(body, surf)`** (2026-12-09) — post-pass after `ApplyWaterAndShores`: on a living world,
  Grassland/Plains within 2 tiles (Chebyshev, x wraps) of a Mountains tile (or snow over one) becomes Forest at
  ~60% (adjacent) / ~35% (2 out), rolled on a seamless `WorldNoise` field so the woods come in stands. Deterministic.
- **Beaches max 1 tile from water** (2026-12-10): `ApplyWaterAndShores(surf, inland)` step 2b turns any Beach with no
  LIQUID water (Ocean/Reef/Lake/River) among its 8 neighbours back into `Sample.inland` — the biome the tile would be
  without the beach band (`TerranGround`, through `ClimateCoherence`; Island on an ocean world). Saved games keep their
  stored biomes (the save's terrain grid wins on load); a world regenerated by terraforming picks up the new rule.

### SolarSystemGenerator.cs
- **`GenerateSystemStepped()`** — rolls a star cluster, takes its Solar System Mass allowance, and lays
  out LANES outward until the allowance runs out (or `MaxLanes`). Each lane is a gas giant, a
  terrestrial world or an ASTEROID BELT.
- `ChooseLane(rel, budget)` — the frost line, made mechanical: past `WorldClassifier.FrostLineRel` a
  lane is usually a giant; inside it a giant is a 5% surprise (hot Jupiters). `TerrestrialBandMax(rel)`
  keeps inner worlds small.
- **Belts share one orbit**: same radius AND same angular speed, different phase, so the rocks hold
  formation forever and can never converge. `CelestialBody.beltId` is how `OrbitSafety` knows a shared
  lane is deliberate.
- `ApplyWorldPipeline` — mass → rotation → magnetic field → tectonics → seed → climate → water → air →
  CLASSIFY. `SeedTerrain(body)`, `ApplyHabitability(body)`, `RollStarType`.

### WorldConsistency.cs  *(does every world make sense where it orbits? 2026-10-10)*
The Mirfak report: a 35 °C grassland just outside a molten world, inside its G sun's runaway zone. Cause:
the home system was generated around whatever star `RollStarSystem` rolled (a red dwarf 45% of the time)
and `ForceHomeWorld` then swapped the species' G/K sun in underneath it, re-deriving nothing — that world
was the red dwarf's habitable-ring world. Fixed at the source (`SolarSystemGenerator.forcedStars`: the
home system is built around its real sun), and this class is the backstop, run once at the end of
`GalaxyGenerator.Finish`:
- **`Problem(b, star, species, out exception)`** (pure) — heat outside its orbit's `HeatBand` (beyond
  `HeatSlack`, 3%, for OrbitSafety's nudges), or a temperate type / living biosphere / home-grade rating
  outside the habitable zone. A liquid climate outside the zone that really comes from its greenhouse or
  internal heat is an EXCEPTION, recorded with its reason on `CelestialBody.climateException`.
- **`Enforce(galaxy, species)`** — checks every body, repairs (a natural world is re-derived from its
  orbit by `SolarSystemGenerator.ReconcileClimate`; a forced one has its heat clamped to its orbit),
  re-rates, checks every starting option is in the zone, and logs with `[WorldConsistency]` in
  development builds. `LastFound` is how many it had to fix.
- Related, same change: the cradle is never a belt rock (Mirfak IV a was one); it goes on the ring that
  suits its species (`PlacementRings.RingForHeat`); a world traded out of that lane, and moons moved by
  `EnsureHabitableWorld`, are re-derived for where they land; the cradle's moons take their heat from the
  orbit instead of `TerrainVariance`; a second starting option must orbit where its species' climate is
  what the sun gives. Tests: `Assets/Tests/Editor/WorldConsistencyTests.cs` (EditMode) and
  `tools/world-placement-check.mjs`.

### ResourceGenerator.cs
- **`GenerateResources(body)`** — bulk Metal/Energy/Water per body type (now covers every type).

### OreGenerator.cs
- **`Enabled = false` since 2026-10-09**: ores are switched off (they speckled the Mineral Index).
  `Populate` clears tiles instead, the loader ignores saved ore cells, and POIs carry no named ore.
- **`Populate(body)`** — seeds mineral-rich tiles; ore choice depends on planet type; higher tiers
  are gated so exotics stay rare.
- `TerrainAffinity, PoolFor, TierAcceptance, WeightedPick`.
- **`OresOnBody(body)`** — distinct ores present on a body.

### POIGenerator.cs
- **`Populate(body)`** — places SpecialResource (from real high-tier ore), Settlement (habitable
  worlds only), AncientRuins, and Mystery POIs. `TryFindLand` rejection-samples non-water spots.

---

## Managers (`Assets/Scripts/Managers/`)

### GameManager.cs
- **`Instance`**, `CurrentBodies`, `CurrentStar`.
- **`GenerateStartingSystem()`** — fresh game: reset research, generate + visualize.
- **`LoadSystem(bodies, star)`** — display a loaded/deserialized system.
- `Visualize()` — hands bodies+star to the `SystemVisualizer`.

### CameraController.cs
WASD pan + mouse-wheel height, fixed 55° pitch, ignores input over UI.
- **`UpdateClipPlanes()`** — drives the far/near planes from the current height every frame. The scene
  shipped with Unity's default 1000 far plane, which silently clipped the whole galaxy away and made
  zooming out look broken; this is what actually lets you pull back to the full map.
- **Proportional zoom** — each scroll notch scales height by a percentage, so one notch feels the same
  at a 4-unit moon close-up and a 2,500-unit galaxy view. A fixed step can't serve both.
- **`ViewWholeGalaxy()`** (HUD "Galaxy" / **Home** key) — centres on the galaxy and frames every system.
- **`GalaxyRadius()` / `HeightToFrame(r)` / `ZoomCeiling()`** — the zoom-out limit is derived from the
  galaxy's real extent, so you can always reach the whole map and never further.
- Panning stays enabled at wide zoom even with a planet selected (the mini-map cursor only owns WASD up close).
- **Following a SHIP (2026-12-10, `Visual/CameraFollowShip.cs`)** — when `followUnit` is set and no gravity well is
  being ridden, the look point comes from `CameraFollowShip.Look(u, t, SlantRange)` instead of `followTarget.position`:
  the hull's visual CENTRE (`UnitMotionSmoother.DrawnCentre` → `UnitModelRenderer.TryCentre`), through a critically
  damped spring (ω 14, exact closed-form step) run in the ship's moving frame with filtered-velocity feed-forward, so
  there is no lag at cruise and its weave / separation pushes are filtered out; leash 0.2 × slant range. A one-frame
  jump bigger than max(40, 3 × slant) is a teleport: blended over 0.35 s when moderate, cut when huge (jumps,
  wormholes). Zoom, rotate and the orbit angle are untouched (only the look point is smoothed); WASD / click space
  releases as before. `CameraFollowIndicator` (same file, canvas "FollowIndicatorCanvas" 46, under the Local Gravity
  plate's slot) shows "Following: <ship>" with its status icon and a × button → `ClearFocus()`.
- **Execution order** — `UnitModelRenderer` and `UnitTokenRenderer` are `[DefaultExecutionOrder(-50)]`, so the
  hulls are placed BEFORE the camera's LateUpdate (both were default order, so the camera sometimes framed last
  frame's hull: the main follow jitter). Screen-space labels (Nameplates, ObjectLabels, ShipMarkers 1000,
  ShipStatusBillboards 1001) still run after the camera.
- **Feel (2026-12-09)** — the zoom eases in LOG space (`EaseHeight`, capped at `MaxZoomRate` e-folds/s), and an
  anchored ease moves X/Z by the same fraction as the height, so the point under the cursor stays pinned every
  frame and long flights pan early going in / late going out. **`GlideTo` / `GlideCentre`** fly instead of
  cutting when within `WithinGlide` range (8 heights, min 400 units); `JumpTo`, `ViewWholeGalaxy`, the static
  `Focus` and `FocusAndZoom` (follow: the zoom lock's `lockBlend` glide at `FocusGlideRate`) all use them. WASD
  eases a velocity (`panVel`; Shift = 2x, diagonals normalised). The wheel is read only on frames it moves, and
  never zooms the map over a `UIFactory.Window` (`UIScroll.PointerOverWindow`) or a scroller.
- **LOCAL GRAVITY (2026-12-09)** — one mechanic replacing the old planet zoom lock (`TryAutoLock`), the explicit
  body follow and ViewPlanet's non-follow framing. Region = a planet's gravity well (`ZoomFieldRules.Radius`); a moon
  has its own smaller one (`ZoomFieldRules.LocalRadius`: 6 moon radii, ≤ half the gap to its planet, ≥ 2 radii).
  **Enter** at height above the body ≤ `EnterHeightPerRadius` (2.5) × region radius with the look point inside it:
  on a wheel notch in (`TryEnterGravityOnZoom`, tested at the zoom's DESTINATION look point; a moon under the cursor
  at its own enter height takes it directly), every 0.2 s while free and settled (`UpdateLocalGravityTransitions`,
  screen-centre look point), on F / Focus / Follow / ViewPlanet on any world (`FocusAndZoom` follow:true), and on a
  left click on a closed well (`FlyIntoLocalGravity`, frames the well at 1.1 R). Entering never moves the camera
  (pan offset + height solved from the current pose); the body's motion is blended in over 0.4 s (`RideGravity`).
  **While riding**: the follow placement puts the camera at `body + gravityPan`, `smoothHeight` above the body's
  plane; WASD moves `gravityPan` (pan keeps riding); the wheel zooms to the cursor in the body's frame
  (`SetGravityCursorAnchor`, exact at every height). Riding a planet, a moon captures the ride when the look point
  enters its region at its enter height; leaving a moon hands back to the planet (`TrySwitchGravity`, camera held
  exactly, velocity blended). **Exit**: zoom out past enter × `ExitHeightFactor` (1.6, the hysteresis) — wheel or
  zoom buttons (`GravityWheel`) — or pan the look point past `PanExitFrac` (1.02) × the region radius
  (`CheckGravityPanExit`). The pose is kept and the camera drifts on with the body at a fading weight for 0.4 s
  (`RideOut`) — no snap. A body just left is not re-captured by the periodic check until the look point is 1.5 R
  clear (`gravitySuppress`). `ClearFocus` / a new focus exit without drift; an empty-space click does NOT
  (`ReleaseFocus`). Static `LocalGravity`, `LocalGravityPlanet`, `EnterHeightFor(b)`. Indicator: the ridden well is
  drawn brighter (`ZoomFieldRenderer`) and a small "Local Gravity: <name>" label sits under the top bar
  (`MapPickerDriver`). Loose ships OUTSIDE every well keep the old ship zoom lock (`TryAutoLockShip`).

---

## Systems (`Assets/Scripts/Systems/`)

### WorldExplanation.cs  *(why is this world like this? 2026-10-11)*
One builder for every body's explanation, gated by `Survey.LevelOf` and the fog (`SystemPresence.Revealed`):
- **`ForDisplay(b)`** — the whole rich-text explanation, cached per body against a signature of every field it reads.
  **`Basic(b)`** (always): kind + main reasons in plain words (orbit band, mass, air, plates, belt, host planet,
  homeworld). **`Measured(b)`** (level 1): temperature split starlight / air / surface (`PlanetTemperature.TypeModifierC`)
  / internal heat, the regime floor or ceiling, equator-pole swing, tidal day/night; air built up from mass, field,
  outgassing, stellar wind and heat (`AtmosphereRules`); magnetic field and why; water and its state; plates and their
  odds (`TectonicsRules.Chance`); tidal lock and the tide that caused it. **`Deep(b)`** (level 2): geology and hotspots,
  mineral modifiers and why, life (`BiosphereRules` gates in order), storm drivers, terraforming outlook.
- Reads `WorldClassifier.Physics(.., out ClassCause)` — the branch that decided the type — so the words and the rule agree.
- UI: `UI/WorldExplanationPanel.cs` (`Build` = one live label; `TooltipOnLastRow` = basic text on the Type row), used by
  the Planet View Overview (under Climate & Weather) and the Inspector planet Overview.

### HomeworldOnboarding.cs  *(the new-game opening, 2026-10-09)*
A new game owns nothing. `GalaxyGenerator.ForceHomeWorld` still builds the species' CRADLE (≥85%, locked)
but no longer claims, settles or builds on it. **`BeginNewGame(home)`** → `ChooseWorld` (home system framed,
species zone on via `HabitableZoneVisualizer.SetSpeciesMode`) → **`Claim(b, name)`** (owned, level-2 survey,
economy + starting fleet re-homed with `UnitManager.SetHomePlanet`) → `PlaceCapitol` (the capitol is placeable
and free only here — `SurfaceBuildManager.Founding`) → **`CapitolPlaced`** settles it → Farm → Combustion →
Mine → 2 housing TILES (City blocks under the capitol; `Have` counts painted buildings by tile via
`ColonyFacilities.Units`, so one 4-tile stroke satisfies it) → Shipyard (`Tick` advances when the job is built or queued; `Possible` asks the placement rule itself,
species-aware and cached, so an Aquarii kelp farm on water counts; on a world with no mineral ground the power step
asks for the first plant that fits — steam turbine, geothermal, wind, solar, hydro — instead of the Combustion
Plant, and a step nothing can satisfy is skipped). Runtime-only; `BlocksSaving` gates
`SaveLoadMenu` until the capitol is down. UI in `HomeworldOnboardingUI.cs` (banner, naming window, `Pick` /
`Settle` / `KeepLooking` / `Browse`), `AlertMarker` (the flashing "!" on the Build category tab and structure card)
and `OnHideHook`.
**Choosing in the surface view** (2026-12-09, no "Are you sure?" dialog any more): clicking a green-ringed world
(`PlanetClick.Select` → `HomeworldOnboardingUI.Pick`) flies the camera into its local gravity
(`CameraController.FlyIntoLocalGravity`) and opens Planet View on it. While `Choosing`, `PlanetViewWindow.Rebuild`
skips the tab strip and builds the **choosing card** instead of any tab panel (`UI/PlanetViewChooseWorld.cs`,
`ChoosingPreview` / `BuildChoosePanel`): name, kind, habitability for the species, size, atmosphere, moons, water
(species that drink only: sea / lakes, no seat site), indexes present (best % only where already unlocked), the
`Eligible` refusal if any, then **Settle here** (`Settle` → the naming window → `Claim`, unchanged; the step change
is in the signature, so the normal panel rebuilds), **Keep looking** (`KeepLooking` → `PlanetViewWindow.ClosePreview`
+ `CameraController.ViewSystem`) and, with 2+ options, **Previous / Next world** (`Browse`, orbit order, via
`PlanetClick.Select`). **Esc = Keep looking** (`EscKeepsLooking`, part of `HomeworldOnboardingUI.SwallowsEscape`;
yields to the naming dialog, context menu, a closable window, the pause menu and Planet View's own pane-restore).
The card has no state of its own: `Reset` (load / new galaxy) and `BeginNewGame` close the view, and an open
naming dialog is dropped once `Choosing` ends.
**Closing the surface view mid-step is safe** (2026-12-09 soft-lock fix): `PlanetViewWindow` hangs an `OnHideHook`
on its root, so every hide path (the X's bare SetActive(false), the HUD toggle, click-away) runs `ResetOnHide`
(held piece, confirm, draw/paint/pan gestures, BuildPlacement/BuildDemolition, ghost, tooltips, UI focus); the
banner adds "(Open <world> to continue.)" while the view is shut, and re-opening resumes the step.

### GameCalendar.cs  *(one second of game time is one in-game DAY)*
30-day months, 12-month years, the game opens on **Year 0001, Month 01, Day 01**.
- **`TotalDays`** (the only state, a `double`; saved as `SaveGame.calendarDays`), `Year / Month / Day`,
  `Stamp()` / `Short()`, `Reset()` / `SetTotalDays()`, `OnDayChanged`.
- **`Duration(seconds)`** — the conversion every readout goes through: "18 days", "4 months", "1 year
  3 months". Nothing about the SIMULATION changed; durations were always in seconds of scaled game
  time, and this changes only the language they are reported in.
- **`GameClock`** — the one component allowed to advance it, so it cannot be double-counted.

### TimeController.cs  *(legacy; Space toggles 1×/5×)*
Writes `Time.timeScale = timeScale` every frame — the HUD sets `TimeController.timeScale` to stay in sync.

### EarthquakeManager.cs  *(on a geological clock, and only on marked ground)*
Return periods, not a per-second chance: **small ~every 25 years, moderate ~50, major ~100** (three
independent rolls, so the numbers mean what they say). A quake damages ONLY what stands on ground the
Geothermal Index has highlighted (≥70%) — a promise the player can verify by turning the overlay on,
which is what makes a fault line a decision rather than a tax. Damage is repairable and nothing healthy
is destroyed outright.

### SystemContext.cs
Global handle to the current system.
- **`Set(bodies, star, starT, parent, vis)`** — called by the visualizer; fires `OnSystemChanged`.
- **`AllBodies()`** — flattens planets + moons.
- Fields: `Bodies, Star, StarTransform, SystemParent, Visualizer, Zone`.

### OrbitalMechanics.cs  *(Kepler defaults, clamped)*
- `StarMass(type)`, `BodyMass(body)`.
- **`AngularSpeedDeg(primaryMass, radius)`** — deg/sec from √(mass/r³), clamped 0.4–30 (stable).
- **`PlanetAngularSpeed(star, r)` / `MoonAngularSpeed(planet, r)`**.
- `OrbitalVelocity`, `PeriodSeconds`, `Spin(body, variance)` — display + spin defaults.

### ResearchManager.cs
- **`NewGame()`**, `IsDiscovered/IsResearched`, **`Discover(ore)`**, **`CanResearch/Research(ore)`**,
  `AwardExploration`, `AddPoints`, `ResearchPoints`, event `OnChanged`.
- **Surveys feed research (2026-10-11):** a level-1 survey pays `PointsPerExploration` (25 RP,
  `AwardExploration`, which nothing used to call), a deep survey `PointsPerIndexRead` (12) per index the
  world has (`AwardDeepSurvey`). **`IncomePerSecond()`** — labs on settled worlds + deployed research auras
  (`StationEffects.ResearchAuraTotal`) x `ResearchRateMult`, memoised 1 s; the HUD shows it as "(+x/day)".
- Survey speed tech: `Tech.surveySpeed` → `TechEffects.SurveySpeedMult` (Deep Sensors +15%, Autonomous
  Survey Drones +35%), folded into `Survey.TechSpeedMultiplier` with the Empire Tech level's +20%/tier.
- `ExportDiscovered/ExportResearched/Import` — save/load bridge.

### FacilityPower.cs  *(the two parallelism pools)*
A facility's LEVEL buys **parallelism**, not just speed.
- **`BuildPower.ForLevel(level)`** — `level + 1 + TechEffects.ShipyardPowerBonus` (Lv1 = 2, Lv3 = 4, Lv5 = 6).
  `ForBody(b)`, **`PlayerTotal()`** (every owned shipyard pools; memoized per frame), `PlayerYardCount()`.
- **`ResearchCapacity.*`** — the identical curve for research centres.
Each hull costs `UnitInfo.buildPower` while on the stocks; each tech costs `Tech.CapacityCost` while studied.

### Terraforming.cs  *(what's wrong with a world, and what fixes it)*
Two layers: **projects raise a world's CEILING**; terraformer ships then grind habitability toward it.
- `enum TerraformProblem` — TooHot/TooCold, NoWater/**TooMuchWater**, NoAtmosphere/AtmosphereTooThick,
  ToxicAtmosphere, NoBiosphere, NoMagnetosphere, Day too long/short, Orbit too close/far, NoSurface,
  UnstableAxis, LowGravity, **WrongWorldType**.
- **`TerraformDiagnosis.Analyze(body, species)`** — the species-relative fault list. This is why an ocean
  world reads 86% to the Aquarii and 24% to the Pyrothians. `SeverityOf`, `Describe`, `Pretty`.
- **`TerraformProjectDatabase.All / Get / For(body, species, techGated)`** — ~23 projects (haul water,
  melt caps, tap aquifers, comet bombardment, processors, scrubbers, forests, mirrors/shades, core
  cooling/ignition, spin up/down, orbit migration, moon capture/disassembly, hydrosphere venting,
  shellworlds, **planetary remodelling**). Each gates on a tech and fixes one problem.
- **`TerraformProjects.CeilingBonus / ReachableCeiling / PotentialCeiling`**, **`SpeedFactor()`**
  (empire level × Expansion tech — slow early, ~a minute late), cost/duration scale by size × severity.

### TerraformManager.cs
- **`CanStart/Start(body, type)`**, `SetPaused`, `Cancel` (full refund), `JobsFor`, `Export/Import`.
- `ApplyPhysicalEffect` — projects really change the world (water added/vented, spin, orbit, and
  **`Reshape`** converts the body TYPE and re-scores habitability).

### TerraformVisuals.cs + the terraform step's cost  *(2026-12-10, "terraforming causes a lot of lag")*
- `Advance(b, s, force)` — the step (ColonyManager.TickTerraform every 1.5 habitability; TerraformManager.
  MorphActiveWorlds once a second per world with a running project; Complete). `Compose` → terrainParams, then
  **`PlanetTerrainGenerator.RegenerateClimateInPlace`** (cached geology, climate only, tiles patched in place,
  dirty list in `LastDelta`), `SurfaceIndex.InvalidateStats` (always — every index reads the climate fields),
  `PlanetHealth.InvalidateWater` (its memo is keyed on the surface object, which no longer changes), then
  `TerraformRepaint.TerrainChanged` (or `SurfaceReplaced` for a replaced grid). Same surface, tile for tile,
  as the old `b.surface = GenerateSurface(b)`.
- What it replaced, per step per world: a full ~48-Perlin-per-cell rebuild (20k cells on an Earth, 80k on a
  mass-2, 205k max) + a new TerrainTile grid; a new globe Texture2D + Color[]; and, with the Planet View open,
  a full 2M-texel map + mips + a new 10 MB texture, every building drawing, the index overlay and the side panel.
- Measured shape: `node tools/terraform-step-check.mjs` (full vs climate-only, split identity, Molten Rock
  cooling monotonic, dirty fraction per step, texture bytes).
- `RescoreOrbit` no longer redraws the ring twice per frame of an orbit migration (`SetRadius` already does).

### Visibility.cs  *(hiding, and WHY a thing is hidden)*
Concealment is a **game mechanic** with a dev tool on top, not a boolean.
- `enum HideReason` — `None · Dev · Cloaked · Undiscovered`. They render identically today, on purpose:
  the reason costs nothing to carry now, and a cloaking tech or a discovery event later becomes a flag
  change rather than a rewrite. What it must not become is one bool — "drop every cloak" and "un-hide
  what I hid in the editor" are then the same operation, and they are not.
- **Concealed is not absent.** A hidden body keeps orbiting, keeps being ticked, keeps its colony and
  its units. Only renderers, colliders and lights go — which is why this never uses `SetActive(false)`.
- **`ConcealBinding`** — the component that does it. **Records** what it disabled and re-enables exactly
  that, because half the galaxy's renderers are legitimately off for somebody else's reasons (a ring the
  player turned off, an airless world's missing atmosphere shell). Re-sweeps on `OnEnable` and on a
  repeat conceal, so a subtree that GREW while hidden (fog swap, atmosphere rebuild) stays hidden.
- **`VisibilityService`** — the one place concealment is decided, and the chokepoint that would become
  server-authoritative if this ever goes multiplayer. `Hide/Reveal` for a `CelestialBody`, a `StarData`
  (one sun, or a black hole), a `Unit` (the cloaking tech's target), `HideOrbitLine/RevealOrbitLine`,
  `HideSystem/RevealSystem`, `HideAll/RevealAll`, `ListHidden()`, `ApplyAll()`.
- `ReasonFor(...)` — the EFFECTIVE reason: a system-wide conceal outranks a body's own flag, because
  that is the one that has to be undone first for anything to reappear. Hiding a world conceals its
  orbit line too (`ReasonForOrbitLine`) — a ring drawn around nothing announces what is there.
- State lives on the DATA (`CelestialBody.hideReason/ringHideReason`, `StarData.hideReason`,
  `StarSystemData.hideReason`, `Unit.hideReason`), so it survives a re-visualize and a save/load. It has
  to be **pushed back** at freshly built visuals — `SystemVisualizer.VisualizeGalaxy` and both unit
  renderers' `Rebuild` do that.
- Three places had to learn about it because they draw things the visualizer doesn't:
  `OrbitController.SetRingConcealed` (the ring hangs off the system container, not the body),
  `GalaxyStarProxy.SetAlpha` and `GalaxyLOD.ApplyProxies` (galaxy zoom replaces a system with a proxy —
  without this you hide a system, zoom out, and there it is).
- **THE SYSTEM FOG OF WAR (2026-10-11)** — `VisibilityService.Unexplored(sys | body)`: in player mode a system
  `SystemPresence.Known` says nobody has visited is drawn as its star only — worlds, moons, orbit lines,
  belts, owner rings, ships parked there, nameplates, gravity wells and the system grid all concealed. A
  DERIVED concealment folded into `Apply(body)` / `Apply(unit)` on top of any stored reason; NOT in
  `IsHidden`/`ReasonFor` (FactionAI and the clues ask those about the world, not the player's view) and never
  saved. **`SystemFog`** (Systems/SystemFog.cs) polls 4×/s and re-applies a system the moment its answer flips
  (a ship crosses the detection circle; Dev Mode toggles) — no reload. **No camera barrier any more
  (2026-12-09):** `EnforceFogFloor` / `ResistPanIntoFog` were removed; the player can zoom into ANY system and
  an unexplored one is drawn fogged — its star, its name plate (no owner colours), and nothing else except
  a very large gas giant (`VisibilityService.FogSilhouette`: top-level GasGiant, mass >= 30) left as a black
  BodyFog silhouette with no orbit line, no name and its collider off. Discovery = `SystemPresence.Known`
  (sticky `sys.visited`, saved in `SystemDTO.visited`): a player ship inside the detection circle, a player
  world there, OR the player's sensors reaching the star. Star Inspector / summary / hover show class, sun
  count and "at a glance" only; everything else reads Unknown. Debris fields in explored-but-unsensed space
  stay undrawn until seen (`DebrisField.seen`, `VisibilityService.SensedAt`). The ROOT CAUSE of "I can zoom into unvisited systems" was
  `SystemPresence.Scan` counting ANY settled world as the player's presence — FactionAI settles every rival
  capital, so every rival system was stamped `visited` (sticky, saved). Now only the player's own (or an
  ownerless legacy colony) counts.
  - **Things in open space** — `FoggedAt(point)` = inside an unexplored circle (`UnexploredSystemAt`, deepest
    circle wins) and outside the player's sensors (`PlayerSensorsSee`: `SquadronAI.SensorRange` or a probe's
    `visionRange`). `FoggedForPlayer(unit)`: never the player's own; docked goes with its world; in space,
    `FoggedAt` its position — `SystemFog.PollShips` re-applies a ship when that answer changes. Comets use
    `FoggedAt` (CometManager), derelicts their system's `Unexplored` (DerelictRenderer.ConcealedSystem).
  - **Effects of hidden ships** — `VisibilityService.ShownToPlayer(unit)` (the hull's actual ConcealBinding
    state if it has a visual, else the rules). A round fired by a hidden ship is simulated but never drawn
    (`ProjectileRenderer` `Shot.hidden`: no bolt, beam, light, muzzle flash, launch sound or intercept burst).
    Impacts and death explosions are keyed on the TARGET (`CombatManager.ResolveHit/Destroy`), so a visible
    ship shot by an unseen one still visibly takes the hits. Scrap flash (`UnitManager.DestroyUnit`) and the
    focus-fire ring (`FocusTargetMarker`) skip hidden ships. Engine plumes and nav lights are children of
    the hull (`ShipLights`) and are concealed with it.
  - The habitable-zone band never moves to an unexplored system (`StarOverview.Open` skips the Retarget;
    `VisualizeGalaxyStepped` falls back to the home system).
  - **Saves before format 2** run `SystemPresence.RepairLegacyVisited`: only systems holding a rival-settled
    world are re-examined, and one stays visited if anything saved shows the player there (a player-owned
    or player-claimed world, any survey/deep-survey progress, a player ship there now). Otherwise it
    returns to the fog. Format 2 saves are never touched.
  - **The galaxy <-> system swap is per system** (2026-12-09, "option 4"): you go to galaxy view once the
    system under the camera's view point has shrunk to `SwapScreenShare` (1/3) of the screen, i.e. at
    `HeightToFrame(SystemReach(sys)) * 3` (`GalaxyLOD.SwapHeightFor`), floored at 150 and capped below the
    galaxy-framing height; system view returns at 0.88 x that. The system is re-picked only when the zoom
    changes, never by panning, so panning keeps the current view. `SystemSwapHeight` (900) is only the
    fallback before a camera exists. Proxies keep their old on-screen size (`cProxyRef`).
    `CameraController.ViewSystem` aims under the focused system's own return edge; combat audio
    (`SimpleAudio.Audibility`) scales with the current swap height.
- Generation seeds a **rare undiscovered world** (`GalaxyGenerator.SeedUndiscoveredWorlds`, ~1.2% of
  unclaimed non-home planets), concealed as `Undiscovered` so a later discovery event can reveal
  exactly those and nothing a developer hid by hand.

### GenesisReveal.cs  *(the galaxy arrives)*
The whole galaxy is generated up front and almost all of it starts **concealed**; only the home system's
sun(s) are drawn. The homeworld joins them when the camera takes over, and everything else arrives at
the very end, a beat behind the orbit lines.
- **`Begin()`** — called from `GameManager.GenerateGalaxyRoutine` right after `Visualize()`, and
  **after `FactionAI.NewGame`**. That ordering is load-bearing: `FactionAI` won't plant a capital on a
  concealed world, so concealing first means it finds no candidate anywhere and the game generates with
  no rival civilisations at all.
- **`RevealHomeworld(body)`** — from `SnapCameraToHome`, the instant the camera is framed on it and
  while the panel still covers everything.
- **`Finish()`** — from the last beat of `LoadingScreen.Finale`, **and again** as a backstop once
  generation returns. Idempotent on purpose: a galaxy left invisible is the worst way this could fail,
  so its existence must not depend on a coroutine reaching its last line.
- Hidden as `HideReason.Sequence` and revealed by that reason alone (`VisibilityService.RevealAll(reason)`),
  which is why the fourth reason exists — a blanket reveal would hand the player the rare `Undiscovered`
  world on turn one and there would be nothing left to find.
- Concealed is not paused: every hidden system is orbiting, ticking and thinking from the moment
  generation finishes.

### GenesisSequence.cs + Visual/GenesisFx.cs  *(the genesis film, 2026-12-14)*
- Beats: **nebula collapse** (`BeginStar`: `GenesisFx.Begin`, music `Nebula`, camera `Drift` push-in) →
  **ignition** (`IgniteOnce`, once, when the star finishes growing or `SetSystem` arrives first: HDR flash +
  shock ring cover the swap to the real star; music `Ignite`) → **disc** (`SetSystem` → `fx.SetSystem`: dust
  re-laned at the planets' orbits) → **accretion** (per planet `fx.PlanetStarted` drains its lane into a
  glowing clump while the world grows; music `PlanetFormed`) → **small bodies** (`SmallsStarted` glints;
  `SmallBodies`) → **reveal** (`Finish`: `fx.FadeOut`, music `Reveal`, `GenesisCamera.EaseToRadius` pull-back,
  `LoadingScreen.ShowGenesisTitles`). Skip kills the fx at once; `Abort`/`ResetState` always `KillFx()`;
  `Abort` sends `End` if it was running (the `finally` backstop is unchanged).
- `GenesisFx`: two preallocated quad meshes (dust 900 + clouds 12, glows ≤ 64 + a 96-segment ring), rebuilt in
  `LateUpdate` with `SetVertices`/`SetColors` (no allocation), FX/Additive, glow `_Color` 4.2 so it blooms.
  Six palettes, random spin; own xorshift seeded per load (`TickCount ^ name`) — never `UnityEngine.Random`.
  PerfProbe `GenesisFx.Tick`.
  **Second pass (2026-12-14):** every size has a screen floor in `u` (world size of one 720p pixel at the
  system's distance, from the camera each frame); alphas ~3x; dust `_Color` 2.0. 30 nebula puffs on two
  spiral arms become the disc's haze once the system exists. A corona (own quad + procedural limb texture,
  drawn just in front of the star so depth does not hide the limb) and 8 streamer rays; a beacon glow on
  the star in the wide shot. `GenesisSequence.ApplyStar` holds the forming star at half emission while fx
  exists, so it is coloured rather than clipped white.
- `GalaxyLOD` forces `proxyFade`/`toDeep` to 0 while `GenesisSequence.Running` (proxies were flat discs over
  the forming system).
- `LoadingScreen.Open` hides every other visible canvas child (CanvasGroup alpha 0, no raycasts — as StartMenu
  does) and `Close` restores them; the genesis title card is a lower-third band: overline, system name
  (64pt, gradient, tracking eases 42→14) and "Choose your homeworld".
- **`Sequence` is never saved.** `GameStateSerializer.Persist/Restore` flatten it to "visible" in both
  directions. A save taken mid-sequence would otherwise restore every system as concealed, and nothing
  on a loaded game ever clears it — an invisible galaxy with the Dev panel as the only way out. The
  pause menu is also gated on `GameManager.IsGenerating` now, so that save can't be taken at all.
- The reveal backstop lives in `GenerateGalaxyRoutine`'s **`finally`**, not at the end of the body. The
  finale is driven by `while (fin.MoveNext())` on the same stack, so a throw inside it skips every
  later line — which would have left the galaxy invisible *and* latched `generating`, so New Game
  silently did nothing forever after.

### GalaxyTrash.cs  *(deletion, with a way back)*
Deleting genuinely removes: out of `galaxy.systems`, `sys.bodies`, `body.moons`. Nothing iterates it,
nothing ticks it, and the save no longer carries it.
- **`DeleteSystem / DeleteBody / DeleteStar`** (each `out string why`), **`Restore / Purge / PurgeAll`**,
  `OnGameReplaced` (a new galaxy or a loaded save empties the bin — restoring a system from a dead
  galaxy into a live one is not a thing).
- **A bin rather than a confirmation dialog.** The mistake you make with a tool like this is deleting
  the wrong row, not clicking the button by accident, and a modal on every delete protects against
  neither while making the tool unusable.
- `DeleteStar` refuses a system's LAST sun: `StarDatabase.Combine` on an empty list rolls a fresh
  G-type, so the system would quietly grow a new star. Delete the system instead.
- Fixes up the two things stored as POSITIONS rather than references — `Galaxy.homeIndex` and
  `Derelict.systemIndex` — on both delete and restore.
- Redraws via `GameManager.RebuildVisuals()`, the same full rebuild a save load does (which is why it
  is safe): everything under `systemParent` is destroyed and rebuilt from what is still in the galaxy,
  so a deleted object needs no destruction of its own.

### ControlGroups.cs
- **`Assign(g, units)` / `Members(g)` / `GroupOf(unit)`**, `Export/Import`.
- **`ControlGroupInput`** — `Ctrl+1..9` bind, `1..9` select + fly camera, `Shift+1..9` add.

### ShipVoices.cs + SimpleAudio "SHIP VOICES"  *(per-ship-type sounds, 2026-12-09)*
No audio assets. `ShipVoices.Build(ShipVoice, out order)` synthesises one short (0.5–1.3 s) voice per
`ShipVoice` from layered primitives (`Tone` glide/vibrato/tremolo, `Noise` low-pass/hiss, `Blip` FM,
`Clank` inharmonic metal, `Thump`, `Echo`) plus its "order confirmed" cut (first ~40%, low-passed).
- **Mapping**: `ShipVoices.Of(unit)` — designs by hull/role (`Fighter`+`Strike` = Bomber, `Cruiser`+
  `Carrier` = Carrier, Corvette / MissileBoat / Gunship / Destroyer / Battleship / Titan …; civilian hulls
  Science = Science, Construction = Miner, Cargo = Freighter; `UnitType.ConstructionShip` = Miner), catalogue
  ships by `UnitType` (Mk II/III share the family voice at `Pitch` 0.94 / 0.89). `Rank` picks who speaks
  for a group. Add a voice: append to `ShipVoice`, add a `case` in `Build`, `Rank`, and map it in `For`.
- **Select**: every selection path still calls `SimpleAudio.PlayUnitSelect(type)`; it only flags a
  request. `ShipVoiceTick` (from `Update`) resolves it against the WHOLE `UnitSelection` (highest-ranked
  ship), skips a re-selection of the same set (order-independent id signature, re-armed when the
  selection empties), 0.35 s gap (trailing: the selection as it stands when the gap ends speaks).
  Plays on its own `shipVoiceSrc` (new cuts old). Replaces the old `cUnitSelect` cues.
- **Order**: `UnitManager.QueueBuild/QueueDesign/QueueRefit` call `PlayShipOrdered` (the quieter cut);
  dropped if the hull completes the same frame (Dev Mode).
- **Launch**: `UnitManager.AdvanceBuild` (new hull or refit) and `RivalFleets.Tick` call
  `PlayShipLaunched(u)`: `Audibility(PosOf(u))`-scaled full voice; own ships out of view get a soft
  non-positional one; rivals only if audible. Max one per 0.5 s — a batch speaks once as its top-ranked
  ship. Suppresses that frame's generic Info chime from the "built" toast.
- **Dev audition**: Sandbox window (Ctrl+Shift+B) → SHIP VOICES: each name plays the full voice,
  "order" the cut (`SimpleAudio.AuditionShipVoice`).
- Clips are built lazily and pre-warmed one per frame after frame 90 (skipped on slow frames).

### MusicDirector.cs  *(procedural songs + battle layer; 19 tracks, moods, segues — 2026-12-09)*
No audio assets. Created by `SimpleAudio.Awake` next to `AmbientDrone`. One AudioSource with a silent
stereo carrier clip; all synthesis runs live in **`OnAudioFilterRead`** (audio thread: no allocation,
no Unity API besides `Mathf`, own xorshift RNG per band, every buffer allocated in `Awake`/`Band` ctor).
- **Main thread (`Update`)** picks the song (shuffled bag; never the same song or the same **mood**
  twice running — `MoodOk`), runs the 20–60 s silence gaps or a **segue**, sets the output gain (Music
  slider × `BaseGain`; 0 when music-muted, master-muted, or `LoadingFiesta.Active`; ×0.7 while paused)
  and the battle **`Intensity`**. Talks to the audio thread only through volatile fields
  (`reqSong/reqSeed/reqFast/reqSegue/reqSerial`, `stopSerial`, `outTarget`, `intensityTarget`; back:
  `finishedSerial`, `outroSerial` — audio only ever raises them to a newer serial).
- **Segues**: at `StartSong` a song is "armed" to crossfade (always for `segueOut` songs, 35 % for
  Slow/Wonder, 15 % otherwise). When its outro starts (`outroSerial`), `PickSegue` takes a song of
  another mood whose scale shares ≥ 6 of 7 pitch classes (`keyMask`); the new song starts on the other
  **Band** with a 10 s fade-in while the old one is told `Stop(12)`. No compatible key → normal gap.
- **Audio thread**: two `Band`s (nested class: sequencer + voices + ping-pong delay each; the second
  only runs during a crossfade or tail) into one shared 4-line FDN reverb (size/wet glide to the newest
  song) and a soft clip. Per band: 3-bank pad (saw / triangle / glass / **choir** = saw through two
  drifting vowel formants / warm / **Rhodes** FM e-piano that comps per bar from `CompSwing`/
  `CompBallad`), voice-led (window centred on the previous chord, half-steps opened to major 7ths);
  bass (round / sub / plucked upright; `BassPatterns` 0–8 incl. drone 5, lazy 6, jazz walk 7 with
  approach notes into `nextRoot`, ballad two-feel 8); battle pulse on the chord root; 2 round-robin arp
  voices (pluck / glass / kalimba / marimba / **Karplus-Strong** string, `ksBuf` preallocated); lead
  (flute / e-piano / square / KS string / "ooh" / vibraphone); 3 bells (FM glass or slow metallic
  swells); **air** (noise through two narrow band-passes on root + fifth); drum kits 0 synth, 1 lo-fi
  kick/brush/shaker, 2 jazz ride/brush/feathered kick. Kick/brush/shaker/ride amplitudes ramp in over
  1–12 ms (no clicks); feedback paths and filter states are flushed with `Dn()` (no denormals).
- **Song shape**: each play picks a length in `lenMin..lenMax` (2–5 min) and `PlanSections` fills it
  (intro → build → full/lift/break … → outro). Per section (seeded): alternate progression
  (`altProg`, mostly in breaks), arp pattern, drum drop-out on the last bar, new phrases. Melody = a
  2-bar call (A) and an answer (B) echoing A a step/third away and landing on a long note, played
  A B A' B'; strong beats snap to chord tones. `swing` = 16th swing, `swing8` = jazz eighth swing.
  Outro fade reaches zero on its last step. Mid-battle a song reaching its outro loops a Full section.
- **Battle**: `ScanCombat` (every 0.25 s) sums `SimpleAudio.Audibility(CombatManager.PosOf(u))` over
  units with `CombatManager.InCombat(u)`; the player's own engaged ships count ≥ 0.5 each and floor the
  result at 0.55. Rises ~2 s, holds 5 s, falls over ~25 s. Fades in the pulse bass, synth drums, a
  faster arp, brighter filter, +7 % tempo, straighter swing and (latched > 0.5, released < 0.3)
  `battleProg`. In a silence gap, intensity > 0.3 starts a `battleFriendly` song immediately.
- **Tracks** (`Songs`): Wonder — Solar Drift, First Light, Vast Horizon; Groovy — Nebula Lounge, Deep
  Field, Marimba Bazaar, Ember Lofi; Dark — Cold Orbit, Starlit Highway, Abyssal Choir, Rust Moon;
  Light — Tidewater Moons, Kalimba Sunrise, Comet Tails; Slow — Aurora Glass, Glacier Breath*,
  Drifting Continents* (*`segueOut`); Jazz — Saturn Lounge, Nebula Ballad.
- **Settings**: `Volume` / `Muted` (`audio.musicVolume`, `audio.musicMuted` PlayerPrefs). SimpleAudio
  persists Master/Effects/Hum/Ambient/Mute too (`audio.master` etc., loaded in `Awake`).
- **Player control (main thread, 2026-12-09)**: `TrackCount`, `TrackName/TrackMood/TrackMoodKind/
  TrackDisplay(i)` (`display` = "Name (Mood)", built once in `Awake`), `CurrentIndex` (-1 in a gap),
  `Play(i)`, `Next()`, `Previous()`, `Paused`/`SetPaused`/`TogglePaused`, and **`ChangeSerial`** (bumped
  on every song start, gap, pause, mute, volume change — UIs poll it and rebuild labels only then).
  `Play`/`Next`/`Previous` go through `StartSong(..., fast: true, chosen: true)` → the normal
  `reqSerial` hand-off: the other band `Stop(2)`, the new one fades in over 2.5 s from its build (no
  intro); works in a gap, mid-crossfade (quieter band reused), and while muted/paused (the request
  waits in `reqSerial` until there is sound). `Play` resets the shuffle bag (`ResetBag`) and sets
  `lastSong/lastMood`, so the next automatic pick follows the mood rule from the chosen song. `Next`
  picks via the bag (or a battle song above 0.3 intensity) with no silence gap; the old `Skip()` (fade +
  short gap) stays for the Dev key. `Previous` pops an 8-entry int ring (`history`, filled by
  `StartSong` unless `remember: false`); empty → restarts the current song. **Pause** = output target 0
  (like mute): the audio thread's "target 0, no work" early-out freezes both bands' sequencers, so the
  song resumes from the same bar; while paused the Starting/Gap timers and the battle auto-start are
  frozen too. Not persisted. No audio-thread code changed.
- **UI** (`UI/MusicPlayerUI.cs`): `MusicUI` (mood colours, 16px pixel glyphs note/prev/next/play/pause/
  slash — the TMP font has no ▶/❚❚/♪ — `IconButton`, `StatusLine()`, `SoundOff()`);
  **`MusicMiniPlayer`** — strip top-right under the HUD bar (created at the end of `GameHUD.Build`):
  note (hover = "Now playing: …", click = `SettingsWindow.OpenMusic()` scrolled to the MUSIC heading;
  dimmed + red slash when music/master muted or volume 0), ◀◀ / pause-play / ▶▶; **`MusicTrackList`** —
  Settings' 178 px nested scroll list (name, mood tag in its colour, the playing row highlighted with an
  animated 3-bar equaliser; click = `Play(i)`; hover = `desc`); `MusicScrollChain` passes the wheel to
  the window's scroll at the list's ends. Settings' MUSIC section: slider, Mute music, "Now playing"
  row with prev / pause-play / next, the track list.
- **Player keys** (anywhere, not while typing — `UIFactory.IsTypingInField`): `Ctrl+Alt+/eriod` next,
  `Ctrl+Alt+Comma` previous, `Ctrl+Alt+/` pause/resume (`PlayerKeys`). Arrows/Space avoided: camera pan,
  time pause, and Ctrl+Alt+arrow rotates the screen on some Windows drivers.
- **Dev Mode keys**: `Ctrl+Shift+N` next track (`Skip`), `Ctrl+Shift+J` force battle intensity on/off.
- **Add a song**: append a `MusicSong` to `Songs` — `name`, `mood` (`MusicMood`), `desc`, root (MIDI,
  pitch class matters), `scale` (Ionian/Dorian/Phrygian/Aeolian/Lydian/Mixolydian), `bpm`, `prog` +
  `altProg` + `battleProg` (0-based scale degrees; avoid the mode's diminished degree — or, with
  `chords` set, indices into a table of `{ root above tonic, 4 voicing intervals }`), `barsPerChord`,
  `sevenths/ninths`, `padWave/padBright/padSweep/padAttack/padRelease`, `bassWave/bassPattern`,
  `arpWave/arpPattern/arpRate`, `leadWave/leadDensity`, `bellWave/bellDensity`, `airLevel`,
  `drumKit/drumBase`, `swing`/`swing8`, `jazz`, `wow`, `reverb`, `delayMix`, `lenMin/lenMax`,
  `segueOut`, `battleFriendly` and the `*Level` trims. Nothing else to register.
- **Contexts (2026-12-14)**: `MusicDirector.SetContext(MusicContext.Menu|Genesis|Gameplay)`,
  `GenesisCue(GenesisMusicBeat.Nebula|Ignite|PlanetFormed|SmallBodies|Reveal|End)`, `Stinger(MusicStinger.
  HomeworldFounded|SystemDiscovered)` (enums at file top level). Two **context songs** outside `Songs` (so never in
  the bag or the track list), at `TitleIndex`/`GenesisIndex` = `Songs.Length`/`+1`, resolved by `SongAt(i)` on both
  threads: **Starfall Overture** (title theme, D Lydian, a written lead motif via `MusicSong.motifA/motifB` — pairs of
  {degree, sixteenths}, played verbatim) which segues into itself at its outro, and **Genesis** (C Lydian cue) whose
  layer mix follows `genesisStage` (`CueMix`, applied at once in `Band.Block`) instead of the section plan; altProg in
  the nebula, prog once ignited, the tonic held from the reveal. In Menu/Genesis `Update` runs `TickContext` only (no
  shuffle, no battle start, no pause-duck). Back to Gameplay: the context song fades (`stopSeconds` 3.5 s after
  genesis, 2.5 after the menu), 3–6 s gap, then the shuffle — or the last track the player picked by hand this
  session (`playerChoice` → `resumeChoice`); a player-picked track still playing is left alone. Same context again
  is a no-op. `CurrentIndex`/`TrackDisplay` report the context songs ("Starfall Overture (Title Theme)", "Genesis
  (Cue)"). **One-shots**: main thread → `PostCue` (32-slot SPSC ring, dropped when output is 0) → audio thread
  `FxCue` schedules notes on a preallocated FX bank (8 FM bells: glass ping / slow swell, a pitch-dropping sub, a
  band-passed noise whoosh; `FxNote` scheduler, 24 slots). Ignite = bell cluster + sub drop + whoosh; PlanetFormed
  = a bell one scale step higher per planet; SmallBodies = a glitter run; Reveal = a swelled tonic chord. Stingers
  play in the current song's key: HomeworldFounded (`HomeworldOnboarding.Claim`) a rising arpeggio onto a swell,
  SystemDiscovered (`SystemPresence.Known` when `visited` first flips) three pings, ≤ 1 per 20 s. Stingers are
  ignored on the title screen and while `GameManager.IsGenerating`. Note `LoadingFiesta` still mutes all music
  when the loading screen closes.

---

## Visual (`Assets/Scripts/Visual/`)

### OrbitController.cs  *(the orbit fix + all orbit params)*
- **`Setup(...)` / `SetupFromData(parent, body)`** — configure orbit from data.
- `Update()` — advances the orbit (deg/sec) and axial spin.
- **`UpdatePosition()`** — positions the body on its (elliptical, inclined) orbit; keeps the ring
  glued to the parent WITHOUT inheriting parent scale (the old ring-mismatch bug).
- Live setters: **`SetRadius, SetSpeed, SetSpin, SetPhase, SetDirection, SetInclination,
  SetEccentricity, SetVerticalOffset, SetRingVisible, SetRingColor`**.
- **`SetHabitableHighlight(on)`** — green ring around a habitable body.
- `BuildRing, DrawEllipse, RedrawRing, RestoreParent, ForceRingRedraw`.

### SystemVisualizer.cs
- **`VisualizeSystem(bodies, star)`** — clears + spawns star (with light/emission/collider), planets
  and moons (data-driven orbits + `PlanetAppearance`), builds the habitable-zone visualizer, and
  registers `SystemContext`. Overload accepts `StarType`.

### ZoomField.cs  *(a planet's own space, 2026-10-09)*
`ZoomFieldRules` — every planet (not moons, not belt rocks) has a flat disc a bit wider than its outermost
moon's orbit (`Radius`). It is the planet's LOCAL GRAVITY region (CameraController — moons get a smaller region
of their own, `LocalRadius`), the planet's single click target at solar-system zoom (`MapPicker`), the planet's orbit (`ParkedIn` adds parked ships to the Orbit
tabs), and where new hulls wait (`BuildOrder.yardBodyId` / `UnitManager.YardFor`). `ZoomFieldRenderer`
draws it (circle + grid, 50% alpha) for every planet while the **Gravity Wells** switch is on (`MapGrids.Show`,
default on, PlayerPrefs — this replaced "always in Dev Mode"), and otherwise from the Orbit tab toggle or for
8 s after a station is queued (`FocusForConstruction`). Never in an unexplored system. Fields are kept across
the galaxy/system switch and only hidden (they used to be destroyed and rebuilt every crossing). Render queue
`ZoomFieldRenderer.Queue` (3000). Per-planet colour / grid / size are Dev sliders in `OrbitControlPanel`, saved.
**Restyled 2026-12-14** ("planets look like grey wireframe bubbles"): default tint cool blue-teal; the grid texture is
baked with a radial falloff (clear inside ~0.2 of the radius where the planet sits, full over the middle, easing off
at the edge; antialiased lines at 110 not 200) and a soft inner glow at the rim; the infill alpha falls to 35% and the
rim to 65% as the field shrinks on screen (radius / camera distance, `NearRatio`/`FarRatio`). PerfProbe
`ZoomFieldRenderer.LateUpdate`.

### The surface view on the globe  *(sphere-surface spec stages 1–2 and 5–10, 2026-12-17; docs/surface-view.md)*
The planet surface is drawn and played ON the 3D globe; the 2D `PlanetViewWindow` is legacy behind a switch.
- **Grid** — `Data/SphereGrid.cs`: the lat/long grid on the sphere (u = lon/2π, v = lat/π + 0.5, `CellDir`, `CellAt`,
  `CapRows` ≈ 6% polar cap, unbuildable via `SurfaceBuildManager.CellBuildable`). `ComputeSplits` derives each
  cell's corner-to-corner split (`TerrainTile.split/splitType`, never saved; gameplay reads `type`).
- **Terrain** — `Generation/SphereNoise.cs`: 3D improved Perlin calibrated to Mathf.PerlinNoise's mean/sd;
  `PlanetTerrainGenerator.WrapU` samples it on the sphere (`LegacyFlatNoise` for probes only).
- **Drawing** — `Resources/Shaders/PlanetSurface.shader` + `Visual/GlobeSurface.cs`: cell from the OBJECT-SPACE
  DIRECTION (Unity's sphere UVs don't match the grid), one texel per cell, split halves, grid lines faded by
  on-screen cell size, lens tint, marks, hover, polar hatch. `GlobeSurface.Install` (from `PlanetAppearance`) gives
  the globe a fresh material; LateUpdate swaps sphere meshes by screen size (`SphereMesh`, outward winding) and lifts
  the night-side fill when landed. `Pick(ray)` is ray–sphere (no collider). `TerrainChanged(b)` after terraform.
- **Camera** — `Managers/SurfaceCamera.cs`: owns the camera like FreeFly/Genesis (CameraController returns early).
  Entered from the dive (`CameraController.DiveWheel`) or any `PlanetViewWindow.ShowFor` (redirected by
  `SurfaceToolsUI.RedirectToGlobe`). Holds look/heading/altitude in the BODY'S frame, so the ground holds still while
  the world turns. Tilts toward the horizon as you descend; wheel out past `ExitAltitude` returns to orbit.
- **Tools** — `UI/SurfaceToolsUI.cs`: top-left toggle + left panel (Build / Lens / World / Terraform). Placement goes
  through the existing `BuildPlacement` (drawn types) and `SurfaceBuildQueue.EnqueueFixed` (fixed footprints);
  selection → Demolish via `BuildDemolition`. "Classic panel" / legacy switch open the old window.
- **Lens** — `Systems/SurfaceLens.cs`: Terrain & height, Resources, Power, City limits → a per-cell colour array.
- **Buildings** — `Visual/SurfaceBuildings3D.cs`: instanced placeholder blocks per footprint cell, colour by
  category, queued jobs grow with progress. `Shape()` is where real models plug in. `CellMatrix(body, x, y, rotDeg,
  heightScale, out local)` is the one globe-local placement matrix of a footprint cell's model (relief, rotation,
  GlobeHeight), shared with the placement ghost.
- **Placement ghost** (2026-12-19) — `Visual/SurfaceBuildGhost.cs`: while a building is held, `SurfaceToolsUI.HeldPreview`
  / `MarkSession` call `SurfaceBuildGhost.Show(body, type, cells, rotation, ok)` every frame; LateUpdate draws the real
  full-LOD model per cell (same role/variant/turn as `RebuildModels`) with `Resources/Shaders/BuildingGhost.shader`
  (depth pre-pass + tinted glass, green/red), matrices via `RenderOrigin.ToRender`, main camera only, ≤ 2 cold model
  builds a frame. `SurfaceBuildGhost.Enabled` switch.
- **Building thumbnails** (2026-12-19) — `Visual/BuildThumbs.cs`: `BuildThumbs.Get(type, level[, species, tint, out
  ready])` → cached 96² Texture2D (null while queued); `Bind(rawImage, type, level, fallback)` / `Icon(parent, type,
  level, size)` attach `BuildThumbView`. `BuildThumbRunner` (DontDestroyOnLoad): one model build per step, ≤ 2 renders
  and 4 ms a frame, stage at y = −40,000 on layer 30 seen only by its own disabled ortho camera, shader GLOBE mode for
  a fixed studio sun (no scene light / RenderSettings touched except fog, off for the Render call and restored).
  Used by the Build cards (`SurfaceToolsUI.CardPicture`, footprint squares until ready) and the selected building
  (World tab). The 2D tray keeps `BuildingArt` pixel art. Dev: `BuildThumbs.Sheet()` (Sandbox button) → contact-sheet
  PNG + .txt index in Screenshots/.
- **Minerals icon** — `ResourceIcons.MetalRows` is now a crystal cluster.

### RingVisual.cs + DebrisRenderer.cs + Systems/RockField.cs  *(rings and belt debris, 2026-12-17)*
`RockField` — every ring and star belt as a ZONE (centre, tilt, spin; belts turn with their asteroids); rocks per
3-u cell from `DebrisHash`: COVER rocks (fixed, block and repel) and DUST (drawn only, × `GraphicsQuality.beltDensity`).
**`Blocks(from, to, out hit)`** (CombatManager.FireOne: an unguided round / beam that meets a cover rock is fired at
the rock with no target → miss + glint) and **`Nearest(pos, within, …)`** (CombatFlight.AvoidRocks). PerfProbe
`RockField.Blocks/Nearest/Frame`; `Enabled` switch. `RingVisual` — the far annulus (own GameObject, not a planet
child), `Resources/Shaders/PlanetRing.shader` (star-lit, planet shadow, no shadow of its own, fades out near the
camera). `DebrisRenderer` — the near 3D rocks, `Graphics.RenderMeshInstanced`, window 18 × `lodDistance`, scale-fade
in. Built by `SystemVisualizer.RenderSystem` → `RingVisual.AttachAll`; `GameBootstrap` creates `DebrisRenderer`.

### SystemGridVisual.cs  *(the solar-system grid, 2026-10-11)*
One per system, child of `sys.pivot` (built beside `DetectionRingVisual` in `VisualizeGalaxyStepped`): a faint
line-only grid centred on the star out to `SystemPresence.DetectionRadius`, plus a stronger 2 px edge ring on
that circle. `MeshTopology.Lines` (1 px, pixel-art friendly, nothing to alias); major lines fade out and a minor
subdivision fades in by ON-SCREEN spacing, so it never moirés. Drawn UNDER the gravity wells by render queue
(`Queue` = wells − 10; both ZWrite Off, so no z-fighting whatever the orbital inclination). Rebuilt only when
the radius changes. Same switch as the wells; hidden in unexplored / concealed systems and during the intro.

### MapGridToggle.cs  *(UI — the Gravity Wells switch)*
`MapGrids` — `Show` / `Set` / `Toggle` / `OnChanged`, persisted as `MapGrids.GravityWells`. `MapGridToggle` — the
38 px button in the bottom-right corner of the main canvas (`PixelIcons.Grid` at exactly 2x, black plate, the
shortcut column's bright square "on" frame). Nothing else anchors to that corner; it is built before the windows
so they draw over it.

### NameplateManager.cs  *(UI)*
Bordered name plates over every surveyed body and every discovered system (anchored to `sys.pivot`, the
barycentre), with the player's crest or a rival's colour swatch on the left. Screen-space, no raycasts.
Plates **declutter** by priority (systems, selected world, planets, moons — `Claim`), and system plates sit above
the galaxy-view proxy (`GalaxyLOD.ProxyStarRadius`). Also draws the map's **hover ring** (the world/sun a click
would pick) and the **selection ring** round `PlanetUI.Selected` (`UpdateRings`). Since 2026-12-09 the hover ring is
`MapPicker.UnderCursor` — a closed gravity well is ringed round the whole well (`PlaceRing(..., wellRadius)`).
Since 2026-12-13 a body plate carries a **habitability disc** on the right of the name when `b.habitability` ≥ 55
(`HabBand`: red 55 · orange 62 · yellow 70 · yellow-green 77 · green 85); ObjectLabelManager no longer draws the
type/owner or "Habitability: N/100" lines under a selected world (stars keep their category line).

### MapPicker.cs  *(Visual — the one tiered map picker, 2026-12-09)*
One place decides what a left click / hover / right-click means in system view (`MapPicker.Owns` = `GalaxyLOD.SystemMode`;
galaxy view keeps its proxy colliders). Screen space only, no physics; hover cached per frame and recomputed only when
the mouse or camera moved (or 0.1 s passed); no allocations (reused well list, `StarInteraction.All` registry, ShipMarkers'
own lists via `GetItem` / `GetHull`).
- **Tiers, per well**: a well is OPEN when it is the camera's local-gravity planet or the camera is at/below its enter
  height (`CameraController.EnterHeightFor`), else CLOSED. A **closed** well is one generous disc (its screen radius,
  ≥ 16 px) and the ONLY target inside it — click = select the PLANET (`PlanetClick.Select`) and fly into its local
  gravity; its moons, ships and stations are not individually pickable. In an **open** well everything shrinks to its
  drawn footprint: bodies on their disc (≥ `MinPickPx` 7), ship markers 10 px × canvas scale, faded-marker hulls half
  their on-screen size (≥ 7). Ships outside every well: 14 px markers. Stars: drawn radius ≥ 12 px. Belt rocks: drawn
  disc. Fogged systems: nothing but the star.
- **Overlaps**: lowest score wins, score = cursor distance + 0.25 × pick radius (nearest first; equally near → the smaller;
  ships win exact ties).
- **Consumers**: `MapPickerDriver` (execution order −100, where OnMouseDown used to run) dispatches left clicks
  (`Dispatch`: `ShipSelect.Click` / `PlanetClick.Select` / `StarInteraction.Activate` / well fly-in). `PlanetClick`,
  `StarInteraction` and `ShipMarkers.Update` stand down while it owns the map; ship hull/token OnMouseDowns reach
  `ShipSelect.Click`, which ignores map clicks not dispatched by the picker. Hover ring (NameplateManager), ship hover
  bracket + label (ShipMarkers.UpdateHover; a hovered faded hull gets a bracket-only item), `ClickPriority.UnitUnderCursor`
  (right-click attack target, T), `FleetMovementController.RaycastBody` / `PassivePreview` / the object menu
  (`ShowPickedObjectMenu`), box-select's "press began on something" and PlanetUI's click-away
  (`ClickWouldHitSomething`, which also counts comet / derelict colliders) all read the same answer. Comets and
  derelicts keep their own colliders and stand down when the picker has a target (`ClaimsClick`).

### Seeing, selecting and finding ships  *(2026-10-11)*
- **`ShipMarkers`** (Visual/ShipMarkers.cs) — a screen-space marker for every ship `VisibilityService.ShownToPlayer`
  allows, in system view only: a 9x9 pixel-art role glyph (`ShipGlyphs`: warship, scout, science, colony,
  terraformer, worker, station, probe) in the owner's colour, drawn at an integer pixel scale. It fades out as
  the hull grows past 22-44 px on screen. Ships docked at one world (per owner) that would overlap collapse into one
  badge with a count, set just beside the world so the world stays clickable; overlapping ships in open space
  collapse where they are. Selected ships get pulsing corner brackets (around the hull once it is big). Hover
  shows name, class and status. No GraphicRaycaster: **`Pick(screen, out Hit)`** picks by distance (14 px, a 7 px
  "core"), so markers never count as UI to the click guards.
- **Selection priority** — in system view this is now `MapPicker` (tiers per gravity well, nearest-wins; see
  MapPicker.cs). The `ClickPriority` rules below only apply where the picker does not own the map.
  (`ClickPriority`): a marker under the cursor wins first. Off the world's drawn disc, anywhere
  in its 14 px radius wins; on the disc, only its 7 px core does. Then the old rule: the body's drawn disc beats a
  ship collider, and a ship collider in the inflated pick halo beats the body. `UnitUnderCursor` (right-click targets,
  T) asks the markers first too. `ShipMarkers.Update` handles marker clicks over open space; `BoxSelectController`
  treats a marker as a collider, so clicking one does not clear the selection.
- **`ShipSelect`** (Systems/ShipSelect.cs) — one click path for tokens, hulls, markers and list rows. Click selects,
  Shift toggles, double-click selects all your ships of that class on screen, a stack click selects your ships in it.
  **No click moves the camera** — map clicks and, since 2026-10-11, list rows too (`SelectRow`: Fleet window, both
  Orbit tabs, the Fleet window's place headers). F/Q frame the selection whatever it came from; Tab frames each ship
  it steps to; the Inspector ship "Focus Camera" button goes through `ShipSelect.Focus` (identity follow, as F).
  One click per frame (`handledFrame`), so a click seen by two handlers is not read as a double-click.
- **`ShipHotkeys`** — Tab / Shift+Tab cycle your ships (build order) and frame each one; "." jumps to the next idle ship.
- **`ShipRoster`** (Systems/ShipRoster.cs) — **`CollectAt(body)`**: every visible ship docked at a world or one of its
  moons, or parked inside its orbital field, any owner, yours first. `StatusWord / StatusLine / StatusColor`,
  `PlaceOf / SystemOf / IsIdle / PlayerShips`, and `Signature(body)` for window rebuilds.
- **`ShipRosterUI`** (UI/ShipRosterUI.cs) — the one ship row (glyph, name, squadron, class, owner, status, hull bar,
  "Send to…") and **`OrbitSections`**, the body of both Orbit tabs (Inspector + Planet View). The Inspector keeps the
  planet on its breadcrumb when a row is clicked. **`FleetWindow`** (HUD "Fleet") is the player's ships grouped by
  system, then place, with All / Idle / Moving / Working filters.

### HabitableZoneVisualizer.cs
- **`Build(star, starT, bodies)`** — build the green band for the current species' zone.
- **`Refresh()`** — rebuild after a species change.
- **`Toggle()` / `SetVisible(state)`** — show/hide band + green rings on in-zone bodies.

### StarInteraction.cs
`OnMouseDown` on the star → opens `StarInfoPanel`.

### PlanetGridVisualizer.cs  *(low-res "general" viewer)*
- **`ShowSurface(surface)`** — build the chunky tile grid, auto-fit tile size, resize the window.
- `BuildGrid, ResizeWindow, SelectTile, ClearGrid`. Colour comes from `SurfaceTileUI`/`TerrainColorMap`.

### SurfaceTextureRenderer.cs
- **`BuildGrid(body)`** — one texel per cell, from the tiles; the globe, thumbnails and moon panes.
- **`BuildGridTextured(body[, budget])`** — N×N texels per cell with the biome grain, plus the 500 m
  **contours** (`PaintContours`, not on a gas giant) and a **mip chain built by hand** (`BuildMips`): a 2×2
  block holding any contour texel becomes a contour texel, so a line stays one dark pixel at every zoom.
  The texture used to have no mips, and at fit zoom Point sampling strode over the one-texel lines —
  that was "the topography lines are not all being rendered when zoomed out".
- **`ElevationShade(body, elevation)`** — the brightness shifter: ±`ShadePerBand` (5%) per 500 m band
  off the datum, applied in all three builds. Sea level keeps the biome's own colour; peaks go bright,
  trenches go dark. Downward is linear, clamped at `ShadeMin`; UPWARD is a soft knee toward `ShadeMax`
  (1.28, was a 1.45 clamp — "high spots too bright"), so every band still steps brighter without whiting out.
- `ShowContours` defaults to **false** (2026-12-09) and is not saved — the Terrain Heightmap shortcut turns it on.
- **Terraform repaint (2026-12-10)**: `GridColor32(body, tile)` / `FillGrid` are BuildGrid's per-cell colour
  (BuildGrid now Color32 + SetPixels32). `BuildGridTextured(body, budget, TexturedMapState)` records what it
  painted (per-cell key = type + elevation-shade band, sea level, patterns); `RepaintGridTextured(body, tex,
  state, changedCells, complete)` rewrites ONLY those cells' texels and the mip texels above them, in the
  texture's own memory (`GetPixelData`), one `Apply(false)`. If the sea moved it re-keys every cell (cheap)
  and repaints only those whose band/type changed. Returns false (caller rebuilds) with contours on, a size
  change or no state. `FillCell` is the single source of a cell's texels for both paths.
- `Build(body)` — the legacy sampled render, same shading. Used by nothing on the main paths now.
- **Per-cell variation (2026-12-14, paint only — tile types and saves untouched)**: `CellMod` multiplies each cell's
  colour — on a gas giant, fine sub-bands wavered by the deck's own noise (`elevation`), a bright equatorial zone and
  darker polar hoods; elsewhere `MacroNoise` (seamless two-octave value noise on a small per-body lattice, last body
  cached) moves brightness ±8% and hue warm/cool. `GridColor32(body, tile, x, y)` carries it (the 2-arg overload has
  none); FillGrid, TerraformRepaint and FillCell all use it. **Dithered biome edges**: at ≥ 4 texels a cell, FillCell
  gives the outer texel row (two at 8+) the neighbour biome's colour through a 4x4 Bayer mask; the repaint path also
  repaints the neighbours of every dirty cell.

### TerraformRepaint.cs  *(Visual — a terraform step's visuals, 2026-12-10)*
- `TerrainChanged(body, TerrainDelta)` — from `TerraformVisuals.Advance`; `SurfaceReplaced(body)` — the old
  full redraw (RefreshTexture + RefreshIfShowing) for a replaced grid.
- Per globe: ONE Texture2D + Color32 buffers, reused; only dirty cells (all cells re-keyed when the sea moved)
  are re-coloured; changed cells **fade** old→new over 0.9 s at 15 uploads/s; **only while
  `renderer.isVisible`** (pending cells wait; an unseen fade snaps); ≤ 2 ms/frame budget; leaves a forming
  world (`TerrainMorph`) alone. Installs its texture the way `RefreshTexture` does (destroys the one replaced).
- Forwards the dirty list to `PlanetViewWindow.OnTerrainStep`.

### PlanetAppearance.cs
- **`Apply(body, go)`** — textures the sphere with its surface map, sets material params, adds a
  per-type **atmosphere** shell (airless bodies get none), and layers optional CC0 detail maps.
- **Limb glow (2026-12-14)**: the shell uses `Resources/Shaders/PlanetAtmosphere.shader` ("Planet/Atmosphere":
  fresnel rim faded to nothing at the shell's own edge, additive, `_SunPos` lights the day side, alpha One One so it
  survives a transparent-clear preview camera). `NewRimMaterial` / `SetRimSun` (sun = the system pivot, skipped on
  far preview stages) / `DestroyShell` (frees the material too). Falls back to the old flat Sprites/Default shell.
- **Lava glow (2026-12-14)**: `ApplyLavaGlow` builds an emission MAP (MagmaField / MoltenRock / Volcano texels lit,
  black elsewhere, `_EmissionColor` 1.6 so bloom catches it) for any world with lava; none otherwise (the old uniform
  red emission on every volcanic world is gone). Owned by the `PlanetGlowMap` component, freed on re-apply/destroy.
- **BodyFog.PaintSilhouette(go, body, rim)** now also hides the cloud shell and adds a faint cool `FogRim` shell (same
  shader, one colour for every unidentified world; not on belt rocks); re-sweeps a concealed body's ConcealBinding so
  the new renderer stays hidden. `Apply` destroys `FogRim`.

### PlanetTemperature.cs  *(°C, derived from heat — and the inverse)*
- **`BaseCelsius(heat, atmosphere, type)`** — `288.15·√heat − 273.15 + typeNudge + atmosphere·45`. The
  greenhouse term is the one that catches people out: it adds up to **45 °C** on top of what `heat`
  alone says, so `heat` and "how warm is this world" are not interchangeable.
- **`HeatForCelsius(targetC, atmosphere, type)`** — the algebraic inverse. Anything choosing a world's
  climate by TEMPERATURE must solve through this rather than assigning `heat` directly.
  `GalaxyGenerator.CradleHeat` is why it exists: the home world's heat was set from the species'
  `idealTemp` by a blind lerp, the greenhouse term pushed the result past the 50 °C liquid-water
  ceiling, and `BiosphereRules` then correctly refused — so two Terran homeworlds in three, and every
  Sylvan one, generated sterile. Bigger cradles now get a lower heat to offset their thicker air.
- **`DeepGreenhouseC(atm, type)`** (2026-10-10) — a runaway sky's extra warming past the saturating 45 °C:
  0 below 10 atm, logarithmic to +250 °C at 90 atm, never for gas giants. Read by `BodyAverageCelsius`,
  the 5-argument `BaseCelsius` (the terrain generator), `WorldClassifier.ClassifyC` and
  `TerraformFeasibility.HoldsWaterWarning`. `GreenhouseCelsius(b)` is the total.
- **`LatitudeSwingC(atm)`** (2026-10-11) — equator-to-pole half-swing: ±25 airless, ±15 at 1 atm (as
  before), ±8 at 4+. Readout and terrain generator share it.
- **`HomeworldVentingC` / `HomeworldVenting(type)`** (2026-10-11) — the internal heat a volcanic homeworld
  is built with (120 ± 20 °C); `GalaxyGenerator.TameHomeworldVents` re-rolls the cradle's seed (no plates)
  to what its orbit needs. A plate world's venting is ~560 °C, which used to put a Pyrothian cradle
  anywhere from 150 to 800 °C.

### AtmosphereRules — the runaway greenhouse (2026-10-10)
- **`RollRunawayGreenhouse(b, rel)`** — inside the zone's inner edge only, a terrestrial of mass ≥ 0.7
  runs away with `RunawayGreenhouseChance` (42% on rings 2-3, ~11-16% on ring 1): 30-90 atm, seas boiled
  off, sterile, no plates (a stagnant lid, so it classifies Barren). Called from `ApplyWorldPipeline` and
  `ReconcileClimate`. **`IsRunawayGreenhouse(b)`** is derived from pressure (≥ 20 atm, not a gas giant),
  so there is no new saved field. `WorldClassifier.Describe` names it "greenhouse world";
  `TerraformDiagnosis` diagnoses Toxic + AtmosphereTooThick instead of "airless"; `WorldConsistency`
  records it as the world's `climateException` inside the edge and repairs one anywhere else.
  `tools/world-placement-check.mjs` section 4 gives the distribution by ring.

### SpaceBackground.cs  *(procedural sky)*
- **`Create()`**, **`Rebuild()`**, **`Regenerate()`**, `SetEnabled/SetSolidMode/SetSolidColor/SetSeed`.
- `LateUpdate` — parallax drift + shooting-star timer.
- Texture gen: `GenerateNebula, GenerateStars, GenerateGalaxy, GenerateDot`.
- **`StarTint`** draws from `StarDatabase.ColorFromTemperature` — the same blackbody ramp every sun in
  the game is coloured from — rather than from three hardcoded tints, so the sky is made of the same
  stars the galaxy is. Weighted for a NAKED-EYE sky rather than a census: by population the galaxy is
  ~76% M-class red dwarfs, but almost none are visible, which is why a real night sky reads blue-white
  with a scattering of orange. Brightness comes back with the colour (`lumBias`) because rolling the
  two independently is what makes a procedural star field look like static.
- Helper classes **`TwinkleStar`** (brightness pulse) and **`ShootingStar`** (streak + fade).

### PostFxController.cs
- **`Create()`** + `Start()` — enables URP **Bloom, Vignette, ACES tonemapping, color grading** in
  code (no downloads). Guarded so it degrades gracefully.

### RaceVfx.cs  *(per-race ship effects, data-driven)*
- **`RaceVfxProfile`** — one civ's drive plume colours/flicker, hull emissive multiplier + pulse
  (beats, depth, throttle boost, **`emissiveFlicker`** — a Perlin gutter on top of the pulse), nav
  lights on/off + colours + blink tempo, weapon tint + blend amount, **shield colour** (the ShieldBubble
  and its splash). Defaults: Pyrothian lava ×3 throbbing on a 2-beat pulse, guttering (flicker 0.18)
  and burning hotter under power; Aquarii ×1.8 and Sylvan ×1.6 slow bioluminescent breath, no lamps;
  Terran ×1 (no glow) with aviation lamps; Cryithn ×1.4 shimmer with lamps.
- **Does the emission actually show? (checked 2026-10-11)** glTFast 6.10's shader graphs gate emission
  behind the `_EMISSIVE` keyword (URP/Lit uses `_EMISSION`), which its importer enables whenever the glTF
  has an emissive map or a non-black factor; every meshy hull ships an emissive map at factor 1.
  **`HullMaterials.EmissionLive`** checks the right keyword per family before a glow is lifted. The project
  is LINEAR and URP converts bloom's 1.05 threshold from gamma (~1.11 linear), so a texel at 1.0 never
  blooms at ×1 — which is why Terran hulls stay paint and the lava/bioluminescent races are multiplied over.
- **`RaceVfx.For(unit)`** — by `UnitModelLibrary.CivFolder(u)`, the SAME rule the mesh uses (player
  = chosen species, others = `owner.id % 5`). **`WeaponColour(shooter, classColour)`** — 40% lean
  toward the race tint; ownerless shooters keep the class colour. **`SnapBeats`** keeps hand-edited
  periods on the FleetClock grid.
- Optional override **`Resources/SpaceAssets/race-vfx.json`** (keys = civ folder names, only named
  fields change, via `JsonUtility.FromJsonOverwrite` onto the defaults). Re-read on **F10** with
  ship-meshes.txt (`UnitModelRenderer.Update`).
- **`HullMaterials`** — property lookup across URP/Lit (`_BaseColor`/`_BaseMap`/`_EmissionColor`) AND
  glTFast's graphs (`baseColorFactor`/`baseColorTexture`/`emissiveFactor`); the generated .glb hulls
  only have the latter, so tint and livery used to do nothing on them. `Prepare` shares one tinted /
  liveried copy per (material, owner tint, livery) instead of cloning per ship.
- Consumers: `ShipLights` (plumes, nav lights, hull glow via a per-renderer MaterialPropertyBlock so a
  shared material can still pulse per ship), `ProjectileRenderer.Fire` (`Shot.colour`), `CivLivery.ApplyTo`,
  `ShieldBubble` / `ExplosionRenderer.ShieldSplash` (shield colour).
- **Which race a ship is**: `UnitModelLibrary.CivFolder` — the player's species for the player; for a rival,
  its FactionAI profile's `speciesIndex` (saved), falling back to `owner.id % 5`.

### Ship effects, shields and combat visuals  *(2026-10-11)*
Everything below draws with **`FxKit`** (Visual/FxKit.cs): one additive HDR shader
(`Resources/Shaders/FxAdditive.shader`, "FX/Additive"), a few procedural textures (dot, streak, ring, beam,
shard, smoke), ONE shared material per texture, colour per renderer through a MaterialPropertyBlock
(`SetColour`), and **`Floor(at, world, px)`** — every effect is the larger of its world size and a size in
PIXELS, so a fight stays readable at system zoom. `SystemView` (= `GalaxyLOD.SystemMode`) gates all of it.
- **`ShipHardpoints`** (Visual/ShipHardpoints.cs) — loads `Resources/SpaceAssets/Ships/ship-hardpoints.json`,
  baked offline by `tools/bake-ship-hardpoints.mjs` from the .glb geometry: per hull, engine NOZZLES (rear-most
  emissive clusters: position, radius, glow) and GUN points (bow tip, flanks, dorsal pair, keel; a station's
  rim) with a facing, in Unity mesh space (= the model root's local frame). Each entry records the
  ship-meshes.txt rotation it was baked under and is REFUSED if the manifest has changed since (an F10 edit),
  so a stale plume never sits on a nose — the rig falls back to the bounds.
- **`ShipLights`** (Visual/ShipLights.cs; `FleetClock` lives at its top) — one per drawn hull, built by
  `UnitModelRenderer.Build` (`Init(u, modelRotation, ownerColour, meshPath)`):
  - **Plumes** at the baked nozzles (biggest 6), else the stern of the bounds: a white-hot core, three dots
    trailing astern and one streak along the hull's on-screen axis, in the race's core→tail colours, sized off
    the bell. Length and brightness follow throttle (`SetThrottle`, from the trip ramp in `TickShip`); a
    **flare** (white-hot, long) while the drive is still spooling up toward what it was asked for.
  - **Running lights** for the races that carry them (aviation red/green, strobes, bow beacon, two owner-colour
    lamps); stations get a **rim chase** on their rim hardpoints plus a crown beacon. All on FleetClock.
  - **Hull glow** (`CollectGlow`/`GlowFactor`): the race's multiplier × pulse × ember flicker × throttle boost.
  - **Guns**: **`TryMuzzle(target, mount, out muzzle)`** — a baked gun facing the target, rotating through the
    good ones mount by mount (CombatManager.FireOne, ProjectileRenderer's point-defence tracers);
    **`FlashMuzzle(pos, colour, dir, size)`** — a flash and a barrel streak that ride the hull;
    **`Recoil(dir, fraction)`** — kicks the hull's own child parts back (never the root, which the renderer owns)
    on a stiff spring. Railgun 10% of hull length, plasma 6%, torpedo 5%, autocannon 2.5%.
  - **Damage**: under 70% hull, smoke from hull points (more, darker, longer as it falls); under 45% sparks;
    under 30% a guttering fire on one point. `DamageEffects` switch.
  - **Shield**: attaches the `ShieldBubble`; **`ShieldStruck(inbound, strength, collapsed)`** (CombatManager),
    **`ShieldContact(from, out p)`** (a beam stops on the shell), **`HullContact(from)`** (impacts land on the
    side that was hit).
  - Detail by on-screen size: under 2.5 px nothing (ShipMarkers' glyph has it), under 12 px plumes only.
    Asks `VisibilityService.ShownToPlayer` 4×/s and draws nothing for a hidden hull. Zero allocation per frame.
  - **`HullRenderers`** — the hull's own renderers (all LOD levels), captured before any effect exists.
- **`ShieldBubble`** (Visual/ShieldBubble.cs, `Resources/Shaders/ShieldBubble.shader`) — an ellipsoid round the
  hull in the race's shield colour: OFF out of combat with a full screen (costs nothing); a faint fresnel rim in
  a fight; a HIT lights the pixel-cell pattern and a ripple ring spreading from the impact point (4 at once);
  under 25% it shimmers unsteadily; on COLLAPSE it stutters out and shatters into pixel shards
  (`ExplosionRenderer.ShieldShatter`); on REGEN it shimmers back in from the keel up behind a bright band.
  `Enabled` switch (Settings).
- **`ExplosionRenderer`** — the pooled particle hub (640 quads, 6 lights): `Burst` (a round swatted down),
  `Flak` (a heavy round swatted down: bigger, with a hanging puff), `Impact` (flash in the shot colour, sparks
  thrown back along the round's path, a scorch that rides the hull, debris, a light for a heavy hit),
  `ShieldSplash`, `ShieldShatter`, `Smoke`, `Spark`, `Glint`, and `Death` — flash + light, a fireball cooling
  white→yellow→orange→smoke, tumbling chunks shedding embers, a shockwave ring in the ecliptic, a pall of
  smoke; a STATION goes up in a run of secondary blasts and then the big one.
- **`ProjectileRenderer`** — one look per weapon class (all race-tinted via `RaceVfx.WeaponColour`, all from the
  shooter's real gun hardpoint):
  - **Beam laser**: a charge-up glint, then a held beam (white-hot core inside a coloured glow, width
    flickering) that tracks its target for 0.2 s, with a scorch spark where it bites.
  - **Railgun**: a bigger capacitor glint, a needle-thin white flash and an ion trail that widens and fades.
  - **Pulse laser**: short bright bolts with a ghost trail. **Autocannon**: rapid thin tracers.
  - **Plasma**: a breathing halo round a hot streak with a long trail (the bottled-gas wander is kept).
  - **Missile / torpedo**: a body and a bright motor (brighter in boost), an exhaust TrailRenderer that fades
    where it is when the round dies, a slight weave (drawing only), a smoke puff at launch.
  - **Point defence**: when a mount catches a round, a burst of rapid tracers flicks from the mount to it; the
    round pops (`Burst`) or, for plasma and torpedoes, goes up as `Flak`.
  - **Instant shots let go after their charge**: hit or miss is still decided at the trigger, but the damage
    lands at discharge (0.06 s beam, 0.10 s railgun) so the beam and the impact arrive together.
  - Pool pieces are retired by switching off their RENDERER, never the GameObject (MapTierVisibility re-activates
    the root's children on the way back from galaxy zoom).
- **Hits on a shield** (`CombatManager.ResolveHit`): the shield absorbs first (`Shields.Absorb`), the splash and
  ripple go on the bubble and the absorbed part never reaches the hull; only what is left goes through armour.
  Impacts are keyed on the TARGET's visibility (fog of war), as before.

### Shields — the rules  *(Systems/Shields.cs, 2026-10-11)*
- **Capacity** is a share of the hull's own maximum (`EffectiveHealth`, so it scales with class and rank):
  **warships 30%**, **stations 40%**, civilian / science / colony / worker hulls **15%**, probes **none**.
  `Unit.MaxShield`, `Unit.Shield` (runtime only, not saved: a loaded game starts with every screen full),
  `Unit.ShieldFraction`.
- **Absorbs first**, ignoring armour, at a per-weapon rate (`VsShield`): beam ×1.2, pulse ×1.1, plasma /
  missile / point defence ×1.0, torpedo ×0.9, autocannon ×0.8, railgun ×0.75. What the shield could not hold
  carries on to the hull, through armour, as before.
- **Regenerates** only out of combat and only after **6 days** (seconds) without a hit (`RegenDelay`), at
  **10% of capacity per day** (`RegenPerSecond`): a full recharge takes ten quiet days. No regen in a fight.
- **Collapse** at zero: the bubble shatters, and it stays down until the regen rule brings it back.
- Shown as a blue strip beside every hull bar: the Fleet window / Orbit tab row (`ShipRosterUI.Row`), the Order
  of Battle (`FleetRosterPanel`, fleet / squadron / ship rows, `Shields.GroupFraction`), the ship panel
  (`UnitInfoPanel`: hull and shield bars side by side) and the Inspector ship Overview (CONDITION) and Stats.
  `Shields.BarColour`. There are no world-space health bars in the game.

### Combat animation, weapon VFX, damage states and combat sound  *(2026-12-10)*
Drawing and sound only: nothing here feeds the simulation. **Race flavour lives in ONE table**: the
`RaceVfxProfile` fields in `RaceVfx.cs`. `beamStyle` (`RaceBeam` Clean/Ripple/Molten/Prism/Spore), `beamAlt`,
`tracerColour`, `turretIdle` (`RaceTurretIdle` Scan/Ripple/Vent/LensPulse/Unfurl), `turretSlew`, `damageStyle`
(`RaceDamage` Burn/Vapour/Magma/Shatter/Sap), `damageColour`, `damageSmoke`, `scorchTint`, and the sound timbre
`soundPitch/Wobble/Grit/Glass/Soft`. Extend the docs/ship-design-v3.md race × family matrix there.
- **Budgets**: `Visual/CombatFx.cs` holds the "Combat effects: High/Medium/Low" setting (PlayerPrefs
  `Graphics.CombatFxQuality`; it is a button in Settings → SHIPS). It sets MaxBeams, Extras (embers/spores/glints),
  TurretPx (the minimum on-screen hull length for animated turrets), MaxFires, MaxDebris (flung parts), MaxWrecks,
  WreckPieces, VoiceCap, FireLoops, EngineLoops and BreachRate.
- **Moving parts**: `ShipModelGen/ShipParts.cs`. At HI LOD only, the module kit (`ShipGenOut.BeginPart`) emits
  the turret heads (`TurretYaw`), barrels (`TurretPitch`, with a `Muzzle`), sensor dishes (`Dish`) and hangar
  doors (`Door`) as separate meshes with pivots. The caps are 10 turrets, 2 dishes and 4 doors. `ShipGenResult.hi`
  stays fully merged for the designer and thumbnails. The cache instantiates `hiBody` and the parts
  (`ShipParts.Attach` → `ShipPartRig` on the model root, parts added to LOD0). Mid and lo LODs stay merged and
  static. A generated gun knows its turret part (`ShipHardpoints.Gun.turret`), so rounds leave the real moving
  barrel tip (`ShipLights.TryMuzzle`). The turret API is kept apart from the hull mesher.
- **`ShipCombatFx.cs`** is added by `ShipLights.Init` and ticked from its LateUpdate (it has no Update of its own).
  - Turrets track `CombatManager.TargetOf(u)` at the part's slew speed × the race's `turretSlew`, and return to
    rest. Kinetic barrels recoil (`Kick`, via `ShipLights.Recoil`).
  - Race idles: Terran turrets scan, Aquarii ripple, Pyrothian ones vent heat after firing, Cryithn lenses
    pulse, and Sylvan turrets unfurl for a fight and fold after it.
  - Dishes spin. Hangar doors open and launch lamps strobe when craft launch (`WeaponInfo.hangar` →
    `ProjectileRenderer.Fire` → `ShipLights.HangarLaunch`).
  - Reactor glows breathe with the throttle and stutter when Ionized or dying. Shield emitters flare on a hit
    (`ShieldStruck`) and go dark while the shield is down.
- **Damage by hull %** (both generated hulls and class art; class art uses its bounds-based damage points):
  - Below 75%: **scorch**. A per-renderer, per-slot MPB darkens toward `scorchTint` in 8 steps, changing only
    when a step changes. Generated hulls also swap in `ShipModelGen.ScorchedPanel(civ, level)`, a cached burnt
    copy of the civ's panel texture. `ShipLights.ApplyGlow` now reads and modifies the block instead of
    clearing it, so the two coexist.
  - Below 50%: **breaches** vent in the race's medium, with sparks or shards and flickering running lights
    (`ShipLights.LightFlicker`). An exterior part tears off (`ShipWrecks.Fling`; class art throws a hull
    plate via `FlingPlate`), again at 25% and 12%. A torn-off turret no longer fires.
  - Below 25%: **fires** (up to `MaxFires`), heavy smoke, the fire loop, and a drifting roll
    (`ShipLights.DamageRoll`, applied to the hull's parts about the bow).
  - Repairs walk all of it back: scorch steps down, parts reattach, fires go out.
  - 2026-12-14: 75–50% also throws an occasional spark; under 25% the drive misfires (`ShipLights.EngineSputter`).
  - **Repair look (2026-12-14)**: while `ShipRepair.IsRepairing` (polled 4×/s) — blue-white welding glints and
    sparks at the damage points (breaches first), a teal scan bar sweeping bow↔stern (`ShipLights.BowLocal/RightLocal`),
    and 3 (drydock) / 2 (station) blinking repair drones circling the hull. Sprites made on the first repair only.
- **Staged deaths + impacts by weapon (2026-12-14, `ExplosionRenderer`)**: `Death(at, size, station, vel, brokeApart)` —
  a rupture flash at once; a fighter (HullScale ≤ 0.5) just pops; bigger hulls get 1–3 internal blasts (1–6 over
  0.6–1.4 s when ShipWrecks broke the hull) through `pending`, then `DetonateShip` (flash, fireball, debris/sparks with
  the hull's momentum, shockwave, a second slow ring for capitals, a lingering glow 0.6–2.4 s, drifting smoke).
  `Impact(..., weapon)`: beam/pulse/plasma = molten scorch riding the hull + vapour wisp (plasma: molten drops);
  rail/autocannon/PD = white pinpoint + dense spark fan (rail punches out the far side) + chips; missile/torpedo =
  fireball, blast ring, smoke. CombatManager passes `w` and `UnitModelRenderer.VelocityOf(victim)` — two call sites.
- **Death** (`CombatManager.Destroy`): a large hull in view (HullScale ≥ 1.3, not a station) breaks into 2–4
  pieces (`ShipWrecks.BreakApart`). The readable LOD0 mesh is cut along a slanted bow axis. The pieces drift
  with the ship's momentum, burn at the cut, set off secondary blasts and fade out over 10–14 s, and the turrets
  fly off too. The main explosion is smaller when a hull breaks up. Cryithn hulls burst into shards. Salvage is
  still `DebrisManager`'s. `ShipWrecks.ClearAll` runs from `CombatManager.ResetAll`.
- **Weapon VFX** (`ProjectileRenderer`): race beam looks (`RaceBeamLook`). Aquarii beams ripple in width with
  a rolling crest; Pyrothian beams are molten, ragged and shed embers; Cryithn beams are prismatic, with a colour
  gradient and glints; Sylvan beams are a spore halo. Ion beams have a crackling jagged core (`IonCore`, 9
  points). Bolts and plasma get race extras (`BoltExtra`). Autocannon tracers and PD tracers lean to the race's
  `tracerColour`. PD kills leave a little flak puff. Beams over `MaxBeams` still hit but aren't drawn.
- **Drive**: `ShipLights` adds an ignition pop and a shutdown sputter, drops to a dim pilot after 4 s idle, and
  keeps at least a 0.3 manoeuvring burn while in combat.
- **Sound** (`Systems/CombatAudio.cs`, created by `SimpleAudio.Awake`): procedural 32 kHz cues.
  - The cues are Laser, Beam, Ion, Plasma, Cannon, Rail, Missile, Torpedo, Pd, Hangar, ShieldHit, Clang, Breach
    and Groan. Each race gets a `Colourise` variation (pitch, wobble/chorus, grit crackle, glass ring-mod, or
    soft lowpass and breath), cached per profile.
  - Fire loops come one per damage style, plus three engine-hum loops. Ships report to them 4×/s and the most
    audible win the few loop sources.
  - Playback is positional (`SimpleAudio.Audibility`) and panned by screen position, with a per-cue cooldown.
    `SimpleAudio.PlayCombat` uses the voice ring (16 voices), capped by `CombatFx.VoiceCap`.
  - Volume is the new Settings slider "Combat sounds" (`SimpleAudio.CombatVolume`, PlayerPrefs `audio.combat`).
    Weapons, hits, shields and booms use it; clicks, alerts and ship voices stay on Effects.

### ShipPixelation.cs  *(the hulls, slightly pixelated — 2026-10-11)*
The ship meshes (and only they) are drawn at HALF resolution with point filtering and composited back over the
scene, depth-tested, so planets, effects and UI stay sharp. **Runtime-injected, no renderer-feature asset**:
`ShipPixelPass` (a URP 17 RenderGraph `ScriptableRenderPass`, `AfterRenderingOpaques`) is enqueued on every
base Game/SceneView camera from `RenderPipelineManager.beginCameraRendering`. Hull renderers
(`ShipLights.HullRenderers`) are moved to **layer 8** (`ShipPixelation.Layer`, unnamed, used by nothing else)
while it is on, and **both `Assets/Settings/PC_Renderer.asset` and `Mobile_Renderer.asset` leave layer 8 out of
`m_OpaqueLayerMask`** (4294967039), so URP's own opaque pass does not draw them. The pass draws that layer from
the camera's own cull results into a half-res RGBA16F + D32 pair (setting `_ScaledScreenParams` to the half
size for the draw, which Forward+'s light clusters divide by), then `Resources/Shaders/ShipPixelComposite.shader`
point-samples both, clips empty texels and writes SV_Depth under a normal ZTest. Scene view / non-main cameras /
a backbuffer target get a full-resolution draw of the same layer. **Watchdog**: if the pass is queued 60 times
without running, it switches itself off for the session and puts every hull back on its old layer — sharp,
never invisible. Setting "Pixelated ships" (on by default, PlayerPrefs `Graphics.ShipPixelation`).

### Movement life  *(UnitModelRenderer, 2026-10-11 — drawing only)*
- **Docked**: a LOW ORBIT inside the world's gravity well (`ZoomFieldRules.Radius`): planet radius + a fifth of
  the well (0.4..1.6), never past half of it. One clock per world (`OrbitClock` + a per-world phase), so the
  anchorage spacing holds whoever arrives when; rate falls off with radius (ω ∝ r^-1.5, 2..8°/s). Nose along
  the orbit, banked 9° into the curve.
- **Parked inside a well without docking** (AI / Dev fleets, point moves): the drawn hull keeps the offset it
  parked at and circles the world with it (the sim point stays put; combat, markers and box-select read the
  drawn transform — `BoxSelectController` now projects `UnitVisuals.TransformOf`).
- **Parked in open space**: a slow horizontal Perlin drift round its spot and a few degrees of YAW sway.
- **No bobbing, level flight (2026-12-09)**: the idle `Mathf.Sin` bob on the hull's height is gone, and so is the
  open-space ROLL sway (it rocked a long hull's flanks). Under way the momentum model (`Steer`) is PLANAR — the
  marker is flattened to the hull's own height, velocity is horizontal, the nose never pitches — and the height
  eases exponentially (`HeightEaseRate`, no overshoot) to cruise height = marker height + `DockLift` (0.35, the
  docked height) when bound for a world, so leaving and arriving never step it. `Steer` is sub-stepped at
  `SteerStep` (1/30 s, ≤ 8 steps) for 5x / slow frames, and holds `flightPos` while paused (it used to snap to
  the marker). `Separate` pushes are horizontal only. Docked rings turn on a per-world angle integrated per
  frame (`WorldAngle`; was `OrbitClock × rate`, which stepped late in a session and jumped when the rate changed;
  `OrbitClock` is now a double), parked-in-well ships integrate their own `wellAngle` from where they parked,
  and an anchorage re-deal (a ship joins/leaves) glides each hull to its new slot in polar form
  (`slotAng/slotR`, `SlotEaseRate`). Hulls are positioned by their visual CENTRE (`Model.pivotLocal`, root =
  pos − TransformVector(pivotLocal)), so an off-centre mesh pivot no longer swings the hull round as it turns,
  banks or (stations) spins.
- **Arrivals settle** (`Settle`, 1.4 s): the jump from flight to orbit/park is eased away, so a ship flies into
  orbit. **Departures** start from where the hull is drawn (flightPos follows it while parked) with an initial
  heading toward the destination, not from the world's centre where the sim marker sets off.
- **Stations** circle their world at 0.3× and spin at 0.5× their old rates — slow and stately.
- **Smoothing pass (2026-12-10, `Visual/UnitMotionSmoother.cs`, presentation only — sim positions/timing unchanged)**:
  `Settle` is now a critically damped spring (`SpringToZero`, ω 4) SEEDED with the hull's flight velocity
  (`SettleStartVelocity`), so a ship glides into its orbit slot instead of stopping and re-starting (SmoothStep from
  rest); offsets ≥ `TeleportDistance` (40) still snap. Departures: `BeginDeparture`/`DepartureOffset` hold the gap
  between the drawn hull and the sim marker leaving the world's centre and ease it out over 1.6 s / the first 30% of
  the leg (held in full while an FTL drive charges, so the hull no longer slides into the planet). `Steer`
  sub-steps chase `SubMarker` (the marker interpolated across the sub-steps) instead of the end-of-frame marker.
  Bank: `Bank()` — from the filtered YAW RATE, into the turn (the old one leaned out of turns and fed its own roll
  back into the angle, so it shimmered), spring ω 5, ±30°, faded out below 2 u/s. `YawOff` measures the turn on
  the flat. `OrbitController.currentAngle` is wrapped (`Mathf.Repeat`), it grew without bound.
- **Curved hyperlanes (2026-12-10)**: the in-flight point is `FtlTravel.TravelPoint` (a hyperlane transit follows
  its curve). `UnitMotionSmoother.CoursePoint(u)` = that point through `FlightEase` (= `UnitManager.UnitPos` in
  flight) and `CourseDir(u)` = the curve's tangent at the ship (the chord elsewhere). The emblem token
  (`UnitTokenRenderer`) and the formation offset (both renderers) use them; `DestroyUnit` places its wreck X at
  `UnitPos(u)`. All smoothing works on the rendered positions, never by re-lerping between leg endpoints.

### Ship status icons  *(UI/ShipStatusIcons.cs, UI/ShipStatusBillboards.cs — 2026-12-10)*
What each ship is doing, as a symbol. **One primary state + up to two badges**, all DERIVED from existing state
(no new gameplay state), cached per ship and re-evaluated ≤ 4×/s (`Evaluate(u)` → `ShipStatus`); the design checks
(`UnitManager.Outdated`, library default, one-off count) refresh every ~3 s.
- **Primary, by priority** (`Priority`; the first that applies; also what a stack / galaxy fleet marker shows):
  Retreating (travelling to its own world in / within 8 s of combat) · Fighting · Stranded (Ionized, sat 3 s on
  orders it cannot start, or idle between the stars with no FTL method) · Out of ammo (< 5%, not rearming) ·
  Rearming · Charging (warp coils) / Charging jump drive · Warp / Hyperlane / Wormhole / Fling (an FTL plan's
  transit or approach) · Colonising · Surveying · Deep survey · Constructing (building a structure, or a design
  lending Construction-Bay labour) · Travelling · Studying (hyperlane scan, or a science hull near debris) ·
  Repairing (docked, damaged, `ShipRepair.RatePerDay` > 0) · Mining · Hauling · Awaiting orders (yours, open space,
  nothing queued) · In orbit · Holding.
- **Badges** (first two): Needs repairs (< 50% hull) · Low ammo (< 25%) · Ionized · Fleet commander · Outdated
  design · Custom design ("one-off" if it is the only ship of that design) · Cloaked. Standard design has an icon
  for tooltips only.
- **Colour = category, plate shape too**: combat red diamond, movement blue circle, work green rounded square,
  problem amber hexagon (dark glyph), info grey circle; white glyph with a dark outline. Procedural SDF art, 64 px
  icons / 32 px badges with mipmaps, cached (`Icon`, `BadgeIcon`). Preview: `node tools/ship-status-icons-preview.mjs
  <out.png>` — a line-for-line JS mirror of `Plate`/`DrawGlyph`/`Sdf`; keep the two in step.
- **Where**: `ShipStatusBillboards` (order 1001, canvas 48, pooled RawImages, no raycasts) — system view: above each
  ShipMarkers item (stacks show their top state) or above the hull once its marker has faded; your ships unless
  resting without a problem badge, rivals only for combat/FTL, any ship while selected or hovered (`ShowResting`
  shows all). Galaxy view: one fleet marker per owner per system beside the star (class glyph in owner colour +
  top state + count; yours first), ships between stars clustered on screen; regrouped at 4 Hz. `Chip(parent, u,
  size)` — a self-updating icon + badges with a hover tooltip (`Describe`) — on Fleet/Orbit ship rows
  (`ShipRosterUI`), the Inspector portrait and multi-ship rows, and `FleetRosterPanel` ship rows. The map hover
  label adds `LabelLine(u)`; `CameraFollowIndicator` shows the followed ship's icon.

### ShipThumbnails.cs  *(a portrait of every hull × civilization, for the menus — 2026-12-09)*
- **`ShipThumbnails.Get(type, civ, out ready)`** — cached 128² Texture2D per (UnitType, civ index; -1 = player's).
  Lazy: queues the pair and returns a 32 px procedural 2D silhouette placeholder until ready. **`Icon(parent,
  type|unit, civ, size, tip)`** builds a RawImage (+ LayoutElement), **`Bind(rawImage, …)`** re-points one;
  both attach `ShipThumbView` (swaps in the finished picture; re-asks after `Invalidate`) and `ShipThumbTip`
  (hover = ship type [+ design, + "<Civ> hull" for rivals]; leaving onto a row with its own `HoverTip` restores
  the row's tip). `Tip(type, civ, showCiv)` / `Tip(unit)`, `CivOf(unit)` (= `UnitModelLibrary.CivIndex`, the
  map's rule), `PlayerCiv`, `Invalidate()` (livery / species change hook it).
- **Rendering** (`ShipThumbnailRunner`, one DontDestroyOnLoad GameObject): ≤ 2 per frame (stops after 4 ms) in
  LateUpdate. Instantiates the civ's mesh (`UnitModelLibrary.CivPathFor` → `_hi` LOD if present, else shared
  class mesh) under a stage at y = −20,000 with `modelRotation` (bow +Z), colliders/animators off, shadows off,
  `HullMaterials.Prepare` (livery on the player's civ); fits to 10 units; ACTIVATES the stage only for the
  capture; orthographic camera (disabled, `Camera.Render()` like PlanetGlobeWindow; no post, no AA, no HDR,
  no shadows) from above the starboard quarter (bow → upper right; stations more top-down), framed on the
  meshes' projected oriented bounds; warm key / cool civ-tinted rim / dim fill point lights (intensity =
  irradiance × d²). 256² ARGB32 sRGB RT → `ReadPixels` → box-filtered to 128² and composited on the CPU over a
  dark disc with a ring in the species colour and a 1 px glow round the hull. If the clear alpha does not
  survive URP (checked once on a corner pixel) it renders black + white and recovers alpha. Model destroyed,
  stage deactivated in a `finally`; RT released after ~90 idle frames. No mesh at all → the 2D silhouette
  (`ShipSilhouettes`: polygons/discs/rings per class, bow up, drawn rotated 40°).
- **Where they appear**: `ShipRosterUI.Row` (Fleet window, both Orbit tabs; owner-colour glyph as a corner
  badge), `FleetRosterPanel` ship rows, `BodyUnitsPanel` grid, `UnitInfoPanel` (64 px beside the name),
  Inspector ship Overview (80 px) and multi-select list, `ShipyardWindow` catalogue cards (40 px), design cards
  (the design's model class) and the stocks queue (36 px), `ShipDesignerWindow` hull stepper.
- **Dev**: Sandbox → "Ship thumbnails" opens `UI/ShipThumbnailGallery.cs` — every class × civ + the 2D fallback
  column, "Re-render all".

### Dev: Ctrl+Shift+E — start a fight  *(Systems/DevCheats.cs, `DevBattle`)*
Dev Mode only. Spawns a hostile squadron of the first faction at war with the player (Dreadnought, Cruiser,
Frigate, Fighter III, Fighter II, Fighter — every weapon class) 14 units off the first selected player ship,
else the player's ship nearest the camera; if no player WARSHIP is within 30 units (or there are no player ships)
it spawns a matching player squadron as well. Ordinary units (saved, selectable); press again for another wave.

### Settings → SHIPS
"Pixelated ships" (`ShipPixelation.Set`), "Show shield bubbles" (`ShieldBubble.Enabled`), "Battle damage smoke &
fire" (`ShipLights.DamageEffects`), the "Combat effects: High/Medium/Low" cycle button (`CombatFx`) — all persisted (`ShipFxPrefs`, PlayerPrefs `Graphics.*`). "Designed ship looks:
generated (off = class art)" — `ShipModelGen.SetGenerated` (PlayerPrefs `Graphics.DesignedShipLooks`, default on;
the Sandbox "Ship looks" row toggles the same setting through the `ProceduralShips` shim).

### ShipModelGen  *(Visual/ShipModelGen/ — design-driven ship models, docs/ship-building-v2.md §7, M1–M3, 2026-12-10)*
Every designed ship (`Unit.FromDesign`) is drawn from its OWN layout (`designLayout`, via `BuiltDesign`) in its
civ's style; class art is the fallback (setting off, empty design, or an exception). Pipeline:
- **Stage 0 `ShipBlueprint.From(design, civ, layoutKey)`** (main thread): bounds-local arrays — filled, enclosed
  pockets, exterior, open sides, per-cell `ModuleFamily`/`ModuleVariant`, systems (`d.Systems()`: cells, primary,
  facing, group, thrust, `pal`). **`Classify` reads `Data/ShipBlockStyle`** (motif + sub-variant → family/variant;
  the 2D grid and the 3D model always agree), falling back to the def's kind / id text. Mirror symmetry (≥ 90 % of
  tiles mirror onto the same id) → mirrored decoration (`CellRng`, `MirrorSign`). Axes: +Z bow (canvas x), +X
  starboard (canvas y), 1 tile = 1 unit.
- **Stage 1–2 (v3 hard-surface hull, Ship Design v3 P1)**: **`ShipHullLevels.Build(bp, style, detail)`** gives
  exact per-cell levels on the square grid, with no blur or sampling. Each family is a deck slab (`top`/`bot`).
  The superstructure steps up toward the middle: `+ style.step × min(4, depth − 1)`, where depth is an
  8-connected BFS from the hull edge, so terraces come out as rectangles. A module system is one slab: edge
  families take the system's minimum depth, the others its median. The keel is not a mirror of the deck:
  spine −0.12, then −0.07 × min(3, depth − 1). Each exterior side gets a bevel width (`tw/bw`, scaled so the
  straight wall is at least 0.05), and each convex corner is marked for a plan clip (`clip`).
  **`HullFinish`** (`CivShipStyle.finish`): 1 Angular .30/.45 (top/keel bevel), 2 Smooth .45/.60,
  3 Plated .22/.35, 4 Faceted .26/.40 with rise 1.5, 5 Organic .50/.60. Detail levels: 0 full; 1 one
  segment, no clip; 2 no bevels (stepped blocks); 3 one flat slab (0.34/−0.30, thrusters 0.46/−0.40, no
  keel steps). `ShipSilhouette.Build` wraps the levels in a `ShipField` (`TopAt/BotAt/FieldAt/DistAt/Bevel/
  WallMid`, plus `shell` for the rounded finishes).
  **The finishes are meshed two ways, so the races read differently at a glance:**
  - **Angular (Terran) and Plated (Pyrothian)** use the crisp per-cell mesher, `ShipHullMesher.MeshHull`
    (below).
  - **Smooth (Aquarii), Organic (Sylvan) and Faceted (Cryithn)** use **`ShipHullShell`**
    (`F.shell != null`; MeshHull and HullDetail hand over to it). It keeps the same flat deck levels but
    smooths the outlines in plan:
    - Diagonal staircases become 45° lines through the step midpoints.
    - Hull corners are filleted: Smooth 0.85 convex / 0.35 concave, Organic 1.0 / 0.7, capped at half
      of each edge. Deck and keel level outlines use at most 0.45 / 0.35.
    - Faceted has no fillets; instead every convex corner is also cut at 45° (0.35).
    - Organic adds a mirrored lattice-noise wobble of ±0.12.
    - Corners touching an engine block stay almost square (≤ 0.2, no cut), because the bells sit there.
  - Shell heights come from exact signed distances to those outlines (segments bucketed per cell).
    Steps between levels rise in coves, measured only from the parts of a level's outline that are not
    also the hull's: a smoothstep over [−0.4, +0.1] (Faceted: a straight chamfer). The hull edge is a
    quarter ellipse (width rT/rB, at most 42 % of the thickness, Faceted: a chamfer) × the family factor
    (engines 0.3, hangars and torpedo tubes 0.5).
  - The shell is meshed on a sub-grid: 2 samples per cell at detail 0, 1 below. Detail 2–3 drop the edge
    rounding, and detail 3 has no steps.
  - Marching squares on the hull distance gives the outline (crossings refined by regula falsi; saddles
    split by the centre value). The deck and keel shells share the crossings with a wall strip, so the
    hull is closed by construction.
  - Triangles are wound from geometry: decks up, keels down, walls out.
  - Normals are analytic (one smooth surface from the deck over the edge into the wall); Faceted uses
    face normals.
  - Flat sub-cells merge into rectangles.
  - `Detail` adds windows on straight walls (not Organic) and running lights snapped to the outline.
    `Rib` draws Sylvan ribs.
  **`ShipHullMesher.MeshHull(bp, F, m)`** (Angular / Plated) meshes the levels as follows:
  - Deck and keel caps are run-merged (plain cells merge along x; bands merge as runs).
  - Bevel corners are exact: the crease runs where the two drops are equal (`HullFinish.DropAt/DistAt`), and
    the plan clip uses Sutherland–Hodgman. Valleys are L rings.
  - Walls come from `SidePoly`: exactly h − max(neighbour, perpendicular drops), merged into strips.
  - Clipped corners get plan-bevel faces. Normals are split at every chamfer.
  - Watertight apart from sub-centimetre pinholes where Plated's keel corner clip meets the wall (≤ 0.1
    total edge length per hull).
  - UVs are explicit and grid-aligned at 0.25 per tile, so panel lines follow the tiles.
  **`HullDetail`** adds window strips and running lights (red port, green starboard, white stern; palette
  `ShipBlockPalette.NavRed/NavGreen/NavWhite` = 253–255).
  `GenMesh` (5 triangle lists = material slots HULL/ACC/EMIS/MARK/**DARK** gunmetal; `uvKind` per vertex: box /
  palette / explicit via `VertUv`; `Paint(slot, pal)`; `Tri` orients itself from vertex normals),
  `Rot3` (hand-written `Quaternion.Euler`, R = Ry·Rx·Rz), `Xf`, `GenPrim` (Box/Cyl/Disc/Sphere/Torus/EllipseRing/
  Prism/Fin/Strut/**Bell**: engine bell with outer, inner and glow throat).
- **Stage 3/5 `ShipModuleKit`**: per SYSTEM, not per tile — a conformal housing ("plinth") over the system's row
  runs (continuous inside the system, 0.07 inset against other systems, 0.18 from the hull edge), heads on the
  primary + exterior tiles (turrets/barrels per variant, barrels stop inside their tile when the next is filled),
  one nozzle per exposed tile of an engine block, reactor bank (core + small cores + bus bar), one wide shield dome
  when the system is compact (fill ≥ 0.6), cargo pods per row run, construction gantries, Survey Scopes (dish +
  feed horn, telescopes), FTL warp cores (blue core column, coils, field ring), bridge tower, hangar doors,
  radiators. Power conduits across reactor ↔ consumer edges; islands joined by struts (greedy nearest, biggest
  first, twin boom when long). In v3:
  - Plinths follow the bevels and deck heights (`SideInset`), and split their runs where the deck height changes.
    On shell finishes, `Plate` draws a **`Pad`** instead of the grid plate: plan corners rounded (Faceted:
    cut), a soft top edge (hi detail 0–1 only) and a skirt. A block taller than it is long (an engine row)
    is laid in columns (`PlinthCols`) so it stays one pad.
  - Thrusters are taller blocks with real `GenPrim.Bell` bells, a collar and a MARK ring at the exit.
  - Hangar doors span the hull's thickness (top to keel).
  - Decoration (`Decorate`): a 2×2 bare interior block at one height gets a civ deck house. Pyrothian and
    Cryithn get rim pieces on the bevel (`F.WallMid`). Frame cells get **`ShipGreebleKit.Cell`** (vents,
    hatches, sensor blisters, pipes; density = `CivShipStyle.greebleDensity`; Sylvan: wandering veins, one
    in four glowing, and seed nodes; Aquarii: pods and glow beads; Cryithn: shards). Then **`Conduits`**
    along the spine, a **`KeelRow`** of fittings under the hull (mostly in the DARK slot), and **`Ribs`**
    (Sylvan: tubes that follow the rounded edge from deck to keel, every third cell).
  Outputs hardpoints (`ShipGenOut`: nozzles p/r/glow, guns p/dir/system group).
- **Stage 6 `ShipModelGen.BuildData(bp, style)`** (pure, runs on any thread). Each hull detail level is
  meshed once and cached for the call (`Fd`/`HullOf`):
  - **hi**: steps 0..4, keeping the first that fits the budget. Module detail is min(step, 3); hull detail is
    0,0,0,1,2. `HullDetail` is added at every step.
  - **mid**: hull detail 1 if it costs ≤ half the budget, else 2; then 2; then 3 (flat slab), each with simple
    modules.
  - **lo**: hull detail 2 if it costs ≤ 80 % of the budget, else 3, plus nozzle discs.
  The pivot sits at the hi mesh's bounds centre. Budgets hi/mid/lo: Fighter/Bomber
  1500/600/150, Scout 2000/800/200, Corvette 3000/1200/250, MissileBoat/Gunship/Science/Construction/Cargo
  5000/2000/400, Destroyer 8000/3000/600, Cruiser 12000/4500/900, Battleship 16000/6000/1200, Dreadnought
  20000/8000/1600, Titan 24000/9000/2200 (unknown 8000/3000/600).
- **Stage 7** (main thread): `ToMesh` (UInt32 indices past 65k verts, one submesh per slot (5); uvs box-projected
  or explicit at 0.25/tile, EMIS/MARK palette verts → their palette texel). `BaseMaterials(civ)`: URP/Lit (→ Simple
  Lit → Standard) hull (civ colour × a code-drawn 256² panel texture covering 4×4 tiles, v3 patterns: Terran
  plating, Aquarii long plates, Pyrothian slabs with rivets, Cryithn facets, Sylvan grain; `Plates` / `SStep`),
  accent, glow (emissive palette texture), marks (palette texture), dark gunmetal (`GenDark_`). Palette
  (`ShipBlockPalette`): index = `ShipBlockStyle.index + 1` (MARK = the style's accent, glow = its emissive leaned
  25 % to the civ glow), 0 = civ, 1 = warp blue, 253–255 = running lights (never a style); repainted when new
  styles appear. `RulesVersion` "4" (v3 hull), so every cached key changes. `HullMaterials.PrepareGenerated`:
  hull = shared owner-tinted copy (as `Prepare`), accent = livery primary (player) or civ accent leaned to the
  owner, glow/marks untouched. `ShipLOD.AttachMeshes(root, hi, mid, lo, mats)` builds the LOD group (same
  thresholds as imported hulls). `EntryFrom`: class size × clamp(√(tiles / hull interior), 0.85, 1.2), identity
  rotation. `MountGroups(u)`: gun mount → design system group (FiringArcs' matching).
- **`ShipModelCache`**: key `gen:<Fnv64(layout)>:<civ>:<RulesVersion>`; `Acquire` (sync build), `Instantiate` (+
  `GeneratedShipRef` refcount, released in OnDestroy), LRU eviction of unreferenced entries above 48 (meshes
  destroyed, hardpoints unregistered). The key is the "mesh path" `ShipLights` gets: `ShipHardpoints.Register/
  Unregister` keep generated nozzles/guns (≤ 16, round-robin across groups; `Gun.group`) and `For` skips the
  rotation-staleness check for `gen:` keys; `ShipLights.TryMuzzle` restricts a mount to its own battery's guns.
- **Built ships always show their own design (2026-12-10 audit).** Every path ends in `UnitModelRenderer.Build` →
  `ShipModelCache.Acquire(u.BuiltDesign, u.designLayout, UnitModelLibrary.CivIndex(u))`: shipyard build (`QueueDesign`
  snapshots `LayoutSnapshot` into `BuildOrder.designLayout` → `ApplyDesign` → **`OnUnitsChanged` raised again after
  ApplyDesign** — CreateUnit's own event fired before the design was on the ship, which used to leave every newly built
  design on class art), refit (same, the Unit keeps its object), Dev Mode instant builds (`CompleteDevBuilds` → the
  same `AdvanceBuild`), load (`designLayout` restored before the event). `UnitModelRenderer.Rebuild` now rebuilds a
  model whose look changed under the same Unit (`Model.lookGen/lookLayout/lookCiv/lookLib`, `LookChanged`); it also
  listens to `ShipDesignLibrary.OnChanged` (a pre-layout ship follows its live design). `UnitModelLibrary.HasModel` is
  true for every designed ship while generated looks are on (no token fallback when the class has no art).
  `UnitModelRenderer.ModelSourceLine(u)` = the Dev Mode line in the unit inspector ("Model: generated from <design>
  (gen:<hash>:<civ>:<rules>, built layout, <race> style)" or "Model: class art because …"). Catalogue hulls (rival
  garrisons `RivalFleets`, Dev Ctrl+Shift+E squadrons, orbital-structure ships) have no design and stay class art.
  Setting: `Graphics.DesignedShipLooks` is reset to ON once (`Graphics.DesignedShipLooks.v3` marker since the v3
  hull; was `.v2`) so an old "off" can't keep class art; the Sandbox "Ship looks" row is the same setting.
- **Designed-ship thumbnails** (`ShipThumbnails.DesignKey(u)` / `DesignKey(design, type)` / `GetDesign`): a second slot set
  keyed by the `ShipModelCache` key, rendered by the same runner from the cached meshes (`MakeDesign`); the class
  thumbnail stands in while it renders. `Icon(parent, Unit)`, `Bind(img, Unit)` and `FollowDesign(img, u)` follow the
  ship (re-keyed on a refit — `ShipThumbView` compares the layout string reference, no per-frame allocation);
  `Icon(parent, ShipDesign, type, …)` = the shipyard's design cards. Galaxy tokens are only for units without a model.
- **`UnitModelRenderer.Build`** uses it when `ShipModelGen.Generated && u.FromDesign`. `CivShipStyle` (per-civ
  numbers; optional `Resources/ship-styles.json` overrides). The v3 hull reads `step`, `finish` and `greebleDensity`
  from it. The older field-shape fields (profile, steps, blur, jag, wobble, bias, bulk, falloff,
  keelRatio, rim, heightScale, flat) are kept for JSON compatibility but are no longer used. `ProceduralShips` is now only a shim.
- **Designer 3D lattice build view** (2026-12-14, P2; `UI/ShipDesignerWindow.Lattice.cs`, partial; plan
  dev-requests/planning/2026-12-14-designer-3d-plan.md §4). The default middle view: cubes per cell (unlit, one cached
  material per face colour, inner faces skipped; red = must-face-space system that doesn't, amber = cut off, hovered
  system lit, off-slice dimmed, cells between slice and camera a transparent ghost) rendered by a disabled camera on its
  own stage (`L3StageOrigin`) into a RenderTexture (View 3D technique). Slice bar (bottom-left of the grid area): Plan/3D
  swap, axis Z (layers, default) / X (frame, fixed x) / Y (profile, fixed y), -/+ step (PageUp/PageDown), View (reset
  camera). Pointer → `L3PointerCell` (ViewportPointToRay onto the slice mid-plane) → the window's lattice edit core.
  Middle-drag / WASD orbit (yaw + clamped pitch, no roll), wheel zoom, Shift+wheel turns an arc, R / Shift+R turn a
  directional piece (`ShipDesign.RotatePiece`), Shift+PageUp/Down nudges the design a layer. Mesh rebuilt only when
  `l3Dirty` (set by `RefreshGrid`); cursor cubes placed per frame. `CloseLattice` on destroy. **Window edit core is 3D**
  (`ShipDesignerWindow.cs`): `hover` / `strokeFrom` / `strokeLast` are `Vector3Int` lattice cells; `PressCell`,
  `PointerOver`, `StrokeTo(Vector3Int)` (walks x, y, then z), `ApplyStroke`, `MirrorPaint`, `TurnFacingAt`,
  `CursorColour`, `PaintVerdict(Vector3Int)`; the Plan board (`CellDown/Enter/Scroll`) feeds them (x, y, `layerZ`) and
  draws only the active layer (`RefreshGrid` filters `p.z == layerZ`, `OutsideMap(layerZ)`, `blockArt.Refresh(working,
  layerZ)`, wedges for primaries on the layer). `ShiftDesign(dx,dy,dz)`; Recenter also centres the layers on 0; `Load` /
  `NewDesignFor` → `LatticeOnLoad` (layer 0).
- **Designer mirror planes** (2026-12-14, P3): `mirrorX` (fore-aft, red, sum `mirrorAxisX2`), `mirror` (port-starboard,
  green — the old gold line and the tool row's Mirror button, sum `mirrorAxis2`), `mirrorZ` (dorsal-ventral, blue,
  `mirrorAxisZ2`); even sum = through cell centres, odd = between cells. `ToggleMirrorAxis(bit)` (1 X, 2 Y, 4 Z; slice-bar
  "Mirror X Y Z"), `RecomputeAxis(bits)` (through the ship's middle), `Reflect(cell, mask)`, `MirrorCopies(cell)` (every
  distinct reflection, up to 7), `mirrorGroups[mask]` (each copy's system), strokes fold to their starting side of each
  plane (`SideOn`). `ShiftDesign` moves the planes with the ship. Plan board: red X line + green Y line, up to 3 copy
  cursors on the active layer. 3D: translucent plane quads + 4 corner tabs each (`L3PlaceMirrors`); a left press on a
  tab (`L3HitTab`, 14 UI px) drags the plane along its normal in half-cell steps (`L3TabDrag`, measured against one
  cell's on-screen length); a cursor cube per copy.
- **Designer 3D aids** (2026-12-14, P4; `UI/ShipDesignerWindow.Blueprint.cs`, partial, driven by `L4Tick` from
  `TickLattice`). Blueprint Box: white double-line orthographic outlines of the placed cells on all six inner faces of
  the lattice box (plan top/bottom, profile port/starboard, section bow/stern) + the box frame, rebuilt only when
  `CellSignature()` (positions + ids) changes. Lattice toggle (slice bar "Lattice"): slice grid alpha fades to a whisper
  after 1.5 s idle; while placing, green dots on every valid brush point of the slice (`L4RefreshValid` → `l3Valid`,
  via `PaintVerdict`, recomputed only when cells / slice / brush change). Snap (Off / Weak 1 / Strong 2 cells,
  PlayerPrefs `ShipDesigner.Snap`): `L4Snap` pulls hover / left-press to the nearest valid point. Forward arrow (gold,
  ahead of the bow; ships only; the tool row toggle). Firing arcs: flat vertex-coloured fans (Sprites/Default) at the
  mount's layer, hovered system or all with "Arcs".
- **Designer pieces** (2026-12-14, designer pieces pass). `Data/ShipPieces.cs`: `PaletteCategory` (Hull, Wings, Weapons,
  Defence, Propulsion, Power, Sensors, Bays, Control; `CategoryOf`), `PieceArch` (one visual archetype per component,
  `ArchOf`), lattice plate shapes 17-20 (Slope, Half, Corner, InnerCorner; v3 codes 1-16 kept) oriented by `rot`,
  `Forward/Up(rot)`, `MirrorRot/MirrorShape/MirrorFacing`, `AxialThrust` (only a drive pushing astern adds thrust; sideways
  / vertical = manoeuvring, evasion ×1.5). New structure pieces (`ComponentDef.structure`, kind Armor, `Str(...)`):
  hull_strut, hull_spine, hull_bulkhead, hull_keel_dread, hull_titan_frame, wing_swept, wing_delta, wing_fin; always
  directional. `Visual/ShipModelGen/ShipPieceKit.cs`: per-cell piece mesher into a `GenMesh` — body (cube faces not
  touching a full neighbour, race edge profile + surface detail), shaped plates (cube clipped by planes), fittings per
  arch (cached per arch/race/lod/primary/palette, stamped by mount face, gun facing or rot); `PieceProfile` per race
  (Terran chamfer + greebles, Aquarii round/teardrop taper, Pyrothian heavy + vents + spikes, Cryithn faceted
  crystals, Sylvan curved ribs + upward bend); `Cells(design)` / `CellFor(...)` main thread, `EmitCell/EmitAll` pure.
  `ShipPieceModel.cs`: the generated model of a LATTICE design (z ≠ 0, any rot, plate shape > 16, or a structure
  piece; every design with PlayerPrefs `Graphics.DesignedShipPieces`) is built from the same pieces in 3D
  (`ShipBlueprint.usePieces/pieces`, branch at the top of `ShipModelGen.BuildData`; key suffix ":p" only when forced
  for all); flat designs keep the hull-shell generator. Designer (`UI/ShipDesignerWindow.Pieces.cs`): build view draws
  pieces with one colour-table material (`PieceRaceColours` = THE race-colour read, TODO-merge → `RacePalette.For`),
  geometry cached by layout+slice signature (hover only recolours); see-through preview of the brush piece + mirror
  copies in mirrored orientation (`L3UpdatePreview`); brush `brushRot` / `brushShape` (R / Shift+R over empty space,
  shape row for armour), `ApplyBrush(cell, mask)` after each paint / mirror paint; R over a placed piece turns it (guns:
  facing ±90°) and its mirror twins (`RotatePlacedPiece`); palette tabs + every component (locked greyed with
  `LockReason`; other races' exclusives hidden outside Dev Mode); `OpenShowcase(species)` / `ShowcaseNextRace()`.
- **Designer sections** (2026-12-14, P5; `UI/ShipDesignerWindow.Sections.cs`, partial). `BuildList()` →
  `BuildSections()`: the bottom-left list (now 40 % of the column) is three tinted sections — MILITARY (red), CIVILIAN
  (blue, `ShipDesignLibrary.CivilianPayload` hulls), STATIONS (green, `!IsShipHull`; none ship yet) — each with a big
  "+ New Design" and the saved designs of every unlocked hull in it (`DesignButton`). Flow: "+ New Design" →
  hull choice (`pickingSection`; skipped for a one-hull section) → `StartDesignFor` (`NewDesignFor` + "place parts on
  the lattice, then Save"). The old single "+ New Design" / `NewDesign()` are gone.
- **Designer View 3D** (`UI/ShipDesignerWindow.View3D.cs`, partial): tool-row "View 3D" / V; the working design's
  model in the player's civ style + livery on an isolated stage (disabled camera → RenderTexture → RawImage);
  layout polled every 0.25 s, 0.2 s debounce, stages 1–6 on a `Task`; auto-rotate, drag orbit, wheel zoom,
  double-click reset, "Hardpoints" overlay; Escape returns to Design (`SwallowsEscape`, checked by EscapeMenu).
  Everything released on close.
- **Offline preview**: a Python mirror of the pipeline (scratchpad `preview/shipgen.py`, `preview.py`) renders
  sheets of test layouts × civs — not part of the build. For v3 the real `ShipModelGen/*.cs` (blueprint, levels,
  mesher, module kit, greebles, BuildData) was compiled with Roslyn (NuGet `Microsoft.Net.Compilers.Toolset`, on the
  .NET 8 runtime) against a small UnityEngine stub (Vector2/3, Color, Mathf). The harness exported the standard
  designs' meshes for rendering and triangle counts. It lives in the scratchpad and is not part of the build.

### AssetIntegration.cs
- **`ApplyPlanetDetail(material, type)`** — auto-applies optional CC0 detail/normal maps from
  `Resources/SpaceAssets/Detail/`.
- **`LoadSkybox()`** — optional `Resources/SpaceAssets/Skybox` material. See `SPACE_ASSETS_SETUP.md`.

---

## UI (`Assets/Scripts/UI/`)

### StartMenu.cs + MenuBackdrop.cs + MenuButton.cs  *(title screen, 2026-12-14)*
- Opaque full-screen layer. `MenuBackdrop` (nested Canvas, no raycaster): nebula (400x225 domain-warped fBm,
  6 palettes, dust lanes, Ken Burns `uvRect`), far/near star tiles (static 512² textures, scrolled), inclined
  spiral galaxy (384², 2–4 arms; tilt holder → squash → spinning RawImage), `PlanetLayer` (StartMenu's showcase
  RenderTexture view, lower right, rim light `RimColor`), 40 motes; mouse parallax per layer. `Roll()` on every
  open re-seeds (System.Random) and rebuilds the textures in a ≤ 4 ms/frame coroutine, fading them in; `Stop()`
  on close. `BuildShade` = left shade + vignette on the menu canvas. PerfProbe `MenuBackdrop.Update`.
- Left column: overline, 92pt gradient title with an 8-copy static halo, animated accent rule, tagline, then
  five `MenuButton`s (invisible hit image, accent bar, wash, sliding label, hint line; hover/keyboard select;
  sleeps via a flag, never `enabled = false`, so pointer events still arrive). Staggered entrance per open.
  Footer: version + "Now playing" (refreshed on `MusicDirector.ChangeSerial`).
- Music: `Open` → `SetContext(Menu)`; after `Close` the next `LateUpdate` hands to Gameplay unless a load or
  genesis has begun (genesis takes Menu → Genesis itself).

### PlanetUI.cs  *(scene-wired hub)*
- **`Show(body)`** — info panel + grid window; broadcasts `OnBodySelected`; builds the body readout
  (orbit, spin, habitability with gradient colour, resources, ores, POIs).
- Static: **`Selected`, `OnBodySelected`, `OnClosed`**.
- **`ShowTerrainHover(tile)` / `HideTerrainHover()`** — terrain tooltip above the viewer.
- `ShowTileInfo(tile)` — terrain + ore + research status. `CloseAll/CloseGridOnly`, `RefreshInfo`.

### SurfaceTileUI.cs
- **`Init(tile)`** — colour (TerrainColorMap × per-tile shade) + ore marker.
- `OnClick` (discovers ore + selects), `SetHighlight`, `OnPointerEnter/Exit` (hover tooltip).

### UITheme.cs
Shared palette + font sizes for all runtime UI.

### UIFactory.cs  *(builds all UI in code)*
`CreateCanvas, EnsureEventSystem, Panel, Window` (draggable shell), `VerticalLayout, Text, Label,
Button, Toggle, LabeledSlider, Slider, InputField, ScrollView`, plus `Stretch/AddLayout` helpers.
> **Buttons sit at their normal colour and only light up while pressed.** Hover and post-click
> selection deliberately do not tint, and navigation is off. Windows rebuild as the economy ticks, and
> a hover/selected tint restarts its fade on every rebuild — which read as a blue strobe.
> **`HoverTint(button[, colour])`** opts a button IN to a hover tint — only for buttons that are built
> once and never rebuilt (HUD bar, Escape/Start menus, a window's X, context-menu rows, dialog buttons).
>
> **`WindowChrome`** (on every `Window` root): a 0.14s fade + scale-settle on open (CanvasGroup alpha and
> localScale only — `activeSelf` is untouched; not replayed if re-shown within 0.25s), and
> `WindowChrome.Topmost(since)` — the most recently opened/title-bar-grabbed window with an X, which
> **Escape closes before the pause menu opens** (EscapeMenu; it invokes the X's onClick, so extra X
> listeners run). Planet View is `isMainView`: fades without scaling and is never Escape-closed (its
> build mode owns Escape). Escape order: modal confirms/prompts (NamePrompt, SaveLoadMenu's Overwrite/Delete
confirm, via `SwallowsEscape`) → context menu → topmost window → pause menu; with the pause menu
> up, a window opened from it closes first.

### ResourceIcons.cs + ResourceMapMarkers.cs  *(the resource symbols, 2026-12-09)*
**One icon and ONE signature colour per resource, used everywhere.** `enum ResourceKind` and its colours:
Metal steel-grey ingot `B8C6D4` · Energy yellow bolt `FFD23F` · Water blue droplet `4FB3FF` · Food green wheat
`72D94A` · Research lavender flask `C29BFF` · Industry orange gear `FF8A3D` · Labor tan sledge hammer `E8B57E` (grey head, tan handle) ·
Storage brown crate `C79A5E` · Population rose two-people `FF9FC6` · PowerDraw amber plug `E9C13A` · research pools
Physics blue atom `5AB4FF` · Society green book `5AD88C` · Engineering orange spanner `FFAA4D` (= `GameHUD.PoolHex`).
- **`enum StatIcon` (2026-12-09, same sprite asset, stored after the resources so every resource name/tag is
  unchanged):** stats — Attack crossed swords `F25A4A` · Hull heart `FF5468` · Armor riveted plate `86A9D6` · Shield
  hollow energy shield `4FE3FF` · Speed double chevron `7DE85A` · Evasion arc over a shot `B5EE7A` · Reach (travel
  range) map pin + dotted route `4FD6A4` · WeaponRange span bar `FFA54A` · Accuracy crosshair `FF7A45` · Sensors eye
  `6FE3D2`; weapon kinds — PointDefense turret + flak burst `5FCFD8` · Laser beam emitter `FF5CD6` · Plasma bolt
  `B8FF4A` · Kinetic shell `DDA645` · Missile `FF8C42` · Torpedo `E8643C` · Fighter (hangar) delta jet `FFC05A` ·
  Bombard falling bomb `D27A44` · PlanetBuster cracked world `E0448C`; readouts — Supply jerry can `C9C25A` · Time
  clock `DDE6F0` · Rank star `FFC94D` · Satisfaction smiley `FFE066`; orders — Move arrow `8FD8FF` · Survey magnifier
  `8FD0FF` · Colonize dome `8FE9C0` · Claim flag `C8E6FF` · Terraform globe `6FD98F` · Home house `C8D8E8` · Stop
  square `FF7A6A` · Pause bars `DDE6F0` · Play (resume) triangle `9FE8A0` · Hold anchor `FFBF4D` · Info "i" `8FD0FF` ·
  Refit up-arrow `7FD8FF` · SelfDestruct explosion `FF6A3D` · Scrap bin `B4BCC8`. Deep survey reuses Research's flask.
  Families: offense reds/oranges, defence blues/teals, mobility greens, actions pale cyan/white. Sprite names are the
  lower-case enum names (`attack`, `weaponrange`, `pointdefense`, `selfdestruct`...). API mirrors ResourceKind:
  `Tag(s)`, `HexOf(s)`, `ColorOf(s)`, `Label(s)`, `SpriteName(s)`, `TextureOf(s)`, `SpriteOf(s)`; plus `For(WeaponClass)`
  (mounted weapons: pulse/beam→Laser, railgun/autocannon→Kinetic...), `For(ComponentDef)` (designer parts by family/
  kind), `CategoryTag(ComponentKind)` (designer palette headers), `OrderTag(OrderKind)`, and `With(icon, "Label")` —
  a CACHED "[icon]Label" for constant labels returned from per-frame `LiveSet` bindings (never pass changing text).
  **Applied (icon before the label, readouts and controls only, not prose):** Inspector ship tab (design stats line,
  combat stats, rank, service time, build time, hull/shield bars, action buttons, queue rows, refit buttons);
  UnitInfoPanel (stat lines, armament per weapon kind + capacitor, focus/hold lines, hull/shield bars, every order
  button, queue rows); ship designer (stats panel labels, built-ship line, weapon/PD system lists, hovered-system
  readout, component tooltips, palette category headers, upkeep); shipyard catalogue stat lines and build-time;
  fleet command bar strength line; Order of Battle tooltips; `Magazines.SupplyReport`; map right-click menus (move/
  survey/deep survey/colonize/terraform/engage/concentrate fire/out of range/claim with resource price/info) and
  the target-intel notification; satisfaction bars and city row in the Inspector body/facility tabs.
- Drawn in code like PixelIcons: 16×16 character grids (`'#'` colour, `h` highlight, `l` pale, `s`/`d` shade, `w`
  white, `g` grey, `q` dark grey, `k` ink, fixed accents `f` fire / `y` hot yellow / `r` red), doubled to 32×32, plus an automatic 1px near-black outline so they read on any background.
  Bilinear + mipmaps (they are shown at 12–26px). **To change an icon, edit its `…Rows` grid; to change a colour,
  edit `colours` — never hard-code a resource colour elsewhere** (use `HexOf` / `ColorOf`).
- API: `TextureOf(k)`, `SpriteOf(k)` (UI Image), `ColorOf(k)`, `HexOf(k)` ("RRGGBB"), `Label(k)`, `SpriteName(k)`,
  `Tag(k)` (cached `<sprite name="metal">`), `Of(ResourceType)`, `Of(ResearchPool)`, `ForIndex(SurfaceIndexKind, out k)`
  (Mineral→Metal, Water→Water, Fertile→Food, Geothermal/Wind/Solar→Energy). Readout helpers, icon FIRST then number:
  `Price(m, e[, w])` "[metal]40 [energy]30", `Refund(m, e)` "[metal]+34 [energy]+26", `Gain(k, v)` (green +),
  `Cost(k, v)` (red −), `Amount`, `Header(k, "METAL")`. They allocate: in a per-frame `LiveSet` binding inline
  `{ResourceIcons.Tag(ResourceKind.Metal)}{m}` into the existing interpolation instead.
- **Inline icons in text.** `UIFactory.Text` calls `ResourceIcons.Apply(t)`, which assigns a runtime
  `TMP_SpriteAsset` (atlas of all icons, material on the `TextMeshPro/Sprite` shader — borrowed from the default
  EmojiOne asset if `Shader.Find` misses in a build). So `<sprite name="energy">` works in every runtime text,
  tooltips and button labels included; emoji still fall through to TMP Settings' default sprite asset. Sprites are
  NOT tinted by `<color>` runs. The icon is sized to the current font's ascent (faceInfo left at pointSize 0), so it
  follows `<size=…>`. Built against the TMP 3.2 / ugui 2.0 source: tables are filled while `material` is null and the
  internal `m_Version` is set first (FromJsonOverwrite, reflection fallback) so TMP's legacy `UpgradeSpriteAsset`
  (which would wipe the tables and NRE on the null `spriteInfoList`) can never run; unicode 0xFFFE = name-only.
  If anything fails, `SpriteAsset` is null, a warning is logged once and tags show as text.
- **Where they appear:** HUD status strip (icon + stock/cap + net; pool icons via `GameHUD.PoolTag`), HUD hover;
  Planet View stats strip headers + hover; tray cards ("Cost [m]40 [e]30", "Gives [m]+1.6 [labor]+1 / Upkeep
  [e]-0.4", per day); placement running total, confirm/demolish panels, demolish/undo refunds; build-hover yield
  (`SurfaceBuildManager.PredictedYield`); building card (`BuildingGridPopup` Output/Upkeep); shipyard catalogue,
  ship designer costs, refit/class costs (Inspector), terraform costs, compact body panel; research node prices,
  queue button and cost line (pool icons); index buttons (a 13px "finds" badge + tooltip line) and the Survey tab's
  index toggles.
- **`ResourceMapMarkers`** (layer "ResourceMarkers" on the host map, above overlays/pieces/SurfaceFx, below the
  building card, hover frame and markers): while an index overlay is on (`IndexToggles`) and its level-2 survey is
  complete, the best ground gets that index's resource symbol — block-wise local maxima, best first, spaced across the
  horizontal wrap, never the bottom quarter of the floor→best range, ≤40 icons shared between active indexes. Rebuilt
  only when its key (world, surface, active indexes + completion, Dev Mode, `SurfaceIndex.DataVersion`) changes
  (checked 4×/s), reading `SurfaceIndex.Values` grids; pooled Images in
  normalised map space, sized ~1.5 cells clamped 14–26px, resized only when the map size changes. Not mirrored
  across the wrap seam (deliberate).

### QueueDragHandle.cs
The "≡" grip on a queue widget. Drag it to reorder the build/research queue; dragging the row body
still scrolls the list. Reordering moves the MODEL then re-sorts existing rows by sibling index — it
never destroys them, because destroying the row under the cursor would cancel the drag.

### DraggableWindow.cs
Drag a window by its title bar; brings it to front on click.

### TooltipManager.cs
- **`Instance`** (self-creating). **`ShowAboveRect(target, text)`**, `ShowAtCursor`, `Hide`.
- Cursor tips follow the cursor and flip/clamp to stay fully on screen. **`ShowAtCursorDelayed`** (used by
  `HoverTip`/`LiveHoverTip`) waits 0.28s unless a tip is up or was up in the last 0.3s. `HideIfAlive()` for
  OnDisable paths. HoverTip/LiveHoverTip hide their tip when disabled under the cursor; LiveHoverTip
  refreshes its text twice a second while hovered.

### OrbitControlPanel.cs  *(real-time orbit editor)*
- **`ShowFor(body)`** — follows the selection; loads slider values.
- Live edits: **mass** (quantized to whichever class it lands in), radius (updates habitability for
  planets), orbital speed, phase, inclination, eccentricity, vertical offset, **rotation speed**,
  **rotation direction (prograde/retrograde)**, orbit direction, ring visibility.
- **Rotation is not cosmetic.** Dragging spin below `RotationRules.MagneticFieldSpin` costs the world
  its magnetic field, which halves its atmosphere ceiling and sheds the air above it — and a live note
  under the slider says so. Spinning it back up returns all of it.
- **`RecomputeRealistic()`** — reset speed to the Kepler default. `Toggle/Hide`.

### StarInfoPanel.cs
- **`Show(star)`** — star attributes + a **Show Habitable Zone** toggle (disabled if the star has none).

### PlanetViewWindow.cs  *(HUD "Surface" — the world you develop)*
While the opening is choosing a world, the side panel is the starting-world card instead of any tab and the tab
strip is not built (`PlanetViewChooseWorld.cs`; see HomeworldOnboarding.cs).
**Terraform steps (2026-12-10)** — `OnTerrainStep(body, TerrainDelta)` (from TerraformRepaint) replaces the
per-step `RefreshIfShowing`: `TickTerrainSteps` (in Update) repaints only the changed cells of the map
(`SurfaceTextureRenderer.RepaintGridTextured` on `mapTexState`, coalesced per frame; full rebuild if it can't
patch), drops building drawings only when a changed cell is under a structure or queued job, and re-reads the
overlay + side panel at most every `TerrainRebuildInterval` (2 s). `RefreshIfShowing` remains for real
remodels (grid replaced).
Seven tabs over one shared surface grid:
- **Info** — name, type, size class, climate/weather prose, development density, survey state.
- **Sites** — the points of interest on this world (what the retired detailed-map window used to hang).
- **Build** — click a structure to pick it up; it rides the mouse as a loose ghost, then SNAPS to the
  grid over the map (its art = fits, red = doesn't). Controls (2026-10-11): left-click places a fixed
  structure (then Build confirms) or starts a drawn one (drag paints / drags the box, Confirm builds);
  **R rotates** (fixed only, and only advertised when the shape isn't square); **right-click puts the
  piece down** in one step, **Esc** backs out one step (confirm → shape → piece); **X toggles
  demolition** (fixed structures come down whole). Categories: Civil · Electrical · Agriculture ·
  Science · Industry · Military.
  **Refusals are always said where the player is looking** — one path for every reason: the cursor
  window's verdict line ("Can't build here: Mineral Index here 34%, needs 70% — try the highlighted
  ground"), the red ghost, a floating label at the tile on a refused click (`BuildPlacement.Flash`,
  shared by the brush, fixed clicks and pylon runs), the Confirm panels' "Can't build:" line, and the
  card's red/amber line (`CanPlaceType` reason, have-vs-need shortfall, index not surveyed / world's
  best below the floor). The hover verdict is `PlacementCheck`: CanPlace for fixed classes,
  `SurfaceBuildManager.CanStartAt` (this cell + the minimum footprint's cost) for drawn ones.
- **Infrastructure** — everything standing here: tier, condition, siting, and its grid.
- **Power** — the grid overlay (yellow = reach, blue = plants and relays, dull = dark) plus a balance per
  grid and a list of what's in the dark. Diagnostic only; the plants are placed from **Build**, since a
  second placement surface would mean a second copy of the ghost/confirm/rotation handling.
- **Survey** — the index overlays, each with its own colour ramp, plus a live per-tile readout.
- **Terrain** — the sandbox terrain editor. The one tab Dev Mode *gates* rather than opens.

**Placement without confirm (2026-12-09).** Releasing a paint/box stroke commits it (`CommitPaintedShape` →
`BuildPlacement.CanConfirm/Confirm`, queued and paid as before; a shape short of its class minimum stays painted
and says "needs N more"); a fixed structure builds on click (`OnGridClick` → `DoPlace`), except the founding
capitol and the colony landing hull, which keep their Build/Cancel confirm (`SettlesWorld`). One-tile fixed
classes (the Storage Facility) paint from the tray like the toolbox brush (`PaintsAsBrush` / `PollFixedPaint`,
one `EnqueueFixed` per cell crossed). The floating "n/min" tile counter is gone; the placement panel keeps
only Cancel. **Tray cards** are the button (whole card; `TrayCardHover` in PlanetViewToolbox.cs lightens on
hover and draws a white frame while held) and list `TrayCardStats`: "Gives" (+green) and "Upkeep" (-red)
per building at its smallest size on ideal ground.

**Paint method: brush by default, Area fill as a toggle (2026-12-09, PlanetViewToolbox.cs).** Click-drag painting
is the default for EVERY painted class; the rectangle is the toolbox's **Area fill** toggle (slot 7 above the
brush shape, `PixelIcons.AreaFill`, hotkey **B** — not with Ctrl; green frame/icon when on; `areaFill`, saved in
PlayerPrefs `PlanetView.AreaFill`; refused mid-stroke; toggling clears a half-painted shape). Per class:
- Free (farm, mine, ...): brush paints tiles into one building (`BuildPlacement.Paint`); Area fill drags a filled
  box built as one building (`BuildPlacement.SetBox`, min 1x1 for Free, 2x2 for Rectangle, NxN for Square).
- Square / Rectangle (Fusion Reactor, Geothermal Plant — 2x2 minimum): the brush **stamps the minimum footprint**
  (`StampSide` = `BuildPlacement.MinSide`, ≥2 for Rectangle; `PollStampPaint`): click = one 2x2 building, drag =
  more 2x2s on a lattice snapped to the first stamp (`StampOrigin`, never overlapping), each its own
  `SurfaceBuildQueue.Enqueue` job, all one Ctrl+Z stroke. Area fill drags one bigger square/rectangle as before.
- One-tile fixed (Storage Facility, Hydro Pump, Resonance Spire) and the toolbox Road/Storage brushes: brush =
  one per cell crossed; Area fill = drag a box, release queues one per empty cell (`PollAreaFill`/`FillArea`,
  clamped to `AreaFillMaxSide` 24, preview `DrawFillPreview`; brush size/shape ignored).
- Power-node chain and multi-tile fixed classes are unchanged (chain drag / one click).
**Minimum-footprint ghost:** a class whose minimum is bigger than a tile shows the WHOLE minimum footprint
(`DrawStampGhost`), anchored like the Planet Capitol's (hover cell = first corner, rest at +x/+y): its art when it
fits, else per-tile colour (structure colour = this tile is fine, red = not; all red when only the price/tech
refuses). The verdict (`PlacementCheck` → `StampFits`: `CanStartAt` on every tile) covers the whole footprint; the
cursor window adds "each 2x2: price". `GhostKey` includes the toggle, the area box and the stamp stroke.
`node tools/build-placement-audit.mjs` prints the ghost-vs-placed table for every class and fails on a mismatch.

**Planet stats strip (2026-12-09)** — bottom-middle, between the tabs and the modifier badges, on every tab
of an owned world: METAL / ENERGY / WATER / FOOD / RESEARCH with made (+green), used (-red), net per day and
stored/capacity (`WorldEconomy.Of` + `WorldEconomy.Stored` = since 2026-12-14 the sum of this world's cities'
own stock, `CityStock.WorldTotal`); hover = full breakdown. 3 Hz (`RefreshEconStrip`). The HUD's
resource readout is empire-wide: pooled stock / summed storage, plus the net rate = `WorldEconomy.Empire()`
(every owned world's books added, 1 s memo); the HUD hover lists the empire books.

`TabAvailable(tab, out why)` is the single gate, and it answers **in words** — a greyed tab that won't
say what's missing is a dead end. Milestones: visited → surveyed → deep-surveyed → claimed → settled.

Drawing: overlays are ONE point-filtered texture the size of the grid (a texel per cell), not a
GameObject per tile — a 40×20 world is 800 cells. Structures and the ghost are a few quads on top.
**Index overlay cost (2026-12-10)** — toggling an index is NOT in the window signature any more: Update
repaints the map alone on `IndexToggles.Version` (no side-panel/pieces rebuild). `PaintIndexInto` reads
`SurfaceIndex.Values` (no noise), reuses scratch buffers, per-band colour LUT, memoised texel blend.
`RefreshIndexOverlay` skips the repaint when kinds/world/size/DevMode/`SurfaceIndex.DataVersion` are unchanged
and every index is fully surveyed (no 5 s expiry any more); moon panes likewise (they keep the expiry).

2026-12-09 surface visuals:
- **City limits overlay** (`TickRangeOverlay` / `RefreshRangeOverlay`, layers "RangeOverlay" (wash) and
  "RangeEdge" (outline) under the power grid, both mirrored across the seam — `WrapMirror.range` / `rangeEdge`):
  up automatically whenever the Build tab is, on a world with a seat (not in Dev Mode). Per TILE from
  `CapitalRange.Excess`: the wash is one point-filtered texel per tile — light grey inside the limits and, since
  2026-12-14, the band PAST them shaded by its output penalty (`OutsideMult`: amber `RangePenaltyMild` at 80% →
  red `RangePenaltySevere` near 0%, clear from where a building would be non-functional); the outline is a `RangeOutlineGraphic` (UI/RangeOutlineGraphic.cs, one MaskableGraphic mesh) of
  stair-step runs along tile edges between in-range and out-of-range tiles (or the map's top/bottom), merged per
  row/column in `RefreshRangeOverlay` / `AddRangeColumnRuns`, drawn inside the in-range tile, `LinePx` (2.5)
  canvas px thick at every zoom (capped at 0.45 tile), corners squared via per-end adjust. East-west neighbours
  wrap (no seam line). `TickRangeEdge` pulses ONLY a `CanvasRenderer` tint (`SetTint`, no mesh rebuild; dark blue
  #1E3A8A, alpha 0.6–1.0 x the fade-in, 1.6 s period); the wrap mirror `ShareFrom`s the same run list and tint.
  Rebuilt only when `RangeKey` (`CapitalRange.LimitsSignature` + the outside-penalty curve) changes, checked twice a second.
  No manual toggle yet.
- **Selection glow** (`AddSelectionGlow` / `BuildSelectionGlow`, replaced the pulsing ring): a bilinear texture
  over the footprint's box + 1 tile, yellow at the polyomino's edge fading out over `SelGlowReach` (0.8 tile),
  plus a thin inner rim; cached per selection (`markerGlowKey`) so zoom rebuilds reuse it; `AnimateMarker`
  pulses only the RawImage alpha. The gold frame and the arrow are unchanged.
- **Construction fill** (`ConstructionFill`, `AnimateConstructionFill`): each queued job draws its art twice —
  the breathing ghost (`PieceGroup.art`, now a flat ~0.26 alpha) and a full-opacity copy (`PieceGroup.fill`).
  Every fill cell is clipped to the job's progress line, which runs from the footprint's lowest row bottom
  (0%) to its highest row top (100%): `anchorMax.y` and `uvRect.height` shrink together, so the finished art
  rises bottom-up across the whole footprint at true scale. Written only when a cell's fraction moves 1/32.
  Since 2026-12-10 the line follows `ConstructionFx.CladFraction(type, progress)`, not raw progress: the art
  rises in the CLADDING stage (40–90%) over the frame ConstructionAnim draws, and SWEEP builds (farm, road,
  water, solar) only reveal it from 88% (see "Construction animation" below).
Hover is POLLED (`ScreenToCell`), not `IPointerMoveHandler`, whose dispatch depends on the input module.

### Survey.cs — the two survey levels  *(rules + readouts, 2026-10-11)*
- **Level 1 (Survey)**: any `canExplore` hull at the world (docked in orbit). **Level 2 (Deep Survey)**:
  `canResearch` hulls only; a research hull ordered to deep-survey an UNMAPPED world maps it first (the
  Research order stays at the front while it runs level 1). Progress lives on the WORLD
  (`explorationProgress` + `surveyRows`, `deepProgress`), so a ship leaving or dying pauses it and any
  ship resumes it. Only the player has fleets, so nothing leaks through rival surveys.
- **`CanSurvey / CanDeepSurvey(b, u, out why)`** — the one order rule (ship panel, Inspector, right-click
  menu). The old three-tier `DeepResearch` ladder (Empire Tech 4/7 gates on a "tier" that no longer
  unlocked anything) is deleted.
- Readouts: `Active(b, out deep)`, `Progress`, `RatePerSecond`, `EtaSeconds`, `LeadShip`, `JobName`.
- **`Grant(b, level, discoverOres)`** — silent granted surveys (cradle moons level 2 at generation, the
  chosen homeworld level 2 with ores into the Codex). Charts every site, which the old hand-set grants
  did not (the home sites could never be commissioned).
- **Completions are one path each**: `UnitManager.CompleteGround(u, b)` / `CompleteDeep(u, b)` (u may be
  null) — rows filled, RP paid, ruins announced, sites charted, ores discovered, Vael clue revealed,
  Planet View refreshed. A research hull with nothing queued carries on from level 1 into level 2.
  **`UnitManager.DevCompleteSurvey(b)`** (Dev Mode only): Planet View Survey card button, Inspector
  overview button, hotkey **Ctrl+Shift+U** (Planet View world, else the selected world).
- **BAND SURVEYS (2026-12-10)** — both levels sweep the world in bands of **H grid rows**: the middle H
  rows (equator) first, then the band above (+y; row 0 = south pole), the band below, alternating out to
  the poles (pole bands may be shorter). Each band is swept **left → right across the full width**; a tile
  is revealed when the sweep line passes its column. **H from sensor tech** (`BandRowsTech`:
  `DesignBalance.surveyBandRowsByTier` {2,2,3,4,6} by `TechEffects.SensorTier`; Phased Sensor Arrays ≥
  `surveyBandRowsArray` 6). **Scan rate from sensor SIZE** (`ScanRate`): a designed ship = `surveyScanBase` 0.6
  + `surveyScanPerTile` 0.2 × sensor/scope tiles + `surveyScanPerSurvey` 2 × their survey stat, × (1 + role
  sensors bonus), capped `surveyScanMax`; catalogue research hulls `surveyScanScience` 2.2, others 1 (the
  standard Science design = 2.2 before role, Scout = 1.0). Level 1: `WorldSurveySeconds` = 200 s ×
  (cells/20 000)^0.55 → `TileSeconds` (÷ cells × hostility ÷ `ScanSpeed` = scan × (0.6 + 0.4 × hull surveyRate) ×
  `TechSpeedMultiplier`) → `BandSeconds(b,u,rows)` = rows × width × tile, floored at
  `surveyMinBandSeconds` 1 s per full band; `SurveySeconds` sums the bands (exponent 0.55 > 0.5 so a band on a wider world takes longer,
  per the owner; small/mid worlds come out faster than before, the biggest ~1.5x; `node tools/survey-check.mjs`). Level 2: `DeepSeconds` = the old
  tuned figure (`SweepSeconds` × 1.75 × indexes, scan rate relative to the class default) floored at bands × 1 s.
- **State unchanged**: level 1 = per-row fills `surveyRows` (share of the row swept from the left; a band's
  fill = its least-swept row; rows only rise, so a mid-survey H change just regroups rows); level 2 =
  `deepProgress` = share of the world's tiles in band order (`Reached` closed form per tile, `DeepFrontAt`).
  Band index / sweep position are derived, so saves need nothing new; a pre-band save's rows load as the same
  per-row progress (columns now count from the left). Level 1 ships **split** bands (`BandForShip`: the Nth
  unfinished band by id order); level 2 is **one sweep reading every index at once**, ships **combine** on it.
  `RevealOf` in progress reports `pass = Bands-1` (a reached cell is fully resolved, an unreached one empty);
  `CurrentIndex` is the index whose colour the front wears (cycles per band). The per-index "X index
  charted" notifications are gone (one completion report).
- Readouts: `BandStatus` / `BandLine` ("Band 3 of 9 — rows 12–13 — 42%"), `PacingTip` (band height + scan
  rate tooltip). Geometry for effects: `ActiveBlocks` (one full-width `Block` per band being swept, `frac` =
  sweep line), `DeepFrontBlocks`, `FrontBandOf` / `FrontOf`, `FadeColumns`. `tools/survey-check.mjs` ports
  the model and prints the duration table.
- Save format 3: `deepProgress` is authoritative; the "surveyed shows the Mineral index" inference runs
  only for format < 3 saves (it used to re-grant part of the Mineral index on every load).

### Survey rendering  *(UI/SurveyProgressUI.cs, UI/SurveyMapScan.cs, UI/SurveyShipBars.cs, Visual/SurveyScanFx.cs)*
- **`SurveyProgressUI.BuildSection`** — the SURVEY card at the top of the Planet View's Survey tab (world +
  moons with a survey running/part-done; live bar, ETA, ship, band line; pacing tooltip; Dev button).
  `StatusLine(b)` is shared with the Inspector overview.
- **`SurveyPaneStrip`** — two-line bar top-left of every map pane (job %, ETA, ship / band line), visible
  from any tab, "complete" note for 5 s.
- **Planet View** — `RefreshSurveyMarkers` draws a translucent full-width band per ship; `BuildFogTexture`
  clears tiles as the line passes and fades the last `FadeColumns` behind it (repaint ~15/s, 8/s on grids
  over 60k cells).
- **`SurveyMapScan`** — per band (host + moon panes): bright vertical sweep line + glow, a translucent wake
  behind it with a drifting scanline (scaled time: stops when paused), band frame on moon panes and for the
  level-2 front (index colour). Pooled, no per-frame allocation.
- **`SurveyShipBars`** — pooled screen-space bars over surveying ships (10 pixel cells, cyan Survey / green
  Deep), hidden at galaxy zoom, during the intro, and when the hull is concealed.
- **`SurveyScanFx`** — pooled LineRenderers per surveying ship: two latitude rings bounding the band
  being swept (`FrontBandOf`; coarse 24-gon level 1, fine 64-gon in the index colour level 2) and a scan fan
  from the hull that travels round with the sweep line; per world type tint/lift.

### SurfaceIndex.cs
Per-tile survey overlays, **derived not stored** — a stable hash of the terrain seed + position means
they cost nothing to save and survive a reload untouched (the same guarantee terrain already makes).
- `SurfaceIndexKind` — Mineral · **Geothermal** · Fertile · Weather · Solar · Water.
  `Get / Ramp / Name / Describe`.
- **Value grid (2026-12-10, overlay lag fix)** — `Get` reads `Values(b, kind)`: every tile's value baked
  ONCE per world+index (raws in one pass, the consolidation band built from those same raws, then the remap),
  reused by `GetStats`. Stale when `InvalidateStats` (marks it, array reused) / `InvalidateAll` run, or when a
  per-frame-checked stamp (surface ref, size, type, seed, terrainParams, atmospheres, solar max, biosphere,
  tidal lock, modifier flags, species, remodel) moves. `DataVersion` bumps on every bake/invalidation — key
  drawings on it. Hot loops should take `Values` once rather than `Get` per tile.
- `Field(b,x,y)` samples through `PlanetTerrainGenerator.SampleForIndex` (2026-12-10) — the cached geology
  while a world is being terraformed, so rebuilding the stats after each step re-runs only the climate half.
- **Molten Rock** (2026-12-10): `CrustHeat` 0.97, and `Geothermal` reads at least `MoltenGeothermal` (0.9) on
  it whatever the interior does — the Geothermal Plant's benefit. Mineral 0.08, Fertile 0, Shelter 0.1.
- **`Geothermal` was `Heat`, and it absorbed the tectonics overlay.** One index for "where is the crust
  hot and moving", because two systems describing the same ground could and did disagree — a red fault
  line could run across ground the Heat Index called cold. The field lives in `GeothermalMap`; selecting
  this index also draws the plate lines and the per-plate push arrows over it.
- **Per-index floors** (`Floor(k)`): **Mineral 70%, Solar 20% (since 2026-10-09), everything else 40%**. Under the floor an index is
  not drawn, yields nothing (`Productive(k, v)`) and refuses placement. Bands are 10% steps from the
  floor (`Steps(k)`: 3 for minerals, 6 for the rest). `ShowFloor` is now the MINERAL floor only;
  `EarthquakeManager` keeps its own 70% constant.
- **Three indexes are read ABSOLUTELY** (`IsAbsolute`), bypassing the per-world percentile
  consolidation: **Geothermal** (40 on a plate line, 70 radiated, 97+ a volcano — four systems compute
  from these), **Hydro** (water tiles 100; land rings 1-6 at 94-98 / 90-93 / 80-89 / 60-79 / 50-59 /
  40-49) and **Solar** (whole surface: orbit maximum from `SolarRegionMax` — ~100 at ring 1, ~55 at HZ
  centre, mid-40s at the HZ outer edge — minus 10 per atmosphere, ±10 per 1,500 m of elevation; a
  tidally locked world's night hemisphere reads 0, `SolarDaySide`). `SolarViable` = does any tile
  reach the floor; it gates both `Present` and the Solar Array.
- **Weather** is consolidated, but its patches are **storm zones** (`BuildStormField`, cached per world):
  equatorial weighting × (elevation contrast + land/sea contrast), box-blurred into zones.
- **Fertility**'s ceiling comes from climate (`FertileClimateCeiling`: closeness to 20-22 °C, +6 with
  ≥40% water) and its band is bottom-heavy (`BandCurve` 1.8), so 90s are rare except on a Fertile World.
- **World modifiers bend the consolidation** — coverage, ceiling and `BandCurve` (see WorldModifiers.cs).
- **`Unlocked(b, kind)`** — Mineral needs a survey (you see seams from orbit); the rest fill in as a
  science ship reads the world. That's the reason to go back.
- Ramps: brown (mineral), orange→red (geothermal), dark→vibrant green (fertile), blue→white (weather).

### WorldModifiers.cs + WorldModifierBadges.cs  *(this world has something interesting)*
- `WorldModifier` — TidallyLocked · HighQualityMinerals · VastMineralDeposits · ExtremeWeather ·
  FertileWorld · ContinentalPlates. Several can sit on one world.
- **`Has(b, m)`** is the only way to ask. TidallyLocked reads `b.tidallyLocked`, ContinentalPlates
  reads `b.hasTectonics` (derived, never stored); the rest are bits in `b.worldModifierFlags`, and
  FertileWorld additionally requires its climate to still hold (`MeetsFertileClimate`).
- **Tidal lock is rolled WITH ROTATION** in `SolarSystemGenerator.ApplyWorldPipeline` (spin 0 → no
  dynamo → no field), planets only, likelier close in. `OrbitController.FaceParent` keeps the map's
  centre meridian (the vertex with UV nearest 0.5,0.5) toward what it orbits. Spin Up breaks the lock.
- **Since 2026-10-11 the lock chance reads the star's TIDE** (`TideStrength` = solar masses / AU³, `TidalLockChance`):
  none under `TidalLockMinTide`, so red-dwarf habitable worlds lock more and far outer worlds never.
- The rest are rolled in **`GalaxyGenerator.Finish`** (`WorldModifiers.Roll`) once every surface exists.
  The odds come from the world now: High Quality Minerals 9% on an active crust / 3% quiet, Vast Mineral Deposits
  10% with plates / 4.5% without (and granted to every starting world), Extreme Weather 4% plus its `WeatherDrivers`
  (tidal lock, fast spin, warm seas, deep sky). Same draws in the same order.
- **`WorldModifierBadges`** — self-updating row of 22px framed icons, border = the index colour the
  modifier bends. Nothing before a survey, "?" at level 1, the real icon + description at level 2.
  Shown across the top of the Inspector Overview globe and under the Planet View map's bottom-right
  corner, level with the tabs.
- Art: `tools/make-modifier-icons.mjs` draws every badge **and the Fertility index's apple tree**
  (`Index_Fertile.png`) from character grids, plus `Art/_review/modifier-icons.png`.

### SurfaceBuilding.cs + SurfaceBuildManager.cs
- `SurfaceBuildingType` / `SurfaceBuildingInfo` — footprint `shape`, driving `index`, cost, output.
  Mine = L, Farm = 2×3, Geothermal = O, Solar = I, Wind = T, Habitat = S, Factory/Spaceport = blocks.
- **`Rotated / CellsOf / Footprint`** — 90° rotation, re-normalized so the piece stays under the cursor.
- `CellBuildable` refuses **Molten Rock** to everything but the Geothermal Plant (2026-12-10).
- **`CanPlace / Place / Demolish`** (85% refund, see below), `Occupied`, `Density`. `CanPlace` asks `CanPlaceType`
  for every world/empire gate (one copy, 2026-10-11) and adds the footprint, pending sites and price.
  `Place` is now only the two placements that settle a world (founding capitol, colony landing);
  spaceports and shipyards queue via **`SurfaceBuildQueue.EnqueueFixed`** (list price once, one
  structure's Labor, completes through `ForcePlace` as a rotated record, never a drawn shape).
  Unique classes count queued jobs (`SurfaceBuildQueue.CountQueued`). `ShortfallText` is the one
  have-vs-need wording (and flags a price over the storage ceiling); `MinimumCost` prices the smallest
  legal building; `PowerWarning` is the amber off-grid note. `tools/build-placement-audit.mjs` sweeps
  every class against these rules.
- **`EfficiencyAt`** — the average of the driving index across the footprint, **locked in at placement**.
  A mine on a seam pays forever; one on dead rock is a permanent mistake. `TickOutput` scales by it.
- `TickOutput` / `ResearchPerSec` pay through `SurfaceOutput` (siting × size × tech × condition × power ×
  synergy), then feed the factories (`Industry.Tick`). `AdjacencyBonus` = `SurfaceSynergy.Bonus`.
  `PredictedYield` adds the synergy and power-route preview for the piece in hand.
- `requiredTech` — gates a structure on research (`TerraformProjectInfo.requiredTech`'s twin). Checked in
  `CanPlace`; Fission needs F1, Fusion needs F2.
- **Dev Mode builds instantly** (2026-10-11), on top of being free: `SurfaceBuildQueue.FinishNow` on enqueue/unpause,
  `UnitManager.CompleteDevBuilds`, `TerraformManager.CompleteDevProjects` and `ColonyManager.CompleteDevConstruction`
  (city founding, yard/lab tiers), each through its normal completion path; `GameMode.SetDev(true)` finishes
  everything already queued (`FinishAllConstruction`). Paused jobs stay paused. Build-time readouts go through
  `GameMode.BuildTimeText`, which says "Dev: instant build".
- **Demolish refunds (2026-12-09):** a structure still under construction (a `SurfaceBuildQueue` job) can be
  selected in Demolition Mode (whole job) and refunds EVERYTHING paid (`SurfaceBuildQueue.Cancel`); a fully
  built one refunds `DemolishRefund` = 85%, rounded up per resource (`RefundPart`, `RefundOfCut` — drawn
  buildings refund the marginal BuildScaling price of the cut tiles, fixed records their list price once).
  `BuildDemolition.AffectedJobs / RefundParts`; the demolition hover, banner and panel quote both.
- **Water collectors** (2026-12-09, appended `DesalinationPlant`, `HydroPump`; Agriculture tab, no tech): Fixed 2x2
  Desalination Plant (110/70, 20 days, 2.5 water/day at 100% Hydro, draws 1.2) must TOUCH the open sea; Fixed 1x1
  Hydro Pump (45/20, 10 days, 1.0 water/day, draws 0.3) within `pumpLakeReach` (2) of a lake or river. Both read the
  Hydro Index for output, are exempt from the Hydro survey gate (`CellBuildable`), and are sited by
  `WaterSupply.SiteOk` in `CanPlace`. Art is code-drawn in BuildingArt (`DrawSite`; the pump's site is 16px).
  **Farmland no longer makes water** (it was the only water income; 0.3/s removed).
- **`FindSpot(b, t, …, SpotRule)`** — `SiteRules` (default: + WaterSupply.SiteOk, as the player's placement),
  `Ground` (cells only), `NearWater` (a seat must be near liquid water whoever builds). **`FindSeatSpot`** = near
  water if the world has any, else any ground (rivals' capitols, `EnsureColonySeat`).
- **`EnsureColonySeat` never fails on load** (2026-12-09): near water → any clear ground → `ClearSeatSite`, which
  takes the cheapest 2x2 (fewest tiles of DRAWN buildings or 1-tile pieces — roads, fields, housing, pylons — cut
  with `DemolishCells`, no refund; open water a last choice, placed as a raw record if the cell rules refuse it).
  Fixed multi-tile structures and queued ground are never cleared. Warns only when even that is impossible, and
  says nothing for a rival's world.
- **Housing follows the seat** (2026-12-09): `Habitat` ("Habitat", frontier) only while the world has no Planet
  Capitol; `CityBlock` ("City", Free, denser/dearer) only once it has one — `SurfaceBuildManager.OfferedOn` hides the
  other card, `CanPlaceType` refuses it; upgrading the Colony Ship Base (now an **Upgrade to** button in the
  Infrastructure list, `HasUpgrade`/`CanUpgrade`/`Upgrade`) swaps the tray. Existing habitats keep working.
- **New cities** (2026-12-09): `Town` is placeable (Fixed 2x2, Civil, 320/220) on a world that `HasCity` (capitol,
  City Center or grown City), even outside the city limits. A tray-built Town is `PlacedBuilding.founded` (set in
  `SurfaceBuildQueue.Complete`): a small seat whose city limits are `townRange` (3), never promoted by CityGrowth,
  and upgradable to a **City Center** once `b.population >= townUpgradePop` (40 units). Grown towns (founded=false,
  every old save) behave as before. `CityCenter` (Fixed 2x2, `SO_CITYCENTER` "Urban Charters", 600/450) ≈ 85-90% of a
  capitol, carries the full city limits (`CapitalRange.AnchorRange`/`IsCitySeat`; `IsSeat` still means THE seat).
- Painted buildings count per tile where something counts "structures": `ColonyFacilities.Units` (TotalStructures,
  HousingSources), `Carrying.CityCap` scales painted housing by `SizeMult`.
- `allowMultiple` — opts out of `OneOfEachPerWorld`. Power infrastructure only: a grid you may build one
  relay for is not a grid. `uniquePerWorld` still wins over it.

### PowerGrid.cs  *(adjacency power with a hop limit, 2026-10-11)*
**Electricity as a place rather than a number.** Plants project a disc (2-4 tiles × tier); a Power Node
projects 7 once it is itself energised (a repeater); every other building **conducts by contact, up to
`MaxContactHops` (3) buildings**. Hop 0 = a plant, a live pylon, or anything with a tile in their disc;
hop k = touching a hop-(k-1) building. Past the limit a building is **too far**: off-grid, tagged and
listed as such. A grid = a connected component of energised buildings (every one contains a plant).
- **Derived, memoised across frames.** `Build` runs rounds of BFS (pylons switch on as they are reached),
  then union-find. The topology is cached per world and rebuilt only when the buildings' structural
  signature changes (records, types, tiers, cells) or `Invalidate()` is called; the numbers (generation,
  draw, served) are refreshed once a frame without allocating. Every mutation still calls `Invalidate()`.
- **City limits ARE the seats' reach (merged with the build range 2026-12-09).** A seat (capitol / colony base),
  City Center, founded Town, grown City/Town and Logistics Hub light exactly their `CapitalRange` circle
  (`AddReach` → `CapitalRange.CircleOf` / `AddCircleCells`), so the build boundary and the power boundary are one
  line. The Logistics Hub is a **substation**: `IsRelay` (with the Power Node) — it projects its circle once
  energised. Power Nodes are unchanged (exempt from the build gate, 7-tile relay disc): they link separate cities'
  grids and reach off-limits outposts. `ReachOf` returns the circle's radius for those classes.
- **Draw scales with size, and with distance**: `DrawOf(p)` (base) = powerDraw × LevelMult ×
  `BuildScaling.CostMultiplier(tiles)` for a drawn footprint; **`DrawOf(b, p)`** = that × (1 +
  `CapitalRange.TransmissionLoss`) is THE draw — the grid's demand/Allocate, `WorldEconomy`, the building popup.
  `DrawFor(b, info, cells, tiles, drawn)` is the placement version (`ProspectText` quotes it). Per-tile draws were cut to match (Mine 0.4, Farm 0.15, Factory 0.8, Refinery 0.6, Lab
  0.5, Centre 1.0; Shipyard 1.5 and Spaceport 1.5 are whole fixed structures).
- **Shortfall is shared NEAREST FIRST** (`Allocate`): hop-0 consumers are served in full before hop 1 gets
  anything, and so on — a short grid browns out from the ends of its chains. `ServedOf(b, p)` is a
  consumer's own share; `PowerFactor` = `Lerp(UnpoweredFactor, 1, ServedOf)`.
- `UnpoweredFactor` is the **emergency backup, 0.15** (was 0.35) — the same floor off-grid and on a starved
  grid, so connecting is never worse than not, and a collapsed colony still trickles metal.
- Queries: `NetOf`, `LinkOf` / `HopOf` / `TooFar` (hop, the neighbour it is fed through, the disc that
  lights it), `NeighboursOf` / `OwnerAt` (the cached contact graph SurfaceSynergy also uses),
  **`ProspectFor` / `ProspectText`** (the placement preview: lit directly, via N buildings with K hops left,
  or too far), `CanPlantNodeAt` (respects the limit), `ReachText` (the card's words), `GridColor(index)`.
- `served` vs `SteadyServed` — Tick runs ~1/s, the UI every frame, so served is derived from state.
- `Dead` — nothing generating; `Failed` — dead and the bank is empty. Charge lives on `PlacedBuilding.stored`.
- `PowerNet.projectors` is now only plants + live relays (it used to hold every member, so "pylon" counts
  counted farms); `members` is everything on the grid; `consumers` is sorted nearest first.

### Industry.cs + SurfaceSynergy.cs  *(the industrial chain and placement synergies, 2026-10-11)*
- **Mine** extracts metal (Mineral Index). **Refinery** reads no index any more: since 2026-12-09 it is the mines'
  SUPPORT BUILDING (see SupportBuildings.cs below) and gets +25% per touching mine itself; 0.4 metal/s of its own. **Factory** makes no metal: it makes **Industry** = 1 × its
  output multiplier, worth +15% construction speed on its world per point (cap +100%), eating 0.25 metal/s per
  useful point only while the world's build queue has a running job (`Industry.Tick` from `TickOutput`;
  `SurfaceBuildQueue.Tick`/`Eta` multiply by `Industry.SpeedMult`).
- **`SurfaceOutput`** is the one set of production formulas (Metal/Water/Research/Energy/Storage) — the tick,
  `WorldEconomy`, the card all read it. `Storage` scales a depot drawn bigger than its authored shape.
- **`SurfaceSynergy.Bonus(b, p)`** is the one adjacency function (`SurfaceBuildManager.AdjacencyBonus` now
  forwards to it). Adjacency rules: Mine→Refinery, Refinery→Factory, Storage Facility→industry +10%, housing→
  industry +5% each (cap 15%), Lab↔Centre +10% (cap 30%); PLUS one support Part (`SupportBuildings.BestFor`);
  total cap +75%; a source contributes in proportion to its own power factor and condition. `Parts`/`Gives`
  itemise it for the card (Gives includes a support's area targets; the card counts repeats "3× Farmland +20%");
  `PreviewText`/`PlacementSummary` say it under the ghost and on the confirm panel. `Invalidate` also clears
  SupportBuildings' cache. Farms now multiply food (`Carrying.FoodSupply`) and growth
  (`SurfaceBuildManager.PopGrowthPerSec`, the card) by (1 + Bonus) — their only synergy is the Irrigation Hub.
- `tools/industry-power-check.mjs` ports the hop rule, the sharing, the synergy caps, the opening balance and
  Industry, reading every constant from the C#.

### SupportBuildings.cs + UI/PlanetViewSupportOverlay.cs  *(area-of-effect support buildings, 2026-12-09)*
- **One model, three families** (`Families`): **Refinery → Mine** (tech `I2` "Refineries", id kept), **Power
  Distribution → power plants** (Electrical + energyPerSec > 0; NOT the capitol/cities any more; tech `PH_GRIDDIST`
  "Switchyards", Power, T1, 60, after PH_PWR_FISSION), **Irrigation Hub → Farmland** (appended
  `SurfaceBuildingType.IrrigationHub`, Agriculture, Free 1-tile, 70/45, 16 days, draws 0.3/tile, aquaticWater; tech
  `AG_IRRIGATION` "Irrigation Networks", Expansion/Society, T1, 60, no prereq; art code-drawn in BuildingArt.DrawTile).
  A support boosts ONLY its family's targets whose footprint overlaps its AREA.
- **Area** (`AddArea`, footprint included; longitude wraps, poles clip): Chebyshev square of radius
  `Radius(tier)` = tier + 1 (2026-12-13: tier 0 is 3×3 round a 1-tile building; was a "plus" ring), max `MaxTier` 5. Tier = Support Reach I..V researched
  (`SUP_REACH1..5`, shared by all families, Industry/Engineering, costs 120/180/240/300/360, chained off F1).
- **Strength** = `BaseBonus` 0.20 + `BonusPerStrengthTech` 0.05 × Support Efficiency I..IV (`SUP_YIELD1..4`,
  shared, 140/210/280/350, chained off F1) → +40% max. **No stacking**: a target takes its strongest support
  (× that support's power factor and condition, except for plants). Research is the OWNER's (TechManager for the
  player, FactionResearch.Has for rivals).
- **Memo**: `CoverOf` per world (coveredBy / covers), rebuilt when a no-alloc signature of the building list or
  the reach tier changes, or on `Invalidate`. `BestFor`, `TargetsOf`, `PreviewGets` / `PreviewGives` (the ghost),
  `RoleLine` (Industry.RoleLine delegates), `TrayGain` (the tray card's Gives line).
- **Placement highlight** (`PlanetViewSupportOverlay.cs`, partial PlanetViewWindow, `TickSupportOverlay` from
  Update): while a support OR one of its targets is held on the Build tab, every standing support of that family
  shows its area — fill = family colour (Mineral / Fertile outline colour, energy yellow) 40% toward white at ~28%
  alpha, a 1-texel #9AA0A6 edge tracing tile edges incl. inner corners, 8 texels/tile (4 on >8000-cell worlds).
  Layers "SupportAreas" + "SupportAreaGhost" are made lazily just under Pieces; the map texture is copied to a
  child of the wrap mirror root (under its pieces). Rebuilt only when `SupportKey` (family, tier, that family's
  buildings) changes (checked 4×/s) — the ghost (a held support's own prospective area, bbox-sized texture,
  unwrapped) only when cursor cell / rotation / BuildPlacement.Version / tier changes. SurfaceFx's hover/select AOE
  draws a STANDING support's area; held supports are left to this overlay.
- **Geothermal Plant** (same change): `requiredTech = "EN_GEOTHERMAL"` ("Geothermal Tapping", Industry/Engineering,
  T1, 50, after F1); hidden from the tray (`SurfaceBuildManager.OfferedOn`) and refused in `CanPlaceType` on a world
  where `GeothermalMap.Active(b)` is false (no plates, no hotspots — world-level, survey-independent). Standing
  plants keep working; the onboarding power step's fallback list goes through CanPlaceType so it skips it.
- `tools/industry-power-check.mjs` §4 checks the five adjacency rules, the three families, the tiers, the cap
  and the no-stack rule; `tools/build-placement-audit.mjs` now reads TechContent's tech ids too.

### PowerGridBadges.cs  *(UI — which grid is everything on)*
While the power overlay is up: a tag on every building in its grid's colour (`2` direct, `2+1` fed through one
building, red `x4` too far — its tiles washed red — and `!` unreached), and a **grid list** in the map's
bottom-left corner (health, supply/demand, plants/pylons/users/caps). Clicking a row highlights that grid's
buildings. Wired in PlanetViewWindow next to the building card; `Covers()` is part of `OverMapChrome`.
SurfaceFx's power flow draws a thin **adjacency link** from each contact-fed building to the neighbour it takes
power from.

### SurfaceFx.cs — FARMERS  *(the orange-yellow machines on the fields — 2026-12-09)*
Replaced the old per-Farm `Kind.Mover` (a bounding-box ping-pong that ran off non-rectangular fields).
- **Patches**: every Farmland tile (all pieces, every drawn cell via `SurfaceBuildingDatabase.Footprint`, x
  wrapped) → 4-connected components with east-west wrap (`FarmNeighbour`). Separate patches never share
  farmers. Rebuilt only when `FarmHash` (farm identity, origin, rotation, drawn cells, map size) changes —
  it is also folded into `BuildSignature`, so a repaint with the same tile count still relays out.
- **Count**: `ceil(tiles / FarmTilesPerFarmer=3)` per patch, capped `MaxFarmersPerPatch` 24 and `MaxFarmers`
  160 per world.
- **Areas**: patch tiles sorted in a serpentine sweep (`SerpCompare`: rows by y, even rows by unwrapped x
  ascending, odd descending), cut into consecutive runs of ~3; if any run is disconnected, areas are
  BFS-grown from the first unassigned tile in sweep order and the smallest merged into its smallest
  neighbour until the count is right (always connected).
- **Routes** (cyclic `FarmWp` list per farmer): per tile three furrows at y+0.27/0.5/0.73 between
  x+0.2 and x+0.8 (direction by row parity), `WpHarvest` at the end of the last; then BFS tile centres
  through its own area to the next tile. Every point is ≥ `FarmInset` 0.2 inside its tile and every leg
  joins points of one tile or two edge-adjacent tiles, so farmers never leave farm ground.
- **No overlap**: areas are disjoint; plus `farmOcc` per tile — claim before entering, free on arrival,
  wait if held, reverse the route after a staggered timeout. Min separation 0.4 tile (farmer 0.27 × 0.17).
- **Harvest/yield**: `RefreshFarmPace` (1 Hz) — quality = efficiency × LevelMult × health × (1 + SurfaceSynergy)
  × PowerFactor; pace = clamp(0.45 + 0.55·q, 0.45, 1.6) when powered, 0.25 crawl (no harvest, dimmed
  colour) when unpowered, 0 (idle) when q ≤ 0.02. Harvest beat 1.1 s → 0.4 s with q, 2–6 chaff puffs,
  and a throttled floating Food icon (`ResourceIcons.TextureOf(Food)`, ≤ 1 per 3 s, pool of 4).
- Drawn on `animLayer` (so the seam twins copy them; `TwinLayer` now skips a hidden layer), rotated to
  heading, x wrapped into [0, W). Farmer images and `Particle` records are pooled; the tick allocates nothing.

### Building art by species, merging, and BuildingAnimator  *(UI/BuildingArtSpecies.cs, UI/BuildingArtScript.cs, UI/BuildingAnimator.cs — 2026-12-09)*
- **One art style per species.** `BuildingArt` is now `partial`. `BuildingArtSpecies.cs` re-skins every building's art (the generated PNGs, the code drawings and the script drawings) for the owner's species (`BuildingArt.SpeciesOf(body)`: the player's species, or a rival's `FactionAI.ProfileFor(f).speciesIndex`). It does this by remapping the art palette onto per-species ramps (walls, steel, glass, roofs, accents, ink), adding a species plinth and wall texture, and using the species' lamp and glow colours.
  - Terrans: concrete and glass.
  - Aquarii: pearl and coral, with bio-light spots.
  - Pyrothians: basalt and crystal, with lava seams and ember veins.
  - Cryithn: ice and aurora, with snow caps.
  - Sylvans: bark and canopy, with moss, vines and flowers.
- **Art fills the whole square.** There are no inset margins: a 1x1 fills its tile and a 2x2 fills all four. The black outline runs round the outer edge of the footprint. Selection, hover, construction fill and badges are separate layers above the pieces, so they still read.
- **Painted buildings merge with their neighbours.** This covers every type that is not Fixed, Square or Rectangle (`BuildingArt.IsPainted`).
  - Connected-texture autotiling uses an 8-neighbour mask: edges, outer corners and inner corners. A joined side drops the outline, and a connector (pipe, root, lava channel, ice tunnel) bridges the cells.
  - Merging is across pieces of the same standing type, not just within one piece.
  - It is wrap-aware across the east-west seam. Queued ghosts merge toward standing buildings, but standing buildings do not merge toward ghosts.
  - Textures are cached per (type, kind, species, mask, livery) in `styledTex`. `PieceSig` includes the species.
- **`BuildingArtScript.cs`** is a small drawing language: `@Type kind` entries using rect, frame, hl, vl, line, disc, ring, ell, dome, px and rep, with PAL colour names or `#rrggbb`. It holds the art for buildings that had no generated PNG, plus all the species-unique buildings. Order: script, then PNG, then code fallback.
- **Preview:** `python tools/building-preview.py <out.png>` is a PIL port of the same pipeline. It renders every type for every species (painted types as a merged block). **Keep it in sync** when changing the palette, plinth, connector or script code.
- **Species-unique buildings** (`SurfaceBuildingInfo.requiredSpecies`, `SurfaceBuildingDatabase.IsSpeciesUnique`). The tray offers them only to that species (`OfferedOn`), and `CanPlaceType` refuses everyone else. AI rivals do not build them.

  | Building | Species | Effect |
  |---|---|---|
  | Arcology | Terrans | Housing 60 + research + storage |
  | Tidal Generator | Aquarii | Power; must touch the sea |
  | Spawning Reef | Aquarii | Housing; painted |
  | Magma Forge | Pyrothians | Metal, no power; needs geothermal |
  | Resonance Spire | Pyrothians | Research |
  | Deep Archive | Cryithn | Research + storage |
  | Cryo Vault | Cryithn | Painted storage, 1.6x a Storage Facility |
  | Sun Grove | Sylvans | Painted power + growth |
  | Mother Tree → "Elder Tree" | Sylvans | RETIRED for new builds 2026-12-10 (the Sylvan capitol is the Mother Tree now); standing ones keep working |

  Housing lists: `Carrying.CityCap`, `ColonyFacilities.IsHousing`, `SurfaceLabor`, `SurfaceSynergy`, `PlanetViewWindow.LaborOf`.
- **`BuildingAnimator`** is a MonoBehaviour on the SurfaceFx object, attached in `SurfaceFx.Create`. It animates every class except Farm and StorageDepot (`Owns`); `SurfaceFx.RebuildEmitters` skips the classes it owns.
  - It has its own layer under SurfaceFx's content and its own seam twins.
  - Effects are rebuilt only when the signature changes (buildings or jobs; checked every 0.5 s). Per-building status is refreshed every 0.25 s.
  - **Tempo:**
    - Consumers run at 0.2..1.15 of normal speed, by the share of power they are served (`PowerGrid.ServedOf`). Unpowered buildings are dimmed, stutter, and blink a red warning.
    - Generators run by their efficiency; wind turbines by their tile's Wind Index.
    - Condition multiplies tempo by (0.5 + 0.5 x health). Below 60% health a building smokes and sparks.
    - Factories slow to 0.35x when nothing is being built (`Industry.Busy`).
    - Construction sites are drawn by ConstructionAnim (next section); `AddConstruction` steps aside while
      `ConstructionAnim.Handles` (the old generic crane + weld is the fallback only).
  - Phases are hashed from position. Organic species breathe their lights; the others blink.
  - **LOD:** nothing below 6 px per tile; below 14 px, only each building's primary effect, at half the particle rate.
  - **Caps:** 900 persistent images; a fixed pool of 240 particles. Textures are made once; there are no per-frame allocations.

### Construction animation  *(Visual/ConstructionFx.cs, UI/ConstructionAnim.cs, UI/ConstructionAnimRecipes.cs, UI/ConstructionAnimGraphic.cs — 2026-12-10)*
Every queued surface job's site looks like what is being built, in the owner's race, and moves on GAME time.
- **Where:** `ConstructionAnim` is attached by `BuildingAnimator.Attach` (one line) to the SurfaceFx object. It draws
  ONE `ConstructionAnimGraphic` (a MaskableGraphic mesh: a quad list in grid units, one procedural 8-sprite atlas,
  colour per vertex) just above BuildingAnimator's layer and below SurfaceFx's content, plus a seam twin that draws
  the same list one world over (`ShareFrom`). It only reads `SurfaceBuildQueue.Peek` and the building list.
- **Categories** (`ConstructionFx.TryCategory`, an explicit case per `SurfaceBuildingType`; `node
  tools/construction-anim-check.mjs` fails on any unmapped type and prints the table):
  - Mine (Mine, Deep Core Mine): pits dug, spoil piles, drill rigs raised with spinning bits, a hauler.
  - Farm (Farmland): plots tilled row by row on a serpentine, sprouts following; the machine is the race's.
  - Power: thermal (Combustion, Steam Turbine, Fission, Fusion) = lattice, cooling towers rising and steaming, a
    core glowing on; geothermal = bores then vents breathing faster; solar (Solar Array, Sun Grove) = racks then
    panels laid one by one; wind = masts, then rotors fitted and spun up; grid (Power Node, Capacitor, Power
    Distribution) = an A-frame pylon, cables strung, an arc when energised.
  - Factory (Factory, Refinery, Magma Forge, Orbital Foundry): girders level by level, welding at the top level, a
    crane swinging, a stack topping out with its first smoke.
  - Housing (Habitat, City Block, Settlement, Town, City, Arcology, Spawning Reef, Mother Tree): floors stacking in
    scaffolding, workers on the boards, windows lighting one by one.
  - Lab (Research Lab/Center, Particle Accelerator, Deep Space Array, Cultural Institute, Resonance Spire, Deep
    Archive): a round pad, a dome closing segment by segment (each carried in), lit from inside, antenna.
  - Spaceport (Spaceport, Surface Shipyard): pad poured outward, markings painted, a gantry rising, its arm swung,
    landing lights chasing.
  - Storage (Storage Depot, Storage Facility, Cryo Vault): racks, crates delivered from outside the plot and stacked.
  - Water (Hydro Plant, Hydro Pump, Desalination, Irrigation Hub, Tidal Generator): trench, pipes laid, intake
    housing, water filling with ripples.
  - Road (Road, Logistics Hub): a paver sweeping along the painted run (job.cells order), gravel ahead.
  - Civic (Capitol, Colony Ship Base, City Center, Planetary Administration): stepped plinth, colonnade, pediment,
    flag run up, spotlights. Defence (Proving Grounds): berm, walls built round in turn, turret ring, gun, searchlight.
- **Stages by `job.Progress`:** survey 0–6% (stakes at the footprint's real corners, a scan line, a surveyor; also
  while materials are still hauling, `deliveryLeft > 0`), foundation 6–22% (dug, then poured row by row), frame
  22–48% (`FrameFraction` 20–56%), cladding 48–86% (the real art rises: `CladFraction` 40–90%, everything structural
  in the overlay is clipped ABOVE that line so the art swallows the frame), finishing 86–100% (cranes come down,
  lights on, tidy-up dust). SWEEP categories (farm, road, water, solar) lay their own surface cell by cell and their
  art rises only from 88%.
- **Race flavour** (same mechanics; `ConstructionFx.Race(sp)`; spark = RaceVfx `tracerColour`, Pyrothian pour =
  `damageColour`, smoke = `damageSmoke`, lamp/glow = BuildingArt): Terran steel members, a lattice crane with a
  yellow-and-black jib and hook, hard-hat workers, weld flashes and streak sparks, brisk triangle-wave swing;
  Aquarii bowed pearl members with teal ball joints, a two-segment hydraulic arm spraying a water jet, drones,
  bubbles; Pyrothian basalt with pulsing glowing seams, columns CAST with a molten top, a magma ladle that drips,
  embers, molten pours that cool; Cryithn lattices of growing glinting crystals, a levitating crystal holding the
  load in a beam (no mast), frost glints, slow (pace 0.65); Sylvan vines with leaves as members, a curling tendril
  for a crane, beetle workers, spores and falling leaves.
- **Events** (found by watching, no hooks): a job leaving the queue finished → completion flourish (glow pop, ring,
  dust puff, race burst, lights coming on); unfinished → dismantled in dust; a building disappearing → demolition
  (collapse, chunks, dust cloud; skipped when something new stands on it, or for mass changes > 12); a building's
  level or type changing → upgrade (scaffold wrap, sparks, shine sweep, pop). Nothing fires for changes made while
  the window was shut.
- **Budget:** only sites inside the viewport (`RectMask2D`) are drawn; at most `ConstructionFx.MaxAnimatedSites`
  move (Combat effects quality High/Medium/Low = 24/12/5, running jobs first), the rest are a still picture of their
  stage; particles 320/180/80; events 10/6/3. Nothing below 6 px per tile; no particles or workers below 14 px.
  Per site ≤ 220 quads, overall ≤ 6000. Sites, events and particles are pooled; the frame allocates nothing; while
  the game is paused and the view is still, the mesh is not rebuilt. Motion is game time capped at 3x speed.
- **Preview without Unity:** `node tools/construction-anim-preview.mjs <outDir>` (a line-for-line JS mirror with
  its own rasterizer) writes per-race category × stage sheets, power variants, a race comparison, motion frames and
  the events. `ONLY=terran,events` limits it. Keep it in step with the C#.

### Surface traffic  *(Systems/SurfaceTrafficRoutes.cs, Visual/SurfaceTraffic.cs, Visual/SurfaceTrafficArt.cs — 2026-12-10)*
Little haulers, shuttles, lifters and crawlers going about a world's business on the Planet View.
- **Where:** `SurfaceTraffic.Attach(fx)` (one line in `SurfaceFx.Create`) adds a "SurfaceTraffic" layer, kept as the
  last sibling of the SurfaceFx root, so craft fly over buildings, pieces and construction. One `MaskableGraphic`
  (`SurfaceTrafficGraphic`), one 256×128 atlas (`SurfaceTrafficArt.Atlas`), so one batched draw, with seam twins
  emitted at `WrapSide · mapWidth` when the map wraps.
- **Plan (`SurfaceTrafficRoutes.Build(body)`):** buildings become `TrafficNode`s and the trips between them become
  `TrafficLane`s (max 120), each with a weight, a craft, a ground/air flag and a path. It is rebuilt only when
  `Signature(body)` changes (buildings, jobs, population/10, `TradeRoutes.Version`, `OrbitalStructures.Version`) or
  `SurfaceBuildQueue.OnChanged` fires.
  - Freight follows real chains: Ore Mine → Refinery (else storage); Refined metal Refinery → Factory; Parts
    Factory → Spaceport; Harvest Farm → nearest housing; Fresh water Desalination → housing; Fuel Mine/storage →
    Combustion plant; Fuel cells storage → Fusion reactor (by lifter). Freight is a round trip: out loaded, unload,
    back empty.
  - Data couriers go from labs to the Research Center (or the seat).
  - Commuters go from housing to the two nearest workplaces; their weight scales with that housing's share of
    the population.
  - Officials go from the seat to city centres.
  - Repair crews go from the nearest storage to any building under 97 % health. They hover over it with sparks.
  - Orbital shuttles take off from every Spaceport (weight grows with √pop and trade routes), or from the seat if
    there is no port. They land anywhere on the port's footprint.
  - Construction convoys come from `SurfaceBuildQueue` jobs (not Road jobs, since ConstructionFx paves those), up
    to the setting's convoy cap. Crawlers (1 + tiles/3, max 3) and a lifter for big jobs or Cryithn/Sylvan leave the
    nearest `MaterialDelivery` storage point. They are timed to arrive as `deliveryLeft` runs out, then park round
    the site and work (nudging, sparks, a girder on a cable) while it builds. They go home when the job leaves the
    queue. With no storage point, the crew drops from orbit.
  - Ground craft use road BFS when both ends are within 2.6 tiles of the same road network. Otherwise they go
    straight, but never over water unless the craft skims; if a ground route is impossible, a lifter flies instead.
- **Density:** `D = 1.4·√pop + 1.1·√(goods/day) + 0.45·structures + 0.05·road tiles`, where
  structures = Σ max(1, tiles/4). D is the number of craft aloft, spawned per lane by Little's law
  (rate = D·weight share / trip time). A fresh colony gets ~7 craft and a developed capital ~45.
- **Races** (`BuildingArt.SpeciesOf(body)`; a rival's world shows its owner's race):
  - Terran: boxy wheeled haulers, VTOL shuttles, red/green nav lights.
  - Aquarii: hover-skimmers that cross water with wake streaks, mist trails.
  - Pyrothian: heavy tracked crawlers, ember exhaust, slower.
  - Cryithn: crystal gliders with glint trails; the hauler skims.
  - Sylvan: seed-pod flyers (the hauler flies too), leaf-wing lifters, falling-leaf trails.
- **Motion:** takeoff/landing phases with downwash dust, rings and a flashing landing light. Craft bank into
  turns, and flyers grow and cast offset shadows by altitude. Orbit climbs and descents have contrails. Ground
  craft keep right on roads and kick up crawler dust. At night (`RotationRules`-driven terminator) there are
  headlights, beams, tail lights and a light pool.
- **Hover:** the nearest craft within max(0.45 tile, 11 px) gets a ring, its route dots and a tooltip such as
  "Ore: Mine → Refinery (returning empty)" or "Construction crew → Factory (hauling materials from Storage
  Facility, ~3 days)". Hover is off while a building is held.
- **Budget:** setting "Surface traffic" (Settings → SHIPS, beside Combat effects; PlayerPrefs `Graphics.SurfaceTraffic`, default High). The caps are:

  | Setting | Craft | Particles | Convoys |
  |---------|-------|-----------|---------|
  | High    | 140   | 420       | 10      |
  | Medium  | 80    | 240       | 6       |
  | Low     | 36    | 100       | 3       |
  | Off     | 0     | 0         | 0       |

  Only the viewed world is simulated. Everything is pooled and the frame allocates nothing. No draw happens below
  5 px per tile, and no particles below 9 px. Traffic runs on game time (`√timeScale`, so 5x does not look frantic)
  and stops when paused.
- **Preview without Unity:** `node tools/surface-traffic-preview.mjs <outDir>`. It uses `tools/surface-traffic-lib.mjs`,
  a JS port of the plan, sim and emit code that parses the sprite grids from SurfaceTrafficArt.cs. It writes per-race
  capital, close-up, night and colony sheets plus the atlas, and prints craft census and hover lines. Keep it in step
  with the C#.

### Species economies, the Sylvans and the Food stockpile  *(Systems/SpeciesEconomy.cs, SylvanWays.cs, SpeciesCosts.cs — 2026-12-10)*
Every race builds with the SAME SurfaceBuildingType members (so everything that looks for a capitol, town or
farm keeps working); a race's own economy is a **SpeciesEconomyProfile** looked up by SpeciesDatabase index
(`SpeciesEconomy.For(sp)`, `.Player`, `.OfWorld(b)` = the owner's race). A race without a profile gets the
do-nothing default, so its costs, names, art and outputs are exactly as before. Profiles rebuild when
DesignBalance changes. A profile holds:
- **Costs** (`SpeciesCosts`): an authored (metal, energy) price keeps its energy and `metalShare` of its metal
  (`largeMetalShare` for buildings of `largeTiles`+ tiles, `shipMetalShare` for ships / stations / yard tiers —
  `CostKind`); the rest of the metal becomes Food at `foodPerMetal`. `PlayerEconomy.CanAfford / Spend` convert
  (two-arg forms = an ordinary building; callers pass `CostKind`), `PlayerEconomy.Refund(m, e, kind)` converts
  refunds the same way (never refund a Spend with raw `Add(Metal)`). Display: `SpeciesCosts.Words / Tags /
  Shortfall`, `ResourceIcons.Price(m, e, kind)` / `Refund(m, e, kind)` (the 3-int `Price(m, e, water)` stays raw
  for terraforming), `SurfaceBuildManager.ShortfallText(m, e, kind)`, `SurfaceBuildJob.Kind`.
- **Names / blurbs**: `SurfaceBuildingInfo.name` and `.description` are properties that read the player's
  race's overrides (`BaseName` / `BaseDescription` are the authored words).
- **Art**: `artSuffix` — BuildingArt draws `@Type kind<suffix>` script entries (BuildingArtScript.cs) in place of
  the shared drawing (`BuildingArt.BaseArt(t, kind, sp)`; tools/building-preview.py `ART_SUFFIX` mirrors it).
- **Output**: `typeOutput` / `categoryOutput` multiply SurfaceOutput.Metal / Water / Research / Energy (PowerGrid
  reads Energy), Deep Core Mine lift, and a farm's food (Carrying).
- **Availability**: `unavailable[type] = reason` hides a type from the tray (OfferedOn) and refuses it
  (CanPlaceType); onboarding's power step and FoundStartingCity skip it.
- **Seats & food**: per-type `housingBonus` (Carrying.HousingCap → SpeciesHousing), `growthBonus`
  (PopGrowthPerSec), `foodOf`, plus `buildingFood` for every other non-farm building (Carrying.FoodSupply).
- **Space**: `organicStations` + tints — OrbitalStructureVisuals.BuildModel(…, species) grows a bark hull with leaf
  pods and a vine ring on gates / beacons / sites.
- **Start**: `startFood` (PlayerEconomy.NewGame; an old save of a food-paying race is topped up on load).

**To add a race**: write a builder like `SylvanWays.Profile(bal)`, add one `Add(...)` line in
`SpeciesEconomy.Ensure`, put its numbers in DesignBalance, optionally add `.suffix` art entries.

**The Sylvans (index 4)** — numbers in DesignBalance "The Food stockpile and the Sylvan way":
- Planet Capitol = **Mother Tree** (+45 housing, +2.2 growth, feeds 6); Town = **Great Seedling** (+0.3 growth,
  feeds 1.5); City and City Center = **Great Tree** (+12 housing, +0.8 growth, feeds 4); Settlement = Sprout Grove;
  Colony Ship Base = Seed Ark. CityGrowth's ladder is unchanged. The old placeable MotherTree is `retired`.
- Every building has a Sylvan name (Grove Garden, Root Tap, Growth Vat, Bough Hollows, Leaf Array, Whisper Reeds,
  Root Weir …) and feeds 0.8 people x size (not roads). Farms x1.5, mines x0.7, Solar x1.4, Wind x1.2, Hydro x1.2;
  **no Combustion Plant**.
- Costs: 25% of the metal (45% for 4+ tiles, 55% for ships / stations / yard tiers), the rest as food 1:1.
  Opening food 900.
- Art: `.sylvan` entries for the capitol, City Center, Town, Colony Ship Base and the City, Settlement, Habitat,
  City Block, Mine and Factory tiles, on top of the bark & canopy style. Construction (vines, tendril crane) and
  traffic (seed pods) were already Sylvan.

**Food stockpile** (`ResourceType.Food`, appended): each player world's surplus (FoodSupply − FoodDemand, ≥ 0)
banks `foodStockPerSurplus` (0.25) food per population unit per day (`FoodStock.Tick` in the colony step;
`WorldEconomy.Books.foodBanked`). Same storage ceiling as the rest; on the HUD bar for every race; saved as
`SaveGame.ecoFood` (+ `foodStockVersion`).

### Race resources — which ground, ores and worlds each race values  *(Systems/RaceResources.cs — 2026-12-14)*
Jacob: "how the presence of different resources affects play styles between the races ... some resources would be
more useful to some races than others; how it affects gameplay and development and how it is represented."

**The model: one table, three layers.** `RaceResource` = Water (wet ground: sea, lake, river, reef, swamp, shore) ·
Ice (ice, snow, glacier, sea ice, tundra, cryo-vents) · Heat (volcano, magma, lava, obsidian, ash, geysers, cracked
ground, molten rock) · Soil (plains, forest, grassland, jungle, savanna, steppe, taiga) · Dry (desert, dunes, salt,
badlands, wasteland) · Rock (mountains, hills, highlands, crater, barren, regolith, canyon) · Metal (metallic crust) ·
Crystal (crystal fields) · Rare (rare elements: ores and High Quality Minerals worlds only). Each race has a
multiplier per family (1 = neutral; DesignBalance "Race resources"). RaceWays says how good a race is with a
MACHINE; this says how good it is with a kind of GROUND, ORE and WORLD — no RaceWays number is repeated.
1. **Ground (live yield).** `GroundMult(b, p)` = 1 + the footprint-average of (family multiplier − 1) over the
   building's tiles (tile TYPE, so a building on sea ice stands on ice), capped ±`raceGroundCap` (0.35).
   Read by `SurfaceOutput.Metal / Water / Research / Energy` (so PowerGrid, the books, the building card) and
   Carrying's farm food; never growth, housing or storage. Cached per `PlacedBuilding` (ConditionalWeakTable;
   re-scanned when the building moves / changes / the race changes, or on a new `SurfaceIndex.DataVersion` at most
   every 2 s). `GroundMultAt(b, cells)` is the placement preview's figure.
2. **Ores (live research).** `OreKey(ore)`: Pyronium, Uranite = Heat; Cryonite, Helium-3 = Ice; Luminite, Quantite =
   Crystal; Aurelium, Argenite, Platinode, Neutronium, Xenocryst = Rare; the rest = Metal. `StudyCost(ore)` =
   researchCost × (1 − (affinity − 1) × `raceOreStudyWeight`), 0.6..1.4, for the PLAYER's race — read by
   ResearchManager (CanResearch / Research / TryResearchSample / CanAffordSample) and every ore card. Tile seams
   are switched off (`OreGenerator.Enabled`); when they return a seam under a mine is the natural next reader.
3. **Worlds (decisions).** `Appraise(b, species, faction)` / `Score(...)` (no allocation) = terrain make-up
   (one strided ≤2048-tile scan per world, cached until its surface, type, air or biosphere changes) × family
   multipliers + ½ × ground-index presence (whole-world proxies: modifiers, type, plates, `SolarSurfaceMax`) × the
   race's RaceWays leaning on the buildings that read that index (`IndexMult`, derived, cached) + High Quality
   Minerals × Rare. **FactionAI** adds `Score × raceAppraisalAIWeight` (60) to both homeworld seeding and
   `TryExpand` scoring (about −15..+25 against habitability 0..100 and +25 for a foothold). `Label`: Prized ≥0.15,
   Good fit ≥0.05, Ordinary, Poor fit, Hostile ground ≤−0.15.
4. **Research.** `ResourceTech(species)` — TR_RECLAIM, AQ_PELAGIC, PY_VENT, CR_BURROW, SY_ROOTS: once known (player
   `TechManager`, rivals `FactionResearch.Has`) every POSITIVE multiplier of the race grows by
   `raceResourceTechGrowth` (0.5: +20% → +30%) for ground, ore study and appraisal. Tech texts say "half as much
   again".

**Per-race design** (defaults; ground figures are yield on that terrain, before the tech):

| Race | Values more | Values less | Plays like | Settles / builds first | Researches toward | Trades / fights for |
|---|---|---|---|---|---|---|
| Terrans | wet ground +10% (river & shore cities, the race that drinks), living soil +5%, rare elements +25% (ores study −25%, HQ Minerals worlds) | — (no ground penalty anywhere) | the generalist; water-anchored cities, a science lead fed by rare elements | temperate worlds with seas and rivers; Desalination / Hydro Pump early (RaceWays water ×1.25) | Water Reclamation (deepens wet ground), Scientific Method | High Quality Minerals worlds, water |
| Aquarii | wet ground +15%, icy ground +5% (ice is water waiting) | arid −15%, volcanic −10% | builds ON the sea (aquatic), breeds fast, food and hydro economy | ocean worlds, then ice moons with seas beneath; Kelp Beds and Hydro first | Pelagic Colonisation (deepens wet / icy, + Ice / Ocean habitability), Kelp Cultivation, Tidal Harmonics | oceans; metal (mines ×0.85) from others |
| Pyrothians | volcanic ground +20%, metal crust +20% (fire and metal ores study −20%) | icy −15%, wet −10% | the industrial furnace; metal and heat power, poor on water worlds | volcanic worlds with live plates; Vent Bores, Heart Vents and the Magma Forge on lava fields | Vent Mining (deepens volcanic / metal), Deep Forge Rites, Magma Reactors | volcanic and metal-crust worlds; water and food |
| Cryithn | icy ground +20%, crystal fields +20%, bare rock +10% (ice ores and crystals study −20%) | volcanic −15% | patient miners and scholars of the cold dark; solar-poor | cold, rocky and icy worlds and moons; mines and Halls of Memory in the ice and rock | Burrow Cities (deepens icy / crystal / rock, + Barren / Moon / Asteroid habitability), Crystal Lenses | crystal-field and ice worlds; power from others (Solar ×0.75) |
| Sylvans | living soil +15% (and through SylvanWays: Fertile ×1.5, Solar ×1.4 — bright stars) | bare rock −10%, arid −10%, volcanic −15% (fire ores study +15%) | an empire of gardens; food is money, light is power | bright, living worlds with deep soil; Grove Gardens and Leaf Arrays | Root Networks (deepens soil), Canopy Engineering, Chloroplast Lattices, Spore Colonies | Fertile Worlds and bright systems; metal from others |

Development consequences: a race's best worlds are now a different set (rivals spread toward theirs, so the
galaxy partitions by race: Aquarii to the seas, Cryithn outward to the ice, Pyrothians inward to the furnaces),
the same world is worth different amounts to different players (the Inspector says so), and within a world the
tile family under a building matters, so siting reads the terrain as well as the index. Balance stays small: a
building fully on its race's best ground is +15–20% (+22–30% with the tech), on its worst −10–15%.

**Representation (player's race; colours: race UI colour for the name, 5AD88C better, FF7A6E worse):**
tile hover ("volcanic ground +20% for Pyrothians", PlanetViewWindow tile readout); index legend card, Survey
status line and index-button tooltips (`IndexTag(k)`: "Pyrothians: Vent Bore +20% · Combustion Plant +15%" —
the RaceWays leaning, in the race's own building names); placement preview (`PreviewText`: "ground +12% for
Pyrothians"); building card (`GroundNote`); Inspector Overview "Resources:" line (`AppraisalLine`, cached 30
frames: "Prized for Pyrothians  + volcanic ground · + Geothermal ground"); every ore card (ResearchWindow Ore
Codex, Inspector ores, Planet View survey ores: race cost + `OreTag`); species codex "Resources:" line and the New
Game species tooltip (`AffinityLine`, `Seeks`).

**Tuning:** DesignBalance `terranWaterGround`, `terranSoilGround`, `terranRareElements`, `aquarii{Water,Ice,Dry,Heat}Ground`,
`pyro{Heat,Metal,Ice,Water}Ground`, `cryithn{Ice,Crystal,Rock,Heat}Ground`, `sylvan{Soil,Rock,Dry,Heat}Ground`,
`raceResourceTechGrowth`, `raceGroundCap`, `raceOreStudyWeight`, `raceAppraisalAIWeight`. New fields: an older
sandbox file simply lacks the keys and keeps these defaults (no balanceVersion bump). Nothing is saved; old saves
start producing at their race's ground rates on load.

### InspectorWindow.cs + InspectorBodyTabs / InspectorUnitTabs / InspectorFacilityTabs / InspectorStarTabs
**One tabbed window for everything you can click on.** `partial class InspectorWindow`.
- `InspectorTarget` — a tagged union: Body · Unit · Fleet · City · Shipyard · ResearchCenter · Structure · Star.
- **`Inspect(target)` / `Drill(target)` / `Back()`** — drilling into a planet's shipyard re-targets the
  window and leaves a breadcrumb, so a facility is a subject in its own right, not a sub-panel.
- Tabs — Planet (2026-12-13): Overview · Orbit · Terraform · Ores · Society · Production · Info (Climate renamed, plus
  "Why is it like this?"). Overview: stats beside the globe, Surface View button under it, a detail card (surface
  waffle grid of the top base types with hover tips, Moons if any, Orbital constructs/ships, Points of Interest if
  any, Average Temperature). No claim section: claiming is no longer a player action (Claim.cs header).
  Ship: Overview · Orders · Stats · Effects. Fleet: Ships · Orders. Star: Overview · Zone · Worlds.
  Shipyard: Overview · Build · Stocks. Research Centre: Overview · Research · Projects.
- Rebuilds ONLY when `Signature()` changes (subject, tab, structural facts); every value refreshes in
  place through a `LiveSet`. Values are deliberately absent from the signature — that's the strobe fix.
- Shared helpers: `Card / Header / Stat / Note / DrillRow / Bar / UnitRow`.

### UILive.cs
`LiveSet` — the "refresh in place" half of the rebuild rule. `Text / Button / Bar / Custom` bindings,
`Tick()` once per frame. A `Button` binding dims and re-captions itself when it can't be used.

### ResearchWindow.cs  *(radial tech tree + side panel: selected tech, queue, focus, Empire Tech, dev, Ore Codex)*
- **Radial tree (2026-12-09):** three wedges round a "Starting Tech" circle — Engineering up (30–150°), Society
  lower-left (150–270°), Physics lower-right (270–390°), names along the boundary lines. `LayoutTree`: depth =
  longest visible prerequisite chain (no prereq = ring 1, joined to the centre); ring by ring each node wants the
  circular mean angle of its parents; ring radius = max(last + `RingGap`, room for the most crowded wedge at
  `NodeSpacing`); prereqs from exactly two pools → the node sits on that boundary line (`SlotOf`); wedge nodes are
  spread by a cluster-merge pass (`Spread`). Ancients filtered as before; visibility is `InView`
  (UI/ResearchWindowSecrets.cs, a `partial` of this class) instead of `TechManager.IsVisible`.
- **Secret techs and the Dev tree view (2026-12-10, A5; `UI/ResearchWindowSecrets.cs`).**
  - **"?" nodes:**
    - A Mystery secret at Rumour or Fragment is a `TreeNode.mystery` node with `NodeState.Mystery`: a violet hexagon,
      italic "Unknown" / "Unknown <kind>".
    - Its emblem `iconTech` is a stand-in Tech (icon Question; at Fragment the badge is the real glyph), cached per
      pool, tier and badge.
    - It is laid out by its real parents, which are then cleared: no links in or out.
    - Parentless secrets sit on `SecretDef.ring` (`TreeNode.minDepth`).
    - Clicking only selects it; `ToggleQueue` and `TogglePlan` refuse.
    - The tooltip shows the rumour and leads. The card (`BuildMysteryCard`) shows the stage and points, the rumour, the
      kind and one requirement (Fragment), the clue journal and the leads.
  - **Understood secrets:** the normal card plus `BuildSecretBlock` (unlock type, lore, "How it was found").
  - **Dev Mode overlay** (top-right under Recentre, shown and hidden with the mode; view only):
    - "Tree as: <race>" `<` `>` cycles `devViewSpecies`. -1 = yours, like the designer's "Design as". Other species'
      civ techs are hidden in Dev unless they are the viewed race.
    - "Secrets: shown in full / as discovered" is `devShowSecrets` (default shown = the old Dev behaviour). Shown adds
      `TechDiscovery.Route` (every key, points and hits, steps) and a "Dev: advance discovery one stage" button.
  - **Rebuilds:** both signatures append `TechDiscovery.Version`, the view race, the switch and your species.
  - **Effects:** `EffectSummary` now also lists popGrowth, satisfaction, water need, FTL charge, quake damage and
    building boosts.
- **Nodes (2026-12-09 overhaul):** each tech is its `TechIcons` emblem (56px) inside a state shape — locked = dim
  hexagon outline, reachable-but-unaffordable = dim pool ring, **available = bright ring + pulsing glow**, queued =
  blue ring + numbered badge, researching = radial progress ring (`Image.Type.Filled`) + a spinning comet arc,
  done = lit ring + soft glow; white outer ring = selected. Under it: name, then cost (pool icon, red if you can't
  afford it) and research time once started (`ResearchSeconds` = remaining cost / `TechManager.ProjectRate`), or
  "62% · 4.2 days left" / "#2 · done in ~38 days". States are applied only when they change (`ApplyState`,
  checked 4x/s in `RefreshNodes`). Hover tip = `LiveHoverTip` (`NodeTooltip`): cost, have/short + time to earn at
  income, research time, capacity, status, requirements met/queued/unmet, unlocks, effects (resource icons),
  leads-to. Click = select, double-click or right-click (`TreeNodeHover`) = queue/remove. **Hover** (`SetHovered`)
  grows the node to 1.2x (eased), traces the full prerequisite chain + direct children (`chain`/`kids`), makes
  those links flow fast and bright (`hotMat`), dims every other node (per-node CanvasGroup) and link.
- **Animation** (`Animate`, every frame, allocation-free, bounded): link streaks are RawImages with a repeating
  `TechIcons.FlowTexture` whose UV offset moves via two shared materials (`flowMat` frontier links = prerequisite
  done, child not; `hotMat` hovered chain) — copies of `Graphic.defaultGraphicMaterial`, so no mesh rebuilds; two
  starfield RawImages in the viewport drift + parallax with the pan (material offsets); a pointer spotlight;
  backdrop and two dashed orbit layers (`DrawOrbits`, counter-rotating) parallax against the mouse; one CanvasGroup
  alpha pulses every available/researching glow (`GlowPulse` layer); spinners + progress fills on the running
  techs only; the dim fade runs only after a hover change. **Completion**: a tech researched while the window is
  open gets a burst (expanding ring + flash, 0.9s) and its node pops 1.45x -> 1x (`SpawnBurst`; at most 6 at once,
  none for what finished while the window was shut). Icons are drawn lazily, `TechIcons.Pump(3ms)` per frame.
- **"Researching:" bar** (top-left of the tree, `BuildActiveBar`/`UpdateActiveBar`): one row per running project
  (up to 3, "+N more"): emblem, pool tag, name, %, days left, a pool-tinted progress bar; idle/waiting text
  otherwise. Queue ETAs: `ComputeEtas` replays `TechManager.Schedule` forward (capacity, blocking, paused,
  prerequisite waits) at `ProjectRate` -> `etaById` (seconds = days), used by nodes, the bar, the tooltip and the
  side-panel queue rows (which also show the emblem). Detail card: emblem header, cost + shortfall + research time.
  Wheel zoom eases to a target (`StepZoom`); the header, signatures
  and live captions run at 10 Hz (`panelRefreshAt`, immediately when a signature is nulled). Clicking "Research" while
  the window is open but under another window brings it to the front (`CoveredByAnotherWindow`). Lines are rotated Images; wedges/rings/centre disc
  are `RadialSectors` (a MaskableGraphic). Pan = a ScrollRect (Unrestricted, `ClampPan`), wheel zoom = `TreeZoom`
  on the viewport (zooms about the cursor); a ScrollRect also stops the galaxy camera zooming (UIScroll).
- Rebuild discipline: `TreeSignature` (Dev Mode, Ancients, reveals, researched set) rebuilds the nodes, also once
  per open; node borders/labels refresh in place 4×/s (`RefreshNodes`). The side panel rebuilds on `Signature()`
  (incl. the selection); point-dependent captions refresh in place via `dynamics`.
- The **research queue** is the laboratory twin of the shipyard stocks: capacity readout, per-project
  drag-reorder / pause / abandon (refunds sunk RP), progress bars. Several technologies study at once.
- **Research plan panel** (2026-12-10, `BuildResearchPlanPanel`, under the queue): rows = pool stripe, drag grip
  (`QueueDragHandle` -> `TechManager.MovePlanned`; a move that puts a tech ahead of its planned prerequisite is
  refused and the reason shown in the panel's status line), emblem, "N. name", pool tag + price, amber waiting
  reason (`PlanWaitingReason`) and a rough "affordable in ~X" (each pool's planned prices summed in plan order vs
  points held / income), "?" selects, "X" removes (`RemovePlanned`, cascades). "Show path on tree" toggle + "Clear
  Plan". Rows rebuild when `TechManager.PlanVersion` changes (not mid-drag); captions refresh with the nodes (4x/s,
  `UpdatePlanRows`). Hovering the panel or the toggle draws the path (`UpdatePlanPath`): pooled RawImage strips with
  a repeating dash texture through the planned nodes in plan order (`PlanPath` layer, marching via `planMat`).
  Nodes: a planned tech wears a HOLLOW amber numbered ring top-left (`planBadge`; queued = solid blue disc
  top-right) and "plan #k" before its requirement line. Interaction: **Shift+click** = plan / unplan (`TogglePlan`);
  double/right-click and the card button (`ToggleQueue`) = queue if `CanQueue`, else unplan if planned, else
  `PlanTech` (with path). Card button reads "Queue now (...)" / "Add to plan" / "Plan path (N techs)" / "Planned #k
  — remove from plan"; a live line lists the path ("Plan path (3 techs): A -> B -> C"). Tooltip says the same.

### TechIcons.cs  *(procedural tech emblems + the tree's UI art, 2026-12-09)*
Every tech's 64x64 icon is DERIVED from its data, so new techs get icons with no art work. Grammar:
- **Theme glyph** — the lower-case name is matched against `Rules` (keyword -> `Glyph`, first hit wins, else the
  branch `Fallback`): ~57 glyphs (kinetic shells, missile, beam, shield dome, armour, reticle, hull, fleet, hangar,
  thruster, warp/jump/wormhole/fling/lane, reactor, pylon, flame, sensor arcs, drone, atom, flask, chip, collider,
  burst, pickaxe, ingots, gear, dock, station, wrench, reach squares, chevrons, network, road, crate, trade, civic,
  city, planet, droplet, leaf, thermometer, sun, magnet, rotation, moon, strata, comet, shell, mirror, desert,
  helix, banner, rune, cloak, crystal; v2: Ftl field bubble, species Sol/Wave/Magma/Snowflake/Tree, Question,
  Sigil), each with ONE colour (`Hex`, enum order). `Tech.icon` (a Glyph name) overrides the rules; node-data
  helper `.WithIcon("Magma"[, "Rune"])`. FTL / precursor rules sit BEFORE `" drive"`; rules for the planned civ
  (A4) and secret (A5) tech names are already in (2026-12-10, phase A6).
- **Frame** = pool colour (plate + rim lit from the upper left) and TIER shape: circle / hexagon / octagon; depth
  >= 4 / >= 7 (`DepthOf`) adds one / two inner frame rings.
- **Chain level** (`LevelOf`: `Tech.level` (FTL II..V use `.AtLevel`), else a Roman suffix, else 1 + deepest same-glyph prerequisite): a rim diamond per level
  past 1 (max 6), halo at L>=2, rays at L>=3 (longer at L>=5), glyph grows slightly (hull line Corvette->Titan
  also lengthens and gains nacelles at L>=4).
- **Badge** (`BadgeOf`), first that applies: `Tech.badge` ("None" = no badge); a named `BadgeRules` keyword (makes
  twins differ: railgun/gauss = magnet, ion = bolt…; doctrines War = shells, Science = flask, Exploration = sensor,
  Expansion = planet, Prosperity = trade; Vael/precursor secrets = Sigil); the species emblem of a civ tech
  (`SpeciesGlyph(t.species)`); the first differently-themed prerequisite (echo); a keyword `Modifiers` hit. A
  doctrine (Banner) paints its badge as an engraved EMBLEM on the flag instead of the corner badge.
- Rendering: SDF ops (circle, capsule, rounded box, polygon, arc, ellipse ring; stroke via `sw`) with add / cut /
  clip CSG, analytic AA; dark outline, vertical gradient + bevel, pale accent layer. API: `Get(t)` (cached or null +
  queued), `GetNow(t)`, `Pump(ms)`, `HasPending`, `GlyphOf/ColorOf/LevelOf/DepthOf/BadgeOf`; UI art: `Disc`, `Ring`
  (progress), `HexRing`, `Glow`, `Spinner`, `FlowTexture` (repeat streak), `StarTexture` (tileable).
- **Preview without Unity:** `node tools/tech-icons-preview.mjs out.png [ID,ID]` — a line-for-line JS mirror (it
  parses Tech.cs/TechContent.cs (+ TechContentSpecies/Secrets.cs once they exist), incl. `.Deprecate` (skipped),
  `.AtLevel`, `.WithIcon`; numbered loops are expanded by hand there). `--planned` draws the doc's planned civ and
  secret techs instead. Ids are printed under each icon. Keep rules/glyphs/colours in step.

### ShipyardWindow.cs  *(catalogue + live stocks)*
- Top: stockpile, pooled **build power** (free/total) and the selected yard's own contribution.
- **Catalogue** — hull thumbnail (ShipThumbnails), name, resources, build power, time. Bright + clickable when affordable, dimmed
  and inert when not, with the reason on the button. Clicking queues one; click again to queue another.
- **On the stocks** — every ship building or queued, each with a progress bar, a drag grip, pause
  (hands its power to the next ship) and cancel (full refund).
- Same rebuild discipline as ResearchWindow: signature-gated structure, per-frame values in place.

### ObjectVisibilityWindow.cs  *(HUD "Objects" — every object in the galaxy)*
The tool that makes `Visibility.cs` and `GalaxyTrash.cs` usable. A tree grouped by system: the system,
its suns, its planets, their moons, and each world's **orbit line as its own row** — every row carrying
the same hide switch and delete button, because the requirement was universal rather than a list of
special cases.
- A **system row acts on everything under it**, which is what makes "delete an entire solar system" one
  click. Collapsed by default (a twelve-system galaxy is several hundred rows); the filter box expands
  whatever matches.
- **HIDE AS** picks which reason the hide buttons write — `Dev` by default, with `Cloaked` and
  `Undiscovered` selectable so the other two states can actually be looked at.
- **Bin** shows what was deleted, newest first, with Restore and Delete forever.
- Controls that are deliberately unavailable **say why** (a single sun can't be deleted on its own; an
  orbit line has nothing to delete because it is drawn from the body's orbit) — same rule as
  `PlanetViewWindow.TabAvailable`.
- Dev Mode only, and unlike the terrain sandbox it **closes itself** when Dev Mode goes off rather than
  greying out: it deletes things, and a delete button reachable in normal play is a way to lose a save.

### SaveLoadMenu.cs
- **`Toggle()`**, `DoSave` (named), `RefreshList`, `BuildRow`, `DoLoad`, `DoDelete`. Multiple saves supported.
- (2026-12-09) **Banners + overwrite.** Each save row is one full-size button (hover lighten, pressed, and
  an accent frame when selected); Load / Delete are its children on the right, so they draw on top and
  take their own clicks. Clicking a banner selects it and puts its title in the name box. The highlight
  always means "Save writes over this": `Match` compares the typed name with each save's
  `SaveSystem.FileKey` / title, case-insensitively, so typing another name clears it. Saving onto an
  existing save opens an in-window modal **"Overwrite Save?"** (name, summary, local date; red
  Overwrite / Cancel); Delete opens **"Delete Save?"**. Enter accepts (not on the frame it opened),
  Escape cancels. **`SwallowsEscape`** (checked by EscapeMenu) stops that Escape from also closing the
  window. An overwrite writes the existing title back to the same file. Load, Delete and overwrite go
  by `SaveHeader.fileName`, which `ListSaves` fills and which is never saved to disk.

### SpeciesWindow.cs
- **`Toggle()`**, `Refresh`, `BuildCard(species)` — full dossier (biology/habitat/strengths/
  weaknesses + attribute bars) and a "View worlds as …" selector. `AttrBar` draws stat bars.

### BackgroundSettingsWindow.cs
- **`Toggle()`** — show/hide, solid-colour mode, **Regenerate**, and RGB sliders + swatch.

### DetailedSurfaceWindow.cs  *(expanded map)*
- **`Open(body)`** — renders the high-detail texture + POI markers; legend.
- Helper `MapHoverProbe` (terrain-under-cursor tooltip) and **`POIMarker`** (hover details; click a
  mystery to explore → awards research + may discover an ore).

### GameHUD.cs  *(top command bar)*
- **`Build(canvas)`** — buttons for New System, Save/Load, Species, Ore Codex, Background, Zone,
  Orbit, Detailed Map, and time controls (❚❚ / 1× / 2× / 5×) + a species/research/speed status readout.
- `SetSpeed` keeps `TimeController` in sync; context buttons enable on selection.
- (2026-12-09) The resources / species / research readout lives in its own **status strip** centred
  under the bar (`StatusStripHeight` = 26; the toast stack sits below it). Bar buttons shrink to ~80%
  with auto-sizing labels on narrow screens, a flexible gap docks the time controls right, and bar
  buttons use `UIFactory.HoverTint`.
- (2026-12-09) The end of `Build` creates **`MusicMiniPlayer`** (`MusicPlayerUI.cs`, try/catch-guarded):
  a strip anchored top-right at y = -40 under the bar (note + ◀◀ / pause-play / ▶▶). See MusicDirector.

### GameBootstrap.cs  *(auto-wiring)*
- `[RuntimeInitializeOnLoadMethod]` **`Init()`** — spawns the tooltip, canvas, all windows, the
  background, post-FX and the HUD at play time (no Inspector setup).
- `OnSystemChanged` — gives each system its own sky and re-syncs habitability. `DeriveSeed` for the sky.

---

## Core systems (2026-12-08 design outline)

The ten-part outline in `dev-requests/planning/2026-12-08-core-systems-design-outline.txt`; the plan, with what was
and was not built, is `2026-12-08-core-systems-plan.md` beside it. Everything tunable reads **`DesignBalance`**.

### DesignBalance.cs *(Data — every tunable number)*
`DesignBalance.Current` = compiled `Defaults()` → `Resources/design-balance.json` (FromJsonOverwrite) → the sandbox's
`persistentDataPath/design-balance.json`. `balanceVersion` (const `DesignBalance.Version`, 1): a saved sandbox file
older than it gets the changed defaults put back on load (`UpgradeOldFile` — v1 resets capital range/cap;
v2 hull/role unlockTech; v3 squadron split; … v7 (2026-12-14) the outside-the-limits penalty fields
`outsideFirstTilePenalty` 0.20 / `outsidePenaltyGrowth` 0.05 / `outsideZeroTiles` 4; `softBand`/`softOutputMult`/
`softCostMult` removed; v8 (2026-12-14) Master Outline hull sizes). Also control capacity (`controlPerRoom` …) and Ion Cannon (`ion*`) numbers.
City limits (capital range)/cap/outside-limits penalty, transmission loss (start, max, cut per tech), town range/upgrade pop, storage, sharing, roads, research focus, fleet
logistics, planet HP, sensors, debris, and the **hull table** (`HullBalance`: size, min/max size, flagship, support,
supportTech, unlockTech, unlockAnyOf, squadron, base stats, `interior` (0 = built-in table; `InteriorOf(h)` / `DefaultInterior`; `baseComponents`
is unused since the freeform designer), `modelType` = the existing UnitType drawn for it), ship mass numbers
(`hullMassPerSize`, `componentTileMass`, `armourTileMass`, `frameTileMass`) and **role
table** (`RoleBalance`: modest bonuses per role). Ids are strings, never ordinals. `Hull(id)`, `Role(id)`, `RolesFor(hull)`,
`SaveUser`, `ResetUser`, `NotifyChanged`.
**Hull sizes (2026-12-14, Master Outline §9)**: Fighter / Bomber 1, Scout 1 (1–2), Corvette 2, Science 2, Construction /
Cargo 3, Missile Boat / Gunship 4 (3–5), Destroyer 8 (7–11), Cruiser 18 (14–22), Battleship 30 (24–36), Dreadnought 42
(35–49), Titan 60 (52–72) — were Destroyer 6 (5–8), Cruiser 10 (8–12), Battleship 16 (13–19), Dreadnought 24 (20–28),
Titan 30 (26–36) (`PreOutlineSize`). Strength kept: the grown hulls' `hpPerSize` / `armorPerSize` / `metalPerSize` /
`energyPerSize` (floats now) are × old/new, and `HullBalance.sizeWeight` = old/new (1 elsewhere) feeds
`WeightedSize(h, size)` / `ShipDesign.WeightedSize` — used by every shared size formula (hull mass, base sensor
25 + 2×, spinal damage 0.5 + /12, `FtlRules.DriveNeeded`, `UnitManager.DesignPower` / `DesignBuildDays`,
`ShipPerformance.SizeOf` and mass spread, generated-model fallback size). Size gates on the new scale (same hulls pass):
`SpinalMinSize` 8 (was 6), `BigHullSize` 18 (10), `HeavyHullSize` 30 (16), `CapitalHullSize` 42 (24); yard level
≤4 / ≤18 (was ≤10) / more; `RefAccel` 0.7 at 50+ (was 28+). Old designs: `ShipDesignDTO.hullScale` 0 →
`FromDTO` moves the size with `UpgradeDesignSize` (× new/old, clamped to the range); built ships' / orders' layouts
in a save older than format 5 get the same (`GameStateSerializer.UpgradeHullScale` → `ShipDesign.UpgradeLayoutHullScale`).

### Research pools *(ResearchManager, Tech, TechContent, ResearchWindow, GameHUD)*
- `enum ResearchPool { Physics, Society, Engineering }`. `ResearchManager` banks three pools; **`ResearchPoints` is now
  their total (get-only)**. `AddPoints(pool, p)`; `AddPoints(p)` shares general research by **focus** (`SetFocus`,
  carried fractions); a negative amount or `SpendAny` spends fullest-pool-first (ore samples, anomalies, Empire Tech
  level). Surveys and ore finds pay Physics. `IncomePerSecond(pool)`.
- `Tech.Pool` (`poolOverride` or `TechDatabase.PoolOf` by branch); `TechManager.CanQueue/Enqueue/refund` use it.
- New `Tech` fields: `hidden`, `revealWhen`, `revealHint`, `starting`, `capitalRange`, `shareBonus`, `sensorRange`,
  `sensorTier`, `fleetLogistics` → `TechEffects.CapitalRangeBonus / ShareBonus / SensorRangeMult / SensorTier /
  FleetLogisticsLevel`. **Don't use `Tech.With` on new nodes** — it rewrites every effect field and the unlock note.
- Hidden techs: `TechManager.IsVisible`, `CheckReveals` (CoreSystemsTicker, 4×/s), `Reveal`, `AddInsight` (debris;
  reaching 1 researches it), `Grant` (starting list), saved revealed/insight.
- **Tech tree v2 data model** (2026-12-10, docs/tech-tree-v2.md, phases A1/A2). New `Tech` fields, all defaulting to
  "nothing special": `species` (-1 = all; else SpeciesDatabase index), `hiddenMode` (`enum SecretMode { None, Hidden,
  Mystery }`, append-only), `mysteryHint`, `discoveryKey`, `anchor`, `constellation` (`TechConstellation.*` consts;
  null in node data = `TechDatabase.DefaultConstellation` (branch + id prefix), filled at Build), `icon`, `badge`, `level`
  (0 = derived), `deprecated` + `mergedInto`, `exclusiveGroup`, `reqBuilding` (a `SurfaceBuildingType` NAME, resolved at
  Build into `reqBuildingType`, -1 = none), `buildingBoost` (`(SurfaceBuildingType type, float mult)`, mult 0 = none),
  `popGrowth`, `affinity` (`(CelestialBodyType type, float add)[]`, an ARRAY: several civ techs boost two world types),
  `waterNeedCut`, `satisfaction` (SO_MEDIA's channel). `TechEffects` gained `PopGrowthMult`, `WaterNeedCut` (≤ 0.9),
  `SatisfactionBonus`, `BuildingTechMult(type)` and `AffinityBonus(type)` (per type, capped at `AffinityCap` 0.2) — folded
  in `Recompute` — **read since A3** (see "Tech effect hooks" below). Node helpers (`TechExtensions`, set one thing each, unlike
  `With`): `Deprecate(survivor)`, `Exclusive(group)`, `InConstellation(c)`, `AtLevel(n)`.
  - **Merges** (`deprecated`): never drawn, planned or queued (`IsVisible` false even in Dev Mode), rivals skip them,
    `Recompute` skips them (the survivor carries the effect). Ids are kept forever. `TechDatabase.FinishBuild` (end of
    `Build`) rewrites every prereq naming a deprecated id to its survivor (`Resolve` follows `mergedInto` chains).
    `TechDatabase.SyncMerged(set)` keeps a researched set consistent both ways (merged id ⇒ survivor; survivor ⇒
    merged ids, so stray `IsResearched("W1")`-style reads still hold) and runs in `Grant`, `MarkResearched`, `Import`,
    and for rivals in `FactionResearch` (`For`, `Tick`, `Import`). Load migration: `Import` (researched),
    `ImportQueue` (a queued merged id becomes its survivor keeping `pointsPaid` and its RP progress, or is dropped with
    `pointsPaid` refunded (a pre-pay-up-front order: its progress) if the survivor is researched/queued; after any
    mapping `PruneQueue` drops a survivor whose own prerequisites aren't researched or queued), `ImportHidden` (insight moves to the survivor, max),
    `ImportPlan` (planned merged ids become the survivor; `PrunePlan` then cleans up), `AddInsight` (a debris field on a
    merged id teaches the survivor), `GrantWithPrereqs`/`Grant` (grant the survivor). `TechContent.TwinOf` now returns
    null for any pair with a deprecated side (all nine today), so `CompleteTwin` and the window's "Same discovery" line
    stay quiet; `TechContent.Has` still checks the raw pair.
  - **Gates** (`TechManager`): `IsVisible` (deprecated never; other species' civ tech no unless researched; a secret —
    `IsSecret` = `hidden` or `hiddenMode != None` — only once revealed/researched; Dev Mode shows all but merged);
    `IsMystery(t)` (unrevealed Mystery of your species: the "?" node, phase A8); `OreGateActive` (= `OreGenerator.Enabled`,
    false today, so `reqOre` is SKIPPED everywhere — the 19 ore-blocked techs are researchable); `SpeciesMet`;
    `ExclusiveCap(group)` (`DoctrineGroup` "doctrine" = 2, others 1), `ExclusiveTaken(t, countQueued)`, `ExclusiveMet`
    (researched + queued; a save already over the cap keeps them); `BuildingMet` / `PlayerHasBuilding(type)` (any player
    world, cached 1 s per type). `OtherGatesMet` (species, ore, schematics, building, exclusive) is shared by `CanQueue`,
    `CanResearch`, `RequirementsMet` and the plan's `PlanCheck`; `PlannableEver` refuses merged, other-species, unrevealed
    and exclusive-full techs. `PrereqNames` (reason strings) names an invisible prereq "an undiscovered technology".
    `Reveal`/`CheckReveals`/`AddInsight` use `IsSecret`, so hiddenMode techs reveal like `hidden` ones.
- **Research plan** (2026-12-10, `TechManager.Plan`): an ordered list of tech ids on top of the paid queue, so the
  player can lay out a long-term order. `CanPlan`/`PlannableEver`: anything not researched/queued/planned that is
  visible, not an unopened Ancients tech (`AncientsOpen`, also the window's rule) and within the species' ceiling
  (`minEmpireLevel <= EmpireTech.MaxLevel`), recursively for its prerequisites. `PlanTech` appends the missing
  prerequisite chain (`PlanPathPreview`, post-order DFS = topological) then the tech. `AdvancePlan` (from `Tick`
  every 0.5 s unscaled, or at once when `planDirty`/after a plan change) prunes, then walks in order and `Enqueue`s
  each entry `PlanCheck` calls ready — except that once an entry is waiting ONLY on points, later entries of the
  SAME pool wait behind it ("saving Physics points for X first"); other pools may go ahead. Reasons per entry
  (`PlanWaitingReason`): "waiting on X", "needs Empire Tech Level N", "needs research capacity", ore, schematics,
  "needs N more Pool points". `Enqueue` takes a tech off the plan. `PrunePlan` drops researched/queued (silently),
  impossible, and unreachable entries (a prereq neither researched, queued nor planned AHEAD) — so `RemovePlanned`
  auto-removes dependents (named in its message) and cancelling a queued prereq drops planned dependents (one
  notification). `MovePlanned` refuses orders that put a tech before its planned prereq. Held untouched while
  `DevCheats.AllTechGranted`. Saved as `SaveGame.researchPlan` (`ExportPlan`/`ImportPlan`, loaded after
  `CoreSystems.Apply`; old saves = empty). `Reset` clears it; `Import` doesn't (Dev grant-all round trip). Rivals
  (FactionResearch) have no plan.
- `TechContent.AddTo` — the outline's tree: Society (roads, storage, Power Transmission I–IV (ids SO_CIVIC1-4, once Civic Planning) = +1 city limits and −20% transmission loss each, hubs,
  Logistics Networks I–III, cargo, trade, Planetary Administration), Engineering (hulls corvette→titan, Fleet Logistics
  I–III, kinetic/explosive weapons, hangars, planetcracker, bombard, flak/PDC, armour line, bays, deep core mining,
  Orbital Foundry), Physics (Sensors I–IV, Deep Space Array, five FTL methods incl. Warp Drive + FTL II–V (FtlRules), lasers/ion, shields, tracking PD, thruster
  line, power line, science modules), Hidden (crystalline, living, lumen, monolith, stealth, ZPE-link, xeno).
  **v2 cleanup (2026-12-10, A2):** merged (deprecated → survivor, effect carried): W1→EN_AUTOCANNON, W2→EN_ARMOR1,
  W3→PH_SHIELD1, W4→PH_PD (−6% build cost), F2→PH_PWR_FUSION (−5% build cost; the surface Fusion Reactor plant is now
  gated on PH_PWR_FUSION), E1→PH_THR_ION (+12% range), S1→PH_SENS2 (+5% research, +15% survey), E4→PH_FTL_JUMP (its +60%
  range moved to PH_FTLD3), E7→PH_FTL_WORM (+80% range moved to PH_FTLD5), SO_CARGOBAY→EN_CARGOBAY. W5 reworked
  (EN_TORPEDO + PH_PWR_AM, no ore; +20% explosive via FamilyTechMult once B5 wires it; block `torpedo_am`). Renames (ids
  kept): E2 "Stellar Cartography", E3 "Long-Haul Drive Theory", SO_CARGO "Freight Lines", FTL tiers lose "(FTL II)" and
  carry `level` 2–5. Doctrine first tiers are `exclusiveGroup` "doctrine" (cap 2). New §2.5 techs (ids fixed by the doc;
  ShipComponents' v2 blocks name them): EN_GAUSS, EN_KINETIC3, PH_LASER3, PH_PLASMA, EN_SWARM, EN_HANGAR2,
  EN_ARMOR_HARD1/2, EN_ARMOR5, PH_SHIELD3, PH_PD2, PH_PWR_CONTAIN, PH_SENS_ARRAY, SO_CENSUS (popGrowth 0.03), SO_MEDIA
  (satisfaction 0.05). The in-place upgrades (KINETIC3, LASER3, ARMOR_HARD, CONTAIN, W5) and SO_CENSUS/SO_MEDIA are text
  + data until B5/A3 wire them — **wired 2026-12-10 (A3/B5)**, see below.
- **Tech effect hooks (2026-12-10, tech tree v2 A3 + B5; `Systems/TechHooks.cs`).** Every effect is one multiply/add
  in one place. Empire fields (player only): `PopGrowthMult` → `Population.BirthRate` (player worlds); `WaterNeedCut`
  → `WaterSupply.Demand`; `SatisfactionBonus` → `Satisfaction.Breakdown` (a "Public life" line, ×100 points);
  `BuildingTechMult(type)` → `PlacedBuilding.OutputMult` (so every output: metal, energy, research, water, food,
  growth, industry) and `SurfaceOutput.Storage`; `AffinityBonus(type)` → `Habitability.Rate` (the kind term, player
  species) AND `Colony.TerraformCeiling` (+100 × bonus, so already-rated worlds gain too). New `Tech.ftlChargeCut` /
  `quakeDamageCut` → `TechEffects.FtlChargeCut` (≤0.75, `FtlRules.ChargeDays`, player ships) / `QuakeDamageCut` (≤0.9,
  `EarthquakeManager.Strike`, player worlds) — no node carries them yet (A5 SEC_THRESHOLD / SEC_QUAKE).
  Population: `Population.Forecast(b, infra)` (" · census: full in …", needs SO_CENSUS) on the Inspector body tab and
  the planet panel's satisfaction card.
  **Ships, PER OWNER** (`TechHooks`: player = TechContent.Has, rival = FactionResearch via `ShipComponents.OwnerHas`,
  ownerless = none; cached per owner, re-read on `TechHooks.MarkDirty` — called by `TechManager.Recompute` and every
  FactionResearch change): weapons kinetic EN_KINETIC2/3 ×1.15 each, energy PH_LASER2/3 ×1.15 + HID_LUMEN ×1.10,
  explosive EN_WARHEAD2 ×1.15 + W5 ×1.20 (multiplied); plating EN_ARMOR_HARD1/2 +10% each (added); reactor
  PH_PWR_CONTAIN +10%; W6 field repair; PH_PD (carrying W4) = a ship with point defence takes ×0.8 from strike craft
  (Fighter/II/III, Bomber). `ShipDesignStats.Of(d, owner)` (Of(d) = player) bakes weapons (`FamilyTechMult(f, owner)`,
  no longer the player's set for everyone), plating (Armor-kind tiles) and reactors (generators' output) into a DESIGN —
  a snapshot like every design stat, so ships already flying get them by refit (`Outdated` notices). `Unit.BuiltStats`
  uses the ship's owner. CATALOGUE ships (all rivals') get them live in combat: `CombatManager.ResolveHit` ×
  `TechHooks.HitMult(shooter, target, w)` (shooter's family mult by `KindOf(w.cls)` if not a design; PD vs strike craft)
  and armour × `TechHooks.ArmourMult(target)`. Ion Cannon: `Shields.VsShield` × the "ion" component's vsShields (2)
  for `w.ionizes` mounts; other designed guns' vsShields (Resonance 1.5) ride `ShipDesignStats.vsShields` (damage-
  weighted) via `Shields.Absorb(..., shooter)`. Phase Cloak: `TechHooks.DetectMult(u)` = 1 − 0.5·clamp01(stealth) on
  the reach a hostile picks the ship out at (`CombatManager.PickTarget`, `SquadronAI.NearestHostile`). Fleet
  Coordination Net: `ShipDesignStats.fleetTracking` (Command-kind tiles' tracking) adds to the commander's fleet aura
  (`FleetLogistics`). v2 block flags: `massMult` → `ShipDesign.TileMass`; `repairMult` (best aboard) and `selfRepair`
  (summed, ≤0.05/day) → `ShipRepair.RatePerDay`; `squadronRegrow` (best) → `Magazines.Tick` hangar mounts' re-arm;
  `energyAccuracy` → energy clusters' accuracy in `ShipDesignStats.Of`. The designer's "Role extras" lists them.
  Audit: the scratchpad `techaudit/audit.mjs` "A3 EFFECT AUDIT" section greps every TechEffects field and ComponentDef
  stat for readers and writes where-applied.tsv. HID_CRYSTAL reveals on Xenocryst while ores are on (`OreGateActive`),
  else once EN_ARMOR3 Ablative Armor + PH_SHIELD2 Shield Harmonics are both researched.
- **Civ (species) techs (2026-12-10, tech tree v2 §2.4, phase A4; `Systems/TechContentSpecies.cs`).** 39 techs, one
  `TechContentSpecies.AddTo(all)` call at the end of `TechContent.AddTo`. Each sets `Tech.species` EXPLICITLY
  (`.Civ(species: n)`, 0 Terrans · 1 Aquarii · 2 Pyrothians · 3 Cryithn · 4 Sylvans; the TR_/AQ_/PY_/CR_/SY_ prefix is
  naming only) and its pool (`.InPool`); helpers `.Boost(type, mult)` (buildingBoost), `.Affinity((type, add), …)`,
  `.Fx(named effects)` — never `Tech.With`. Gates are the A1 ones: `IsVisible`/`SpeciesMet`/`OtherGatesMet` (player),
  `FactionResearch.Choose` (`t.species == profile.speciesIndex`; own civ techs score ×`CivPreference` 1.5). Prereqs are
  general techs or the same species' only (audit-checked), so each is reachable by its species. Constellation: Species.
  Effects (all through existing hooks; one new): Terrans TR_MODULAR (block arm_tr_modular), TR_RECLAIM (water −30%),
  TR_DOMES (Barren/Moon +0.10), TR_COILGUN (rail_tr_coil), TR_METHOD (+8% research, +10% survey), TR_ARCO (Arcology
  ×1.35), TR_COMMAND (+1 Fleet Logistics, command_tr_cic), TR_DIRECTORATE (capitalRange 1 + shareBonus = one Power
  Transmission + one Logistics Networks tech). Aquarii AQ_KELP (Farm ×1.15), AQ_SONAR (sensor_aq_sonar, +5% survey),
  AQ_HYDRAULICS (arm_aq_hydraulic), AQ_TIDES (TidalGenerator ×1.30), AQ_BROOD (SpawningReef ×1.25, +5% growth), AQ_FILM
  (shield_aq_film), AQ_PELAGIC (Ice +0.10, Ocean +0.05, terraform +10%), AQ_LEVIATHAN (hangar_aq_brood). Pyrothians
  PY_VENT (GeothermalPlant ×1.20, ore +5%), PY_SLAG (arm_py_slag), PY_FORGE (MagmaForge ×1.30), PY_HARMONICS
  (ResonanceSpire ×1.30), PY_MAGMA (pwr_py_magma), PY_PRESSURE (Rocky/Barren +0.10), PY_RESONANCE (py_resonance),
  PY_CARAPACE (arm_py_carapace). Cryithn CR_VAULT (CryoVault ×1.25), CR_LENS (sensor_cr_lens), CR_BURROW
  (Barren/Moon/Asteroid +0.10), CR_MEMORY (DeepArchive ×1.30), CR_ICELASER (laser_cr_ice), CR_ELDERS (**new**
  `Tech.ruinSchematicChance` 0.2 → `TechEffects.RuinSchematicChance` → `ResearchTaskManager.Complete`: an AncientRuins
  dig, major or minor, may recover an extra schematic), CR_LONGCOUNT (+1 research capacity), CR_SUPERCOOL (pwr_cr_supercool). Sylvans
  SY_CANOPY (SunGrove ×1.25), SY_SAIL (thr_sy_sail), SY_ROOTS (shareBonus, MotherTree ×1.20), SY_BARK (arm_sy_bark),
  SY_SEEDPOD (sy_seedpod), SY_SPORES (Ice +0.10, terraform +15%), SY_GAIA (terraform ceiling +10, speed +20%, growth +5%).
  Block lines by tech (prereqs chain the species' blocks): Slag (mark 1) → Thermal Carapace (3); Crystal Lenses →
  Cryo-Focused Laser / Superconducting Core; Bio-Hydraulic → Water-Film Shield; Brood Currents → Leviathan Broods;
  Vent Mining → Magma Reactor; Canopy → Grown Hulls / Seed-Pods; Spore Colonies → Gaian Accord. Deviations from the
  doc table: AQ_SONAR +5% survey instead of sensorRange (sensorRange counts as a whole Sensors tier, +20%); TR_METHOD
  +10% survey instead of the scopes' anomaly stat (read nowhere); CR_ELDERS costs 240 (its prereq S3 is 220) and the
  "SEC_ mystery hints" part waits for A5. **Rivals:** `TechHooks` gives CATALOGUE ships (all rival fleets; also the
  player's) a +5% (`CivStep`) stand-in per civ block tech of the owner's OWN species, in combat only (`HitMult`,
  `ArmourMult`; designs have the block instead): kinetic TR_COILGUN; energy CR_ICELASER, PY_RESONANCE; explosive
  SY_SEEDPOD; plating TR_MODULAR, AQ_HYDRAULICS, PY_SLAG, PY_CARAPACE, SY_BARK. `FactionResearch.CivicPlanning /
  ExtraWorlds / GrowthMult` also count civ techs with capitalRange / shareBonus / growth-affinity-terraform-building
  effects. Icons: keyword glyph + species emblem badge; eight nodes override with `.WithIcon` (AQ_TIDES Pylon+Wave,
  PY_FORGE Ingot+Magma, PY_RESONANCE +Magma, CR_LENS +Snowflake, SY_CANOPY Sun+Tree, SY_SAIL +Tree, SY_BARK Armor+Tree,
  SY_SEEDPOD +Tree) where a named badge rule or the emblem-as-glyph would hide the species. Audit: scratchpad
  `techaudit/audit.mjs` "A4 SPECIES AUDIT" (explicit species, prefix, foreign prereqs, per-species reachability, block
  species = tech species, TechHooks ids, per-tech table).
- **Secret techs v2: staged discovery (2026-12-10, tech tree v2 phase A5; docs/tech-tree-v2.md "Secret techs v2:
  discovery").**
  - **Files:**
    - `Systems/TechContentSecrets.cs` holds:
      - the 19 SEC_ nodes (`TechBranch.Hidden`, `Tech.hiddenMode` Mystery or Hidden, registered by one
        `TechContentSecrets.AddTo(_all)` line after `TechContent.AddTo` in `TechDatabase.Build`);
      - a `SecretDef` route per secret plus the 7 HID_ techs. A route has an unlock (`SecretUnlock.Research`: revealed when
        understood, then researched normally after its ordinary prerequisites; or `Instant`: standalone, granted on the spot),
        a show mode (Mystery = "?" at Rumour/Fragment; Hidden = nothing until Understood), fragmentAt / understoodAt points,
        a native species, the kind, rumour, nativeRumour and lore texts, clues `.Clue(key, points, times, found, hint)`,
        steps `.Step(label, anyOf keys)` and an optional on-research `.Insight(id, amount)`.
    - `Systems/TechDiscovery.cs` holds the per-faction state: hits per clue, stage, rival bonus, done.
  - **Stages** (never lowered):
    - Rumour: 1 point.
    - Fragment: fragmentAt.
    - Understood: understoodAt AND every step (a step is any one of its keys completed).
    - The native species scores ×2. `species:N` clues are worth 0 points but satisfy steps.
    - Understood calls `TechManager.Reveal` (Research) or `Grant` (Instant).
  - **Event hooks**, one line each:
    - `AnomalyWindow.StudyDerelict` → `OnDerelictStudied` (derelict:<Orbit>, derelict:vael).
    - `ResearchTaskManager.Complete` → `OnSiteStudied` (ruins:<civ parsed from the "Ruins of …" title>[@BodyType], ruins:any,
      poi:<Mystery kind>[@BodyType]; "Re-survey find" included).
    - `CometManager.Study` → comet:<Payload>/any.
    - `UnitManager.CompleteDeep` → deep:<BodyType>/any, deep:scope (ShipBays.IsScience).
    - `EarthquakeManager.Strike` → quake:<Severity>/any (player worlds).
    - `DebrisManager.Complete` → debris:<tech>/any.
    - `CombatManager.Destroy` → kill:any/station/ownerless/alien/species:N (player kills), salvage:<id> for every secret
      the victim's faction understands.
  - **Polled every 2 s unscaled** (`TechDiscovery.Tick` from CoreSystemsTicker, before the dt gate; world facts are gathered
    only when a pending clue needs them):
    - species, tech (`TechContent.Has`), civtechs, colony/colonies, building (`PlayerHasBuilding`), terraform,
      insys:blackhole, gate, own:<UnitType>;
    - contact:<species|any>: met = a rival ship or world in a system where the player has one; sticky and saved;
    - vael/vaelcount (`AncientClues`), schematics, level, stage:<id>:<n>, revealed:<id> (keeps the old HID reveal rules
      working), rival:<id> (a met people understands it).
  - **Rivals:** every 20 game days, 12% per native secret: +1 point. When understood, the tech is added to their
    `FactionResearchState.researched` once they hold its prereqs (+ `TechHooks.MarkDirty`).
  - **Notifications** (click → `ResearchWindow.ShowTech(id)`):
    - only Mystery secrets announce clues and stages;
    - Instant secrets announce "Secret technology mastered";
    - the first poll after Reset/Import is silent;
    - a "Grant every technology" Dev grant never promotes stages, and an understood secret that lost its unlock is
      re-unlocked.
  - **Save:** `SaveGame.secretDiscovery` (`SecretDiscoveryDTO`: met species + `SecretStateDTO` per faction and secret, hits
    by clue KEY). Exported before `core`, imported right after `CoreSystems.Apply`. `CoreSystems.NewGame` calls
    `TechDiscovery.Reset`.
  - **Append-only:** ids and clue keys.
  - **Audit:** scratchpad `techaudit/audit.mjs`, "A5 SECRETS AUDIT". It checks:
    - nodes ↔ routes, dangling prereqs, effect fields, modes;
    - every key valid against the C# enums, POI kinds and civ slugs, and all hooks present;
    - per-species reachability with ores off and no rival help, and no ore keys.
- HUD: three coloured pool tags (`GameHUD.PoolTag`), total income; hover = `LiveHoverTip` breakdown, click opens
  Research. The research window draws the radial tree (one wedge per pool, see ResearchWindow.cs), hides
  unrevealed hidden techs, has focus buttons in its side panel.

### EmpireStart.cs
`StartingWeapon` (Energy/Ballistic/Launcher) and `StartingFtl` (Hyperlane/JumpDrive/WormholeGenerators/FlingBeacons),
chosen in `GenerationMenu`; `Apply()` grants every `starting` tech + the two choices + default designs.

### GenerationMenu.cs + NewGameIdentityBlock.cs  *(New Game screen, layout 2026-12-10; three columns 2026-12-14)*
**2026-12-14:** window 1340x830, three columns (scroll view kept only as a safety net) + a pinned footer
(summary, large START GAME): **left 360** name, species (colour strip, accent outline when selected),
difficulty (three in a row, highlighted, with its rules), galaxy size slider + shape cycle; **middle** identity
block, then Starting Weapon | Starting FTL side by side; **right 400** preview: species card (colour bar, name,
signature, description, five attribute bars /10, habitat + air) and a 360x190 CPU sketch of the chosen shape
with N systems and the home marked (`RefreshGalaxySketch`, redrawn only on change). The notes below describe the
pieces that carried over.

Original (2026-12-10) — window 780x700. Scroll column, top to bottom:
- Faction name.
- **Row: Species | Empire Colours & Mark.** Species buttons are as wide as the widest `name — signature` label
  (TMP `GetPreferredValues` + 18px per side, min 160); selected = accent wash + accent outline; tooltip = description,
  strengths, weaknesses. `NewGameIdentityBlock` fills the rest: crest (84px) then **Primary / Secondary swatches**
  (current colour + palette name), mark name; below, the 5x2 mark grid (selected = full alpha + accent frame).
  Clicking a swatch slides a `CivLivery.Palette` drawer out to its right (RectMask2D clip, 0.16s ease-out,
  unscaled), parented to the WINDOW ROOT so the scroll mask never clips it, clamped to the canvas. Pick = set that
  slot + `CivEmblem.InvalidateColours` + repaint + close; other swatch switches slot; click elsewhere closes; Escape
  closes only the drawer (it has its own `WindowChrome` + X, and is the most recently opened window).
  `CivIdentityPanel` (the old stacked version) is no longer built anywhere.
- **Row: Starting Weapon | Starting FTL.** Each option = pool-colour strip + the granted tech's `TechIcons.GetNow`
  emblem (drawn on first `Open`, not at boot) + label; washed/rimmed in the tech's pool colour (`GameHUD.PoolHex`,
  as ResearchWindow); selected = strong wash, white rim, bold white label. Tech ids from `EmpireStart.WeaponTech/FtlTech`.
- Difficulty and everything below unchanged (only wider).

### FTL methods, drives and interstellar travel *(Systems/FtlRules.cs, FtlTravel.cs, Hyperlanes.cs, RouteResearch.cs, Visual/FtlVisuals.cs, UI/HyperlaneRouteUI.cs, Resources/Shaders/HyperlaneConduit.shader; 2026-12-10, replaces the ac212df class ladder)*
**Nothing is stranded.** Any ship may leave its system at **sublight**, which is much slower between the stars. FTL methods are faster ways across. A trip is **interstellar** when the destination's system differs from the ship's (`FtlTravel.Interstellar`: `ShipRoster.SystemOf(u)` ≠ `SystemAt(dest)`; open space between stars counts). Range (`CanReach`) limits only moves inside a system; an interstellar move is always reachable.
- **Methods** (`enum FtlMethod { Sublight, Hyperlane, Jump, Warp, Wormhole, Fling }`, append-only, saved as int). Techs (TechContent, Propulsion → Physics, ids kept):
  - `PH_FTL_LANE` Hyperlane Navigation: T2, 240, needs Sensors II.
  - `PH_FTL_JUMP` Jump Drive: T2, 320, needs Fusion; twin E4.
  - `PH_FTL_WORM` Wormhole Generators: T3, 420, needs FTL II; twin E7.
  - `PH_FTL_FLING` Fling Beacons: T3, 440, needs FTL II.
  - **new** `PH_FTL_WARP` Warp Drive: T3, 520, needs FTL III + Antimatter.

  The game-setup pick is granted (`EmpireStart`); the others are researched. `FtlRules.Owns(f, m)` checks the player (`TechContent.Has`, or Dev Mode) and rivals (`FactionResearch.Has`). Each method keeps its +15% range bonus (`TechManager.Recompute`).
- **FTL II–V** (`PH_FTLD2..5`, ids kept): FTL Field Efficiency, Warp Miniaturisation, Integrated Warp Fields, Deep Jump Coils. They improve every method you own. `FtlRules.PlayerLevel` / `LevelOf`: 1 = base, 2–5 = tiers. Per-level DesignBalance lists, indexed 0..5:

  | List | Values |
  |---|---|
  | `ftlRatingMult` (drive rating per tile) | 1, 1, 1.25, 1.5, 1.5, 1.75 |
  | `ftlChargeMult` | 1, 1, .9, .8, .65, .5 |
  | `ftlJumpRange` | 0, 3200, 4000, 5000, 6500, 8500 |
  | `ftlSpeedMult` (lane, warp, fling) | 1, 1, 1.2, 1.4, 1.7, 2 |
- **Drives** (ShipComponents, `ComponentDef.ftlDrive` = rating per tile; `ftlMethod`): `ftl_hyper` Hyper Drive (LANE), `ftl_jump` Jump Drive (JUMP), `ftl_warp` Warp Coil (WARP).
  - Offered on every hull except Fighter/Bomber squadrons (`AllowedOn`, `FtlRules.HullTakesDrive`).
  - **Legacy** `ftl_drive` / `ftl_drive_compact` (`legacy = true`, `ftlMethod` Sublight) still load and count for every drive method (`ShipDesignStats.ftlLegacy`). They are hidden from the palette (ShipDesignerWindow filter). Standard designs convert them (`ShipDesignLibrary.FitFtlDrive` / `HasLegacyDrive`).
  - `ShipDesignStats`: `ftlHyper/ftlJump/ftlWarp/ftlLegacy`, `warpCore` (largest connected Warp Coil system).
- **Efficiency** (`FtlRules.DesignEfficiency`):
  - A design needs rating `DriveNeeded(size)` = max(1, ceil(size × `ftlDrivePerSize` 0.25)); size = the design's
    weighted size (`ShipDesign.WeightedSize`, 2026-12-14), so a standard Titan 60 needs what the old Titan 30 did.
  - eff = clamp01(rating × RatingMult(level) / need).
  - Below `ftlMinEfficiency` 0.5 the method is unusable. Otherwise charge is ÷ eff, jump reach × eff, and lane/warp speed × eff.
  - Catalogue ships (except Fighter / Fighter II/III / Bomber), and grandfathered ships (`Unit.ftlGrandfathered`), have built-in drives at eff 1 for every owned drive method. Probes and stations have none.
  - Ionized ships can't use FTL but can still go sublight (`FtlRules.ShipCan`).
  - The designer's FTL row (`DesignLine`) shows a █░ gauge per owned drive method.
  - Standard designs get the primary drive (`PrimaryDriveMethod`: the start method if it uses a drive, else the first owned of Hyperlane/Jump/Warp) when generated, on load (isDefault) and on FTL research (`OnResearched` → `FitStandardFtlDrives`).
- **Travel** (`FtlTravel`). `UnitManager.SendUnits / SendUnitsToPoint` hand each interstellar ship to `SendFar`: `FtlTravel.Begin`, else `SendSublight`. In-system ships fly the ordinary trip.
  - `Issue` stamps fresh orders: `ShipOrder.ftl` = the chosen method (`IssueMoveVia` / `IssueMovePointVia`; `SplitFor` keeps ships that can't use it in place) or the auto method (`AutoMethod`: the fastest one every ship can use, so the fleet stays together; else -1, meaning each ship picks its own fastest). `ftlCharge` = the group's longest charge, so a fleet jumps together.
  - Each leg is an ordinary Traveling leg. The plan lives on `Unit.ftlMode/ftlPhase/ftlDest/ftlRoute/ftlFromSys/ftlDropOut`. `UnitManager.Travel` calls `FtlTravel.OnLegDone`, which returns Continue, Arrive (normal arrival) or Park (holds at `travelTo`, then `StartNext` re-plans the order from there).
  - **Sublight**: `SublightDays` = (length inside the start and end detection circles) / (speed × 6) + the rest / max(`sublightInterstellarFloor` 16, speed × 6 × `sublightInterstellarMult` 0.4), clamped 3..`sublightMaxDays` 3650. Example: 2,500 units at speed 9 ≈ 116 days.
  - **Jump**: a charge leg of `jumpChargeDays` 5 × ChargeMult / eff (the ship holds still), then a teleport (`FtlVisuals.Flash` at both ends) if within `JumpRange` = ftlJumpRange[level] × eff × `ShipUpgrades.RangeMult`.
  - **Warp**: a charge leg of `warpChargeDays` 8 × ChargeMult / (1 + `warpChargePerTile` 0.35 × (core − 1)) / eff, then a committed transit at `warpSpeed` 420 × SpeedMult × eff, aimed at the intercept point. Reach = jump reach × `warpRangeMult` 1.6.
  - **Hyperlane**: a sublight approach to the departure gate (`Hyperlanes.Gate`, at `laneGateFrac` 0.8 of the detection radius toward the next star), a committed lane transit at `laneSpeed` 260 × SpeedMult × eff, junction crossings at lane speed, then Park at the final arrival gate. The order continues in-system from there. Only lanes the ship's OWNER has charted are used (`Hyperlanes.Route(a, b, Faction, route)`, Dijkstra; player = its set, a rival = its own set, no owner = every lane).
  - **Wormhole**: needs the owner's completed gates (`FtlStructures.HasGate`) in both systems. A sublight approach to the local gate, then the ship steps out of the far gate (Park; re-plans if a gate is gone).
  - **Fling**: needs the owner's beacon in the ship's system. A sublight approach to the beacon, which then charges `FlingCost` = `FtlStructures.FlingEnergyCost(dist,1)` × `flingEnergyMult` Energy (player only; refused up front with the cost when you can't pay). The ship is then thrown on a committed transit at `flingSpeed` 320 × SpeedMult, any distance.
  - **Ionized** at the end of a charge or approach leg (`OnLegDone`): the plan is dropped and the ship parks, then re-plans (sublight).
  - **Committed** (`ftlPhase` 2: warp, lane, fling): a fresh order replaces the queue but waits (`MarkDropOut`; Park at the end of the leg). **Stop All** (`StopActivity` → `FtlTravel.Clear`) drops out on the spot.
- **Hyperlanes** (`Hyperlanes.cs`):
  - The graph is derived, never saved. It comes from `Galaxy.visualSeed` plus star positions: a Prim MST (connected, no crossings) plus nearest-neighbour extras (2–4 per star, ≤ 2.2 × the nearest distance, non-crossing).
  - Lane key = a×1000+b (`KeyOf`, `IndexOfKey`, `LaneBetween`, `LaneName` "A – B"). **Nothing is charted at the start** (2026-12-10 rev 2: the home-lane charting `ChartHomeIfBlind` and the passive daily chance are gone; `laneOwnedChancePerDay` / `laneVisitedChancePerDay` are no longer read). A Hyperlane start gets `PH_FTL_LANE` (EmpireStart) and no routes.
  - **What the player sees** (`Hyperlanes.PlayerState(i)` → `LaneState` Hidden / Uncharted / Researching / Charted): nothing without `PH_FTL_LANE` (or Dev Mode); with it, every lane with an end in a system the player KNOWS (`SystemKnown`: home, visited, or owning a world there) and no hidden end. Uncharted lanes can't be travelled. `CheckKnown` (1 s real time) bumps `Version` when the known set or the tech changes.
  - **Charting**, two ways:
    - **Route research** (`Systems/RouteResearch.cs`, below).
    - **Scan for Hyperlanes**: a UnitInfoPanel button on ships with Survey Scopes (`science_lab` tiles; catalogue research ships count as 1). It must be idle inside a system and takes `laneScanDays` 16 / (1 + 0.5 × (scopes − 1)). It charts every lane out of the system and COMPLETES any route project on those lanes (`RouteResearch.OnCharted(key, byScan)`; points already spent aren't refunded). Moving cancels it.
  - **Rivals** chart into their own sets (`rivalFound` by `Faction.id`; `ChartRival`, `RivalSet`, `ChartedBy(f, key)`).
  - **Geometry** (`BuildGeometry`, once per graph build, `GraphVersion`): each lane ends at an ANCHOR just outside the system's outermost orbit ring (`RingOuter` = max apoapsis, moons add their orbit; radius × 1.12 + 6, ≤ 97% of the detection radius so a parked ship is still in the system). Anchors start toward the other star and are relaxed apart to ≥ 24° per system. The lane is a cubic bezier leaving both anchors radially (handles 0.33 × chord); where it passes through a third system's ring disc (ring × 1.1 + 6) the handles are pushed away (6 rounds). If that fails or the lane grows past 1.4 × the chord it stays unbent and the drawing fades it under the disc (`DiscFade`). API: `Curve(lane, t)`, `LanePoint(lane, fromSys, t)`, `Anchor`, `AnchorDir`, `RingOuter`, `DiscRadius`. `Gate(s, toward)` and `Edge` now return the anchor when a lane joins the two systems.
  - **Ships follow the curve**: `FtlTravel.TravelPoint(u, t)` (used by `UnitManager.UnitPos`, `StopActivity`, FleetMovementController's lead position) puts a ship in a lane transit on the lane's curve; the leg TIME stays the straight anchor-to-anchor distance (no change to ETAs or route costs). A leg from an older save that doesn't start on the anchor flies straight. (`UnitTokenRenderer`'s own lerp, owned by another workstream, still draws the token on the chord.)
  - **Drawn** by `FtlVisuals` (created by `CoreSystemsTicker`): one mesh per lane (ribbon of 64 samples + two gate-glyph quads), built when the graph is built; `Resources/Shaders/HyperlaneConduit.shader` ("FX/HyperlaneConduit", URP, additive, ZWrite off, queue Transparent-20) widens it to a constant SCREEN width in the vertex shader and draws a Gaussian core + haze (no hard edge, so no aliasing; lanes never overlap ring discs, so no z-fight) with flowing pulses. A MaterialPropertyBlock per lane (set every frame, no allocation): `_Color` (owner of both ends tinted 55% into the lane blue, else neutral; stronger by your systems; research amber), `_Params` (state 0 charted / 1 uncharted dashes / 2 researching shimmer filling to the progress with a bright front, progress, in use, seed), `_Sweep`, `_Ship`, `_ShipCol`, `_Len`. Globals `_LaneTime` (real time, frozen while `TimeControl.IsPaused`) and `_LaneWpp` (world per pixel at the camera focus: dash / pulse spacing).
  - **Highlights**: `FtlVisuals.RouteOrdered(u)` (from `FtlTravel.StartLanes`) sweeps a soft highlight along each lane of the route in sequence (0.75 s per lane, one sweep per lane for a fleet); the remaining route stays gently LIT while the ship is approaching a gate. A ship in a lane gets a small COMET at its rendered position (`UnitVisuals.TransformOf`, projected onto the lane in LateUpdate) with a short tail, the lane ahead faintly brighter and its pulses faster (in use); it fades over 0.45 s after the ship leaves; lane entry / exit gates get a small `FtlVisuals.Flare`. Max 12 comets, one per lane; output clamped under the bloom threshold. Offline mirror (geometry + shader look, before/after PNGs): scratchpad `lanes/lanes-mirror.mjs`.
  - Charge rings and flashes as before (`Flash`; `Flare` = 0.4 size, 60% alpha).
- **Route research** (`Systems/RouteResearch.cs`, 2026-12-10):
  - A project "Chart route: A – B" per lane (`Start(lane, notify)`, `Cancel(key)`, `Prioritise(key)`, `Projects`, `IsQueued`, `QueueIndex`, `Progress01`, `EtaDays`, `RatePerDay`, `WaitingShips`). Cost = `CostBase` 40 + `CostPer1000` 20 × length / 1000 RP (lanes run ~2,100–6,000 units: ~82–160 RP). Projects QUEUE; only the front one advances. Dev Mode charts at once.
  - **Rate** per game day = `FloorPerDay` 0.25 (free) + `Share` 0.30 × `ResearchManager.IncomePerSecond()`. The share is SPENT from the bank (`ResearchManager.SpendFrom(Physics)`, else `SpendAny`, partial if short; an unpaid remainder waits, capped at 3 RP) — the existing spend API, so **no hook in Tech.cs or ResearchManager**. Tech research is unaffected (paid up front, own clock); the bank grows at 70% of income while a route is being charted. Early game (~0.8 RP/day income) ≈ 0.5 RP/day → the first ~82 RP lane ≈ 160 days ≈ 2.5 min at 1×.
  - **Orders**: `OfferFor(group, to)` (player, tech owned, group[0] in a system, target in another, no charted route): the uncharted lanes on the shortest all-lane route (≤ `MaxLanesPerOrder` 4, else "too far"), new-lane cost, ETA (whole queue), whether any ship can use a Hyper Drive. `Request(offer, group, body, pt, dock, wait)` queues the lanes; with `wait` the ships hold and, when every lane is charted (`CheckWaits`), the ones still in that system, idle and order-free set off by `IssueMoveVia` / `IssueMovePointVia(…, Hyperlane)`. Cancelling a lane drops orders waiting on it.
  - **Rivals** (`TickRivals`, once a game day): a rival with `PH_FTL_LANE` (FactionResearch) researches the shortest uncharted lane out of a system it owns or has reached by lane, at `FloorPerDay` + `Share` × its income (1 + pop/50 per world), drawn from its own Physics pool (`FactionResearchState.pools`; no FactionResearch edit).
- **UI** for lanes (`UI/HyperlaneRouteUI.cs`, created by `CoreSystemsTicker`; canvas order 43): at galaxy zoom a marker mid-lane per visible lane — "?" uncharted, amber percent researching, small dot charted — with a `LiveHoverTip` (state, length, cost / progress / ETA / ships waiting) and a click menu (Research route; work on it first; cancel). A "HYPERLANE ROUTES" panel under the HUD's Research button lists the queue (bar, %, ETA, waiting ships, Top / X) while any project exists. Rows rebuild on `RouteResearch.Version`; numbers refresh twice a second; markers are pooled. ResearchWindow is untouched.
- **UI**:
  - The right-click menu shows the main line with its auto method and ETA, then (when the hyperlane route isn't charted) "Research route: A – B — N RP, about T; ships wait, then go" and "Research route only", then one line per method (ETA, ships able, or the greyed reason; sublight reads "Go sublight (slow) — T"). Fresh orders only. SendToWindow's confirm card has a "Research route" button too.
  - The path is coloured by method (amber = sublight). `UnitManager.TripDays` gives the preview and SendTo ETA.
  - SendToWindow rows show method and ETA, and the confirm card has one button per method.
  - `FtlTravel.TaskText` / `StatusWord` ("Charging", "In warp", "In hyperlane", "Flung", "To gate"…) and `FtlRules.StatusLine` (per-method efficiency, reach, charge).
  - `TechSummary` / `UnlocksFor` feed the research cards.
- **Saves**:
  - `UnitDTO.ftlMode/ftlPhase/ftlDestX..Z/ftlRoute/ftlFromSys/ftlDropOut` and `OrderDTO.ftl/ftlCharge` (older saves load 0 / -1, so in-flight ships arrive as before).
  - `CoreSystemsDTO.lanesFound/laneScans` (older saves: nothing charted; a save that charted lanes keeps them) and `CoreSystemsDTO.routes` (`RouteResearchDTO`: projects key/progress/cost, waiting orders with unit ids / lanes / from-to system / body id or point, rivals' charted lanes + project; absent = nothing under way).
  - DesignBalance v6 resets `ftlDrivePerSize`, `ftlJumpRange` and `ftlSpeedMult`.
  - `UnitDTO.ftl` → `ftlGrandfathered` is unchanged.
- **AI**: rivals don't fly between systems (RivalFleets garrisons stay docked). Any rival move that does go interstellar uses the same rules, over the lanes that rival has charted (RouteResearch.TickRivals).

### Orbital structures, construction ships, Wormhole Gates & Fling Beacons *(2026-12-10)*
Files: `Systems/OrbitalStructures.cs` (rules, sites, builders, save), `Systems/FtlStructures.cs` (read API for the FTL rules),
`Visual/OrbitalPlacementTool.cs` (placing), `Visual/OrbitalStructureVisuals.cs` (procedural models, site renderer),
`UI/InspectorOrbitalSection.cs` (Inspector partial).
- **Placement modes** (`OrbitalPlaceMode`, `OrbitalPlacement`, keyed by Unit in OrbitalStructures): **Free** = a fixed point
  BETWEEN the planets (`local` offset from the system pivot); **Orbit** = snapped onto a host planet's orbit line, riding it at
  a fixed `phase` (degrees of the ellipse's own angle from the planet) — `FrameTick` writes `u.parkPosition` every frame from
  the planet's OrbitController (`AngleOn` / `PointOn` mirror `OrbitController.UpdatePosition`); **Legacy** = everything
  else: shipyard-built stations docked at a world (`location == body`) — untouched. A tow (Traveling) or dock drops the placement.
- **Rules** (`EvaluateFree` / `EvaluateOrbit` → `Candidate` with a `Problem` code, `Why` formats it): inside a system's
  detection circle; player: system visited; Free: clear of the star (`StarRadius × 1.6 + 3`), outside every host planet's
  orbital lane (distance to its orbit ellipse ≥ `ZoomFieldRules.Radius`) and belt rocks' paths; Orbit: outside the planet's
  gravity well (+0.5); both: `StructureGap` 2.5 from any placed structure / site. Snap = within `SnapPixels` (16 px, screen
  space, 96 samples + bisection) of an orbit line.
- **OrbitalPlacementTool** (`Arm(type, builders)`, `Cancel`, `Busy`): ghost follows the cursor (green free / cyan on an orbit /
  red invalid, ≥ 26 px), the hovered orbit line is redrawn highlighted (accent, thick, `HoldScreenWidth`) with an amber phase arc
  from the planet; cursor note says where / why not. Left-click lays the site (Shift = place another), right-click/Esc cancels.
  `Busy` (armed, or the frame it consumed the click) makes MapPickerDriver, BoxSelectController.OnDown,
  FleetMovementController.HandleRightClickMove and EscapeMenu stand down.
- **Sites & builders** (`OrbitalSite`): `PlaceSite` pays up front (`DiscCost`), work = `buildTime × BuildTimeMult` labor-days
  (`WorkFor`). Builders = any ship with `LaborOf > 0` (design Construction Bays `ShipDesignStats.labor`; catalogue Construction
  Ship = 1). Each flies to where the site WILL be (orbit prediction, `TravelTime`), holds station within `WorkRange` 3.5 riding
  with it, and adds its labor per day. Redirected / docked by the player / unreachable → released. `Cancel` refunds 100% before
  work, 50% after. Dev Mode completes at once. Completion = `CreateUnit` + placement + notification.
  Inspector (construction ship Overview): ORBITAL CONSTRUCTION — labor, job, progress bar, "Build an orbital structure…"
  (ContextMenu of `Buildable`: gate, beacon, every station class; FTL structures only for the matching method), join nearest
  site, leave, abandon. Effects tab: Placement line, gate network / fling cost.
- **Gates & beacons**: `UnitType.WormholeGate` / `FlingBeacon` (appended), `StationRole` appended likewise; `isStation`,
  `deepSpace`, `designOnly` (hidden from shipyards), new `UnitInfo.constructionOnly` + `proceduralModel`. Gate 260 M / 220 E,
  40 labor-days, needs `PH_FTL_WORM` (or twin E7); Beacon 480 M / 420 E, 64 labor-days, needs `PH_FTL_FLING`
  (`OrbitalStructures.HasMethod`; rivals via FactionResearch + twin). Other stations: Empire Tech `minEmpireLevel`, own price/time.
  Drawn as a token whose icon is replaced by the procedural model (`UnitTokenRenderer.BuildToken` → `AttachModel`,
  `StructureModelFollower` keeps it at UnitPos, upright); `UnitModelLibrary` skips `proceduralModel` in its station fallback.
  Gate: tilted torus, six emitters, two counter-rotating additive swirl discs (`GateSwirl`, procedural `SwirlTex`). Beacon: base,
  mast, legs, five coils lit by a climbing charge pulse (`BeaconCharge`), tilted dish + flaring emitter. Sites (`OrbitalSiteRenderer`):
  cyan ghost, turning amber scaffold, weld beam from a working builder, billboard progress bar; system view only.
- **StationEffects.Deployed** also counts a placed structure in open space (`OrbitalStructures.IsPlaced`).
- **FtlStructures** (system = `StarSystemData`; the `string systemId` overloads take `StarSystemData.name`; faction = `Faction.id`,
  player 0): `GatesIn / HasGate / GatePosition (+ near overload) / ForEachGate(int, Action<string, Vector3>) / ForEachGateSystem`,
  `BeaconsIn / HasBeacon / BeaconPosition / ForEachBeaconSystem`, `SystemOf(u)`, `FindSystem`, `SystemId`, `FlingEnergyCost(distance,
  ships)` (20 + 0.02/unit per ship — a suggestion; nothing spends it here). Counts completed, non-travelling units only.
- **Rivals**: every 90 days a rival with the method raises one gate (then one beacon) on its most populous world's orbit
  (`TickRivals`, abstract, no ships). RivalFleets' garrison count now skips stations.
- **Saves**: `CoreSystemsDTO.orbital` (`OrbitalStructuresDTO`: placements by unit id + system index + body id + phase/local; sites
  with work, paid, builder ids; rival clocks). Older saves: absent → nothing placed, every station stays docked. Units' own
  `inSpace`/`parkPosition` were already saved. `Reset` on new game (CoreSystems.NewGame); `OrbitalStructuresDriver.ResetClock`
  on load so the calendar jump isn't paid as work.

### Ship designs *(ShipComponents.cs, ShipDesign.cs, UI/ShipDesignerWindow.cs)*
- `ComponentDef` / `ShipComponents.All` — weapons (kinetic, energy, explosive, hangar, planet-buster, bombard, spinal),
  PD (tracking/flak/PDC), power, thrusters, armour (vs kinetic/energy/explosive), shields, sensors, bays, command.
  `Unlocked(c)` (tech gate — only unlocked items are offered), `AllowedOn(c, hull)`. **Hull Frame** (`ShipDesign.FrameId`
  = `hull_frame`, armour-class, no tech, 1 metal, no stats): bare structure for shaping/joining a hull.
- **Tech tree v2 block data** (2026-12-10, docs/tech-tree-v2.md §2.8, phases B1 + B2 done; B3 2D art, B4 3D kit, B5 stats
  still to do). `ComponentDef.mark` (1..4, tier in its family; pre-v2 blocks set in `Build`'s `Mark(...)` pass, default 1),
  `species` (-1 = all, else SpeciesDatabase index 0 Terran .. 4 Sylvan), `upgradeFamily` (`ShipComponents.UpKinetic /
  UpEnergy / UpExplosive / UpPlating / UpReactor / UpSensor / UpFtl`, filled from kind/family when not set). Gates:
  `Unlocked(c)` = `UnlockedFor(c, null)` (player); `UnlockedFor(c, Faction owner)` — player: TechContent.Has or Dev Mode
  + `SpeciesManager.CurrentIndex`; rival: FactionResearch (twins count) + `FactionAI.ProfileFor(f).speciesIndex`. **A tech
  id not in TechDatabase = locked outside Dev Mode** (`TechExists`; Dev Mode unlocks it since 2026-12-10 "Design as"), so blocks name future techs (EN_GAUSS, TR_*, ...)
  and stay hidden until track A adds them (the civ blocks' techs exist since A4). `LockReason(c, owner)` (used by UnitManager.CanBuildDesign), `OwnerHas`,
  `SpeciesIndexOf`, `IsPlayer` (null = player). In-place upgrades: `UpgradeTechs(family)` (kinetic EN_KINETIC2/3; energy
  PH_LASER2/3 + HID_LUMEN; explosive EN_WARHEAD2 + W5; plating EN_ARMOR_HARD1/2; reactor PH_PWR_CONTAIN; sensor PH_SENS2 +
  PH_SENS4 (I and III are block gates); ftl PH_FTLD2..5), `UpgradesFor(c, owner)`, `DrawnTier(mark, ups)` = clamp 1..`MaxTier` 5.
  30 new blocks — general: `gauss`, `plasma_cannon`, `missile_swarm`, `torpedo_am` (W5), `hangar_heavy`, `arm_adaptive`,
  `shield_phased`, `pd_laser`, `sensor_array`, `scope_drone` (E5), `bay_core_drill` (EN_DEEPCORE), `bay_container`
  (SO_TRADE), `command_nexus` (EN_FLEET3); species: Terran `arm_tr_modular`, `rail_tr_coil`, `command_tr_cic`; Aquarii
  `arm_aq_hydraulic`, `sensor_aq_sonar`, `shield_aq_film`, `hangar_aq_brood`; Pyrothian `arm_py_slag`, `pwr_py_magma`,
  `py_resonance`, `arm_py_carapace`; Cryithn `sensor_cr_lens`, `laser_cr_ice`, `pwr_cr_supercool`; Sylvan `arm_sy_bark`,
  `thr_sy_sail`, `sy_seedpod`. Ids are permanent. **Read since 2026-12-10 (B5, TechHooks)**: `massMult` (slag 1.3 →
  ShipDesign.TileMass), `repairMult` (modular 1.5) and `selfRepair` (hydraulic 0.01, bark 0.02 per day) → ShipRepair,
  `squadronRegrow` (brood 2) → Magazines hangar re-arm, `energyAccuracy` (crystal lens 0.02) → ShipDesignStats; the
  per-owner FamilyTechMult is done. Still not built: SpeciesBlockFlavour.
- **Block style tier + civ** (`Data/ShipBlockStyle.cs`, B2): `level` stays DECK HEIGHT. New `mark`, `upgrades`, `tier`
  (1..5 = mark + upgrades, clamped) and `civ` (-1 = no owner known → neutral/current look, else species 0..4).
  `For(def)` / `For(id)` unchanged: the BASE style (tier = mark, civ = the block's own species or -1).
  `ForOwner(def | id, Faction owner)` (owner null = player) reads the owner's research + species — **main thread only**;
  hand the returned style (immutable) or its `tier` / `civ` ints to worker-thread builders (the 3D generator's Task).
  `style.WithTier(upgrades, civ)` is the thread-safe part (locked cache of `MemberwiseClone` copies; same args = same
  instance). Copies share the base's `index` (= colours, ShipBlockPalette), so **every art/model cache key must add tier
  and civ** (B3 `TileKey`, B4 `ShipModelCache`). New `BlockVariant`s (appended): Gauss, Coil, Plasma, Resonance, IceLaser,
  Swarm, SeedPod, AmWarhead, HeavyDeck, Brood, Adaptive, Modular, Hydraulic, Slag, Carapace, Bark, Phased, Film, LaserPd,
  Magma, Supercool, Sail, PhasedArray, Sonar, CrystalLens, Drones, CoreDrill, Container, Nexus, Cic — resolved by exact id
  in `ResolveV2` onto existing motifs; until B3/B4 they draw as their motif's default (e.g. Gauss/Plasma = twin barrels).
- `ShipDesign` — hull, role, size, parts painted **freeform** on an open canvas (2026-12-09: `CanvasW`×`CanvasH` = 40×28,
  `InCanvas`/`InGrid`; the old size-driven W×H rectangle is gone). The ship's shape = the painted tiles; it must be one
  4-connected piece (`Pieces(out largest)` — a Problem otherwise). **Interior space**: `InteriorBudget` =
  `DesignBalance.InteriorOf(hull)` (fixed per hull class, NOT scaled by size: Fighter 12, Bomber 14, Corvette 20, Missile Boat /
  Gunship 30, Destroyer 42, Cruiser 64, Battleship 100, Dreadnought 140, Titan 180) + Fleet Logistics ×
  `componentLimitPerTech` (4); `InteriorUsed` / `InteriorWith` count every non-armour tile; armour and frame
  (`IsArmour`) use none but have mass (`TileMass`). Over budget = `CanPlace` refuses interior tiles + a Problem (blocks
  save/build). **Open space** (`Outside`, cached on a shape signature) = an empty cell joined to the canvas border
  through empty cells — an enclosed pocket is not space; `Exterior(x,y)` = a tile touching open space on a side;
  `OnBow(x,y)` = nothing of the ship ahead of it in its row (spinal); `Bounds`. **Component systems** (2026-12-09, SR2 on
  square tiles): each `ShipDesignPart` has a `group` (its system) and a `primary` flag (the turret/nozzle/core tile).
  `Paint(id, x, y, group, ...)` starts a system (group 0; the tile must meet `PrimaryOk`) or grows one; `Remove`,
  `MovePrimary`; `Normalize()` after every edit/load keeps one connected run per system and one valid primary. Rules:
  weapons, point defence and thrusters (`NeedsExterior`) need a tile touching open space DIRECTLY (armour over the face
  doesn't count; `SystemExposed`) and their primary on one; reactors/shields/command/armour may be enclosed by anything;
  one spinal (single tile) clear ahead; weapon system size = n guns + 10% dmg / 3% acc per extra tile (cap 50/15%).
  `Problems()`. Layout snapshot `hull|role|size|id@x,y#group*/f;...|F` (`*` = primary, trailing `|F` = canvas coords).
  **Old saves** (`ConvertLegacy`, run by `FromLayout` when there's no `|F` and by `FromDTO` when `ShipDesignDTO.canvas`
  is 0): on the old rectangle (`LegacyGridFor`) group-less layouts' buried drives and any buried PD move to the rim
  (`LegacyRehome`, the old load rules), then the rectangle is centred on the canvas with every tile in place and its
  EMPTY cells filled with Hull Frame — so outline, exterior tiles, auto facings and spinal mounts are exactly as before
  and the hull is one piece. Group-less runs still become one system each (= the old cluster). `UnitManager.Outdated`
  compares via `BuiltDesign` (library DTO and built layout convert identically).
- **Firing arcs** (2026-12-09): each weapon/PD system has a facing — `ShipDesignPart.facing` on its primary, 0 = auto
  (toward the open space it touches: ahead, abeam, astern, two sides = diagonal; opposite sides cancel → first open of
  ahead/starboard/port/astern), 1..8 = 45° steps clockwise from the
  bow (grid +y = starboard); spinal always ahead — and an arc width `ArcOf(c)` from `DesignBalance` (`arcTurret` 270,
  `arcHeavy` 120 railgun/bombard via `ComponentDef.heavyMount`, `arcSpinal` 30, `arcGuided` 300, `arcHangar` 360,
  `arcPointDefence` 270). `FacingOf(sys)`, `RotateFacing`, `InArc`, `FacingName`. Snapshot writes `/f` after `*` only
  when set, so unturned designs snapshot as before. Stats: `WeaponClusterStats.facing/arc`, `ShipDesignStats.pdSystems`.
  Designer: wheel over a weapon/PD system turns it (grid has `UIWheelOwner`, so `UIScroll` stops the camera zooming);
  hovered system's arc drawn as a wedge ("Arcs" shows all); stats list arcs per system and damage that bears ahead /
  abeam / astern. **Combat**: `Systems/FiringArcs.cs` maps a built ship's mounts to its systems (gun entries of
  `designWeapons` matched by id in order to `BuiltStats.weapons`; PD mounts share PD systems round-robin; unmatched or
  catalogue = all-round). `CombatManager` fires a mount / lets PD engage (`ProjectileRenderer.InterceptIncoming(..,
  ArcGate)`) only inside its arc vs the drawn hull's heading (`ShipLights.TryHeading`; no drawn hull = a simulated
  heading, `CombatManager.UpdateHeading`: course at `ShipPhysics.BaseTurnRate` under way, wantBow at `arcTurnDegPerDay`
  at rest, scaled time = per game day; runtime only; `TrySimHeading` seeds a freshly built model), before
  any ammo is spent; `PickTarget` prefers targets a mount can bear on; `WantsHeading` turns an idle open-space hull
  (`UnitModelRenderer`, `arcTurnDegPerDay`). Future: real ship AI/manoeuvre for arcs (docked/travelling ships don't turn).
- `ShipDesignStats.Of(design)` — power, sensors, HP, armour (+ resistances), shields + regen, **mass** (weighted size ×
  `hullMassPerSize` + every tile's `TileMass`, armour heaviest), **thrust** (drives with an exterior tile, × power) and
  **acceleration** = thrust / mass; speed = base × (1 + √acceleration) and evasion use mass (a bare hull reads exactly
  as the old size-only formula), per-weapon-SYSTEM damage/accuracy/tracking/fire rate/per-day
  (`WeaponClusterStats.group`), PD, role bonuses and extras. `HitChance` = the accuracy-vs-evasion rule.
- **ShipDesignerWindow** — top bar (name/hull/role/size + interior budget/cost; Paint/Move/Undo/Redo/Clear/Arcs/Fit;
  New/Save/Copy/Delete), collapsible component categories on the left (+ the hull's designs), the canvas, right panel
  of totals (incl. mass / acceleration / interior) + hovered system + hovered tile. The canvas: a `board` RectTransform
  (grid texture, all 40×28 cells, wedges, cursor) inside `gridHolder` (RectMask2D viewport); the board's scale is the
  zoom (`ZoomAt`, wheel when not over a weapon; 0.25–2.5) and its position the pan (`BeginPan` middle-drag, `ClampPan`);
  `FitView` frames the ship on load/new ("Fit" button). Cells are built once and re-coloured per edit
  (`EnsureGrid`/`RefreshGrid`), walls made lazily on first paint (`EnsureWalls`); tiles cut off from the main piece are
  tinted amber, enclosed empty pockets shaded; the bar under the canvas = interior used / budget (red when over),
  armour/frame tiles, mass, piece count. `DesignerCell` relays down/up/enter/exit/scroll (also on the viewport). Size
  changes no tile. **Mirror** toggle (polish 2026-12-09): `mirrorAxis2` = row sum through the ship's middle (set on
  toggle/load, drawn as a gold line); strokes fold to their starting side (`StrokeTo`), `ApplyStroke` paints/erases
  the mirrored tile too (`MirrorPaint` joins the stroke's system where it touches). Ctrl+click = eyedropper. Hover
  is coalesced per frame (`hoverPending`; board re-coloured only when the hovered system changes); the cursor tint
  and readout use `PaintVerdict` (includes the new-system primary rule). Art (2026-12-10, connected blocks): **`Data/ShipBlockStyle.cs`** is the single
  source of truth for each block's look in 2D AND 3D — `ShipBlockStyle.For(def | id)` → `motif` (`BlockMotif`: Deck,
  Conduit, Plates, Barrels, MissileCells, Torpedo, HangarDoor, Spinal, BallTurret, NozzleBell, RingCore, DomeArc, Dish,
  Scope (Survey Scopes), Crosshair, CrateGrid, Drill, Gear, Pods, Hatch, Magazine, ConsoleStrip, Fins, Lens, WarpCore (FTL
  drives), Generic), `variant` (`BlockVariant`: per weapon family / PD / reactor / plating / drive glow / FTL), colours
  (`hue` identity, casing `baseCol/shade/dark/highlight` = steel tinted 40% to the hue, `accent*`, `emissive/Core`),
  `level` (0 deck = frame/conduit, 1 raised), `skin` (frame/armour/conduit join by id), `height3D`; unknown ids styled
  from id text (radiator, conduit, targeting, magazine...). Enums append-only. **`UI/ShipBlockArt.cs`** paints 24px
  tiles by a KEY (style, 4 edge states Link/Merge/Space/Other/Higher/Lower, 4 corner states, primary, facing 0..7,
  drive exhaust side, deck parity, active) cached as point-filtered textures (bilinear below 22 screen px:
  `SetDisplaySize`, called from the designer's Update). Autotiling: same system (skins: same id) = one casing, no
  lines; open space = 1px ink hull outline + bevel (2px on armour) + 2px chamfered outer corners + inner-corner
  notches; another system = one bulkhead seam (dark bottom/right, lit top/left); a raised block shades the deck.
  Motifs are self-shading masks (ink ring, top-left light); guns point along `FacingOf` (stub barrels when a gun of
  the same system is ahead), nozzles open on the drive system's exposed side (astern first) with a shared manifold,
  reactors / shields / sensors / scopes / FTL cores join their tiles with buses, lattices and coils.
  `ShipBlockArt.Board` (one per designer) re-keys only changed cells + 8 neighbours per `RefreshGrid`, no allocations
  once warm; walls now only ring the HOVERED system (the art draws seams). **ShipComponentArt** is a facade:
  `Colour/Hex` = style hue, `Primary/Filler(c)` = the block alone (`ShipBlockArt.Icon`, palette icons). Offline
  preview of the same algorithm: a node script (JS mirror of ShipBlockArt) rendering test layouts to PNG.
- **Shaped standard warships (2026-12-10 v2)** — `Generate(h)` = `Generate(h, DefaultRole)`; every non-squadron hull goes through
  `ShipDesignLibrary.ShapedLayout` (nested class): a per-hull/role silhouette `Plan` (sections E engine / N neck / M mid / S sponson /
  P prow, length + half-widths + keel gap; Titan cleft twin-nacelle stern, Dreadnought hammerhead bow, Carrier flight-deck
  sponsons, Bulwark broad belt, Raider dart), mirrored about the keel; drives on every stern-facing tile (2 deep on the keel, size
  18+ (`BigHullSize`; 10+ before the 2026-12-14 hull sizes)), FTL block on the keel ahead of them (`FtlRules.PrimaryDriveMethod`, full rating at `PlayerLevel`), spinal on the bow tip
  (artillery roles / size 42+ line (`CapitalHullSize`), if researched), batteries by role order (keel tip or artillery gun deck, sponson broadsides 2
  deep, prow flanks, shoulders, flanks; port/starboard separate systems), PD / shields / torpedoes / hangars only if researched,
  sensors at the prow root, Control Rooms (systems / `controlPerRoom`) as a keel block set back from the middle, fission reactors
  (half as packs inboard of broadsides on size 18+, rest the core), armour on exposed faces (Bulwark 2 deep), frame inside. Guns
  ~40% of the interior (role shares less); retried with one gun fewer until it fits budget + control; then `Problems()` (no
  blocking ones) and the FTL rating must pass, else the old block (`GenerateSlab`, also the squadrons'). `Regenerate` keeps the
  design's role. `ConvertArmourTile` prefers a tile touching the same id (drives added later grow one block). Old campaigns keep
  their saved standard designs (no version marker; only the existing regenerate paths apply). Offline JS mirror: scratchpad
  `preview/gen2.mjs` (+ `defaults2d.mjs`, `preview3d.py`).
- **Race-styled standard designs (2026-12-10, Ship Design v3 R1)** — `Data/SpeciesRecipes.cs`, `static class RaceDesigns`
  (+ nested `RaceLayout`). Every race (Terran 0, Aquarii 1, Pyrothian 2, Cryithn 3, Sylvan 4) gets its own standard design set
  on today's square cells: Terran a flat engine block, hammer sponsons, stepped prow, radiator fins; Aquarii a broad short manta
  (rounded nose, swept wings at the engines); Pyrothian an arrowhead ram (aft horns, forward blades at the widest point);
  Cryithn a crystal diamond (drive stalk, tapered shard spikes); Sylvan a leaf (stem stern, leaf lobes). HOW: the role's plain
  silhouette (same section Plan as `ShapedLayout`, plus small plans for Fighter/Bomber/Scout/Science/Construction/Cargo) is laid
  out first and its drive count, armour plates and gun count become targets; the race reshapes the profile, scales the body to
  the same tile count, grows one engine block of the target count from the stern, grows every battery from an exposed seed
  (one connected system on any outline), places core systems on any body tile when a thin hull has no enclosed core, and
  trims (decoration first) or doubles the plates to the target within 5%. Validation = `FitFtlDrive` (player) or
  `FtlRules.DesignHasDrive` (rival), then `Problems()` minus warnings, retried with one gun fewer; null if nothing passes.
  Race blocks (`arm_tr_modular`, `rail_tr_coil`, `command_tr_cic`, `arm_aq_hydraulic`, `sensor_aq_sonar`, `shield_aq_film`,
  `hangar_aq_brood`, `arm_py_slag`/`arm_py_carapace`, `pwr_py_magma`, `py_resonance`, `sensor_cr_lens`, `laser_cr_ice`,
  `pwr_cr_supercool`, `arm_sy_bark`, `thr_sy_sail`, `sy_seedpod`) replace the shared ones only when `UnlockedFor(c, owner)`
  (none is a starting tech, so a normal new game's set uses shared blocks in race shapes; Dev Mode / later restyle / rivals
  get them). API: `SeedStandard()` (called by `EmpireStart.Apply` just before `ShipDesignLibrary.EnsureDefaults`; hulls with
  no design and not in the sandbox `ship-defaults.json` get `"<Hull> (standard)"`, the Cruiser also `"Carrier (standard)"`;
  `EnsureDefaults` then fills whatever is left), `RestyleStandard()` (regenerates `isDefault` designs in place; no UI button
  yet), `Standard(h, role)`, `Generate(h, role, owner)`, `ForRival(f, UnitType)` (Fighter→Corvette, Frigate→Destroyer,
  Cruiser→Cruiser, Carrier→Battleship, Dreadnought→Dreadnought; cached per faction/kit; NOT wired into `RivalFleets` — rivals
  still build catalogue `UnitType`s without a design, because setting `designName` switches them to design stats (about 10x
  the catalogue attack) and every `FromDesign` path). Parity (JS mirror, start tech): attack / defence / speed within ±6% per
  class across races. Old saves keep their saved designs. `ShipDesignLibrary.Regenerate` / Import still produce the shared look.
  Offline mirror + contact sheets: scratchpad `r1/race.mjs`, `sheet.mjs`, `render3d.py` (not in the repo).
- **Dev Mode "Design as" (2026-12-10)** — `ShipDesign.species` (-1 = the owner's species, default; 0..4 SpeciesDatabase).
  Carried in `LayoutSnapshot` as an optional trailing `|S<n>` (absent when -1, so every older layout and snapshot is
  unchanged), parsed by `FromLayout`; `ShipDesignDTO.speciesPlus1` (0 = owner's) for the library. A built ship keeps
  it through `designLayout`; `UnitModelLibrary.DesignSpecies(u)` → `CivFolderFor` / `CivIndex`, so mesh, generated
  model (cache key = layout hash, so it differs per race), thumbnails and `RaceVfx` all use that race. Designer: the
  Dev row's "< As <race> >" stepper (`StepDesignAs`, undoable; your own race stores -1); View 3D and the hull thumbnail
  use `DesignCiv`. Dev Mode lifts EVERY block gate for the player in `ShipComponents.UnlockedFor` (research, species
  and — new — techs not in TechDatabase yet). Outside Dev Mode the stepper is hidden; `ShipComponents.ForeignSpecies /
  ForeignBlocksProblem(d, owner)` ("contains Pyrothian blocks (Dev Mode only)") is a designer Problem, a mark in the
  design list, and a `CanBuildDesign` refusal. A foreign "Design as" race with no foreign blocks is cosmetic and
  still builds. `ShipComponents.RaceAdjective(i)`.
- **Ship Design v3 P0: layout format** (`Data/ShipDesignV3.cs`, partial of `ShipDesign`; docs/ship-design-v3.md §11).
  Fields after `|F` are TAGGED and order-free: `[|S<n>][|V3][|C x,y,shape;…][|M x,y,rot;…][|X id@x,y,side,size,design,dihedral,sweep,z,region,m;…]`.
  `FromLayout` passes each to `ReadLayoutSection` (first char = tag; unknown tags and bad entries skipped; a fixed-grid
  layout reads only S). `LayoutSnapshot` writes S, V3, C, M, X in that order, only when non-empty, so a design using no
  v3 feature snapshots byte-for-byte as before. Data: `ShipDesignPart.shape` (byte, 0 square … 16), `ShipDesign.mounts`
  (`ShipMount` x,y,rot; size class from the anchor's id: `MountSizeOf` / `SizeClassOfId` → `WeaponSizeClass`),
  `attachments` (`ShipAttachment`), `skin` (`ShipSkin`, null = inherit; paint/pattern/decals/finish, NEVER in the
  layout). DTO: `layoutVersion` (0/3), `mounts`, `attachments`, `skin` (JSON string, "" = inherit); old saves default.
  Hashes: `StatsHash()` = layout (what Outdated compares), `SkinGeomHash()` = finish fields only (0 when none → model
  cache keys unchanged; add to the mesh key), `LookHash()` = whole skin (materials/thumbnails). Repainting changes only
  the last two, so it never outdates ships. Accessors: `ShapeAt`, `FinishGrid()` / `FinishAt` (0 = civ default),
  `MountAt`, `UsesV3Layout`, `LayoutVersion`, `CopyV3Into`. `Normalize` prunes mounts whose anchor is gone. No stats,
  art or UI read any of it yet (P1–P6). Offline mirror + round-trip test: `node tools/layout-format-check.mjs [defaults*.json]`.
- **3D lattice designer, P1 data model (2026-12-14)** — plan: dev-requests/planning/2026-12-14-designer-3d-plan.md.
  `ShipDesignPart.z` (layer, + = dorsal; `ShipDesign.LayerMin..LayerMax` = −6..+6, `LayerCount` 13, `InLayers`,
  `InLattice`, `CellKey(x,y,z)` = old 2D key on layer 0) and `rot` (byte: bits 0-1 yaw, 2-3 pitch, 90° steps;
  `IsDirectional(c, part)` = drives + shaped armour/frame; `Normalize` zeroes it on cubes; `RotatePiece`, `RotYaw`,
  `RotPitch`, `MakeRot`; no stat reads rot yet). Every old design = layer 0 (JsonUtility default) — no conversion.
  Rules: open space flooded PER LAYER (`OutsideMap(z)`, `Outside(x,y,z)`; `OutsideMap()` = layer 0); `Exterior(x,y,z)` =
  side face on open space in its layer, OR — only when `IsLayered` (tiles on 2+ layers) — top/bottom face on an empty
  cell open in its own layer / off the lattice (a flat design keeps the old implied deck plating, so its stats are
  identical); `Pieces` / `Normalize` / `Paint` touch = 6-neighbour (`Dirs6`); `OnBow(x,y,z)` per row AND layer;
  `AutoFacing(x,y,z)` from the side faces (arcs stay horizontal). 3-arg/z overloads: `At`, `CanPlace`, `Paint`, `Remove`,
  `MovePrimary`, `SystemAt`, `Exposed`, `InteriorWith`, `PrimaryOk`, `RotateFacing`, `Shift/CanShift(dx,dy,dz)` (skin maps
  only move in x/y); the 2-arg forms mean layer 0 (generators, legacy). `LayerBounds`, `PlanView()` (flat → itself;
  layered → per-column topmost tile on layer 0, normalized), `LayerSlice(z)`. Layout entry `id@x,y[,z]#g*/f[^r]` (`,z`
  and `^r` only when non-zero → flat snapshots byte-identical, no outdated flood); C `x,y,s[,z]`, M `x,y,r[,z]`
  (`ShipMount.z`); `LayoutVersion` 4 = `UsesLattice`. Consumers: `ShipLayout.Analyse` 6-neighbour feed / fire control /
  fabrication, mass moments with z, thrust offset √(dy²+dz²), coverage rays per row per layer; `ShipDamage` 3D keys (6
  faces when layered); `ShipBlueprint.From` meshes `PlanView()` (interim: no deck heights from layers yet);
  `ShipBlockArt.Board.Refresh(d, z)` draws one layer; `ShipyardWindow` signature adds z/rot. Arcs / combat / standard
  and race generators unchanged (flat). Mirror test: `node tools/layout-format-check.mjs` (lattice cases §8b).
- `ShipDesignLibrary` — saved designs; `EnsureDefaults` (sandbox defaults file, else `Generate`: a solid ~2.5:1 hull of
  area ≤ the interior budget, centred — drives on the stern column, the starting weapon down the bow column and back
  along the top/bottom rims (≤ 40% of budget), fission reactors to feed it inside, a sensor on size 4+, leftover rim =
  composite armour, leftover inside = Hull Frame; always one piece, in budget, every facing rule met); `FitToLimit` is a
  no-op now (armour uses no interior); the last design of a hull can't be deleted; `CanSupport(hull)`,
  `SupportCapacity(flagship)`. `ShipDesignDTO.canvas` = 1 on every save. Procedural ship looks
  (`Visual/ProceduralShips`) centre on `Bounds` and lay one keel block per row run, so the model takes the painted outline.
- **Built at the shipyard** (pass 2): `UnitManager.CanBuildDesign / QueueDesign` (yard level and build power from size,
  price from the stats); `BuildOrder.design` + stats; on completion the `Unit` gets `designName` and the snapshot
  (`designHealth/Armor/Attack/Speed/Sensor/Shield`, from `ShipDesignStats.ToUnit` / `ShieldToUnit`). `Unit.BaseAttack /
  BaseHealth / Armor / Speed / SensorRange` and `Shields.MaxFor` prefer them. Saved in `UnitDTO` / `BuildOrderDTO`.
- `Unit.designLayout` / `Unit.BuiltDesign` (pass 4) — the layout the ship was BUILT to (`ShipDesign.LayoutSnapshot`);
  bays, bombardment, fleet command and procedural looks read it, never the live design. Armour uses no interior space
  (`ShipDesign.InteriorWith`). `UnitManager.RefitPrice(unit, design)` = new price − half the old value (≥ 25%).
- `FleetLogistics` — per fleet: the largest flagship commands (`SupportCapacity`), no flagship = `looseGroupCapacity`;
  extra flagship hulls escort if `CanSupport`, else fight at 75%; aura → `AttackFactor(unit)` (read by `Unit.EffectiveAttack`).
- `ShipRepair` (CoreSystems.cs) — out-of-combat repair at owned worlds (15% yard / 4%), W6 field repair, Living Armor.
  2026-12-14: + 8% at a world with a friendly station, + 1.5% anywhere in a system its owner claimed; nothing while
  `InCombat` or within `RepairDelay` (4 days) of the last hit (`Unit.shieldHitAt`); the player's drydock rate costs
  metal (10% of the hull's metal price per full hull; unpaid → world rate). Rates cached 2×/s (`IsRepairing`, `RateOf`,
  `SourceOf`, `EtaDays`, `StatusLine`) for the visuals, the "Repairing" status icon, the ship panel and Inspector CONDITION.
  `CombatManager.DesignDefence` — a designed target's evasion and armour-type multipliers per round.
- Unit / order / build-order body references are saved with `*Sys1` (system index + 1): body ids repeat per system.
- `Bombardment` (in PlanetHealth.cs) — designed ships with planet weapons at an enemy world. `ShipBays` (CoreSystems.cs) —
  bay Labor (`SurfaceLabor.Max`) and science labs (`DebrisManager`).
- `TechContent.TwinOf` — old/new tech pairs (`TechManager.CompleteTwin`: completes the twin only if its requirements
  are met and it costs ≤ 1.5x, else ≤ 75% insight); `HullTechFor` gates the catalogue warships (Fighter Mk II/III too)
  in `UnitManager.CanBuildShip`. `TechManager.AddInsight` stops at 90% while requirements are unmet.
  `TechContent.Has(id)` = researched or its twin is (every designer gate reads it). Since 2026-12-10 every pair is a
  MERGE (see "Tech tree v2 data model"): `TwinOf` returns null for them; `Has` still checks the raw pair.
- **Hull / role gates (2026-12-09)** — EVERY designer hull has `HullBalance.unlockTech` and the designer and shipyard
  HIDE unresearched hulls (`ShipDesignLibrary.HullUnlocked`); roles can be gated too (`RoleBalance.unlockTech`,
  `RoleUnlocked`, `UnlockedRolesFor`, `DefaultRole`; `DesignUnlocked(d, out tech)` = hull AND role). Start set
  (all from `starting` techs): **Corvette** and (2026-12-10) **Scout** (EN_HULL1), **Science Ship** (`Science`, PH_SENS1, flies as
  `ResearchShip` = survey + deep survey + debris study), **Construction Ship** (`Construction`, EN_CONBAY — now a
  starting tech; flies as the design-only `UnitType.ConstructionShip`, its Construction Bays lend Labor where it docks
  via `ShipBays.LaborAt`). **Hangar Bays** (EN_HANGAR, Eng tier 2, 190, needs EN_HULL4) unlocks the Fighter / Bomber
  Squadron hull (2026-12-10: Fighter and Bomber hulls, below), the Cruiser's Carrier role, the Hangar Bay part and the catalogue Fighter and Carrier. **Cargo Bays**
  (EN_CARGOBAY, Eng tier 1, 50, needs EN_HULL1) twinned with **Freight Haulage** (SO_CARGOBAY, Society tier 1, 50,
  needs SO_STORAGE) unlocks the `Cargo` hull (flies as `Transport`), the `bay_cargo` part (`ComponentDef.cargo`)
  and the catalogue Transport; a designed transport's supply = `supplyBonus` × `ShipBays.CargoFactor` (bays / 2, ≤ 1.5;
  catalogue ×1, read by `StationEffects`). Catalogue gates: `TechContent.CatalogueTechFor` (2026-12-10 also Miner → I1,
  Explorer → E3) (NOT `HullTechFor`, so
  `GrantFlownHulls` can't hand an old campaign the cruiser chain), `CatalogueHidden` (design-only or unresearched:
  skipped by ShipyardWindow / InspectorFacilityTabs; `UnitInfo.designOnly`). Civilian default designs:
  `ShipDesignLibrary.CivilianPayload` + `GenerateCivilian` (drives, fission, 2 sensors / construction / cargo bays, no
  guns). Designer: under the design list a "More hulls unlock with research: …" line (`RefreshLockHint`, tooltip lists
  what each tech brings); a design whose hull/role isn't researched (a pre-gate Carrier) is marked "(needs …)".
  Old saves: designs on now-gated hulls/roles load and their ships keep flying; they're hidden from the shipyard and
  refuse to build ("research Hangar Bays first") until researched. Load grants any `starting` tech a save lacks
  (`CoreSystems.Apply`). `DesignBalance.Version` 2: an older sandbox balance file gets every hull/role `unlockTech`
  reset to the defaults. Rivals (`RivalFleets.Pick`) are NOT gated: their baseline "Fighter" is a generic warship.
- **Fighter / Bomber squadrons (2026-12-10)** — two designer hulls, both `HullBalance.squadron` (no Control Room) and
  both gated by Hangar Bays: **Fighter Squadron** (id `Fighter`, kept for saves; role Interceptor) and **Bomber
  Squadron** (id `Bomber`, size 1–2, interior 14, role **Strike** — the role moved here, same id; flies as the new
  design-only `UnitType.Bomber` (appended), drawn with the Fighter's art via `UnitModelLibrary.ArtType`, own
  silhouette in `ShipSilhouettes`, `ShipVoice.Bomber`, catalogue fallback loadout torpedo + pulse). The Bomber ALSO
  needs **Torpedoes OR Ion Cannons**: `HullBalance.unlockAnyOf` (List<string>, empty = none) on top of `unlockTech`.
  `ShipDesignLibrary.HullNeed(h)` = the missing tech, or the any-of key "EN_TORPEDO|PH_ION"; `TechName` reads such a
  key as "Torpedoes or Ion Cannons" (shipyard reasons, design list "(needs …)", the designer's lock hint, which lists
  "Bomber Squadron (also Torpedoes or Ion Cannons)" under Hangar Bays). `AnyOfKey(h)`. Standard Bomber
  (`Generate`): torpedo tubes, or ion cannons if only those are researched (`BomberWeapon`). **Migration**:
  `ShipDesign.MigrateHull(hull, role)` turns a saved "Fighter" + "Strike" design into a Bomber — in `FromDTO` (library,
  defaults file) AND `FromLayout` (built ships), so a ship and its design still compare equal. Such ships keep
  flying as `UnitType.Fighter`; the migrated design is locked until Torpedoes/Ion Cannons and refits across the
  class change aren't offered (`RefitOptions` = same model class). `DesignBalance.Version` 3: an older sandbox file
  gets every hull's `squadron` / `unlockAnyOf`, the Fighter's name and the Strike role's hull back from the defaults.
- **Control Rooms (2026-12-10)** — `control_room` ("Control Room", Command kind, no tech, 8 metal / 4 energy, 1
  interior tile, no power) and the flagship `command_bridge` carry `ComponentDef.control` = 1: each such tile gives
  `DesignBalance.controlPerRoom` (4) control. Every SYSTEM uses `ShipDesign.ControlCost(c)`: `controlPerSystem` (1)
  for weapons, PD, drives, shields, sensors, bays, special and fleet-command gear, +`controlExtraSpinal` (1) spinal,
  +`controlExtraHangar` (1) hangar; reactors, armour, frame and control rooms 0. `ShipDesignStats`: `needsControl`
  (= `ShipDesign.HullNeedsControl(h)` = not a squadron), `controlRooms`, `controlCap`, `controlUsed`,
  `controlPenalty` = (used − cap) × `controlPenaltyPerPoint` (0.08), ≤ `controlPenaltyCap` (0.40), applied to every
  weapon system's fire rate AND accuracy (so damage/day and the built ship's attack). `Problems()`: no Control Room on
  a non-squadron hull = `NeedsControlProblem` "needs a Control Room …" (BLOCKS `Save` and `CanBuildDesign`); over
  capacity = `OverControlPrefix` "over control capacity …", a warning like "underpowered" (`ShipDesign.IsWarning`,
  used by both). `MissingControlRoom`, `ControlRoomTiles`. Defaults: `Generate` and `GenerateCivilian` put one
  Control Room inside (after the reactors). **Old saves**: player designs without one load, show the Problem (and
  "(needs a Control Room)" in the designer list) and won't build or re-save until fixed; ships already built keep
  flying unchanged. The STANDARD (`isDefault`) designs of an old save, and a sandbox `ship-defaults.json`, get one
  fitted on load (`ShipDesignLibrary.FitControlRoom`: a Hull Frame tile, else an armour tile, enclosed first,
  becomes the Control Room — same shape, needs one free interior tile); ships built to them read "out of date". A
  player flagship design with a Command Bridge and more than 4 systems now takes the over-capacity penalty.
  Designer: "Control used / cap" line in the stats, component tips say what a part uses/gives, " · squadron" in the
  hull header, the paint hint mentions it.
- **Ion Cannon / Ionized (2026-12-10, `Systems/Ionization.cs`)** — the existing `ion` block (`ComponentDef.ionizes`)
  → `Weaponry.ParseDesignLoadout` marks its mounts `WeaponInfo.ionizes` (copied by `Clone`; mount named "Ion
  Cannon", pale-blue `Ionization.IonColour`). `CombatManager.ResolveHit` → `Ionization.Apply(target, shooter)` on a
  surviving target (shield or hull hit). Runtime only (Dictionary<Unit, State>, never saved; `Tick` from
  `CombatManager.Update` on game days, `ResetAll` from `CombatManager.ResetAll`, `Forget` from `UnitManager.RemoveUnit`).
  Stacks to `ionMaxStacks` (5), each hit refreshes `ionDurationDays` (5), then one stack drops per
  `ionDecayStepDays` (1). Effects × the target's susceptibility (`ionBaseSusceptibility` 0.35 + 0.65 × the energy-fed
  share of its `Weaponry.For` loadout, + `ionShieldDependence` 0.15 with shields, ≤ 1, fixed when first ionized):
  power-fed mounts (`WeaponInfo.ammo == Energy`, PD included; ordnance mounts and hangars are not) cycle slower —
  `CooldownMult` = 1 / (1 − min(stacks × `ionFireRatePerStack` 0.10, `ionFireRateCap` 0.40) × sus); speed −
  min(stacks × `ionSpeedPerStack` 0.08, `ionSpeedCap` 0.30) × sus via `Unit.Speed` (`SlowSpeed`; trips started while
  ionized take longer). **FTL offline** for every ionized ship: it can't use an FTL method (`FtlRules.ShipCan`) but
  still crosses between stars at sublight (2026-12-10; `BlocksFtl` / `NotifyFtlBlocked` are no longer called by UnitManager). Player ships getting ionized notify (throttled 8 s). Shown: `StatIcon.Ion` (appended, "ion"/"Ionized"),
  `Ionization.StatusLine` in UnitInfoPanel and the Inspector's "Systems" row, blue sparks on the hull
  (`ShipLights.TickIonCrackle`, rides the muzzle-flash pool). Affects rival and unowned ships alike. Sandbox: control
  per room, over-control penalty, ion duration / fire-rate / speed per stack.
- **Small civilian hulls / Survey Scopes (2026-12-10)** — interior 10 for **Science**, **Construction** and the new
  **Scout** hull (`DefaultInterior`). Scout: id `Scout`, size 1 (1–2), evasion 0.32, speed 12, baseHp 40 + 50/size,
  model `Scout` (flies as `UnitType.Scout`, like the Corvette: surveys), unlock EN_HULL1 (starting), role
  **Explorer** (sensors +15%, speed +10%, evasion +5%), `ShipVoice.Scout`. The Corvette and its roles are unchanged.
  `science_lab` is now **Survey Scopes**, `ComponentKind.Sensor` (Sensors tab; id kept for saves; same stats; still
  a science module — `ShipBays.IsScience` reads survey/anomaly; designer art = side-on receiver dish + feed horn +
  telescope, `ShipComponentArt.SurveyScope`). PH_SCIENCE ("Science Modules") is a STARTING tech now. Defaults
  (`GenerateCivilian`, 5×2 hull, drives 2 + fission 1 + Control Room 1): Science + 2 scopes + 1 sensor
  (`CivilianExtra`) = 7/10; Construction + 2 bays = 6/10; Scout + 2 sensors = 6/10. `DesignBalance.Version` 4: an
  older sandbox file gets Science/Construction interior reset (Scout hull/role come via `RestoreMissing`).
  Old saves: a STANDARD design over budget is regenerated under its own name in `Import` (built ships read "out of
  date"); a sandbox `ship-defaults.json` design over budget is passed over; player designs load and show "interior
  space … over" (blocks save/build) until trimmed.

### Design → performance *(Data/ShipPerformance.cs, Systems/ShipDamage.cs, UI/ShipDesignerWindow.Performance.cs — 2026-12-10)*
- **Layout facts** (`ShipLayout.Analyse`, called once in `ShipDesignStats.Of`): reactor contacts per system, fire
  control (a system within 3 tiles of a Sensor tile, BFS through the hull), centre of mass + moment of inertia,
  thrust line, armour coverage per face (bow / starboard / stern / port = share of outline rows/columns whose
  outermost tile is plate). Folded into Of: thrust x thrust line (-6%/tile past 0.5, cap -30%); energy guns touching
  a reactor +3% fire rate per contact (cap 9%), kinetic +2% damage (cap 6%); fire control +0.12 tracking, no sensor
  at all -0.10 (not squadrons); shield touching a reactor +15% regen per contact (cap 30%); construction bay touching a
  mining bay +25% labour. `FinishPerformance`: agility = sqrt(accel / RefAccel(hull: 2.3 size 1, 1.3, 0.7 size 50+ = Titan))
  0.6..1.5, handling = sqrt(slab inertia / inertia) 0.8..1.2, turnMult = agility x handling (0.5..1.6), spoolMult =
  1/agility, researchCrew = 16 x survey, miningRate = 0.45 x mining, spareControl.
- **Run-time readers** (`ShipPerformance`, all neutral for catalogue ships): `ShipPhysics.BaseTurnRate` x TurnMult,
  `SpoolTime` x SpoolMult; `Unit.Speed` x SpeedMult (drives left); `CombatManager.ResolveHit` — GrazeMult (evasion
  x family weight x (1.3 - mount tracking), whenever a design is on either side; catalogue evasion estimated from
  size), SizeMult (role damageVsSmall / damageVsLarge), CoverMult (armour x lerp(0.85, 1.15, cover of the face hit,
  from the target's combat heading)); at-rest arc turn x TurnMult. `Shields.MaxFor` x ShieldMult, in-combat trickle
  CombatRegen; `Magazines` CapacitorMax / MagazineScale from the design's own attack/HP (+ reactor headroom),
  IsSupplier = a design with cargo or a hangar (no longer every Battleship); `Survey` deep term uses ResearchCrew;
  `StationEffects` adds MiningOf; `SquadronAI.NearestHostile` reaches the best member's sensor; `FleetLogistics`
  adds CommandAura (spare control, +1%/point, cap 5%).
- **Weapon mounts tuned per design** (`Weaponry.TunedDesignLoadout`, cached per snapshot+layout, never mutated):
  range x design/reference block (0.75..1.4), dispersion x (1-acc)/(1-ref), crossing x (1-tracking)/(1-ref), guided turn
  x tracking; PD flak +30% reach, PDC -25% cooldown by share. `WeaponInfo.designTracking / designGroup` (copied in
  Clone). v2 blocks map by family (gauss/coil -> Railgun, plasma -> Plasma, resonance -> Beam, swarm/seed -> Missiles,
  AM torpedo -> Torpedo); every Hangar-family deck sets `hangar`.
- **Block damage** (`ShipDamage`, runtime only): (1 - hull fraction) x 0.5 of the tiles knocked out, picked from the
  surface toward the shooter; repairs restore last-lost first; rebuilt from HP after a load. Drives -> speed / turn,
  gun systems -> MountMult (lerp 0.25..1, 0 when gone), shields -> capacity, reactors -> capacitor. Visible ships fling
  a plate per loss; `StatusLine` in the Inspector "Systems" row and the unit panel.
- **Designer**: a Performance block under the totals — each line a TMP `<link>` with a "why" tooltip
  (`UpdatePerformanceHover`), plus warnings (power %, no sensors, guns can't track fighters, thrust off-centre,
  sluggish, FTL drive too small, a bare face). Mirror + balance table: scratch `designaudit/` (stats.mjs, balance.mjs).

### Surface: city limits (capital range + power reach), cities, roads, toolbox
- **CapitalRange = CITY LIMITS = POWER REACH** (build range and power grid merged 2026-12-09). Each seat carries a
  **Euclidean circle**: radius = range + half the footprint box, from the box's centre; a cell is inside when its
  centre is (longitude wraps). Ranges: seat and City Center `HardRange` (6 + Power Transmission I–IV + 3 with an
  Administration, clamped to `capitalRangeCap` 10); founded Town `townRange` 3; substations Logistics Hub
  `extenderRange` 3, grown City 2, grown Town 2 (was build 1 / power 2). City limits = union of circles. The SAME circles are lit by the grid
  (PowerGrid). Circles are cached per world against `Signature` (anchor buildings, ranges, map width; `Invalidate`
  via `PowerGrid.Invalidate`), each building's fit (`FitOf`: nearest-tile excess and distance/radius) against the same.
  **Transmission loss** (why the limit exists): extra draw = `transmissionLossMax` (0.5) × smoothstep from
  `transmissionLossStart` (0.5 of the radius) to the edge × `LossScale` (1 − 0.2 per Power Transmission tech);
  measured to the best circle (so a Logistics Hub makes its ground cheap again); buildings outside every circle
  pay the full edge loss. `TransmissionLoss(b, p)`, `TransmissionLossAt(b, cells)`; placement hover line via
  `PlanetViewWindow.RangeNote` ("Transmission loss +18% power upkeep here"). Techs SO_CIVIC1..4 are now named
  **Power Transmission I–IV** (ids unchanged; `TechEffects.CivicTechs`, `FactionResearch.CivicPlanning` for rivals).
  **Outside the limits (2026-12-14, reverses the 12-09 refusal + soft band):** the PLAYER may build there; output
  falls with d = whole tiles past the nearest circle (`TilesBeyond` = ceil `Excess`; a building is judged at its
  nearest tile, `FitOf`): `OutsideMult(d)` = max(0, 1 − 0.20·d − 0.05·d·(d−1)) → 80/50/10/0% at d 1/2/3/4, and 0
  from `outsideZeroTiles` regardless (`ZeroOutputTiles`). `OutputMult(b, p)` applies it (SurfaceOutput.Run/Energy);
  `OutputMultAt`/`NonFunctionalAt`/`OutsideNote` answer for cells. `RangeZone` = Unrestricted/Inside/Outside/
  NonFunctional. `CellAllowed` is gone — `CellBuildable` no longer refuses on the limits. The GAME stays inside:
  `FindSpot` (rivals, founding facilities; bounding box from `LimitsBounds` kept) and `FindDrawnSite.Usable`
  (founding plants) ask `InsideLimits` per cell. Power: past the limits is outside every seat/node circle, so no
  ground is lit there; PowerGrid is unchanged (contact hops can still feed it; a linked Power Node's circle brings
  it inside). UI: `PlanetViewWindow.RangeNote` (amber with the %, red "NON-FUNCTIONAL" at 0%), the building card
  line (`BuildingGridPopup`), the Inspector's Cities card (80/50/10% readout). A 0% placement needs a confirm:
  fixed classes go through `AskPlace` (`NonFunctionalFixed`), drawn shapes are not built on release and show
  "Build anyway" (`DrawnShapeNonFunctional`, `placeAnywayBtn`), the one-tile brush asks on the press and skips such
  tiles mid-drag, the area fill skips them. Exempt: seat, settlements, City Center/Town founders, roads, power
  nodes. Old saves: buildings outside a circle stay and pay the same curve.
- **CityLogistics** — cities (seat + settlements), districts (nearest city), per-city storage (a Planet Capitol's base is
  5k, district storage on top), road networks (union-find over Road cells), no road storage sharing (a world
  pools its cities; the share % is for trade partners, `ReachableShare`), specialisation bonus, road build speed (`Industry.SpeedMult`).
  `PlayerEconomy.Capacity` = Σ `WorldStorage` (≥ `unsettledStorage`).
- **CityStock** (2026-12-14, transport plan `dev-requests/planning/2026-12-14-transport-plan.md`) — PER-CITY
  STOCKPILES. A `Ledger` per city keyed (world, city building origin x,y) + one empire `Reserve` (pre-capitol stock,
  an old save's pool, a lost world's stock). `PlayerEconomy` is a facade: `Get` = Σ ledgers (`Total`), so the HUD and
  `CanAfford` are unchanged. Income: `PlayerEconomy.AddFrom(b, p, t, amt)` (surface output, Deep Core Mine) → the
  building's district city (`LedgerFor`), capped at that city's `Storage`, spilling into same-road-network cities with
  room (`Deposit`); `Add(t, amt, body, cell?)` located income/charges (PowerGrid surplus, Industry metal, FoodStock,
  terraforming); unlocated `Add` / `Refund` land at the capital (`CapitalLedger`: home birthright world's seat).
  Spending: `SpendAt(m, e, kind, body, cell?, draws)` draws in `DrawOrder` (that world's cities nearest the cell, capital
  city, capital world, other worlds, reserve last) and records `Draw`s; plain `Spend` = no site. `RefundAt` is
  uncapped. `Maintain` (≤ once a frame, from `IncomeLedger`/`LedgerFor`/`DrawOrder`): ledgers of vanished cities move
  to the nearest city on the world, of unowned worlds to the reserve; the reserve is split by city storage (capital
  takes the remainder). `SetStock` raises at the capital / cuts capital-first / zero clears all. Readouts:
  `WorldTotal`, `CityAmount`; `WorldEconomy.Stored` and `CityLogistics.Readout` show real per-city stock.
- **CityFreight** (2026-12-14) — real shipments between a world's cities. `SurfaceBuildQueue.Enqueue/EnqueueFixed`
  pay with `PlayerEconomy.SpendAt(..., b, site, draws)`; `Dispatch(b, job, draws)`: the site's own city = on hand,
  each OTHER city on the world = a `Shipment` (cargo per resource, source city cell, site, unload city), other worlds
  = `job.importShare` (MaterialDelivery adds `importDays` × share, Cargo Haulers −25%). Route: Dijkstra over the grid
  (8-neighbour, x wraps; one full search per source city per frame, `Search` / `Tree`), per tile
  `freightRoadSpeed` (6/day) × `freightOffRoadMult` 0.5 off-road / 1 road / `freightInterstateMult` 1.5 interstate
  (orthogonal step, both tiles), ÷ nothing else; ×`TechEffects.FreightSpeedMult`; + loading
  `cargo / (freightLoadRate × FreightCapacityMult)` days; capped `freightMaxDays`. Routed at departure (cut roads
  affect new shipments). `Tick(b, dt)` from `ColonyManager.TickColony` before the queue; arrival with its job still
  queued = consumed, else unloads (uncapped) into its destination city. `MaterialDelivery`: `job.localLeft` = local
  haul countdown, `deliveryLeft = max(localLeft, PendingDays(job))`, so the build waits for the last truck.
  `RefundJob` (cancel / failed completion): trucks on the road keep going and unload at the site's city, the rest
  of what was paid is refunded there. `Maintain` (from `CityStock.Maintain`): shipments on unowned worlds → reserve.
  `Readout(b)` lines in `CityLogistics.Readout` and the planet stats hover (`PlanetViewWindow.CityStockLines`).
  SURPLUS: income a full city (and its network) cannot take is booked as `Ledger.overflow` (part of `amt`) when the
  world has another city; `ShipSurplus(b)` (start of `Tick`) trucks it to the nearest city with room (minus `Inbound`),
  topping up a truck still loading at the dock (`Shipment.surplus`, unloads capped); with no room anywhere it is lost.
- **Freight in Surface traffic (2026-12-14):** `SurfaceTraffic.SyncShipments` (with `SyncConvoys`, 4 Hz) gives each
  `CityFreight` shipment on the viewed world a Hauler (`Veh.ship`; ≤ 2 × MaxConvoys), its path buffer = the shipment's
  route thinned to `MaxPts`; `StepShip` eases `v.pos` to `Shipment.Position` (loading at the source, then driving),
  `v.s = DistanceFraction × len` for the hover's route dots; arrival → `shipDone`, fade out. `Describe` "Freight: …".
- **Interstate + transport techs (2026-12-14):** `SurfaceBuildingType.Interstate` (appended; toolboxOnly, 1×1 fixed,
  tech `SO_INTERSTATE` "Interstate Highways"). `CityFreight.IsRoad(t)` (Road or Interstate) replaced the `== Road`
  checks in CityLogistics networks, MaterialDelivery, PowerGrid, CapitalRange.Exempt, SurfaceTrafficRoutes,
  BuildingAnimator, SurfaceTraffic convoys; ConstructionFx paves it; SylvanWays "Root Highway". Art:
  `BuildingArtSpecies.InterstateTile/DrawInterstate` (wider band, double centre line, dashed lanes; joins like a road).
  Toolbox slot 3 "HW" (`PlanetViewToolbox`, slots now: 2 RD, 3 HW, 4 ST, 5 BR). Techs (`TechContent`, after SO_CARGO):
  `SO_FREIGHT1` Freight Logistics (`Tech.freightSpeed` → `TechEffects.FreightSpeedTechs` × `freightSpeedPerTech` 0.25),
  `SO_FREIGHT2` Containerised Freight (`freightCapacity` → × `freightCapacityPerTech` 0.5 load rate), `SO_INTERSTATE`.
- **Save (2026-12-14):** `SaveGame.stockVersion` 1, `cityStocks` (`CityStockDTO`: bodyId (−1 reserve), city x,y, 4
  amounts; `CityStock.Export/Import`) and `shipments` (`ShipmentDTO`: body, source city, destination, unload city,
  cargo, elapsed/duration; `CityFreight.Export/Import` re-derives the route and resumes at the same fraction; loaded
  shipments have no job, so they unload into their city). `eco*` still written as the sums. Older saves: the pool goes
  to the reserve (`PlayerEconomy.Import`) and `CityStock.Maintain` splits it by city storage, capital gets the remainder.
- **AutoRoads (2026-12-14)** — `Systems/AutoRoads.cs`: per-world road planner and builder, ticked from
  `CoreSystemsTicker` (steps every 0.25 days; PerfProbe `Core.AutoRoads`, `Core.AutoRoads.Plan`). `Plan` builds a grid
  (`BuildGrid`: kinds Free/Road/RoadSite/Blocked/City, terrain costs, road clusters + union-find networks), links the
  networks Prim-style from the capital (one `Run` Dijkstra per link, planned tiles as zero-cost sources), adds spurs to
  outlying production (`CapitalRange.TilesBeyond` > 0; rivals: ≥ `autoRoadRivalSpurMin` from cities), and with
  SO_INTERSTATE lists trunk tiles (`PlanTrunks`: freight tally from `CityFreight.On`, else capital spines) to upgrade.
  `BuildNext` queues via `SurfaceBuildQueue.EnqueueFixed` (player; reserve via `Affordable`) or `ForcePlace` (rivals),
  `Reconcile` turns a vanished auto job into built or "no road" (`noRebuild`; cancelled upgrade → `noUpgrade`).
  Hooks: `BuildDemolition.ConfirmSplit` → `NotePlayerCleared`; `RivalFleets.Develop` counts `CountNonRoad`;
  `CoreSystems` NewGame/Capture/Apply (`CoreSystemsDTO.autoRoads`, `AutoRoadsDTO`); toolbox slot 6 "AR" and the ghost
  dots in `UI/PlanetViewAutoRoads.cs` (`BuildAutoRoadsToggle` / `TickAutoRoadsView`); Settings → Gameplay default
  (`AutoRoads.DefaultOn`, PlayerPrefs `AutoRoads.DefaultOn`); tunables `DesignBalance.autoRoad*`.
- New `SurfaceBuildingType`s (appended): Road (toolboxOnly), StorageFacility (1×1, +1k storage, +1 Labor), LogisticsHub,
  DeepCoreMine, PlanetaryAdministration / OrbitalFoundry / DeepSpaceArray (`empireUnique`). `CoreBuildings` holds the
  limited buildings' effects (`FoundryBonus` in `BuildPower.ForLevel`, `SensorMult`).
- The Build tray hides `toolboxOnly` and tech-locked structures.
- **PlanetViewToolbox.cs** (`partial class PlanetViewWindow`) — shortcut slots 3–7: Road, Storage, brush size, brush
  shape, Area fill toggle (B); `PollPaintTool` queues one `EnqueueFixed` per brushed cell (or per cell of the
  area box). Also holds the minimum-footprint stamp brush and ghost (see "Paint method" under PlanetViewWindow).

### Planets *(PlanetHealth.cs, PlanetProfile.cs)*
- `PlanetHealth` — HP / World Material / Water / Biomass from mass; `Damage(body, amount, family)` (planet-buster full,
  bombard 2% + surface damage, anything else nothing); severe-loss rule; regen; Deep Core Mine (`Tick`). Side table,
  saved by (system index, body id).
- `PlanetProfile` — average °C + 2–3 dominant base (`ground`) types + water/ice/biosphere layers; Water Convoy now
  draws from `ConvoySource` (`TerraformManager` HaulWater). `AnomalyResurvey` — at Sensors III, re-reads surveyed worlds
  and may add a yellow "Re-survey find" (`PlanetViewWindow.SiteColor`).
- Inspector planet Overview: Planet type, World resources and integrity, Cities/storage/roads cards.

### Fog, debris, AI, sandbox
- **FogTint** (Visual) — per-system disc: none in sensors, light grey seen, dark grey never seen. `SensorRangeMult` scales
  `VisibilityService.PlayerSensorsSee`.
- **DebrisManager** — `CombatManager.Destroy` spawns a field; nearby `canResearch` ships study it → insight toward its
  tech or points to its pool.
- **FactionResearch** — rivals' own pools and tree; need-scored pool choice × personality (Balanced/Energy/Kinetic/
  Economic); preferred ship role. `Choose` skips merged, secret (`TechManager.IsSecret`) and other-species techs (the
  rival's `FactionAI.Profile.speciesIndex`) and respects exclusive caps (`GroupTaken`); `reqBuilding` is ignored for
  rivals. Researched sets go through `TechDatabase.SyncMerged`; `Import` also maps a merged `current` to its survivor
  (or clears it if the rival lacks the survivor's prerequisites; `Choose` picks again).
- **CoreSystems** — `NewGame`, `Capture/Apply` (`SaveGame.core`, `CoreSystemsDTO.present` false in old saves),
  `CoreSystemsTicker` (game-time tick; `ResetClock()` after a load, ≤ 2 days per frame).
- **SandboxWindow** (Dev Mode; Designer's Sandbox button or Ctrl+Shift+B) — balance sliders, hull/role editing,
  save/reset balance, place anomaly/debris/rival empire/new system, bombard/planetcracker tests, save default designs,
  reveal hidden techs, fog toggle, rival research readout.

---

### WaterSupply.cs + UI/HydroAutoOverlay.cs  *(drinking water, 2026-12-09)*
- **Upkeep**: `Demand(b)` = population × `waterPerPop` (0.05) × `Species.waterNeed`, player's settled worlds only.
  `Tick(dt)` (ColonyManager, after every world's income) drinks from the pooled `ResourceType.Water` stock (storable,
  same ceiling as metal/energy). `WorldEconomy.Books.waterDrunk` is the drinking part of `waterUpkeep`, so the
  Planet View strip (WATER stored/made/used/net), its tooltip and the HUD totals include it; the HUD shows DRY.
- **Shortage** (mirrors famine): `served` < 1 when the stock can't cover a tick → `Thirst(b)` = 1 − served on every
  drinking world. Births stop (`Population.BirthRate`, `StallReason`), satisfaction falls ("Water shortage"/"Drought",
  −8..−40; "Water rationing" −4 under `waterWarnDays` of reserve), and after `waterDeclineDelayDays` (10) dry days
  `DehydrationRate` (pop × thirst × 0.006/day) joins starvation in ColonyManager. Notifications: "<world> is running
  out of water" (<30 days left, every 60 days) and "<world> has run out of water" (once per drought).
- **Siting** (`SiteOk`, from `CanPlace`/`FindSpot`): for a drinking species' world (player's or unowned), Planet
  Capitol, Colony Ship landing, City Center and founded Town must have a footprint cell within `waterSiteRange` (6 since 2026-12-10, was 3;
  = `SurfaceIndex.HydroReach`, so every Hydro ring on land is valid seat ground; old sandbox files holding 3 without
  `waterSiteRangeRev` are moved to 6 in `DesignBalance.Reload`;
  rounded like the Hydro rings) of LIQUID water. Sea = `Ocean`/`Reef`, lake = `Lake`/`River`, straight from the terrain
  generator's flood fill (`PlanetTerrainGenerator.ApplyWaterAndShores`: a connected body ≥ 1/18 of the map is Ocean,
  smaller is Lake); frozen sea doesn't count. Distances: a per-world chamfer field (cached, dropped by
  `SurfaceIndex.InvalidateStats/InvalidateAll`). Waterless worlds: no city (claim stays as an outpost; the landing
  refuses, a notification says so on arrival, the tray card warns); the species' own cradle is exempt.
- **Onboarding**: a `Water` step after Farm (desal, else pump; either counts; skipped for non-drinkers or when
  impossible). `Eligible` refuses a starting world with no near-water capitol site (except the cradle).
- **Saves**: `SaveGame.waterUpkeepVersion` (0 in old saves) → `OnLoaded` tops the stock up to `waterGraceDays` (150)
  of drinking (within storage) on the first tick, with a notification.
- **HydroAutoOverlay**: holding a city seat in the Build tray (the Planet Capitol for every species, incl. the founding
  capitol; the other seats only where `SeatRuleApplies`) switches the Hydro overlay on via `IndexToggles.Set`;
  putting it down restores it unless `IndexToggles.Version` moved (the player changed overlays meanwhile).

## Save / Load (`Assets/Scripts/SaveLoad/`)

### SaveData.cs
Serializable DTOs for `JsonUtility`: `SaveGame` (star, species, timeScale, background settings,
bodies, research), `BodyDTO`, `ResourceDTO`, `OreCellDTO`, `POIDTO`, `ResearchDTO`. Terrain is NOT
stored tile-by-tile — it regenerates from `terrainSeed`; only ores + POIs are stored.

### SaveSystem.cs
- **`Save(game)`, `Load(name)`, `Delete(name)`, `Exists(name)`, `ListSaves()`** — JSON files under
  `persistentDataPath/Saves`. `Sanitize` cleans file names; `FileKey(name)` exposes it (the file a
  name saves to). `Save` replaces an existing file in place.

### GameStateSerializer.cs
- **`Capture(name)`** — live game → `SaveGame` (bodies, ores, POIs, research, species, background).
- **`Apply(game)`** — `SaveGame` → live game: rebuild bodies (regen terrain from seed, re-apply
  ores/POIs), restore research, load the system, restore species + background + time scale.

---

## Scripts root (`Assets/Scripts/`)

- **TerrainColorMap.cs** — (2026-12-14: hot/volcanic colours re-painted — GeyserField sulphur ochre, darker basalt
  LavaRock, rustier CrackedGround/Badlands/Canyon, lighter AshWaste, cream SaltFlat; see the file's header)
  `Get(type)` single source of truth for terrain colours (fixed the magenta
  bug); `Describe(type)` for tooltips.
- **TerrainTile.cs** — one surface cell: `type, occupied, ore, oreRichness, shade`, `HasOre`.
- **ResourceDeposit.cs** — `Add/Get` over a `ResourceType→float` dictionary.
- **PlanetSurface.cs** — `width, height, tiles[,]` grid container.
- **PlanetClick.cs** — `OnMouseDown` → `PlanetUI.Show(data)`.
- **ShipOrbit.cs / ShipTransfer.cs** — legacy ship motion stubs.
- **SystemTester.cs** — press **R** to regenerate the system (debug).
- **MouseRaycastDebugger.cs** — logs what the mouse ray hits (debug).
- **SandboxEditorPanel.cs** — legacy scene panel; now edits size/radius/speed **live** (real-time
  sliders) as well as on Apply.
- **TerrainEditorPanel.cs** — legacy scene panel; regenerates terrain from slider params and
  re-seeds ores.

---

## Debugging aids (kept intentionally)
`SystemTester` (R = regen), `MouseRaycastDebugger`, and the many `Debug.Log` calls in the generators,
visualizers and save system are deliberately retained for tracing. The HUD status line and
`PostFxController`/`SpaceBackground` also log their state on start.

## Tooling (`tools/`)

**`Check-Scripts.ps1`** — a structural tripwire over `Assets/Scripts`. Not a compiler; Unity is the
real check and always will be.

```
powershell -ExecutionPolicy Bypass -File tools/Check-Scripts.ps1
```

It exists for the case Unity cannot cover — work done on a machine with no editor and no .NET SDK,
where the first sign a file is broken is the next person opening the project. Nine checks:

* **HEAD** — the first non-blank line of a file must look like the top of a C# file. Catches text
  dropped in above the `using` directives.
* **BALANCE** — braces and parens must balance and never dip below zero on the way. Catches a
  truncated or duplicated block anywhere.
* **ENUMS** — every `SomeEnum.Member` reference must name a real member (2,100-odd of them, across 38
  enums).
* **STRING** — every regular string literal must close on the line it opens. Delegated to
  `tools/check-string-literals.mjs` so there is one implementation of the rule rather than two that
  drift apart.
* **STATIC** — every `SomeType.Member` reference onto a project type must name a real member. This is
  the ENUMS check applied to classes, and it is where a refactor actually bites: rename or delete a
  static method and every call site still looks perfectly well-formed. Delegated to
  `tools/check-static-refs.mjs`, which is deliberately conservative — it skips any type it cannot see
  the whole of (ambiguous names, and anything inheriting from outside the project).
* **MEMBER** — the same question for a **local** whose type can be resolved: `var b = Type.Member;`
  and then, two hundred lines later, something that is not on it. `tools/check-member-refs.mjs`. It
  does not track scopes, so it counts every declaration of a name and throws the name away if there is
  more than one — C# code reuses `d` and `m` constantly, and the first version reported 26 findings
  that were all one variable being mistaken for another.
* **FOREACH** — whatever a `foreach` iterates has to *be* iterable. `tools/check-foreach.mjs`. This is
  `CS1579`, and it reached `main` once: `foreach (var b in SystemContext.Galaxy)`, where a `Galaxy` is
  a bag of *systems* and the flattened walk is `SystemContext.AllBodies()`. Nothing else could see it
  — the expression is balanced, correctly quoted, and every identifier in it is real.
* **UNITY** — no `??`, `??=` or `?.` on a `UnityEngine.Object`. `tools/check-unity-null.mjs`. The odd
  one out: it catches a *runtime* fault rather than a compile error, and it is here because that fault
  reads exactly like a compile error in the console. Unity overloads `operator ==` so a component whose
  native half has been destroyed compares equal to null — and `??` and `?.` are C# *language* operators
  that never run the overload. So `GetComponent<LODGroup>() ?? AddComponent<LODGroup>()` hands back the
  DEAD component and the next call throws `MissingComponentException: There is no 'LODGroup' attached
  to the "Model_Scout 1" game object`. That reached `main`, and the check found four more of the same
  shape the first time it ran. The fix is always `x = GetComponent<T>(); if (x == null) x = ...`,
  which is what `UIFactory.Ensure<T>` already is.
* **SCOPE** — no local may shadow one from an *enclosing* scope (`CS0136`). `tools/check-scope.mjs`.
  Every other check here asks about a **name**: does this member exist, does this string close. This
  one asks where a name is **live**, which is the thing a regex over `Type.Member` cannot see — and it
  is here because one got past all eight of the others on 2026-08-23. `SolarSystemGenerator` counted
  filled rings in `placed`, then counted asteroids in a second `placed` four hundred lines further in.
  Both readable, both correct alone, illegal together.

  It models scope as **extents** rather than as a brace stack, because a `for` header's variable is
  scoped to its loop and not to the block the loop sits in. The stack version reported 59 findings
  across code Unity compiles daily; every one was a sequential `for (int i …)`. It deliberately does
  not claim same-scope redeclaration (`CS0128`, equally loud from the compiler) or anything across a
  **lambda boundary**, where the language rule has moved between versions and this repo has no
  compiler to ask.

  **What it does not cover:** `CS0103`, an identifier used where it is not declared — which shipped in
  the same commit, `ClimateCoherence` reading a `body` that only its neighbours have. A check for it
  was written and thrown away at 239 findings, essentially all of them declaration forms the parser
  had missed (`int w = …, h = …;` alone accounted for dozens). Catching it needs a resolver, and a
  check that cries wolf gets ignored and then gets deleted.

The third earns its keep because the other two cannot see a *truncated identifier*. The stray line
that once reached `main` above PlanetViewWindow's usings read
`... activeIndex == SurfaceIndexKind.Minera ||` — perfectly balanced, and wrong. Comments, strings,
verbatim strings and char literals are stripped before counting, with newlines preserved so reported
line numbers are true. Exit code 0 clean, 1 with findings.

The fourth earns its keep the same way, and for the same reason it had to be added: a scripted edit
put **real newlines where `\n` escapes belonged** in three FleetCommandBar tooltips, and the first
three checks all reported clean, because a stray newline inside a string leaves the head line, the
braces, the parens and every enum reference perfectly intact. The first anyone knew was eighteen
compiler errors in Unity, seventeen of them spurious and none pointing at the fault.

**A skipped check exits 1, not 0.** The last six need `node` on `PATH`; if it is missing the script
reports them as `DID NOT RUN` and fails, because this script's whole job is to stand in for a compiler
that is not here — "Clean." has to mean all nine checks ran, or it is a claim it cannot back.

**None of this is a type checker.** It will not catch a wrong argument count, a wrong return type, or
an assignment to a get-only property. It catches the classes that have actually reached `main`, which
is a different and much smaller claim. Unity is still the real check.

**`verify-wiring.mjs`** — is every ship part of the game? Since 2026-10-11 it prints the full **wiring
matrix** and FAILS on any hole: for all 29 UnitTypes × 5 civilizations, its own mesh resolves; a UnitInfo
exists; a UnitModelLibrary fallback exists; exactly one ShipyardWindow category offers it (the catalogue is
the ONLY way to obtain a ship — no starting fleet, FactionAI builds none, tech gates no class); its shipyard
and Empire Tech gates are reachable; and every civ mesh has baked hardpoints with guns. Plus the older
checks (manifest lines, orphans, Ships/ vs Stations/ placement).

**`bake-ship-hardpoints.mjs`** — bakes `Resources/SpaceAssets/Ships/ship-hardpoints.json` (engines + guns per
hull, Unity mesh space) from the .glb files under the ship-meshes.txt rotations, and prints the orientation
table with a confidence column (`ok` / `??` the sharpness and bulk measures disagree / `LOW` both say the bow
is behind — check those by eye). `--check` writes nothing and fails if the json is stale. Re-run after any
ship-meshes.txt rotation change, or those hulls fall back to their bounds.

**`ship-orientation-sheet.mjs`** — renders `Art/_review/orientation-<Civ>.png`: every hull top-down as the
game flies it (glTFast X negation and the manifest rotation applied): top and side views, bow up, emission in orange, baked nozzles cyan, guns red.

**`world-placement-check.mjs`** — does every world make sense where it orbits?

```
node tools/world-placement-check.mjs [--seeds 2000]
```

Ports `InsolationRules`' band, `PlacementRings.RingForHeat`, `Habitability.PlacementZone`, the cradle and
second-option choice and `WorldConsistency`'s rules (constants read from the C#). Asserts the law runs
hotter inward and nothing inside the zone's inner edge is temperate; rebuilds Mirfak from the 2026-10-10
screenshots (Mirfak II's 35 °C is exactly a red dwarf's habitable ring, and 262-317 °C on the G sun it
actually orbits); then sweeps thousands of home systems per species and difficulty, OLD pipeline against
NEW. The layout is simplified — which rings fill is plain odds — because what it checks is where the
forced worlds go and what climate they get. Since 2026-10-11 it also pushes a share of worlds outward
after their climate is rolled (OrbitSafety's backstop) and asserts they were re-derived — the Mirfak Eta
II bug it used to miss — holds every species' cradle to its own band at its ideal, and (section 4) gives
the runaway-greenhouse distribution by ring.

**`world-causes-check.mjs`** (2026-10-11) — the whole natural-world pipeline ported (rings, lanes, ApplyWorldPipeline,
classifier, biosphere, AmplifyBiome, EnsureHabitableWorld, modifiers), run OLD and NEW over the same seeds: share of
every world class per ring and per star class, tidal lock by zone band and star, modifier rates, the CAUSE of every
paradoxical-sounding world (frozen inside the zone, hot giants, sterile water worlds) and the flags — worlds no rule
explains. Fails if the NEW pipeline produces any.

**`habitability-audit.mjs`** (2026-10-11) — every species × star class, BEFORE and AFTER the one zone
rule: band in xR and units, rings covered, cradle ring, type, °C and own-species rating; then the
temperature chain (a rocky world on each ring under 0-60 atm: °C, liquid or not, pole swing). Fails if a
cradle leaves its band, misses its ideal by more than its tolerance or rates under `ExcellentRating`.

**`terraform-step-check.mjs`** (2026-12-10) — Node port of the cost shape of one terraform step: full
rebuild vs climate-only over cached geology (same WrapU/FBm octave counts, a Voronoi stand-in for the plate
query), split identity (climate over stored geology == one-shot), Molten Rock on a furnace world cooled step
by step (monotonic; constants read from PlanetTerrainGenerator.cs), dirty cells per step, texture bytes.
Absolute ms are Node's; the ratio carries over. Exits 1 on a broken promise.

```
node tools/terraform-step-check.mjs
```

**`terrain-relief-check.mjs`** — how rough is a dead world from one tile to the next, and does a small
moon read as a small moon?

```
node tools/terrain-relief-check.mjs         # writes Art/_review/terrain-relief.png
```

Ports the variation pass and builds dead-world grids at four real masses, measuring the mean height
step between neighbouring tiles (which IS the contour-line density) and the 5–95% spread, before and
after the three things `SampleNormalized` now does by grid size: caps the base frequency so a feature is
never under `MinBasePeriodCells` wide (a 15-cell moon had five three-cell "continents"), caps the
variation octaves at `MinVariationPeriodCells` (octaves under a cell are static, not terrain), and
scales relief by cells-per-feature (`ReliefScale`, floor `SmallBodyReliefFloor`). Measured: a tiny moon
went from a line on 87% of its cell edges and 3.5 km of spread to 33% and 0.9 km; an Earth-mass world is
essentially unchanged. The zero the metres are read from is `DatumShift`: the waterline when the world
has a sea, a fixed level when it does not — the old waterline datum sat 0.74 units under a dry moon's
mid-line, which is why every tile on one read 11,000–17,000 m.

**`terrain-elevation-check.mjs`** — does a biome still secretly mean *"how high"*, and do the contour
lines read as contours?

```
node tools/terrain-elevation-check.mjs      # writes Art/_review/terrain-elevation.png
```

Two requests, one tool, because they are halves of one change: taking altitude out of the biome names
removes the only thing that showed relief, so the 500 m contours have to put it back. Checking either
alone passes a map that is either flat or striped.

The probe **holds `ridge`, moisture and temperature fixed and sweeps elevation alone**, at five
roughness levels per classifier. Under a correct classifier that sweep is nearly silent — nothing
about the ground changed except its height — so every extra type it produces is an altitude band
wearing a biome's name, and the count is the measurement. It is a harsher test than a rendered world:
on a real map elevation and roughness correlate, so an elevation-driven band hides inside a
roughness-driven one, and here they are decoupled by construction.

**It caught the band that reading the code had missed** — `Volcanic`'s `elev > 0.62f -> LavaRock`,
which capped every volcanic world's high ground in one type whatever the ground was like up there. The
same sweep confirmed the two that were fixed on purpose (`Barren` and `Airless`'s Metallic Crust).

The contour half draws a cone **on the longitude seam**, which is the whole reason for its position:
centred instead, its rings run parallel to the seam and nothing ever crosses it, so a broken wrap
passes unnoticed — which is exactly what the first version of this probe did.

**`verify-civ-marks.mjs`** — does every empire crest the game will ask for actually exist, and does
the mark reach the map?

```
node tools/verify-civ-marks.mjs
```

The command-icon lesson applied to a second directory. `CivEmblem.Mask` builds a Resources path out of
the `Symbols` array and `Resources.Load` returns **null** for a name that is not there — not an
exception. So a crest renamed by one character takes the mark off every colony marker, every system
marker and every hull in the game, and the only symptom is an absence.

Both directions, like `verify-command-ui`: a name with no file is a missing mark, and a file no name
reaches is either a typo in the array or a crest nobody can pick. It also asserts that `CivMarkBadge`
is actually *attached* at both sites rather than merely existing — a badge nothing calls is exactly as
invisible as a missing PNG, with the added trap that it looks built — and that the player-only gate is
still in place, since the player's crest must never be drawn over a rival's ground.

**`make-script-metas.mjs`** — for a `.cs` file that has no sidecar **and no Unity anywhere to make one**.

> **Check whether an editor has already seen the file first.** A sidecar generated here for a script
> a working Unity install has already imported does not merge — it lands as *"untracked working tree
> files would be overwritten by merge"* and the pull aborts. That happened on 2026-08-22 for 27 files
> and the answer was to take them back out: **where an editor's sidecars exist, they win**, because
> they are the ones its Library database is already keyed to. This tool is for the other case.

```
node tools/make-script-metas.mjs            # report what is missing
node tools/make-script-metas.mjs --write    # create them
```

Unity identifies an asset by the GUID in its `.meta` sidecar, not by its path. A script without one is
not broken — the editor writes one on import — but every checkout that imports the project invents a
*different* GUID for the same file, and from then on they disagree about the identity of every script
in the list. Drag one onto a prefab and that reference is a GUID nobody else has. 27 had accumulated
by 2026-08-22.

The GUID is the **MD5 of the asset path**, so the tool is deterministic: two runs agree, and so do two
machines. It only ever writes a sidecar that is *missing*, never touches one that exists, and refuses
to write at all if a GUID it generated is already in use. Scripts only — art and meshes have importer
blocks whose settings matter, and inventing those is a different and riskier job.

**The sidecars in this repo come from the editor.** Every `.meta` under `Assets/` should be committed,
including the ones for the ship meshes, the command icons and the symbols: they carry real importer
settings, and a sidecar that is never committed is regenerated differently by every checkout. Commit
them from the machine that has Unity; do not generate them anywhere else.
