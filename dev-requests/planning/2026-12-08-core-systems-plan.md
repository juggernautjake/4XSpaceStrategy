# Core systems design outline — Jacob Maddux — 2026-12-08

**Source:** `2026-12-08-core-systems-design-outline.txt` (next to this file)
**Branch:** `design-outline-core-systems` (not `main` — nothing here is compiled; build it before merging)
**Status:** First pass complete (see the closing note for what is still open)

## What was asked for

A ten-part design outline: logistics and roads, capital range and build tools, simplified planet types,
surface modifier layers and terraforming, planet HP and world material, a three-pool tech tree with hidden
techs, sensors and fog tint, material storage and labor, a grid ship designer with hulls/roles/components,
an empire AI that researches by need, and a sandbox mode for testing all of it.

How I read it, against what the game already has (mapped 2026-12-08):

- **Already there and kept:** the surface grid, drawn buildings, power grid, Labor (per world, derived),
  storage depots and an empire storage ceiling, terraforming projects, surveys, system fog, derelicts,
  ship classes with fixed loadouts, FactionAI (expansion only), Dev Mode.
- **Biggest gaps:** three research pools, hidden techs, the ship designer, capital range, roads, planet
  HP/world material, fog tint, debris research, AI research, and a balance file.
- **Where I took a smaller reading (and why):** the stockpile stays ONE empire pool. Splitting it into
  per-city item ledgers with vehicles carrying goods touches every spend and income path in the game
  (`PlayerEconomy.Add/Spend` and ~10 callers). Without a compiler that rewrite is not safe to do blind.
  Instead each city now has its own storage *capacity* (capital 5k + 1k per storage facility), the empire
  ceiling is the sum of its cities, and road-connected cities share Labor and get specialisation bonuses.
  True per-city stock + delivery vehicles is listed below as the next step.
