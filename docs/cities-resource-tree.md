# Cities & Resource Hierarchy + Streamlined UI (design + build plan)

Written 2026-12-23 (mainpc). Source request: Jacob's "Cities & Empire Resource Hierarchy + Streamlined
UI — Design Prompt" (Discord). This doc is the per-phase review artifact. Each phase is built, then shown to
Jacob before the next.

Inspired by Star Ruler 2's export tree, but rooted at the **empire total** and drilling down to individual
cities, with one click jumping the camera to the matching map view. At the same time the top bar is cut to
the essentials, speed becomes discrete buttons, fleet command becomes ship-derived, and the separate
per-building upgrade track is removed (power comes from research + good design).

Do **not** re-introduce per-building upgrade tracks.

---

## Build status (updated 2026-12-23)

On branch `sphere-surface-2026-12-17`, fast-forwarded to `origin/main` (what Raptok pulls) at `3ca4ee2`.
Every commit recompiles clean (0 errors) and the HUD passes a Play-mode smoke test.

- **Phase 1 — Resource tree data + UI:** ✅ built (`EconomyTree.cs`, `ResourceTreeWindow.cs`). In checkpoint `7fa93b2`.
- **Phase 2 — Click-to-navigate:** ✅ built (tree rows jump the camera). In `7fa93b2`.
- **Phase 3a/b — Speed buttons + day length:** ✅ built & Play-verified (`c0de7df`). Discrete `0.25×–8×`;
  1× = 2 real seconds/day. Done elegantly: `SecondsPerDay` left at 1, the display-speed→`timeScale` mapping
  changed in `TimeControl` (1× → `timeScale` 0.5) so the whole sim slows uniformly — zero economy rebalancing.
- **Phase 3c — Top-bar reduction + "More" menu:** ✅ built (`3ca4ee2`). Bar = Menu · Research · Resources ·
  Designs · Fleet · Diplomacy · More · (Dev tools) · Pause · speeds · date. Secondary windows + camera jumps
  under one "More" dropdown; nothing orphaned.
- **Phase 4 — Fleet command from ship size + flagship + components:** ✅ built (`880d2e0`). Size-cost capacity,
  +5% flagship role with instant handoff, per-additional Command-component cost escalation, new Fleet Supply
  Module (Destroyer tech) for endurance. Designer shows each ship's command cost / buff / +capacity.
- **Phase 5a — Fleet-layout presets:** ✅ built & pushed (`e22a7ac`). `Systems/FleetPresets.cs` (PlayerPrefs
  store) + a "Fleet presets" section in the Shipyard: save the current build queue as a named composition,
  rebuild the whole fleet in one click. Static API smoke-tested.
- **Phase 5b — Ground-unit designer:** ⏳ not started (the large mini-designer half).
- **Phase 6 — Remove building-upgrade paths:** ⛔ **BLOCKED on a design decision — see note below.**
- **Phase 7 — Art pass:** ⏳ not started.

---

## Jacob's decisions on the open items (2026-12-23)

1. **Fleet command capacity curve — Escalating by class.** Baseline ~10. Per-ship capacity cost rises sharply
   with size: squadron/light **1**, medium **2**, destroyer **4**, cruiser **7**, battleship **12**,
   dreadnought **20**, titan **32**. Big ships are a real commitment; swarms of small ships stay viable.
2. **Flagship buff — +5%, instant handoff.** +5% to core systems fleet-wide. If the flagship dies the buff is
   simply lost until another eligible ship exists; it reassigns on the next tick (no timed penalty window).
3. **System grouping — group when 2+.** Always show the System tier; a single-colony system still shows its
   system node with the one planet under it (consistency over flatness).
4. **Day length at 1x — 2 seconds.** Divides cleanly at 8x (0.25 s/day) and keeps sim accumulation whole at
   every speed.

---

## What already exists (from the code audit, 2026-12-23)

Grounding so the build reuses, not rebuilds. Paths under `Assets/Scripts/`.

