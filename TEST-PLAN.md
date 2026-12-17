# Test Plan — everything to test in 4X Space Strategy

The master checklist, built from every system in `Assets/Scripts` (351 scripts). Each line says what to do and what should happen.

**Who runs it**
- **[A]** Claude runs it automatically through the Unity CLI (`AgentScripts/PlayTest.cs`, `BattleSim.cs`, `TechAudit.cs`, screenshots).
- **[M]** Needs a human hand: feel, mouse and keyboard, readability (Jacob or Raptok).
- **[A+M]** Claude stages it and takes screenshots; a human confirms it feels right.

**Every test pass checks:** 0 console errors · no frame over 100 ms after load (`[Perf] slow frame`) · screenshots saved to `Screenshots/` · results logged in `PROJECT-LOG.md`.

Mark results inline: `✅ 12-14` pass · `❌ 12-14 <what>` fail · `—` not run yet.

---

## 0. Build and health
- [ ] [A] The project compiles in Unity 6000.2.7f2 with 0 errors and 0 new warnings.
- [ ] [A] `tools/Check-Scripts.ps1` is clean (the 4 CS0136 hits in CapitalRange.LinkNodes are known false positives).
- [ ] [A] Entering Play Mode in `SampleScene` shows the start menu with 0 console errors.
- [ ] [A] A standalone Windows player builds and launches. *(Pass D)*
- [ ] [M] Raptok's clean pull compiles and runs.

## 1. Start menu and new game
- [ ] [A+M] The title screen looks finished at 720p, 1080p and 1440p, with an animated backdrop and button hover feedback.
- [ ] [A] Every button works: New Game, Load, Sandbox, Options, Exit (Exit is not run in the Editor).
- [ ] [A] The New Game wizard shows each of the 5 species; the summary updates; the name field accepts spaces.
- [ ] [A] Empire colours and mark, starting weapon and starting FTL are all selectable and saved into the game.
- [ ] [A] Galaxy size slider at min, default and max: generation finishes and the system count matches.
- [ ] [A] Every difficulty (Easy/Medium/Hard): the cradle meets its habitability floor (95/80/70) and second options appear only on Easy/Medium.
- [ ] [A] New Game started from a running game's Escape menu: the old galaxy is fully cleared (no leftover ships or caches).
- [ ] [A] Clicking New Game twice quickly does not start two generations.

## 2. Galaxy and planet generation
- [ ] [A] Generation time for the default galaxy is ≤ 20 s (GenProfiler). Check small and max galaxies too.
- [ ] [A] Generation is deterministic: the same seed gives the same galaxy.
- [ ] [A+M] The creation cinematic plays, stays smooth (no frame over 100 ms), hides the HUD, and Skip works at any moment.
- [ ] [A+M] Planets look lit and textured during creation and in system view; unsurveyed bodies have a deliberate "unexplored" look.
- [ ] [A] Exceptions are handled: a thrown error mid-generation still gives a playable game (loading screen closes, camera released, onboarding starts).
- [ ] [A] Every world class appears across 20 galaxies (WorldClassifier counts), with no impossible combinations (WorldConsistency).
- [ ] [A+M] Planet surfaces are varied and plausible per class: biomes, polar caps, oceans, gas giant bands, storms, atmosphere glow.
- [ ] [A] Systems and bodies:
  - Moons, asteroid belts, comets, derelicts and POIs generate and can be clicked.
  - Hyperlanes connect every system.
  - Black holes and star clusters render.
- [ ] [A] Resources, ores, tectonics, geothermal and the survey index layers generate for every surface body.
- [ ] [A] Names are unique and readable (NameGenerator); renaming a world renames its moons.

## 3. Opening (homeworld onboarding)
- [ ] [A] ChooseWorld: the game is paused; only the options have green rings; clicking opens the surface preview; "Keep looking" goes back.
- [ ] [A] Claim gives a level-2 survey, sets the cradle moons, and starts the starting stock and fleet; time runs at x1.
- [ ] [A] PlaceCapitol: the capitol is free, must follow the water rule (Terrans) or water placement (Aquarii), and settles the world.
- [ ] [A] Steps Farm → Water → Combustion → Mine → Housing ×2 → Shipyard advance as each job is queued; the "!" markers follow along.
- [ ] [A] Saving is refused before the capitol is placed and allowed after.
- [ ] [A] The opening works for all 5 species, including a species that doesn't drink (the Water step is skipped).