- **Ship designs** are a new data layer. A design picks a hull class and is drawn with the existing model
  for the nearest current ship class (the outline's "assign existing models" option); procedural looks are
  left for after that decision.

## Slices

### 1. Balance data (everything tunable in one place)
- [x] `DesignBalance` holds capital range, soft band, storage, sharing %, hull sizes, role bonuses, fleet capacity
- [x] Optional override file `Resources/design-balance.json`, laid over the defaults like RaceVfx

### 2. Three research pools
- [x] Physics / Society / Engineering banks in `ResearchManager`; the old single bank becomes their total
- [x] Every tech belongs to a pool and is paid from it; refunds go back to it
- [x] Income split by source, with an empire focus split for general lab output
- [x] HUD shows total research income; hover shows the per-pool breakdown and banks
- [x] Saves keep the three banks; an older save's single bank is split on load

### 3. Tech tree content, hidden techs, unlocked-only menus
- [x] Society techs: Civic Planning (+1 capital range each), roads, logistics sharing, storage, cargo, trade routes
- [x] Engineering techs: hull line (corvette → titan), kinetic and explosive weapons, armor line, bays, Fleet Logistics I–III
- [x] Physics techs: sensors I–IV, FTL types, energy weapons, shields, thruster line, power generator line
- [x] Hidden techs invisible until their condition is met, then announced
- [x] The research window lists only techs that are visible

### 4. Empire creation choices
- [x] New-game menu: starting weapon (energy / ballistic / launcher) and starting FTL
- [x] The choices grant their starting techs, and are saved

### 5. Ship design data
- [x] Hull classes with size, grid, support/flagship and roles with modest bonuses (data-driven)
- [x] Components: weapons (kinetic, energy, explosive, hangar), point defense (tracking, flak, PDC), power, thrusters, armor, shields, sensors, bays, command
- [x] Grid rules: weapons on the hull edge, matching adjacent weapons cluster, spinal mounts
- [x] Live stats: power, sensors, HP, armor, shields + regen, speed, evasion, weapon clusters, PD, role extras
- [x] Design library: a default for every hull, the last design of a hull can't be deleted, saved with the game

### 6. Ship designer window
- [x] Name field + random name, hull dropdown, role dropdown, editable size
- [x] Component palette and grid, live stats panel, save / delete / new
- [x] HUD button to open it

### 7. Fleet logistics
- [x] Support-fleet capacity from Fleet Logistics techs; cruiser and battleship support roles unlock from them
  - Computed and shown in the designer; the existing fleets do not enforce it yet (fleets are still built from catalogue ships).
- [x] Designer component limit raised by Fleet Logistics

### 8. Capital range, storage facility, labor
- [x] Capital hard range (6 + Civic Planning) gates placement, logistics buildings extend it
- [x] Soft band just outside: allowed with an output penalty (80%)
  - The outline allowed "efficiency drop or higher cost"; I did the efficiency drop only (`softOutputMult`).
- [x] Capital storage at least 5k; new 1×1 Storage Facility: +1k storage, +1 Labor
- [x] Per-city storage capacity readout; empire ceiling = sum of cities

### 9. Roads, connected cities, toolbox
- [x] Road building (1×1, painted from the toolbox only, not in the Civil list)
- [x] Cities joined by roads form a network: storage sharing (10%, +5% per Logistics Networks), +25% build speed, and a specialisation bonus
  - Labor is still per WORLD (it already pools every city on a world), so the share applies to storage.
- [x] Toolbox at the map's bottom right: road button and brush size 1×1 / 2×2 / 3×3 next to topography and bulldozer

### 10. Planet HP, world material, water, biomass
- [x] Every major body has World Material (from mass), Water, optional Biomass, HP from mass
- [x] Damage rules: planet-busters hurt HP/material; bombardment hits buildings and chips HP only slightly
  - `PlanetHealth.Damage` is the rule; ships do not yet fire at planets in combat (test it from the Sandbox: Bombard / Planetcracker).
- [x] Severe loss (≥20%) permanently removes a little world material; HP regenerates out of combat
- [x] Deep Core Mine building harvests world material
- [x] Shown on the planet overview; saved

### 11. Planet profile and modifier layers
- [x] Average temperature + 2–3 dominant base tile types, with water/ice/biosphere as layer coverage
- [x] Water Convoy draws water from a real source world
- [x] Sensor tech re-surveys anomalies: yellow highlight on the surface grid + notification

### 12. Sensors and fog tint
- [x] Sensor range from techs (and ship designs)
- [x] Dark-grey tint on systems outside current sensor range; lighter grey on previously seen ones
- [ ] Freeze the last-seen picture of rival ships in a seen-but-unsensed system (next step)

### 13. Space debris
- [x] Destroyed ships and stations leave a debris field (saved)
- [x] A science ship near debris studies it: progress toward a hidden/unknown tech, or points to the matching pool

### 14. Empire AI research and personality
- [x] Rival empires research from three pools, picking by need, not at random
- [x] Personality weights: energy, kinetic, economic, balanced, plus a preferred ship role
- [ ] Rival empires build ships and surface buildings (they still only expand and research)

### 15. Sandbox
- [x] Sandbox window (Dev Mode): edit balance values live, save/load them
- [x] Place debris, anomalies, a rival empire on a world, a new star system (experimental); save the current designs as hull defaults
- [ ] Place individual planets into a system (next step)

### 16. Wrap-up
- [x] Review the whole diff together; update CODEBASE_GUIDE.md; closing note

## Closing note (2026-12-09)

Built on branch `design-outline-core-systems` in two commits, then merged to `main` for Raptok to test.
**Nothing here has been compiled** — there is no Unity on the machine this was written on. Three review agents went over
everything (34 findings, all fixed) and a fourth over the fixes, and `tools/Check-Scripts.ps1` is clean, but the first
Unity build is the real test. If it doesn't build, paste the console errors into a request file.

Look at first:
1. **New Game** — the Starting Weapon / Starting FTL buttons, then the HUD: three pool tags (PHY / SOC / ENG); hover them.
2. **Research** (the button was "Ore Codex") — listed by pool, focus buttons, the new branches.
3. **Design** (new HUD button) — pick hulls with `<` `>`, place components, read the stats panel.
4. **Surface** — the four new buttons above the bulldozer (RD roads, ST storage, brush size, brush shape); the capital-range
   refusal when building far from the capitol; Inspector Overview's new Planet type / World resources / Cities cards.
5. **Dev Mode → Design → Sandbox** (or Ctrl+Shift+B) — balance sliders, bombard/planetcracker, debris, anomalies.

Deliberate changes to existing behaviour:
- The capitol (and colony ship base) now light their whole hard build range with power — the outline says capitals
  define a power supply range. Their OUTPUT is unchanged, so plants are still needed.
- The empire storage ceiling is now the sum of city storage (capital at least 5,000) instead of 3,000 + buildings.
- Tech-locked buildings are hidden from the Build tray instead of shown as locked ("only unlocked technologies appear").
- `ResearchManager.ResearchPoints` is the total of the three pools; old saves split their bank evenly.

## Pass 2 (2026-12-09): making it one game

Jacob: "keep working on stuff to try and make it consistent and congruent so that everything works as consistent fluid
gameplay." What the first pass left disconnected, now connected:

- [x] **Designs build real ships.** Shipyard → "Your designs" (every saved design of a researched hull). A design rolls out
  as its hull's model class and carries its own HP, armour, attack, speed, shields and sensors (`ShipDesignStats.ToUnit`,
  scaled to the catalogue: HP and armour x0.5, damage/day x0.25), snapshotted on the ship and saved. Combat, shields, travel
  and the Inspector read them. Editing a design changes the next ship, not the ones flying.
