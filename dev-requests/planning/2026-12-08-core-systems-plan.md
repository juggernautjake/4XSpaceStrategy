# Core systems design outline — Jacob Maddux — 2026-12-08

**Source:** `2026-12-08-core-systems-design-outline.txt` (next to this file)
**Branch:** `design-outline-core-systems` (not `main` — nothing here is compiled; build it before merging)
**Status:** In progress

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
- [ ] `DesignBalance` holds capital range, soft band, storage, sharing %, hull sizes, role bonuses, fleet capacity
- [ ] Optional override file `Resources/design-balance.json`, laid over the defaults like RaceVfx

### 2. Three research pools
- [ ] Physics / Society / Engineering banks in `ResearchManager`; the old single bank becomes their total
- [ ] Every tech belongs to a pool and is paid from it; refunds go back to it
- [ ] Income split by source, with an empire focus split for general lab output
- [ ] HUD shows total research income; hover shows the per-pool breakdown and banks
- [ ] Saves keep the three banks; an older save's single bank is split on load

### 3. Tech tree content, hidden techs, unlocked-only menus
- [ ] Society techs: Civic Planning (+1 capital range each), roads, logistics sharing, storage, cargo, trade routes
- [ ] Engineering techs: hull line (corvette → titan), kinetic and explosive weapons, armor line, bays, Fleet Logistics I–III
- [ ] Physics techs: sensors I–IV, FTL types, energy weapons, shields, thruster line, power generator line
- [ ] Hidden techs invisible until their condition is met, then announced
- [ ] The research window lists only techs that are visible

### 4. Empire creation choices
- [ ] New-game menu: starting weapon (energy / ballistic / launcher) and starting FTL
- [ ] The choices grant their starting techs, and are saved

### 5. Ship design data
- [ ] Hull classes with size, grid, support/flagship and roles with modest bonuses (data-driven)
- [ ] Components: weapons (kinetic, energy, explosive, hangar), point defense (tracking, flak, PDC), power, thrusters, armor, shields, sensors, bays, command
- [ ] Grid rules: weapons on the hull edge, matching adjacent weapons cluster, spinal mounts
- [ ] Live stats: power, sensors, HP, armor, shields + regen, speed, evasion, weapon clusters, PD, role extras
- [ ] Design library: a default for every hull, the last design of a hull can't be deleted, saved with the game

### 6. Ship designer window
- [ ] Name field + random name, hull dropdown, role dropdown, editable size
- [ ] Component palette and grid, live stats panel, save / delete / new
- [ ] HUD button to open it

### 7. Fleet logistics
- [ ] Support-fleet capacity from Fleet Logistics techs; cruiser and battleship support roles unlock from them
- [ ] Designer component limit raised by Fleet Logistics

### 8. Capital range, storage facility, labor
- [ ] Capital hard range (6 + Civic Planning) gates placement, logistics buildings extend it
- [ ] Soft band just outside: allowed with a cost and output penalty
- [ ] Capital storage at least 5k; new 1×1 Storage Facility: +1k storage, +1 Labor
- [ ] Per-city storage capacity readout; empire ceiling = sum of cities

### 9. Roads, connected cities, toolbox
- [ ] Road building (1×1, painted from the toolbox only, not in the Civil list)
- [ ] Cities joined by roads form a network: Labor sharing (10%, raised by Society tech) and a specialisation bonus
- [ ] Toolbox at the map's bottom right: road button and brush size 1×1 / 2×2 / 3×3 next to topography and bulldozer

### 10. Planet HP, world material, water, biomass
- [ ] Every major body has World Material (from mass), Water, optional Biomass, HP from mass
- [ ] Damage rules: planet-busters hurt HP/material; bombardment hits buildings and chips HP only slightly
- [ ] Severe loss (≥20%) permanently removes a little world material; HP regenerates out of combat
- [ ] Deep Core Mine building harvests world material
- [ ] Shown on the planet overview; saved

### 11. Planet profile and modifier layers
- [ ] Average temperature + 2–3 dominant base tile types, with water/ice/biosphere as layer coverage
- [ ] Water Convoy draws water from a real source world
- [ ] Sensor tech re-surveys anomalies: yellow highlight on the surface grid + notification

### 12. Sensors and fog tint
- [ ] Sensor range from techs (and ship designs)
- [ ] Dark-grey tint on systems outside current sensor range; lighter grey on previously seen ones

### 13. Space debris
- [ ] Destroyed ships and stations leave a debris field (saved)
- [ ] A science ship near debris studies it: progress toward a hidden/unknown tech, or points to the matching pool

### 14. Empire AI research and personality
- [ ] Rival empires research from three pools, picking by need, not at random
- [ ] Personality weights: energy, kinetic, economic, balanced, plus a preferred ship role

### 15. Sandbox
- [ ] Sandbox window (Dev Mode): edit balance values live, save/load them
- [ ] Place debris and anomalies; save the current designs as hull defaults

### 16. Wrap-up
- [ ] Review the whole diff together; update CODEBASE_GUIDE.md; closing note

## Not in this pass (next steps)
- Per-city item stockpiles and labor vehicles carrying materials to build sites.
- Interstellar trade routes as a map object.
- Building ships from custom designs at the shipyard (designs exist, are saved and priced; the yard still builds catalogue ships).
- Procedural ship looks from the designer layout.