## 4. Planet view and building
- [ ] [A+M] The planet view opens at all resolutions and its tabs work (Overview/Build/Survey/Orbit/Transform).
- [ ] [M] Map controls: pan, zoom, paint brush, rotate (R), undo/redo, demolish, right-click cancel.
- [ ] [A] Every SurfaceBuildingType can be placed on valid ground and is refused on invalid ground, with a reason shown.
- [ ] [A] City limits (CapitalRange):
  - Inside the limits: full output.
  - 1–4 tiles outside: 80/50/10/0% output.
  - 0% asks for confirmation.
  - FindSpot only searches inside the limits.
- [ ] [A] Build queue and labour: jobs progress, cost is paid, cancelling refunds, the queue reorders by drag.
- [ ] [A] Power grid: nodes, transmission range, techs SO_CIVIC1–4 extend the limits; overload and brownout behaviour.
- [ ] [A] Water supply, satisfaction, population growth, city growth into a City Center.
- [ ] [A] Surface synergy, support buildings, facility power, building upgrades and demolition.
- [ ] [A+M] Index overlays and icons (IndexIconBar), the layers line in the Inspector, survey scans.
- [ ] [A+M] Index 2.0 (2026-12-14):
  - Per-tile numbers read "×0.75"–"×1.25" in 0.05 steps, with the index symbol on the left. ×1.00 is white, above is greener, below goes yellow → orange → red. Several indexes stack.
  - The legend strip has 11 bands labelled .75 … 1.25.
  - The Natural Resources parent opens Geothermal / Solar / Wind, and Surface Ecology opens Water / Fertility. A child appears only if its index exists on the open world(s).
  - On a world without an index (dry rock: Hydro; no plates: Geothermal; sterile: Fertile; airless: Weather), the toggle is missing and the build card says "… is absent on this world: <reason>". Placement is refused.
  - Holding a building: the hover shows "Mineral ×1.15 (…)" and, separately, "Race ground ±N% for <race>" plus the combined ×. Tiles at ×1.15+ glow and are ringed green. The output figures equal what the building then produces (check against its card after placing).
  - The building card, the Built-here list, the Inspector's structures and the grid popup show the multiplier, not "% sited".
  - The economy is about the same as before Index 2.0 on a typical start (compare metal, energy and food per minute on the same seed).
  - Load a save from before Index 2.0: it loads, buildings keep producing, and nothing reads 0 that didn't before.
- [ ] [A+M] Tectonic Plates toggle (bottom of the index bar, on worlds with plates once the survey has started): plate tints, red/blue/violet boundaries, push arrows. The hover shows "Plate margin: pressure N% · shear N%". It works with an index on at the same time and on moons, and turning it off clears the arrows.
- [ ] [A] Earthquakes damage buildings and Seismic tech reduces it; planet health; bombardment.

## 5. Economy, logistics and transport (pass 2)
- [ ] [A] PlayerEconomy and per-city ledgers (CityStock) balance: SpendAt / AddFrom / RefundAt never go negative or lose resources.
- [ ] [A] A city lacking resources gets them shipped (CityFreight) from nearby cities, by road, at 50/100/150% speed.
- [ ] [A] Interstate building and SO_INTERSTATE / SO_FREIGHT1 / SO_FREIGHT2 visibly speed up freight and raise its capacity.
- [ ] [A] Material delivery, roads connecting buildings, surface traffic visuals.
- [ ] [A] Auto-roads (2026-12-14): found a second city (City Center) on a settled world → within a few days a dotted planned route appears and road sites queue (≤ 2 at a time), cheapest link first, around water/mountains, never through buildings; once built, CityLogistics shows both cities on one network. `AgentScripts/AutoRoadsProbe.cs` checks plan, queue and network.
- [ ] [A] Auto-roads pacing: with metal under the reserve (150) nothing queues; player's own jobs keep first call on Labor; PerfProbe `Core.AutoRoads.Plan` stays under a few ms per plan.
- [ ] [A] Auto-roads spurs: a mine/farm/power plant built outside the city limits gets a short spur (≤ 12 tiles) to the network.
- [ ] [A] Auto-roads interstates: research SO_INTERSTATE → trunk road tiles (busiest freight pair, else capital to nearest city) become Interstate sites one or two at a time; blue dots mark the ones still to come.
- [ ] [M] Auto-roads control: the AR toolbox button switches one world (frame on/off, tooltip status); off cancels and refunds queued auto sites; Settings → Gameplay "Auto-build roads" sets the default. Bulldoze an auto road tile → it is never rebuilt (survives save/load); cancel an auto site from the queue → same.
- [ ] [A] Auto-roads rivals: rival worlds grow roads to their outlying buildings (and between cities if they have several); their development cap is unaffected.
- [ ] [A] Auto-roads save: a save from before 2026-12-14 auto-roads loads with every world on the default; toggles and "no road" tiles round-trip.
- [ ] [A] Trade routes between systems; industry; world economy numbers match the HUD.
- [ ] [A] Saves with `stockVersion` 1 load; older saves without stock load with sensible ledgers.