- [x] **One progression path.** Catalogue Frigate / Cruiser / Carrier / Dreadnought need the same hull techs as designs
  (Destroyer / Cruiser / Battleship / Dreadnought Hulls); an old save keeps every class it already flies.
- [x] **No duplicate research.** Where the original tree and the new one name the same thing (Ballistics/Autocannons,
  Energy Shields/Deflector Shields, Point-Defence Grids/Tracking PD, Fusion Power/Fusion Reactors, Ion Drives/Ion
  Thrusters, Jump Drives, Wormholes, Deep Sensors/Sensors II), researching one completes the other and refunds a queued copy.
- [x] **Fleet Logistics enforced.** Flagships lead `SupportCapacity` support ships; past capacity the fleet's attack falls
  (to capacity/support, min 60%); a Titan's command aura adds +5%. Fleet roster tooltip shows it.
- [x] **Ships fire on planets.** Designed ships with Bombardment Batteries / a Planetcracker docked at an ENEMY world attack it
  every day (cities and buildings / HP and World Material).
- [x] **Role extras do things.** Construction and Factory Bays add Labor to the world the ship is docked at; a Science Lab
  makes a designed ship a debris-studying science ship; a design's sensors extend player sensor reach (the fog).
- [x] **Rival research matters.** Society logistics raise a rival's world cap, propulsion/FTL speeds its expansion,
  expansion/terraforming speeds its growth.
- [x] **Refits (upgrading ships you have).** Jacob: "make it so that we can actually build ships … and have the whole
  upgrading". A ship docked at one of your shipyard worlds can be rebuilt to the newest version of its design (edits and
  new research reach it) or to another design of the same model class: half price, half time, build power, shown as
  "Refit: <design>" on the stocks, keeps name/rank/XP. The Inspector's ship Overview flags out-of-date ships and lists
  the refit options. A ship that leaves the yard or is lost before the refit finishes is refunded. Renaming a design
  carries its ships along; two designs can't share a name.
- [x] **Soft band shown.** Cursor and confirm panels say "Just outside capital range: output 80%".

## Pass 3 (2026-12-09): "keep building"

- [x] **Designed ships fight with their designed weapons.** The design's weapon clusters are snapshotted on the ship
  (`Unit.designWeapons`) and `Weaponry.For(unit)` turns them into real mounts — lasers fire pulses, torpedo boats torpedoes,
  railguns railguns, missiles and hangars missile racks, point defence PD — each carrying its share of the ship's attack by
  damage per day. A refit clears the old mounts and magazines.
- [x] **Materials are hauled to build sites.** A surface job waits while crews' vehicles bring its materials from the
  nearest storage point (capitol, depot, storage facility, hub, settlement): 8 tiles/day along roads, 2 overland, at most
  12 days; nothing moves without Labor. The queue says "materials arriving in ~N days from <source>".
- [x] **Interstellar trade routes.** Interstellar Trade Routes tech; 1 route + 1 per Logistics Networks. Two settled worlds
  in different systems: +5% output each per route (max 15%) and a share of the partner's own Labor. Opened and closed in
  the Inspector, drawn as gold lines on the map, saved.
- [x] **Rival empires field ships.** Garrisons of 2 + one per world (max 8) at their worlds, one new ship every 25 days,
  of the hulls their own research has reached, leaning toward their preferred role. Rivals at war with you defend.
- [x] **Fog freezes the last-seen picture.** Foreign ships outside your sensors (and outside any system you hold a world
  in) are hidden; a dim marker in their colour stays where each was last seen until your sensors cover that spot again.

- [x] **Stock lives in cities.** The empire's stock is held by its cities in proportion to their storage (shown per
  city in the Inspector). A surface job whose world — with its road network and trade partners — holds less than the job
  needs waits up to 10 more days while the rest is imported from other worlds.
- [x] **Rival worlds develop.** Rival colonies grow a capitol and then farms, power, mines, housing, storage, labs and
  factories (one every 18 days, by the same placement rules as yours). Abstract economies — they produce nothing — but they
  stand on the map when surveyed and can be bombarded.
- [x] **Procedural ship looks, testable.** Sandbox → "Ship looks": existing models (default) or procedural — every designed
  ship drawn from its own grid (a block per component, coloured by kind, gun barrels, drive nozzles). The outline's
  "decide before heavy art production; test both in sandbox" — both are there to compare.