- **Resource types:** `ResourceType { Metal, Energy, Water, Food }` (`Data/CelestialTypes.cs`, APPEND-ONLY).
  Research is a separate pool (`ResearchPool { Physics, Society, Engineering }`, `Systems/ResearchManager.cs`),
  shown alongside the four as a 5th line in the tree.
- **Empire economy:** `PlayerEconomy` (static, `Systems/PlayerEconomy.cs`) is a facade over `CityStock` — stock =
  `CityStock.Total(t)`, capacity = sum of `CityLogistics.WorldStorage(b)`. Income *rate* is a read model:
  `WorldEconomy.Empire(out worlds)` sums `WorldEconomy.Of(b)` over owned worlds.
- **Per-planet:** `WorldEconomy.Of(b)` → `Books` struct (metal, water, research, energyMade/Used, foodMade/Eaten…).
  Stored: `CityStock.WorldTotal(b,t)`; capacity: `CityLogistics.WorldStorage(b)`.
- **Per-city:** `CityLogistics.City` (`{ building, cells, isCapital, network, specialisation, ownStorage, Name }`),
  one `CityStock.Ledger` per city keyed by `(body, x, y)`. `CityLogistics.CitiesOf(b)`, `DistrictOf(b, p)` (each
  non-city building → nearest city). Per-city *production* is not summed today but is derivable by summing
  `SurfaceOutput.*(b, p)` over the buildings whose district is that city.
- **System grouping:** `Galaxy.systems` → `StarSystemData.bodies` (+ `.AllBodies()` adds moons). **No economic
  aggregation at the system level exists** — this is the new layer.
- **Navigation targets (camera):** system → `CameraController.JumpTo(worldPos, height)` /
  `ViewSystem()`; planet/body → `FocusAndZoom(body.visualObject.transform, body.surfaceSize, follow)`; city
  surface → `SurfaceCamera.Enter(body, towards)` (pass the city's world point so it lands focused on it).
- **Top bar:** `UI/GameHUD.cs` `Build()`, buttons made by `BarButton(parent, label, width, onClick)`; ~25 buttons
  today, each toggling a singleton window. Time controls docked right: Pause button + continuous `timeSlider`
  (0..`TimeControl.Max`) + `speedReadout`. A status strip below shows empire resources + `PlanetIncomeBar`.
- **Speed:** `Systems/TimeControl.cs` (static; `Set(v)` writes `Time.timeScale`, `Max = 5f`, `OnChanged`). UI goes
  through `Coop/PlayerCommands.SetSpeed/TogglePause` → `CommandBus` (coop-safe). Clock: `Systems/GameCalendar.cs`,
  `const SecondsPerDay = 1f` (1 real second @1x = 1 day), `GameClock.Update()` calls
  `GameCalendar.Advance(Time.deltaTime)` (already timeScale-scaled).
- **Fleet command:** `Systems/FleetLogistics.cs` — today **per-fleet**: largest `HullBalance.flagship` hull is
  commander; `capacity = ShipDesignLibrary.SupportCapacity(leadDesign)` = base 6 + FleetLogisticsLevel×2 +
  flagship `command`; over-capacity drops every ship's attack via `AttackFactor` (the only enforcement — nothing
  blocks building). Hull sizes: `HullBalance.size` (Fighter 1 … Titan 60); `flagship` bool on Cruiser+.
- **Ship components:** `Data/ShipComponents.cs`, `ComponentKind.Command` already exists with flagship-only
  command parts (`command_bridge`, `command_net`, `command_nexus`). `ComponentDef` has `command`, `supply`,
  `troops`, `control`. Build table in `ShipComponents.Build()`.
- **Flagship concept:** `HullBalance.flagship` + `RoleBalance.fleetAura` + `ShipPerformance.CommandAura` +
  `FleetLogistics.Recompute` commander pick. No admiral/officer entity — the ship is the leader.
- **Fleet supply:** `Systems/FleetSupply.cs` fully built (per-ship crew/combat supply, carrier + station
  resupply ranges, speed/morale penalties when Away). Tech gates in `Systems/TechContent.cs`
  (`EN_HULL3` = Destroyer, `EN_FLEET1..N`).