## 6. Research and tech
- [ ] [A] Tech data: no broken prerequisites, cycles, level inversions or techs without effect (`TechAudit.Run`). ✅ 12-14
- [ ] [A] Every tech's effect is measurable after granting it (a before/after number for each effect field).
- [ ] [A+M] The research window: radial tree readable at 720p/1080p, pan and zoom, recentre, the selected-tech panel, queue, focus, plan path.
- [ ] [A] Queue: add, remove, reorder, pause all, clear with refund; capacity matches research centres.
- [ ] [A] Hidden and mystery techs reveal on their conditions; ancient schematics gate the Ancients branch.
- [ ] [A] Species techs: only the right species can research them and each works (see §10).
- [ ] [A] Rival factions research (FactionResearch) and their techs affect their ships.
- [ ] [A] Tech discovery, insights (e.g. the HID_CRYSTAL debris crystal at 6%), empire tech level gates.

## 7. Ships, fleets and movement
- [ ] [A] Every UnitType can be built at a shipyard of the right level, with cost and time correct.
- [ ] [M] Selection: click, box select, control groups, double-click to select a class; the Fleet window; the roster.
- [ ] [A] Movement: in system, between systems by hyperlane, jump, warp, wormhole and fling; FTL charge and FtlRules.
- [ ] [A] Orbits and parking, orbit safety, formations, patrol tool, follow camera.
- [ ] [A] Survey ships survey bodies (levels 1 and 2); colony ships found colonies (ColonyLanding).
- [ ] [A] Construction ships build orbital structures and stations; miners mine.
- [ ] [A] Fleet logistics: support capacity, support reach and efficiency techs.
- [ ] [A] Ship upgrades and refits; magazines and ammo resupply.

## 8. Combat
- [ ] [A] Mirror match (same ships, no tech) is roughly 50/50 over 10 runs. (`BattleSim.Fight`)
- [ ] [A] Each combat tech alone gives a measurable edge in kills, time and hp lost:
  - Lasers: PH_LASER2/3, HID_LUMEN
  - Kinetics: EN_KINETIC2/3
  - Explosives: EN_WARHEAD2, W5
  - Armour: EN_ARMOR_HARD1/2
  - Reactor: PH_PWR_CONTAIN
  - Repair: W6
  - Point defence: PH_PD
  - Shields: PH_SHIELD1–3
  - Component techs on designed ships
- [ ] [A] Tech tier 1 vs tier 3 fleets: tier 3 wins decisively at equal size and loses to about 2× numbers (tune target).
- [ ] [A] Class matchups make sense:
  - fighters vs frigates vs cruisers vs carriers vs dreadnoughts vs battle stations
  - point defence vs missiles and strike craft
  - shields vs energy, armour vs kinetic
- [ ] [A] Designed ships vs catalogue ships at equal cost.
- [ ] [A] Already-built ships benefit from new research (or the refit path is clear to the player).
- [ ] [A] Hostility: player vs enemy, ally on the player's side, neutral stays out, enemy vs enemy (decide whether they fight).
- [ ] [A] Firing arcs, range, dispersion and misses, point-defence interception, graze/size/cover multipliers, evasion applies.
- [ ] [A] Squadron protocols: Withdraw If Hurt at 35%, Hold Fire; combat orders.
- [ ] [A+M] Visuals:
  - Each weapon class has its own projectile (beam, rail, plasma, tracer, missile, torpedo, bolt).
  - Race tints; impacts differ by weapon class.
  - Shield ripple and collapse; staged death explosion scaled by hull; wrecks and debris fields.
- [ ] [A+M] Tech visuals: higher weapon tiers look stronger; shield tier shows on the bubble; armour tier shows on the hull.
- [ ] [A+M] Damage looks match the health bands (>75 / 75–50 / 50–25 / <25%) and clear as health is repaired.
- [ ] [A] Repair:
  - None in combat.
  - Rates in owned systems, at a station and at a shipyard.
  - W6 field repair.
  - Cost charged if any.
  - "Repairing" status and ETA shown.