- [x] **Sandbox: add a planet** to the selected world's system (the generation climate + surface pipeline), clear fog ghosts.
- [x] Wreckage of another species teaches Xeno-Derived Components; hostile rivals announce when they arm; hauling without
  Labor is slow rather than stopped.

## Decisions for Jacob (built, but worth a look)
- **One stockpile, held in cities.** Stock is located proportionally rather than kept as separate per-city ledgers that
  ships, research and terraforming would each have to draw from. If true separate ledgers are wanted, the next step is to
  decide which spends are local (surface construction) and which stay empire-wide.
- **Model vs procedural looks** — compare in the Sandbox and pick one before more ship art is made.
- **Rivals at war shoot.** From about day 25, garrisons of rivals at war with you engage any of your ships near their
  worlds, survey ships included (a notice warns when each one arms).

## Pass 4 (2026-12-09): first compile + review fixes

The first Unity build reported one error (CS0165, `whyNot` in `UnitManager` — fixed, pushed on its own as `6b8354d`).
A four-way review then went through every system for things that were broken or contradicted each other. Jacob:
"make any other changes or fixes that you think would make the game better and more cohesive". What changed:

**Broken, fixed**
- [x] Loading a save no longer simulates the calendar jump in one tick (Deep Core Mines paid out hundreds of days, rivals
  bought a tech a frame). The daily systems' clock resets on load, and one frame never simulates more than 2 days.
- [x] Ships, their orders and shipyard orders are saved with the STAR SYSTEM of the world they refer to. Body ids restart
  at 0 in every system, so ships used to load at the same-numbered world of another system (rival garrisons in your home
  system). Older saves use the old lookup.
- [x] Hull techs are only granted from flown ships for pre-core-systems saves, and with their prerequisite chain.
- [x] Duplicate techs (old tree vs new) never skip tiers: one completes the other only if that one's requirements are met
  and it costs at most 1.5x; otherwise it gives up to 75% insight (a discount). Eight pairs now (the plan promised eight,
  three were wired).
- [x] Debris study can't finish a tech whose prerequisites / empire level / ore aren't in hand (it stops at 90%); your own
  wrecks are worth research points, not new techs.
- [x] Sensor techs no longer count twice on designed ships; balance sliders for storage, capital range per tech, share
  per tech and sensor range per tech now change a running game.
- [x] Factories don't burn metal while a job is still waiting for its materials; trade-route output bonus covers power.
- [x] Sandbox "Give to a rival" refuses your own worlds.