- **Designs UI:** `UI/ShipDesignerWindow.Sections.cs`, `SectionNames = { MILITARY, CIVILIAN, STATIONS }`, backed
  by `ShipDesignLibrary`. **Ground units are fixed `DivisionTemplates` (`Ground/Division.cs`) — no designer
  yet.** **Fleet-layout presets do not exist** (only `Systems/Fleets.cs` membership + `Visual/FleetFormation.cs`).
- **Building upgrades (to remove):** `PlacedBuilding.level (1..3)` + `LevelMult` (1.0/1.35/1.75) +
  `CanUpgrade`; `SurfaceBuildManager.UpgradeLevel/CanUpgradeLevel/LevelUpCost/SyncFacilityTiers`; world facility
  tiers `CelestialBody.shipyardLevel/researchCenterLevel` (derived from structures) + `ColonyManager` yard-upgrade
  table. `level` is read by `SurfaceBuildings3D`, `BattlefieldStructures` (ground combat), `PlanetViewWindow`,
  and is hashed into `CapitalRange.Signature` + `CityLogistics.Signature`.

---

## Phase plan (build order from the prompt)

### Phase 1 — Resource hierarchy data model + tree UI  *(headline; foundation)*
- **New `Systems/EconomyTree.cs`** (static): builds a snapshot tree for the local player.
  - `Node { Kind kind (Empire/System/Planet/City); string label; object handle; float[] income; float[] stored;
    float[] capacity; List<Node> children; }` where the arrays are indexed by a fixed resource order
    `[Metal, Energy, Water, Food, Research]`.
  - Empire node = root. Children = `Galaxy.systems` the player has presence in. Each system groups its
    `bodies`/moons the player owns (decision 3: always show the system tier, even for a lone colony).
    Planet node children = `CityLogistics.CitiesOf(b)`. Income/stored roll **up** from cities → planet →
    system → empire so every node's number is the sum of its children (+ any node-local amount).
  - Income per node comes from `SurfaceOutput.*` summed per city district (reuse `WorldEconomy.Of` for the
    planet total and split by `DistrictOf`); stored from `CityStock` ledgers; capacity from `City.Storage` /
    `WorldStorage`. Research income from `SurfaceBuildManager.ResearchSplit` rolled the same way.
  - Memoize ~1 s like `WorldEconomy`; rebuild on `PlayerEconomy.OnChanged` or colony/city change.
- **New `UI/ResourceTreeWindow.cs`** (DraggableWindow singleton, matches the clean style): an expandable
  tree. Each row shows the node label, its per-resource income rates and stored amounts (using
  `UI/ResourceIcons.cs` icons/colours), and net contribution to its parent. **City numbers are visible in the
  tree itself — never hidden behind extra menus or multiple clicks.**

### Phase 2 — Click-to-navigate
- Clicking a node jumps the camera using the existing transitions: System → `JumpTo`/`ViewSystem`; Planet →
  `FocusAndZoom`; City → `SurfaceCamera.Enter(body, cityWorldPoint)` (World Surface focused on that city).

### Phase 3 — Top-bar reduction + discrete speed buttons
- **Top bar keep-list:** Research, **Resource Chain** (opens the Phase 1 tree), Designs, Dev Mode (if enabled),
  Pause. Remove dedicated buttons for anything reachable by clicking the world object or wheel-zoom (shipyard,
  construction, orbit, terrain, map, surface, globe, inspect…).
  - **Flag for Jacob:** Diplomacy, Fleet, Species, Research-Notices/Codex are *not* obviously reachable by
    clicking a world object. Default plan: keep **Diplomacy** and **Fleet** as buttons too (they have no world
    anchor), fold Species/Notices/Codex into existing windows or the Escape menu. Confirm at the Phase 3 review.
- **Speed buttons:** replace the slider with discrete buttons `0.25× 0.5× 1× 2× 4× 8×`, active one
  highlighted; each calls `PlayerCommands.SetSpeed`. Raise `TimeControl.Max` to 8.
- **Day length:** set `GameCalendar.SecondsPerDay = 2f`. Make income **per-day** explicit and derive
  per-second = perDay / SecondsPerDay so changing day length never silently rescales the economy (verify the
  income formulas + `PlanetIncomeBar` read per-day).