- [ ] [A] Combat audio and the music battle layer rise during fights and fall afterwards.
- [ ] [A] Perf: a 20 v 20 fight keeps frames under 33 ms; a 60-ship fight stays under 100 ms.
- [ ] [A] Flight model (2026-12-14), run with `AgentScripts/FlightSim.cs`:
  - `Positions`: two ships docked at one world have different combat positions (`CombatSpace.PosOf`).
  - `Handling`: every design has a profile. Hulls with side or retro thrusters score higher RCS, strafe and brake. Off-centre drives crab.
  - `AllDoctrines("Frigate",6)` (or `Doctrine` per species 0–4): every fight finishes inside 150 s, with no stretch over 15 s without damage. Terran Engage closes to its effective reach.
  - `BattleSim.Tally(6)` (mirror, tactics off) finishes in 60–120 s, about 50/50 over repeated runs; shots and hit rate are near the pre-flight-model numbers (~1900 shots, ~95% hits).
  - `Ambush` with Cryithn: they hold fire while the player's fleet flies in, spring inside about 70% of reach (45% when cloaked), then keep firing.
  - The mirror match is still about 50/50 with pilots flying both sides (evasion and crossing speeds changed).
  - Perf: `CombatFlight.Fly` stays under 2 ms in a 20 v 20 fight.
- [ ] [A+M] Flight feel:
  - Attack runs (approach with afterburner, pass, extend, flip or loop). Broadside ships circle with the battery on the target.
  - Spinal ships stay nose-on. Cryithn glide. Pyrothians ram head-on. Aquarii swirl. Terrans fly in line astern. Sylvans turn their armour.
  - Hulls bank and the nose leads turns. Engine glow follows the burn. RCS puffs show.
  - Ships fly back to their slot after the fight with no snapping.

## 9. Ship designer
- [ ] [A+M] Opens readable at 720p/1080p; Plan, 3D and Blueprint views; snap; lattice dots; mirror planes X/Y/Z.
- [ ] [A] Every part and hull from every tech appears in the palette under the right category; locked parts show their unlocking tech.
- [ ] [A] Place, rotate (R / Shift+R), move, shift and recentre, undo/redo (with mirror on), arrow-key nudge, layers z −6..+6.
- [ ] [A] Validation: power budget, interior space, SpinalMinSize, drive needed, control rooms; stats panel numbers match ShipPerformance.
- [ ] [A] Save, copy, delete, New Design, random name; Military/Civilian/Station sections.
- [ ] [A+M] Race shape variants for every part type (5 races).
- [ ] [A+M] The built ship in game and its thumbnail match the design, including Z layers.
- [ ] [A] Old saved designs (before the lattice, `hullScale` marker) load and upgrade correctly (formatVersion 5).
- [ ] [A+M] **Synergies (ShipSynergy.cs):**
  - Each generic rule fires on a minimal layout and shows in Performance > Synergies with its value and tooltip. For example: a laser against a reactor gives Reactor feed; a sensor touching a gun gives Targeting cluster; a cargo bay beside a missile launcher gives Ordnance store; a reactor on the hull edge gives the "Reactor exposed" warning.
  - Damage/Day, shields, evasion and armour change by the stated amount. The per-weapon and ship-wide caps hold when rules stack.
- [ ] [A+M] Synergies per race (design as each of the 5 races):
  - Every race rule fires: Standard pattern, Redundant power, Brood cluster, Living tissue, Shoal darting, Forge heart, Heat vents, Long gun line, Cold reactors, Lens triangulation, Root network, Heartwood.
  - Researching a civ tech raises the race strength (×1.12 each).
- [ ] [M] The synergy links in the 3D build view (green, race colour, red) are readable and update on every edit. Hovering a piece lists its synergies.
- [ ] [A+M] In game, a designed ship with powered guns or shield links shows race-coloured conduits on its generated hull. They are hidden when the ship is small on screen, and nothing allocates per frame.
- [ ] [A] Combat:
  - An exposed-reactor design takes core strikes (about 1 in 8 hits at 12%).
  - Braced blocks are knocked out last.
  - Ordnance store raises magazine size.
  - Catalogue rival warships get their race's standard-layout stand-in (at most +12% attack and +10% defence).
  - BattleSim mirror matches with synergy stay near 50/50.