**Contradictions, resolved (Claude's calls — see "Decisions for Jacob" below to overrule)**
- [x] Storage: a Planet Capitol holds a 5,000 BASE and Storage Facilities / depots add on top (it was max(5k, all), which
  swallowed the first four facilities). A Colony Ship Base gets no base until it becomes a capitol. Road sharing is access
  to a share of connected cities' stock, not extra capacity. Cargo Haulers now speed imports 25%. Roads' logistics value is hauling (4x faster); every city on a world already
  draws on the whole world's storage, and the share % applies to trade partners.
- [x] Rivals' build range uses their own Civic Planning, not yours.
- [x] Ships keep a snapshot of the design they were BUILT to (`Unit.designLayout`): bays, bombardment, flagship command and
  procedural looks read it, so editing or deleting a design changes the next ship only (as the plan always said).
- [x] Fleet command: the biggest flagship commands; a fleet with no flagship coordinates 5 ships at full strength, a
  commander 6 + 2 per Fleet Logistics + command parts. Adding a flagship now always helps (it used to cut every ship to 60%).
  A second flagship hull serves as an escort once Fleet Logistics II/III allows it, otherwise fights at 75%.
- [x] Designs vs catalogue rebalanced: armour plates take half a component slot (they were free, so a day-one corvette
  could be nearly immune), hulls cost about half, attack conversion 0.25 → 0.45, speeds scaled into the catalogue's band,
  smarter default designs (enough reactors, guns before sensors). A standard Destroyer / Cruiser / Dreadnought is now close
  to the Frigate / Cruiser / Dreadnought in cost, hull and attack. The Bombardment Battery no longer counts as a ship gun.
  Catalogue Fighter Mk II / III need Light Combat Hulls, like the designs drawn with them.
- [x] Refits cost the new design's price less half the old ship's value (min 25%), and ships now REPAIR out of combat: 15%
  a day at your shipyard worlds, 4% at your other worlds, +2% anywhere with Adaptive Damage Control (which promised it and
  did nothing), Living Armor +1% per plate.
- [x] Design stats that did nothing now count in combat: evasion turns some hits into grazes (mostly vs kinetic), armour
  types (Reactive / Ablative / Spaced / Crystalline…) are stronger against their family, shield regeneration (Capacitors,
  Escort role, Living Armor) speeds shield recharge.
- [x] Fog: a foreign ship flying through a system where you hold a world is seen (the system shows untinted already).
- [x] FTL methods: +15% range each, only the best counts (all four stacked to +60%). Honest text: the distinct travel
  models (lanes, built wormholes, beacons) don't exist yet.
- [x] Sandbox default designs are only used when their weapons are unlocked for this empire.
- [x] Older saves: designs over the new component limit shed armour plates on load; stock above a shrunken ceiling is
  kept (income stops at the ceiling but never pulls stock down). Ships already built keep their old numbers until refitted.
- [x] Stale text fixed (roads "share Labor", trade routes "next step", old Warfare notes promising catalogue ships).

## Decisions for Jacob (open after pass 4)
1. **Catalogue warships or designs only?** Both are now roughly balanced; the cleanest game retires the catalogue Frigate /
   Cruiser / Carrier / Dreadnought from the shipyard (keep them for rivals) so there is one way to build a warship.
2. **What each FTL method should actually do** (hyperlane graph, built wormhole pairs, beacon network) — today they are
   the same +15%.
3. **One stockpile vs local stock** (from pass 3): which spends should draw from local stock.
4. **Model vs procedural ship looks** (from pass 1). Several hulls borrow another class's model *and its behaviour*: a
   Corvette design is drawn as a Scout and so can survey; a Battleship is drawn as a Carrier and supplies ammunition.
   New hull models (Corvette, Destroyer, Battleship, Titan) would fix the look; the behaviour should come from the design.
5. **Rival garrisons can be farmed** for experience and debris (they rebuild every 25 days at fixed worlds).
6. **Still unused design stats**: role bonuses vs small/large targets (Interceptor, Strike, Hunter), Mining Bay output,
   Science Lab survey speed, the Phase Cloak's stealth. Wire them up or drop them.
7. **Should roads share Labor** between cities on one world (the outline hints yes; Labor is per world today)?

## Pass 5 (2026-12-09)

Done:
- Storage Depot retired. Old saves convert each depot tile into a Storage Facility. The Facility uses the depot's warehouse art and joins with neighbouring facilities, and it inherits the depot's +10% industry adjacency bonus.
- Surface map lag: each building's art is now kept between redraws, and the overlays, ghost, placement, hover and status text are cached. The queue now redraws in place instead of rebuilding the whole side panel.
- Galaxy and system views:
  - Galaxy/system swap is per system (Jacob chose option 4): galaxy view once the system under the camera fills a third of the screen, re-checked only on zoom. (Was a fixed 900 / 792.)
  - Unexplored systems no longer block zooming or panning. They show only the star, plus a black silhouette for very large gas giants (mass ≥ 30).
  - A system counts as discovered once you visit it, settle in it, or your sensors reach it. After that it stays discovered.
  - Out of sensor range, a discovered system is frozen at what you last saw: ownership rings show the last-known owner, foreign ships are hidden, and new wreckage is hidden.
- Orbit speeds halved (save format 4 halves older saves once on load).
- Combat sound is now audible only in system view and near what the camera is looking at.
- Ship designer, rebuilt along the lines of Star Ruler 2:
  - Each component is a system: one primary tile plus the tiles grouped with it.
  - Weapons and thrusters must reach the outer edge of the grid.
  - The primary tile can be dragged to another tile of the same system.
  - Collapsible categories on the left, a stats panel on the right, and pixel art for every component type.
- Research:
  - Three specialised buildings, each making research in one field: Particle Accelerator (Physics), Proving Grounds (Engineering) and Cultural Institute (Society). Their techs are PH_ACCEL, EN_PROVING and SO_INSTITUTE.
  - Labs and Research Centres still make general research, split by the focus sliders.
  - The research window is now a radial tree: Engineering at the top, Society lower-left, Physics lower-right. A tech that needs two fields sits on the boundary between their wedges.

Open for Jacob:
- Turret firing arcs and scroll-wheel facing in the designer. These were not built, because turret facing has no combat mechanic behind it yet.
- The index overlay is drawn at 16 texels per surface tile. Dropping to 8 would cut its memory and CPU cost to a quarter.
- Point defence has no outer-edge requirement. Should it?
- Several numbers need judging on screen in Unity: the swap share (a third of the screen), the sound-range heights in SimpleAudio, and the research tree's default zoom.