- Art: clean style, no large black blocks (part of Phase 7, previewed here).

### Phase 4 — Fleet command from ship size + Command components; Flagship role
- Convert `FleetLogistics` from "flagship grants capacity" to **baseline + size-cost**:
  - `capacity = baseFleetCommand (10) + Σ (Command-component contribution of every ship in the fleet)`.
  - `used = Σ SizeCost(ship)` with the escalating curve (decision 1). Over-capacity keeps the existing
    `AttackFactor` soft penalty (nothing blocks building).
  - Add a **Fleet Command** component (`ComponentKind.Command`, unlocked after Cruiser `EN_HULL4`) that raises
    the limit; **rising build cost per additional Command component on one design** (`n`-th costs more than the
    `n-1`-th).
- **Flagship = role, not hull:** largest `flagship`-eligible (Cruiser+) ship in a fleet auto-takes it; grants a
  flat **+5%** to core systems fleet-wide via `FleetLogistics.Recompute`; on death the buff drops until the next
  eligible ship assumes it next tick (decision 2).
- **Fleet Supply** component unlocked with **Destroyer** research (`EN_HULL3`): a ship carrying it acts as a
  supplier in `FleetSupply` (mirror the carrier path) so fleets run longer without resupply.

### Phase 5 — Designs tab expansion (ground units + fleet layouts)  *(largest new build)*
- Add **GROUND** and **FLEETS** sections to `ShipDesignerWindow.Sections.cs`.
  - **Ground-unit designer** (new, replaces fixed `DivisionTemplates`): infantry kit (primary/secondary/support
    weapon, armour, battle equipment/deployables) and vehicles (light AFV, heavy tank, artillery, mechs with
    leg/arm parts; some species get spider-leg tanks). Backed by a new library parallel to `ShipDesignLibrary`.
    Scope confirm with Jacob — this is a mini-designer; may be split across sessions.
  - **Fleet-layout presets:** saved compositions/formations the player can reuse. New preset library.
- **✅ DECIDED 2026-12-23 (Jacob): build the fleet-layout presets FIRST** (smaller, contained), then the
  ground-unit designer in a later push.

### Phase 6 — Remove deprecated building-upgrade paths
- Neutralize, then clean (not a raw delete — `level` is in cache keys + read by visuals/ground combat):
  1. Collapse `PlacedBuilding.LevelMult` to a constant 1.0 and remove `CanUpgrade`/upgrade actions +
     `SurfaceBuildManager.UpgradeLevel/CanUpgradeLevel/LevelUpCost` and the upgrade UI.
  2. Remove the world facility-tier upgrade table in `ColonyManager` (shipyard/research-centre levels); keep a
     structure "exists → tier present" if anything still needs it, else drop.
  3. Keep the `level` field at a fixed 1 for save-compat for one version, then remove once saves migrate; update
     `SurfaceBuildings3D`, `BattlefieldStructures`, `PlanetViewWindow`, and the cache `Signature`s.
  - Power comes from **research buffs + better designs** only.

> **⛔ BLOCKED — needs Jacob's decision (found 2026-12-23).** The shipyard tier is **not** cosmetic: a world's
> `CelestialBody.shipyardLevel` (1–5) is load-bearing. `UnitType.minShipyardLevel` **gates which ship classes
> can be built** — Carriers and Titans need a level-3 yard, cruisers/destroyers a level-2 — and `shipyardLevel`
> also drives `FacilityPower` (build-power draw) and the "has a yard → can build here" check
> (`CoreSystems`). Removing the shipyard upgrade track therefore isn't a mechanical deletion; it requires
> **moving ship-class gating onto research** (e.g. the `EN_HULL*` hull techs / Empire Tech Level, which already
> gate *designed* hulls). That's a balance/design call. **Question for Jacob:** when shipyards no longer have
> tiers, what unlocks the ability to build bigger hull classes — purely the hull research techs, Empire Tech
> Level, or does every built shipyard build anything? The surface-structure Lv1–3 `LevelMult` track (output
> boost) can be neutralized safely on its own; the shipyard-tier half is what's blocked. Until decided, the
> old track is left intact so ship progression keeps working for Raptok.
>
> **✅ DECIDED 2026-12-23 (Jacob):** bigger hull classes unlock via **hull research techs only** (`EN_HULL*`).
> So Phase 6 becomes: (a) move catalogue ships' `minShipyardLevel` gating onto the matching hull tech, (b)
> flatten `shipyardLevel` to "a built shipyard = can build (and its power draw), no tiers", dropping the
> `ColonyManager` yard-upgrade table + UI, (c) neutralize the surface-structure Lv1–3 `LevelMult` output track,
> keeping the `level` field at 1 for save-compat. Unblocked; build after Phase 5's fleet presets.