- [ ] [A+M] Mirror X / Y / Z makes a true mirror image (2026-12-14): a Corner plate, Inner corner and Delta Wing placed on one side appear reflected on the other (not the same piece moved across); a drive / slope twin is unchanged from before; R on either twin turns both and they stay mirror images; the in-game model shows the twin's faces lit from outside (no inside-out faces).
- [ ] [A+M] Hull shapes (2026-12-14): with an armour or frame block selected the palette shows 32 shape icons in 5 groups (Blocks, Slopes, Corners, Curves, Details), each with a tooltip; [ / ] step through them; every shape draws in the build view, the preview, View 3D and the built ship, for all 5 races (Terran / Pyrothian raised plates on sloped faces, Cryithn crystals and faceted curves, Sylvan ribs, Aquarii soft shading).
- [ ] [A+M] Auto-orient (K toggles, remembered): a Slope dropped on a slab's top edge faces outward and down the edge; a Corner on a box corner closes it; leaning the pointer toward a cell side turns an ambiguous slope that way; the preview shows the orientation before the click; R / Shift+R / Alt+R take over for that cell only.
- [ ] [A] Flush faces: neighbouring shapes hide the faces they cover (slope back on a cube, two slopes side by side, slope beside a corner/hip) — no z-fighting, no holes.
- [ ] [A+M] "Bevel edges" on a box hull: every outer edge becomes the chosen edge shape (Slope / Bevel / Curved slope) and every outer corner its corner (Corner / Bevel tip / Dome), all flush; one Ctrl+Z restores the cubes.
- [ ] [A] Stats: a shaped armour plate costs, weighs and holds hull by its volume (Slope 50%) and armours by volume × (1 + slope bonus), never above a cube; designs without shapes give exactly the old numbers.
- [ ] [A] Old saves load unchanged (shape codes 0..20 and rot 0..15 mean what they did); a design with shapes 21..45 or rolled pieces round-trips through save / load and the built ship's layout (not "outdated").
- [ ] [A+M] Turn / roll / flip any part (2026-12-14): select a sensor, shield or laser; over empty space Alt+R rolls the brush (top -> side -> belly -> other side), M flips it, R / Shift+R turn it; the preview shows the part on that face plus the gizmo (gold forward, cyan up, magenta right that swaps sides when flipped); over a placed part the same keys (and the Roll / Flip tool-row buttons) turn that part and its mirror twins; Upright resets the brush; the status line reads e.g. "Laser: stands on the starboard side, fires to starboard, rolled 90°".
- [ ] [A+M] Surface-aware: with auto-orient on and the brush upright, a system on a flat one-layer ship still mounts on top (old look); one painted into a hull side wall stands on the wall, one under a covered top on the belly, one beside a chine slope leans to the slope's side; a side-wall gun fires out of its wall; arcs stay horizontal (documented limit).
- [ ] [A] Turned systems render the same in the designer, View 3D, thumbnails and the built ship (all ShipPieceKit); old designs (systems rot 0) look exactly as before; a mirror twin of a turned system is its mirror image on the other side.
- [ ] [A+M] Parts browser (2026-12-14): typing in the search box filters as you type (try "shield", "missile", "power", "engine", a race name); Esc clears it and the designer stays open; Sort cycles Default / Name / Power / Cost / Size; chips filter one category and show available/total; categories collapse; "Show locked (N)" lists locked parts with the research each needs; ★ adds and removes Favourites; Recent fills as you pick parts; both survive a restart.
- [ ] [A+M] Part info card: hovering a row shows the card beside the list; moving onto it keeps it; Pin / X work; stat differences against the brush are green when better and red when worse (cost, power, mass: lower is better); resting on a placed piece in the 3D view shows the card at the top right after about half a second, never while painting; the Controls switch turns that off; "More details" shows the full old tooltip.
- [ ] [A+M] Help: no help paragraphs on the build view; the hint line changes with the tool, the hover and the paint verdict; "? Controls" lists Build / Camera / Mirror / Pieces and the current tool's text; nothing from the old help is missing.
- [ ] [A+M] Stats column: warnings at the top (red for Problems, amber for warnings, green when clean); sections collapse and show their summary; Performance hover tooltips still work; nothing is missing compared with before.
- [ ] [A+M] Design list: search filters by name, hull or role; sections fold; thumbnails show; the bench design is highlighted. Everything is laid out correctly at 1920x1080 and 1280x720, full screen and windowed, and after resizing.

## 10. Races (each of the 5)
For **Terrans, Aquarii, Pyrothians, Cryithn and Sylvans**:
- [ ] [A] A new game as this race works end to end (generation → choose world → capitol → first steps). ✅ 12-14 (all 5)
- [ ] [A] The race's signature mechanic works: Intelligence / Fertility / Durability / Longevity / Adaptability.
- [ ] [A] Species costs and economy rules apply (SpeciesCosts, SpeciesEconomy); water rules; aquatic building (Aquarii); Sylvan ways.
- [ ] [A] All of the race's species techs can be researched and each has a measurable effect.
- [ ] [A+M] Visuals are distinct: ship palette and shapes, weapon and engine tints, building art (BuildingArtSpecies), HUD accent, emblem and livery.
- [ ] [A] Rival AI of this race uses the race's look and plays to its strengths.
- [ ] [M] Vibe check: the race feels like its description.
- [ ] [A] Race military (RaceMilitary, 2026-12-15): equal-budget frigate round robin, both ways round (AgentScripts/RaceSim.cs Battle, tactics off): no race wins or loses every pairing; codex card shows the Military line with green strengths and red weaknesses.
- [ ] [M] Race military in play: an Aquarii shipyard quotes cheaper, faster ships; a Cryithn one dearer, slower; a Pyrothian ship's hull bar is visibly longer than a Terran's of the same class; Aquarii rivals keep larger garrisons.