### Phase 7 — Art pass on the new UI
- Match the newer clean style across the tree, top bar, and speed buttons; no large black blocks.

### Raptok feedback pass (2026-12-23, pushed → origin/main `890bf0a`)
Raptok reviewed the shipped build. Four items acted on (verified: recompile 0 errors, Play Mode boot 0 errors,
`EconomyTree.Get()` roll-up runs without exception):
- **Fleet command baseline 10 → 30** (`DesignBalance.baseFleetCommand`) — small-ship fleets viable from the
  start; larger hull classes expand it.
- **Escort Command Deck** (`ShipComponents`) — a light, **non-flagship** Fleet Command module unlocked at
  Destroyer tech (`EN_HULL3`), +1 command, doubles as a Control Room, so fleet command is no longer
  cruiser-flagship-only.
- **Resource Chain shows people + upkeep** at every level: population (+cap), net growth/day, and gross upkeep
  per resource, rolled up city → planet → system → empire (`EconomyTree.Node` gained
  `population`/`popGrowth`/`popCap`/`upkeep[]`; `ResourceTreeWindow` adds a third line per row).
- **Font boxes fixed** — the "More" bar button and the tree fold toggles used triangle glyphs LiberationSans
  SDF lacks → `+` / en-dash. (Pre-existing ★/▶ in the designer lattice are still boxed: a font-fallback job.)

Still open from Raptok's notes (direction, not yet built):
- **Formations + stances on the fleet info card** (so a player changes them on the fly in the field) — this is
  where Phase 5's "fleet behaviour" belongs, not a build-queue preset.
- **Ground units**: infantry with kits now; vehicles / tanks / mechs early-mid game, scaling with tech; the
  dream is dropping a whole armoured ground force. (This is the Phase 5b ground designer, re-scoped.)
- **Modular-station shipyards** (supersedes Phase 6's shipyard-tier removal): a station's **Shipyard**
  components drive "Space Labor" = how many ships it builds in parallel; **Sensor** / **Construction Bay**
  boost it (Construction Bay = orbital constructs, not only ships); **Fleet Supply** storage = a resupply
  point; **Weapon** systems = a defensive station. Player builds role-specialised stations — agency in the
  player's hands. Ship-class gating still moves to hull research (the decided Phase 6 (a)).
- **Starting-capital placement** = the #1 new-player pain point: seed the capital where the species has
  several tiles of each type it needs (Terrans: food + water **and** a path to metal/energy) plus starter
  housing/energy buildings, so a new player has a stable base to build from.
- **Scale**: target several hundred systems (test 400–500 first; perf/lazy-surface tuning expected — see the
  [4x-feature-build note] "100–300 blocked on lazy-surface").
- **Art**: clean sci-fi + stylised, semi-realistic — "looks like a cool sci-fi game", not silly or too gritty.

---

## Risks / open follow-ups
- **Day-length income rescale** (Phase 3): must confirm whether income formulas are authored per-second or
  per-day before flipping `SecondsPerDay`, or balance silently halves.
- **Top-bar keep-list** (Phase 3): Diplomacy/Fleet/Species/Notices have no world anchor — confirm where they go.
- **Building-upgrade removal** (Phase 6): `level` touches cache signatures + ground combat + 3D visuals; stage
  it so saves still load.
- **Ground-unit designer** (Phase 5) is a substantial sub-project; likely its own session(s).