### Ship designer: class limits and cost breakdown (2026-12-15)
- [ ] [A] Every race's standard design of every hull has no Problems and no class limit over its cap (AgentScripts/LimitsCheck.cs Run).
- [ ] [M] Type in the parts search: the list filters per keystroke; Esc / x clears. Hover a row, the card shows; move away mid-typing, the card hides; reopen the window, no stale card.
- [ ] [M] Pin a card, open ? Controls: the card stays on top.
- [ ] [M] Corvette: paint separate one-tile gun systems up to the cap; the next shows a RED preview and the "class allows N weapon systems" reason; growing an existing battery still works.
- [ ] [M] Class limits section: amber at the cap, red over it (and a matching Problem on a loaded over-cap design).
- [ ] [M] Cost breakdown: hull line + category/part lines whose shares add to ~100%; shaped plates cheaper than cubes; You pay matches the Overview (race ship cost included). Each part card shows its price on this design.
- [ ] [M] Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z after paint, erase, R, Alt+R, M, bevel, nudge: status line reports each; buttons grey when history is empty.

## 11. Rivals and AI
- [ ] [A] Rivals expand, settle, develop (RivalFleets.Develop), research and build garrisons up to their target.
- [ ] [A] Rival worlds that are full or have no seat do not re-search every cycle. ✅ 12-14 (cc885a2)
- [ ] [A] Faction AI profiles per difficulty; enemies arm and warn the player; ally behaviour.
- [ ] [A] Fog of war: SystemFog, owner rings, fog ghosts, visibility and detection rings, cloaking (Phase Cloaking, Silent Running).

## 12. Exploration and lore
- [ ] [A] Survey progress, the survey veil and scan FX; the Codex records ores.
- [ ] [A] Ancient clues and lore unlock in order; the anomaly window; derelicts and POIs give rewards.
- [ ] [A] Debris fields, comets (CometManager), ionisation.

## 13. Terraforming
- [ ] [A] Terraform projects progress; ceiling and speed techs apply; climate changes the terrain and its repaint.
- [ ] [A] The X-series techs (atmosphere, hydrosphere, desiccation, moon and stellar engineering) each do what they say.
- [ ] [A] Index 2.0 re-check: terraform a world that has buildings (thin the air under solar, flood near a hydro pump, seed a biosphere under farms). Within a few seconds the standing buildings' × (card and output) follows the new ground. If an index disappears completely, its buildings produce 0.

## 14. Orbital and FTL structures
- [ ] [A] Orbital placement tool, stations and station effects, wormhole gates, fling beacons, the hyperlane route UI.

## 15. Time, saves, settings
- [ ] [A] Time: pause/resume (Space, not while typing), speed slider, calendar dates, every speed step.
- [ ] [A] Save → load round trip equals the same state for: economy, buildings, queues, units (hp), designs, research, rivals, freight, terraforming, calendar.
- [ ] [A] Old saves (each formatVersion/stockVersion) load; DesignBalance upgrades v7 (range) and v8 (hulls) apply.
- [ ] [A] Save while generating or before the capitol is refused cleanly.
- [ ] [A] Settings tabs: volume and mute persist, music player, graphics options, keybinds, zoom resistance slider.
- [ ] [M] The Escape menu, dragging and resizing windows, window fit at small resolutions.

## 16. Camera and UI
- [ ] [M] Camera pan, zoom (soft zoom resistance 1.5 s bank window), follow, focus, galaxy and system views, LOD transitions.
- [ ] [A] The camera doesn't pan while the designer or a menu is open or while typing.
- [ ] [A+M] The HUD: resource bar, notifications, tooltips everywhere, inspector tabs, nameplates and labels don't overlap.
- [ ] [A] UISanity: no window opens off-screen or overlapping at 720p.

## 17. Audio and music
- [ ] [A] Music contexts: the title theme on the menu, the creation cue during generation, the gameplay shuffle, the battle layer.
- [ ] [A] Volume, mute, pause and manual track choice are respected; no audio clicks during crossfades.
- [ ] [A] SFX: UI hover/click, ship voices, launches, explosions, notifications; the ambient drone.

## 18. Performance (soak)
- [ ] [A] 30 min at x1 and 10 min at max speed on a default galaxy: no frame over 100 ms after load; GC stable.
- [ ] [A] Late game (many colonies, 200+ ships): frame-time budget per system (PerfOverlay sections).
- [ ] [A] The first ship-thumbnail render (2.7 s once) is spread across frames or done during loading.
- [ ] [A] Load time of a large save (Load.Apply sections).
- [ ] [M] Raptok's machine: the same soak, with the `[Perf]` log attached.

## 19. Sandbox and dev tools
- [ ] [A] Sandbox mode: the sandbox window, terrain editor, sliders (zoom resistance), view editor, tile catalogue.
- [ ] [A] Dev cheats and reset, SystemTester (Ctrl+Shift+R), the perf overlay and slow-frame logger.

## 20. LOD and graphics quality (2026-12-17, spec stages 4 + 12; docs/lod-and-graphics.md)
- [ ] [M] Console after entering play mode: no shader errors for Space/StarSurface, Space/Corona, Space/Starfield or Planet/Atmosphere, and no "[LOD] Shader ... not found" warning. If one is pink or missing, that system keeps its old look (by design). Note which one.
- [ ] [M] Medium (default, or Settings → Graphics → Medium): the system view looks as before. Planets' atmosphere rims, the ship marker → model handover at the same zoom, bloom the same.
- [ ] [M] Star close-up: zoom onto a sun until it fills about a fifth of the screen. The surface boils (granulation drifting), the limb is darker and redder, and coronal streamers turn slowly around it. Pull back and it fades smoothly back to the plain glowing ball, with no pop. On Low the plain ball stays at every zoom.
- [ ] [M] Binary system, plus the Inspector's star editor: retint or rescale a sun and the close-up surface follows. The streamers never reach the first planet's orbit.
- [ ] [M] Black-hole system: far out it is one warm ring glow. Zoom in and the full accretion disc cross-fades in (beaming still works), then up close a lensed glow with a moving swirl around the horizon (Medium and up). Hide the black hole with the Dev hide tool and nothing stays glowing.
- [ ] [M] Atmospheres: zoom slowly from system view to one planet. Small worlds show a glow ring that cross-fades into the lit shell at about 6 to 15 px, with no visible jump. On High/Ultra, close up, a soft inner haze and an orange sunset band along the day/night line. On Low, only the glow ring at every distance.
- [ ] [M] Unexplored system: the large gas-giant silhouette and any fogged world show NO atmosphere and no glow ring. Explore it, and on reveal the atmosphere appears normally.
- [ ] [M] Inspector Overview globe and the menu showcase planet: atmosphere unchanged (shell, no glow ring) at every preset.
- [ ] [M] Background: more, finer stars that twinkle (the game paused too), a soft galaxy band with a dark dust lane, nebula clouds. Pan: near stars, mid stars and nebula drift at different rates. Zoom out to the galaxy overview: the band eases back. Deep view: the band is gone and the distant galaxies stay bright.
- [ ] [M] Settings → Graphics → QUALITY: each preset button lights and the description changes. Show advanced settings: every slider has a readable value. Move one and the preset turns Custom. Click Medium and every slider snaps back. Close and reopen the window, then restart the game: the settings persist.
- [ ] [M] Background detail slider: release it and about half a second later the sky regenerates once (not on every tick of the drag). Shader detail to Full adds a faint near-layer gas veil.
- [ ] [M] MSAA 4x and render scale 0.6 visibly apply. Bloom off removes the glow. Stop play mode and check that `Assets/Settings/PC_RPAsset.asset` has NO git diff (originals restored on quit).
- [ ] [M] Particles 0.4 vs 2.0: visibly fewer/more sparks and chunks in a ship death (Ctrl+Shift+E fight).
- [ ] [M] Ultra vs Low on the tower with PerfOverlay on: `LodBand.Tick` and `SpaceBackground.LateUpdate` stay well under 0.3 ms. Low on a laptop iGPU stays playable.

## 21. Rings, belts and scale (sphere-surface stage 3, 2026-12-17 — docs/rings-and-scale.md)
- [ ] [A] Compiles with 0 errors next to `Systems/GraphicsQuality.cs` (the branch needs it; it was uncommitted in the main checkout).
- [ ] [A] New game: the console prints `[Rings] N ringed planet(s), M belt field(s) in the galaxy`. Over a few seeds, roughly 2/3 of gas giants carry a ring (see `node tools/ring-scale-check.mjs`).
- [ ] [A] Same galaxy seed twice: the same planets get the same rings (deterministic). Rolling rings never touches the shared random stream or any orbit (only the bigger giant discs can change a layout, see the next line).
- [ ] [A] `OrbitSafety.Validate` warnings are no more frequent than before (bigger giants: the port measured 0.079 vs 0.077 pushes per G system).
- [ ] [A+M] System view, a ringed giant: a flat banded annulus, lit on the sun side, the planet's shadow across the far side, a darker gap at each moon's orbit, no square shadow anywhere, no z-fighting with the planet. Look edge-on and from below (two-sided).
- [ ] [A+M] Variety in one galaxy: thin faint rings, Saturn-like rings with a Cassini-style gap, and at least one very wide dense ring. Ice giants (blue) have dark grey rings.
- [ ] [M] Fly the camera into a wide ring: the sheet dissolves into 3D rocks with no pop; rocks grow in at the edge of the window; the planet's dock lane (just above the surface) has no rocks but keeps its sheet.
- [ ] [A] Settings → graphics presets Low / Medium / High / Ultra while inside a ring: the dust count and the window change live; the PerfProbe section `DebrisRenderer.LateUpdate` stays under ~1 ms on Medium (record Low/Ultra too) and `DebrisRenderer.LastDrawn` stays under the cap (2,400 / 6,000 / 9,000 / 12,000).
- [ ] [A+M] A star asteroid belt: a faint dust band along the lane; up close, rocks that move WITH the belt's asteroids (no sliding).
- [ ] [A] Dev battle (Ctrl+Shift+E) at a planet with a wide ring: some laser / autocannon rounds stop on rocks (a glint on the stone, `RockField.BlockedPerSecond` > 0); missiles and torpedoes are never stopped. Record `BlockedPerSecond / BlocksPerSecond` (expect ~10–35% in dense debris).
- [ ] [A] Same battle: PerfProbe `RockField.Blocks` + `RockField.Nearest` together under ~0.5 ms/frame with 20 v 20 ships.
- [ ] [M] Pilots visibly weave round the big rocks instead of flying through them; nobody gets stuck circling a rock.
- [ ] [A] Mirror battle in a ring and away from rings (`BattleSim`): both still ~50/50 (cover is symmetric).
- [ ] [A] Save and load a game with rings: the same rings come back (style, size, tilt, colour). Load a save from BEFORE this branch: no rings, no errors, and a giant whose innermost moon now clips its bigger disc has its moons re-spaced (one `Validate` → `EnforceSystem` pass), nothing else moves.
- [ ] [A+M] Sizes: gas giants read clearly bigger than rocky worlds (an ice giant ~3.7 Earths across, the biggest ~5.8); moons small beside their planet. The camera dive, ZoomField wells and the click target still frame a giant properly (the lead's camera work — flag anything that now starts too close).
- [ ] [A] The gravity well (ZoomField) of a ringed planet contains its ring; neighbouring giants' wells do not overlap more than before.

## 22. Surface view on the globe (sphere-surface stages 1–2, 5–10, 2026-12-17 — docs/surface-view.md)
Tested by Claude in the Editor (new game → found capital → land): 0 console errors; ground, coasts and splits
draw correctly; capitol/farm blocks sit on their cells; lens and placement paths run. Still to play-test by hand:
1. Dive with the mouse wheel onto your homeworld: it glides down onto the globe (no 2D window). Wheel out far enough
   and you return to orbit smoothly, with orbit lines and clouds back.
2. Grid lines appear only when cells are big enough on screen; none on gas giants. Polar caps show hatching and
   refuse buildings ("too close to the pole").
3. WASD pans (slower when low), Q/E or middle-drag turns, N faces north; the view tilts toward the horizon low down.
4. Build tab: pick Farmland, drag-paint tiles on the glowing ground, release → queued (grey pad that grows). Pick a
   fixed building: green/red ghost follows the mouse, R rotates, click queues it. Right-click/Esc cancels.
5. Click a building → World tab shows it; Demolish works. Esc with nothing held → back to orbit. Tab hides the panel.
6. Lens tab: Terrain & height, Resources, Power, City limits each tint the globe; None clears.
7. Every old entry point (HUD "Surface", notices "Open <world>", founding, landing) arrives on the globe; World →
   "Classic panel" still opens the old window; the legacy switch makes every entry use it.
8. Night side: land on a colony on the dark side — still readable.
9. Old save: loads, terrain looks the same as before (types are saved; splits are derived).
10. HUD metal/minerals icon is a crystal cluster everywhere (stats strip, costs, map markers).

