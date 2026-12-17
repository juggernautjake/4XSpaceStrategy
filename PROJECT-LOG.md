# Project Log — 4X Space Strategy

The running record of every objective, what was found in testing, and what has been completed.
Newest day on top. Status keys: ✅ done · 🔧 in progress · 📋 planned · ❓ needs a decision · ⚠️ found, not yet fixed.

Related docs: `MASTER-OUTLINE.md` and the gap audit in `dev-requests/planning/`, `CODEBASE_GUIDE.md` (how the code is organised).

---

## Roadmap — passes

Each pass ends the same way: compile in Unity → play-test every area it touched → screenshots and perf numbers recorded below → fixes → merge → Raptok build. One pass's findings feed the next. Tick items here as they land.

### Pass A — Build (2026-12-14, in flight)
- [x] Combat FX: explosions by hull size and weapon class, damage looks by health, repair mechanic and visuals
- [x] Race identity: per-race mechanics and tech audit, per-race palettes, HUD accents, weapon tints
- [x] Designer: full parts catalogue, piece meshes, race shape variants, real rotation, true 3D in-game models
- [x] Menu and genesis: title screen, creation cinematic, lit planets in system view, planet palettes, context music
- [ ] Perf: name the cause of the rare 270–1366 ms `Core.RivalFleets` spike; spread out the first thumbnail render
- [ ] UI: Research and Designer windows scale to the screen (readable at 720p and 1080p)

### Pass B — Verify and balance (after Pass A merges)
- [x] Unity compile of all four branches merged together; 0 errors (verifying the last two merges)
- [ ] Screenshot every area for all 5 races, then compare before and after
- [ ] Battle matrix with `BattleSim`: mirror matches (should be about 50/50), each combat tech alone (should give a measurable edge), tech tier 1 vs 3, ship class against ship class (counters make sense), designed vs catalogue ships, at each hull size
- [ ] Make combat techs apply to every ship (standard ships, and already-built ships after research); fix the overwritten evasion; give W2 and D_WAR2 real effects or retire them
- [ ] Visual tech tiers: better lasers look better (width, colour, glow); shield tier shows in the bubble; armour tier shows on the hull
- [ ] Repair: time-to-repair in the field, at a station and at a shipyard feels right; damage visuals clear as health returns
- [ ] Perf soak: 30 min at x1 and 10 min at max speed, with one fight per minute; no frame over 100 ms after load

### Pass C — Depth and feel
- [ ] Combat feel: target priorities, focus fire, retreat and morale, rival vs rival wars (enemy factions currently never fight each other)
- [ ] Race identity 2: a unique building, ship trait and combat flavour per race; AI rivals play to their race
- [ ] Designer 2: station hulls, presets per race, symmetry tools, a design-validation checklist
- [ ] Generation 2: galaxy shapes (spiral, ring, clusters), rare system types, planet surface detail at close zoom
- [ ] Music 2: per-race motifs, discovery and battle-won stingers, ambience per system type
- [ ] Transport 2: upgrades and repairs carried by truck, interplanetary freight using real ships

### Pass D — Polish and onboarding
- [ ] Tutorial flow review with a fresh player (Raptok); tooltips everywhere; readable at 720p
- [ ] Save/load round-trip of every system added in A–C (old saves still load)
- [ ] Full perf pass on mid-range hardware settings; build a standalone player and test outside the Editor
- [ ] Answer the open design decisions (D2, D3, D8–D17) and build them

---

## 2026-12-17

### Sphere surface, LOD and realistic scale (spec docs/sphere-surface-spec.md) — 🔧 most stages built
- ✅ Stages 1–2: the spherical grid (polar caps, split cells) and terrain from 3D sphere noise. Biome shares are within about 2 points of the old generator.
- ✅ Stages 5–8: dive from orbit onto the globe. The surface camera pans, turns, tilts and leaves. The grid and terrain are drawn on the globe, with a left-docked tools panel (Build / Lens / World / Terraform). Every old entry point now opens the globe.
- ✅ Stage 9: placeholder 3D blocks for buildings and queued jobs, plus a single lens picker. 🔧 Real models are still to come.
- ✅ Stage 10: Minerals icon is now a crystal cluster. The old 2D window stays behind a switch (decision 23).
- ✅ Stages 4 and 12: LOD bands and Low/Medium/High/Ultra/Custom graphics, from a parallel pass (docs/lod-and-graphics.md, TEST-PLAN §20).
- ✅ Stage 3: rings, belts, combat debris and bigger gas giants, from a parallel pass (docs/rings-and-scale.md, TEST-PLAN §21). ❓ Gas giants are now 1.7× wider, which reverses an earlier request to undo the 1.5× change. It is one constant, `MassRules.GasGiantDiameterScale`.
- ⚠️ Found and fixed in testing: the generated globe mesh was inside-out close up, and the surface shader's URP/Lit fallback caused keyword asserts. After both fixes a clean run showed 0 console errors.
- 📋 Still open: stage 11 (vehicles and animations), terrain relief, ring shadows on planets, and a moon check. Hand play-test lists are in TEST-PLAN §20–22.

## 2026-12-14

### Objectives (from Jacob, in the order asked)

| # | Objective | Status | Where / notes |
|---|-----------|--------|---------------|
| 1 | Fix the periodic lag in the perf logs (CoreSystemsTicker 0.5–1.8 s stalls) | ✅ | a266235 (12-13); confirmed in the agent play-test below |
| 2 | Build what the Master Outline describes (pass 1) | ✅ | branch `outline-pass1-2026-12-14` (f1795aa) |
| 3 | Outline pass 2: build-outside-limits penalty, outline hull sizes, 3D lattice designer, real road/truck transport | ✅ built, 🔧 testing | branch `outline-pass2-2026-12-14` |
| 4 | Questions + test instructions for Raptok (Discord-sized) | ✅ | `dev-requests/planning/raptok-*-2026-12-14.txt` (commit hash in them needs updating) |
| 5 | Install Unity so Claude can play-test the game itself | ✅ | Unity 6000.2.7f2 + Unity CLI + Pipeline package (local only) |
| 6 | Find and fix errors while playing | 🔧 | 0 console errors so far across 7 new games; see Test findings |
| 7 | Keep finding ways to test and optimise performance | 🔧 | live profiling found the rival-world stall (fixed, cc885a2) |
| 8 | Review graphics in game for all races | 🔧 | 25 screenshots (5 races × 5 views) in `Screenshots/` (local) |
| 9 | Review the tech trees; make them look really good | 🔧 | data audit clean; window too small at 720p (⚠️) |
| 10 | Simulate battles at different tech levels; outcomes, lasers and animations make sense; techs really affect battles, with visuals | 🔧 | battle simulator `AgentScripts/BattleSim.cs`; combat map findings below |
| 11 | Explosion animations; ships look damaged; ships can be repaired | ✅ | merged (58f9311); verified in close-ups at 1080p |
| 12 | Each race's techs and mechanics fit its vibe; race-specific visuals | ✅ | merged (4201b15) |
| 13 | Home menu, galaxy generation, planet generation look cool; music fits | ✅ | merged (ea14352, 62f512d); genesis film draw-order fix 1e721a2 |
| 14 | Ship designer: lattice, every tech/part/hull/wing/gun/engine represented, race-varied visuals | ✅ | merged (e868f28); showcase captured for all races |
| 15 | Keep a complete log of objectives and completed work | ✅ | this file |
| 16 | Plan multiple passes for more testing and improvement | ✅ | Roadmap above |
| 17 | A complete testing list | ✅ | `TEST-PLAN.md` |
| 18 | Push everything so Raptok can pull (GitHub Desktop) | ✅ | main fast-forwarded to 1cd03fe; old main tagged `before-pass2-2026-12-14`; instructions in `dev-requests/planning/raptok-test-instructions-2026-12-14.txt` |
| 19 | Enemy tactics vary by race (stealthy, tactical, brash, aggressive, defensive); flight patterns and fighting styles; tied to their techs and development | 🔧 | `RaceDoctrine.cs`, `RivalTactics.cs` (Claude); see "Race doctrines" below |
| 20 | Resources matter differently per race; how that shapes play style, development and the UI | ✅ built, 🔧 play-test | merged `race-resources-2026-12-14`; see "Race resources" below |
| 21 | Index 2.0 resource multipliers (Master Outline §7: index numbers for resources when building) | ✅ built, 🔧 compile + play-test | branch `index2-2026-12-14`; see "Index 2.0" below |
| 22 | "Please make sure that roads and interstates and stuff get built automatically." | ✅ built, 🔧 compile + play-test | branch `auto-roads-2026-12-14`; see "Auto-roads" below |
| 23 | Flight pathing and patterns from where each ship's thrusters are; realistic but sci-fi battles where a real pilot seems to fly each ship | ✅ built, 🔧 play-test | branch `flight-model-2026-12-14`; see "Flight model" below |
| 24 | Races better at different things (pilots, durability, cheap numbers) with overall balance | ✅ built, 🔧 play-test | `Data/RaceMilitary.cs`; see "Race military" below |
| 25 | More fights between races and ship kinds; mixed fleets; how fighters, frigates and cruisers behave | ✅ sims run | `AgentScripts/RaceSim.cs` (local); see "Race military" below |
| 26 | Keep making the ship editor intuitive and robust; price each part; per-class build limits | ✅ built, 🔧 hand-test | merged `worktree-agent-a15009b78ba1a633c`; see TEST-PLAN "Ship designer: class limits" |
| 27 | Habitable zones per race and star; planet types by conditions (no ice or ocean worlds by the sun without a special reason) | ✅ built, 15/15 EditMode tests, probe clean | merged `worktree-agent-a3ba807da3636bea9`; `docs/habitable-zones.md`; AgentScripts/HabZoneProbe.cs (local): 0 misplaced worlds in Terran/Cryithn/Pyrothian games, homes 100% in zone |
| 28 | Perf log (second play-test): Rival.BuildSearch spikes of 80-1000 ms, Rival.Garrison 40-54 ms | ✅ fixed and measured | Causes: (1) a rival world's first bake of each index map (farm, mine, solar...) ran inside its build search, 36-580 ms per world, on every new colony; now baked a 1.5 ms slice per frame ahead of time (`SurfaceIndex.BakeStep`, `RivalFleets.WarmIndexes`), sliced = whole bake on 24/24 grids. (2) A city across the map's east-west seam searched the whole map; the limits box now wraps (`CapitalRange.LimitsBounds`), 0 mismatches vs a full-map reference. (3) Types that found no ground were searched again every cycle; now remembered until limits change. (4) `FindSpot` judges each cell once. 5x play: no build-search spike; rivals still develop. Garrison: the first ship of each class per race loads its model (~20-25 ms), then ~1 ms; left as is. |

### Ship designer: parts browser, info cards, Controls panel (branch `designer-browser-2026-12-14`)
Jacob: "make the editor for ships more intuitive and easier to use ... things more easily findable and categorized ... read about the different parts easily and understand quickly what they do."
- ✅ **Parts browser** (left, `ShipDesignerWindow.Browser.cs`): a search box (name, category, what it does, plain words like "shield", "missile", "power", "engine", a race; Esc clears it, and the same Esc no longer closes the window); Sort (Default / Name / Power / Cost / Size); Collapse all; Show locked; category chips with available/total counts. ★ Favourites and Recent at the top (remembered between games). Each category is collapsible with an icon and counts; locked parts sit behind "Show locked (N)" and each says the research it needs. Each row: art, name, race tag, a one-line purpose ("+120 shield, regen 6/day") and chips for power, cost and mass.
- ✅ **Part info card** (`ShipDesignerWindow.InfoCard.cs`): hover a part in the list (or rest on a placed piece in the build view) for a card: what it does in plain words (its blurb + a paragraph per category and weapon family), a stats table with green/red differences against your current brush, footprint (power, mass, interior, cost, upkeep, control), firing arc, placement rules, synergies (the adjacency bonuses the game already has, plus a line for the synergy pass), and the unlocking tech. Pin keeps it open, X closes it; "More details" has the old full tooltip.
- ✅ **Help decluttered** (`ShipDesignerWindow.HelpPanel.cs`): the two walls of help text on the build view are gone. A one-line hint under the view now changes with what you are doing (for example "Click to paint Laser here", "Can't paint here: ...", or "Ctrl+click picks it up"). "? Controls" opens a panel with every key and rule grouped as Build, Camera, Mirror and Pieces, plus the current tool's full text and the old summary line. Nothing was dropped. The camera code was not touched.
- ✅ **Stats column** (`ShipDesignerWindow.StatsPanel.cs`): a warnings box at the top (Problems + performance warnings, tinted red / amber / green), then collapsible Overview, Defence, Offence, Mobility, Logistics & roles and Performance sections with a summary on each header, an empty Synergies slot for the synergy pass, and "Selected & hovered" with a button that pins your brush's card. Every number that was there before is still there.
- ✅ **Design list** (`ShipDesignerWindow.Sections.cs`): a search box, one header row per section ("▼ MILITARY (3)" + "+ New"), foldable sections, and 26-px rows with each design's thumbnail.
- 📋 **To check in Unity:** it compiles (written without the Editor); the layout at 1920x1080 and 1280x720, full screen and windowed; the ★ glyph renders (if not, swap it for "*"); Esc in the search box clears it without closing the designer; the build-view card doesn't get in the way while painting (it can be switched off in Controls).

### Auto-roads (objective 21, branch `auto-roads-2026-12-14`)
- ✅ **New `AutoRoads.cs`** (Systems): every settled world with a city (player's and rivals') plans and lays its own roads. City links: Prim's MST over the road networks, one multi-source Dijkstra per link (A* with a zero heuristic) on the tile grid, x wrapping; per-tile costs: road 0.05, queued road 0.1, planned 0, open ground by terrain (plains 1 … mountains 6, lava 8); water, molten rock, every building and site, and "no road" tiles are impassable — nothing is ever bulldozed. Spurs (≤ 12 new tiles) to production buildings outside the city limits. Interstates: once SO_INTERSTATE is researched, the busiest freight pairs (CityFreight shipments tallied) or else the capital spines are upgraded, demolish-and-rebuild through the queue.
- ✅ **Same pipeline as the toolbox:** `SurfaceBuildQueue.EnqueueFixed` (cost, Labor, time, ghosts, freight). Paced at 1.5 tiles/world/day, at most 2 auto jobs per world queue, and only while the empire keeps a reserve (150 metal / 80 energy / 150 food) — `DesignBalance.autoRoad*`, two Sandbox sliders. Rivals ForcePlace theirs at the same pace (abstract economy); their roads no longer count against RivalFleets.Develop's building cap. Sylvans route through living ground (cheaper) and avoid dead ground.
- ✅ **Player control:** "AR" toolbox button per world (slot 6, `PlanetViewAutoRoads.cs`), faint dotted ghost of the planned route (blue dots: planned interstate upgrades); Settings → Gameplay "Auto-build roads" default (PlayerPrefs). A road the player bulldozes, or an auto job they cancel, is remembered and never rebuilt. Saved in `CoreSystemsDTO.autoRoads` (optional; old saves load with the default).
- ⚠️ **Known:** CityLogistics' network test does not treat the map's wrap seam as adjacent (CityFreight's routing does), so a link that crosses the seam speeds freight but doesn't count for the road build-speed / specialisation bonuses. Each auto tile, like a painted one, raises a merged "Road complete" toast. An interstate upgrade breaks its link for the few days that tile is under construction.
- 🔧 Not compiled yet (Editor busy in another session). Probe: `AgentScripts/AutoRoadsProbe.cs` (local, not committed).

### Race resources (objective 20, branch `race-resources-2026-12-14`)
- ✅ **Design:** nine resource families (wet, icy, volcanic, living soil, arid, bare rock, metal crust, crystal, rare elements). Each race values some and dislikes others: Terrans wet ground and rare elements; Aquarii wet and icy ground (not arid or volcanic); Pyrothians volcanic ground and metal crust (not ice or wet); Cryithn ice, crystal and bare rock (not volcanic); Sylvans living soil (not rock, arid or volcanic). Full table and play-style notes in CODEBASE_GUIDE "Race resources".
- ✅ **Economy:** a building's output now depends on the terrain under it for its race (for example +20% for a Pyrothian plant on a lava field, −15% on a glacier; capped at ±35%). Ores in a race's families cost less research to study, and ores outside them cost more. Each race's resource tech (Water Reclamation, Pelagic Colonisation, Vent Mining, Burrow Cities, Root Networks) raises the race's ground bonuses by half.
- ✅ **AI:** rival races now prefer worlds rich in what they value, when picking both homeworlds and colonies.
- ✅ **Shown in game:** the tile hover, index legend, index buttons, Survey line, placement preview, building card, Inspector "Resources" line (Prized / Good fit / Ordinary / Poor fit / Hostile ground), ore cards, species codex and the New Game species tooltip.
- 📋 **To check in Unity:** it compiles; numbers feel right with all 5 races; the Inspector line and tile hover read well at 720p. Rivals should spread toward their own kinds of world.
- ❓ **Decision for Jacob:** ore seams on tiles are still switched off (`OreGenerator.Enabled = false`). Turning them back on would let a seam of a prized ore boost the mine on top of it.

### Index 2.0 resource multipliers (objective 21, branch `index2-2026-12-14`)
- ✅ **Multipliers:** every ground index (Mineral, Geothermal, Fertile, Weather, Solar, Hydro) now gives a building ×0.75 to ×1.25 in steps of 0.05, and ×1.00 is the building's base output. The tile scores and the world generation behind them are unchanged; the score from the index's floor up to 100 maps straight onto ×0.75–×1.25. A building averages its footprint first, then rounds to the nearest 0.05.
- ✅ **Balance:** ×1.00 produces what a building on middle-of-the-range ground made before (85% of the listed rate for mines, 60% for solar, 70% for everything else), so the average economy is unchanged. The best and worst ground are now closer together: the old 40%–100% spread is now 53%–88% for most indexes, mines go 64%–106% and solar 45%–75%. One tuning setting, `index2YieldScale` (1 = today), plus `index2BestSpot` (×1.15), in DesignBalance.
- ✅ **Absent indexes:** a world with no plates, no water, no biosphere, too little air or too dim a sun has that index ABSENT. Its toggle is not shown, the build card says "Geothermal is absent on this world: no plates and no hotspots" and the building cannot be placed there, and a building already standing on a lost index produces 0.
- ✅ **Overlay:** each tile's number is now "×1.15": white at ×1.00, greener above, yellow → orange → red below, with the index's symbol to its left and several indexes stacked. The map's colour bands are the 11 multiplier steps, and the legend is labelled .75 … 1.25. The nested toggles (Natural Resources: Geothermal / Solar / Wind; Surface Ecology: Water / Fertility) were already in, and now use the same "exists" test.
- ✅ **Placing a building:** the preview shows "Mineral ×1.15 (best spot)" and, on a separate line, the race's ground ("Race ground +12% for Pyrothians"), then the two multiplied. Its output figures include both. While a building is held, its best spots (×1.15+) glow and are ringed green.
- ✅ **Terraforming:** standing buildings are re-checked against the changed ground (on the index invalidation, or when air, biosphere, tidal lock or world modifiers change; at most once every 3 s per world, one world per frame). The old "efficiency frozen at placement" rule is gone.
- ✅ **Tectonic plates:** a separate toggle at the bottom of the index bar. Each plate gets its own faint tint, and each boundary is coloured red (pressure), blue (rift) or violet (shear), brighter where it works harder. Push arrows are shown, and the tile hover gives pressure and shear %. It uses the existing TectonicsMap plates, which already feed the Geothermal index (high-pressure and high-shear boundaries are its hot ground).
- ✅ **Saves:** the save format is unchanged. `PlacedBuilding.efficiency` still stores the footprint's average score, and the multiplier is worked out from it when read, so old saves load and produce at Index 2.0 rates.
- 📋 **To check in Unity:** it compiles; the ×1.15 numbers fit their tiles (the size gate went up to 36 px tiles); the green best-spot rings are visible but don't overwhelm the map; the plates view on a world with plates and on a moon; terraforming a world with buildings changes their ×.

### Decisions Jacob made today
- D6: the designer becomes a true 3D lattice.
- D1: building outside the city limits is allowed. Output drops 20% per tile and the drop grows the further out you go: 80 / 50 / 10 / 0% at 1–4 tiles.
- D7: use the outline hull sizes (Destroyer 8, Cruiser 18, Battleship 30, Dreadnought 42, Titan 60).
- D4/D5: resources physically move between cities by road and truck; transport techs speed it up.
- Still open: D2 (power node range 3 vs 4), D3 (storage numbers), D8–D17. Also: should buildings outside the limits keep power from powered neighbours?

### Test findings (Claude playing the game through the Unity CLI)
Setup: the Editor is driven by `AgentScripts/PlayTest.cs` (start a game as any species, found the capital, open views, read state), `AgentScripts/BattleSim.cs` (staged fights), and `AgentScripts/TechAudit.cs` / `GlyphAudit.cs` (tech data checks). Screenshots go to `Screenshots/`. These folders are kept out of git (`.git/info/exclude`).

- ✅ **Compile:** the first real Unity compile of pass 2 found one error (CS0165 in the designer's `RecomputeAxis`), fixed in 7824f09. After that, 0 errors and 0 warnings.
- ✅ **New games:** started 7 new games (all 5 species). Galaxy generation takes about 20 s, choosing a world and founding the capital work, and the console showed **0 errors**.
- ✅ **Old lag fixed:** 5 minutes at x1 showed no repeat of the 0.5–1.8 s stalls.
- ✅ **New stall found and fixed:** a rival world with no room for a capitol re-ran a 52 ms whole-map search every cycle, causing a steady 53 ms hitch. The failed search is now cached (cc885a2).
- ⚠️ **Rarer spikes:** `Core.RivalFleets` occasionally spikes to 270–1366 ms. New perf sections (`Rival.SeatSearch` / `BuildSearch` / `Garrison`) will show which part.
- ⚠️ **Thumbnails:** the first ship-thumbnail render takes about 2.7 s, once per session (`Thumb.Render`).
- ✅ **Tech tree data:** 228 live techs, max depth 7. No missing or deprecated prerequisites, cycles, level inversions, duplicate names, missing descriptions or techs without an effect. Icons are spread across about 60 glyphs, each fitting its tech family.
- ⚠️ **Window size:** the Research and Ship Designer windows open as small boxes at 1280×720, and their text is unreadable.
- ⚠️ **System view:** planets render as grey wireframe-grid bubbles, even the surveyed home world.
- ⚠️ **Home menu:** the sidebar is seven plain coloured bars, and the backdrop is the last game's system with a giant planet half covering it.
- ⚠️ **Galaxy creation:** planets form as flat unshaded cyan discs, and the HUD bar overlaps the "Generating the universe" title.
- ⚠️ **Music:** one song plays through the menu, galaxy creation and gameplay. Nothing changes with context.
- ⚠️ **Races look the same:** the default Corvette has identical pastel blocks for every race.
- ⚠️ **Combat (code map):**
  - Most combat techs only affect custom-designed ships. Shield techs never change a fight between standard ships, whose shield is a flat 30% of the hull.
  - An already-built designed ship doesn't pick up new weapon or armour research until it is refitted.
  - The evasion value from `DesignDefence` is overwritten, so it never applies.
  - Two enemy factions never fight each other.
  - W2 and D_WAR2 have no effect at all.
  - No combat tech changes how weapons or shields look.

- ⚠️→🔧 **Battle sims (BattleSim), before any fix:**
  - A 6 v 6 Frigate mirror match was **unfinished after 150 s**: 3 of 12 ships dead, about 50% hull lost on each side.
  - Cause: armour was subtracted flat from every round, and rapid-fire mounts carry only 1–6 damage a round. Pulse lasers, beam lasers and autocannons hit the 10% minimum against **every** target, fighters included. A pulse laser put 0.4 a round through anything.
  - Effects: fighters can't hurt anything, lasers (a starting weapon) are useless, and laser research changes nothing. Only railguns, torpedoes and plasma mattered.
  - **Fix (uncommitted, under test):** armour now removes a share, `armour / (armour + 16 × penetration)` (`CombatManager.ArmouredDamage`). The design's own evasion is no longer overwritten.
- 📋 **Complete test list:** written in `TEST-PLAN.md` (19 sections, every system). Each item is tagged [A] automated by Claude, [M] manual, or [A+M].

- ✅ **After the armour fix (fresh game, no techs):**
  - Fights finish in 25–90 s.
  - Class matchups make sense:
    - 3 Cruisers beat 6 Frigates (no losses).
    - 1 Dreadnought beats 12 Fighters but loses to 3 Cruisers.
    - 6 FighterIII crush 6 Fighters.
    - 2 Carriers beat 4 Frigates.
    - 1 Battle Station beats 5 Frigates.
    - 6 v 9 Frigates: the bigger side wins clearly.
  - Techs on the player's side now visibly win the mirror: armour +20% → 4 of 6 survive; kinetic, reactor and laser upgrades stacked → 3 of 6 survive.
  - Laser I/II alone moved the result only slightly (the enemy finishes at 12 hp instead of 204). That's still a small effect, to revisit in Pass B.
- ✅ **"The enemy always wins the mirror" was a test artifact.** With the player's ships spawned first the enemy won 3/3; with the enemy's spawned first the player won 3/3. Concord vs Vurl split 2–1. Whoever is spawned second gets a positional edge.
  - ⚠️ Arrival order shouldn't decide a fight this completely; investigate in Pass B.
- ✅ **Merged and compiled with 0 errors:** race identity, combat FX, menu and genesis, designer pieces.
- ✅ **Title screen, New Game wizard, genesis reveal card and title music** verified in game (`Screenshots/v2-*`).
- ✅ **Close-up ships are detailed race-styled 3D models.** Explosions and debris show (`Screenshots/v3-*`).
- ✅ **Gravity-well grid** kept faint close in (77fa0b3). It had become a bright cyan cage over every close-up.
- ✅ **Genesis film now actually shows** (1e721a2). It wasn't faint; it was never drawn on screen at all. The dust, corona and glow meshes were sorted as if 1400 units away, so the sky's own transparent layers painted over them. Verified at 1080p: a pink-white stellar nursery collapses into a disc, then into the system.
- ✅ **Close-ups are clean** (1e721a2):
  - The gravity-well grid fades out once the camera is inside the well.
  - Orbit, owner and habitable-zone rings are capped at about 5 px, instead of ballooning into ribbons.
- ✅ **Damage looks:** a ship at 15% shows scorched, breached plating with glowing hull damage (Pyrothian, Cryithn and Sylvan checked).
- ✅ **Repair works on its own:** damaged ships at a claimed world climbed from 15% to 26% over a few in-game days.
- ✅ **Test harness:** the Game view now renders at a real 1920×1080 (`PlayModeWindow.SetCustomRenderingResolution`). The earlier "1.2× stretched" captures were a 1100×506 Game view scaled to 16:9, not a game bug.
- 🔧 **Notifications** stacked 5 cards down the centre of the screen. Now a right-side column of up to 3, with repeated kills merged into a ×N card (7e8c235).
- 🔧 **Silent gap after genesis:** gameplay music now starts straight away (75ed3eb).
- ⚠️ **Open:**
  - The repair welding/drone effects weren't caught in a capture yet: ships idle at a claimed world repair slowly, with no visible weld. Check at a drydock.
  - The Research and Ship Designer windows are a fixed ~1070×480 even at 1080p; text is readable but the 3D lattice view is small. They should scale with the screen.

### Completed today (commits)
- a266235 — perf: the CoreSystemsTicker stall fix and per-step perf sections (from 12-13; verified)
- f1795aa — Outline pass 1 (perf tools, planet view tools, zoom resistance, sandbox, designer basics)
- 40ee789 — Outline pass 2 (range penalty, hull sizes, 3D lattice, city stock and freight)
- 7824f09 — designer compile fix from the first real Unity compile
- cc885a2 — the cached rival capitol-seat search, plus rival perf sections
- 8ce0fce — armour as a share (`ArmouredDamage`); design evasion no longer overwritten; PROJECT-LOG and TEST-PLAN
- 85102cd, 1a49110 — race identity: RaceWays economy per race, SY_CHLORO, RacePalette, race stations, HUD accent, species window
- 589054e, 4cad2bc — combat FX: staged deaths by hull size, hits by weapon family, repair rules (drydock 15%, station 8%, owned world 4%, claimed space 1.5%/day; none in combat; drydock costs metal), repair visuals
- 3273806 … 469756c, 158e7a1, 7e8c235, 75ed3eb — title screen, wizard, genesis film, planet look and palettes, music contexts, notifications
- d3db832 … ea61b24 — designer pieces: full palette in 9 categories, 8 new structure and wing pieces, plate shapes, a mesh per piece, race shape language, real rotation, true-3D models
- 77fa0b3 — gravity-well grid faint close in
- 1e721a2 — genesis film draw order; grid fades inside the well; ring width ceiling
- Merges: 4201b15, 58f9311, ea14352, e868f28, 62f512d
- hull-shapes-2026-12-14 — designer mirror: true reflections. `ShipDesignPart.rot` bit 4 (16) = the piece is reflected across its keel plane; `ShipPieces.MirrorRot` is exact for every piece (forward/up reflected, flag toggled per plane; the old Z rule was also wrong for pieces turned to port/starboard); keel-symmetric pieces drop the flag (`MirrorPieceRot`); `ShipPieceKit.RotOf` / `Stamp` draw a flagged piece mirrored with its faces outward. Old saves unchanged (rot 0..15 means what it did).
- hull-shapes-2026-12-14 — hull shapes: 25 new plate shapes (21..45: quarter, panel, truss, low / long 1:2 slopes, steep 2:1 pair, hip, valley, 1:2 hips and valleys, bevel / bevel corner / bevel tip, curved slope, round corner, round valley, dome, cylinder, cone, angled plate, pyramid, prow) in one geometry source (`Data/ShipShapes.cs`) sharing edge profiles so neighbours meet flush (checked offline: a box bevelled with slope+corner, bevel+bevel tip or curved slope+dome has 0 mismatched faces; every shape mirrors to its exact reflection under X / Y / Z without the flag). `rot` gains ROLL (bits 5-6) so all 24 orientations exist. The piece mesher draws every shape with coverage-based face culling, smooth normals on curves and the race's form language; shaped armour now costs / weighs / holds hull by volume and armours by volume × (1 + a modest 5-15% slope bonus, capped at a cube). Designer: grouped icon palette with tooltips, auto-orient (K), [ / ] shape, Alt+R roll, "Bevel edges". Compiled clean against the project's assemblies with Unity's Roslyn outside the Editor; geometry, mirror, bevel and mesh tests run with dotnet.
- hull-shapes-2026-12-14 — designer: rotate any part in 24 orientations, roll, flip; surface-aware placement. Every system (not spinal) now carries a rot: its fitting stands on the face its up points out of, rolled and flipped (ShipPieceKit MountOf / FrameOf / MinorFitting; a rolled drive turns its nozzle). Keys R yaw, Shift+R pitch, Alt+R roll, M flip; tool-row Roll / Flip / Upright; orientation gizmo on the preview; status line names the face, facing, roll and flip. With auto-orient on, an upright system brush stands a new system on the hull's open face (ShipShapes.MountDir: open top first, else along neighbouring slopes' cut faces and away from the mass); a side-wall gun fires out of its wall. Limit: firing arcs stay horizontal. Unturned systems (all old designs) are unchanged.

### Race doctrines — how each race makes war (objective 19)

| Race | Doctrine | Stance (and what techs change) | Targets | Withdraws | Raids | Research lean | Fleet | Flight look |
|---|---|---|---|---|---|---|---|---|
| Terrans | Combined Arms | ENGAGE at 75% of reach | most dangerous; strong focus fire (sharper with Sensors II / Fleet Doctrine) | 35% | sometimes, only when stronger | sensors, PD, shields, fleet, railguns, hulls | balanced | standard 2:3 wander |
| Aquarii | The Shoal | ENCIRCLE from every side (CHARGE until hangars/broods/swarm) | weakest, spread fire | never | often | missiles, swarm, hangars, torpedoes, drives, AQ_ | ×1.5 garrison (+broods), small hulls | wide circles, swimming bob |
| Pyrothians | The Forge-Host | CHARGE to 35% of reach (drives chase further) | biggest hull | 10% (lower with Thermal Carapace) | very often, regardless of odds | armour, plasma, torpedoes, warheads, drives, PY_ | biggest hulls | short, hard, jagged shudder |
| Cryithn | The Long Watch | KITE at 95% of reach with long guns; AMBUSH (hold fire until close; much closer with cloaks) before | most dangerous, focus | 50% | rarely, only when stronger | sensors, lasers, railgun/gauss, cloaking, shields, CR_ | ×0.75 garrison, big hulls | slow figure-eight glide |
| Sylvans | The Rooted Grove | HOLD at their worlds; meet only what attacks their post | nearest | 30% (lower with Grown Hulls) | almost never | shields, PD, hangars, society, SY_ | ×1.25 garrison, carriers | small slow sway, with a lift |

- Flight looks keep radius × rate (and the pattern's peak speed) equal, so evasion is the same for every race; only the shape differs.
- **Raids:** factions at war, from day 120. A war-band of 50–70% of the ready garrison sails for the player's nearest world. The player gets a Danger notice naming the race and its doctrine. The band goes home when the world changes hands or after 12 quiet days there.
- **Mirror-bias fix that came with it:** coordinated fire for every ship (`CombatManager.DefaultFocus`). Each ship leans toward what its side is already shooting, so parking geometry no longer decides which side focuses.

### Race military (objectives 24-25, 2026-12-15)
Jacob: "Maybe a race has really good pilots, but their ships are not as durable ... some have relatively cheap building costs and can produce more ships, but their pilots aren't as good ... there needs to be overall balance."
- ✅ `Data/RaceMilitary.cs`: one sheet per race (hull, armour, shields, firepower, gunnery cone, evasion cone, speed, veterancy, ship cost, build time), applied once each: Unit.EffectiveHealth / Armor / Speed / AddExperience, Shields.MaxFor, CombatManager.ResolveHit (firepower) and FireOne (cone x shooter gunnery x target evasion), SpeciesCosts.For (CostKind.Ship), UnitManager ship orders (build time), RivalFleets (garrison size / cost, build clock / build time). Species codex shows a Military line.
  - Terrans **Ace Crews**: sharp gunners, hard to hit, faster veterans; -12% hull, -10% armour, +10% cost.
  - Aquarii **The Shoal**: -22% cost, -25% build time, +15% speed; thin (-15% hull/armour), -8% firepower, loose aim.
  - Pyrothians **Living Anvils**: +30% hull, +25% armour; clumsy gunners, easy to hit, -15% speed, +10% cost, +20% build time.
  - Cryithn **Ancient Gunners**: +5% firepower, sharp gunners (cone x0.88), +50% veterancy; -5% hull, -10% speed, +15% cost, +30% build time.
  - Sylvans **Grown Fleets**: +15% shields; -15% firepower, loose aim, -10% speed, +15% build time.
- Tuning (equal-budget 8-frigate round robins, every pairing both ways round to cancel side bias, RivalTactics off): pass 1 Sylvans won 8/8 and Cryithn lost 8/8; pass 2 (Cryithn +20% firepower) Cryithn won 8/8 by ~50%; pass 3 still 8/8 by 20-35% (sharp gunnery is worth most to unguided long guns); pass 4 within noise for 3 races, Pyrothians -12 / Cryithn +10 per fight; pass 5 showed a harness flaw — whole-ship rounding let a +5% Pyrothian price buy 8 frigates instead of 7 and swing them from last to first — so pass 6 uses exact budgets (a fractional last hull, its health the leftover share): Pyrothians +183, Terrans +151, Aquarii +36, Sylvans -119, Cryithn -251 over 8 fights each; single fights swing ~+-25, so the final sheet averages passes 4 and 6 (Cryithn hull back to -5%). Lessons: firepower and cost are strong levers, gunnery is weak except for slug-throwers, hit rates sit at 60-70%.
- Class sims (Terran v Terran, equal cost): 12 fighters beat 5 frigates in 32 s (frigates try to kite, fighters out-turn them on strafing runs); 2 cruisers beat 5 frigates, 12 fighters, and a 6/2/1 mixed fleet; a 6 fighter / 2 frigate / 1 cruiser mix beat 7 frigates but lost to 17 fighters and to 3 cruisers. **Cruisers are too strong per cost** — open item.
- Behaviour by class: fighters fly attack runs (strafe ~45-55%, come about ~25-35%, extend ~15%) at 7-8 u/s and engage from 10-20 u; frigates mostly hold "engage" at 4-8 u (a race whose standard frigate is gun-forward and agile, e.g. Pyrothian/Aquarii, flies attack runs instead); cruisers sit and engage at 4-7 u at ~1-3 u/s, and kite when a swarm of fighters comes in. With doctrines on, Pyrothians and Aquarii spread fire across classes; Terran frigates and cruisers focus cruisers first.

### Flight model (objective 23, branch `flight-model-2026-12-14`)
- ✅ **Handling from the drives** (`ShipHandling.cs`): each design's thruster tiles are read for where they push from and which way. From that come the main thrust, retro, side-slip, lift and yaw each way, how much the hull crabs when its drives sit off the centre line, and an RCS score. The result is cached per design. Catalogue ships get a middling profile. The speed and turn numbers still come from `ShipPerformance`, so the designer's figures do not change.
- ✅ **A pilot in every warship in a fight** (`CombatFlight.cs`): Newtonian-style flight (velocity, inertia, turn rate that takes time to build, thrust only along the drives), with speed caps and damping to keep it readable. Manoeuvres: attack run (approach with afterburner, strafing pass, extend, then flip or loop round), broadside orbit, spinal standoff, kiting, engage, hold and rotate armour, lurk (ambush), evade, formation and transit. A jink and evasive breaks go on top; both work better with good RCS. Choices come from where the guns point (firing arcs), the hull's handling and the race.
- ✅ **Race flying:** Terrans keep formation and fight broadsides in line astern. Aquarii swirl through in swarm passes. Pyrothians make head-on ram runs. Cryithn glide slowly into a long-range standoff with their engines cold. Sylvans hold their ground and turn fresh armour toward the enemy.
- ✅ **One position for everyone** (`CombatSpace.cs`): `CombatSpace.PosOf(u)` is what combat, RivalTactics and SquadronAI now measure with. The pilot's position, else the drawn hull, else a spot in the ship's own anchorage.
- ✅ **Bugs fixed:** (1) Terran Engage stalled at 26–30 apart. Stand-off is now a share of the *effective* reach (where half the firepower can fire) and never more than 90% of it, and pilots close on anything shooting at them. (2) The Cryithn ambush never held fire. It measured from the sim marker, which put both fleets 0 apart. It now uses real positions and stays sprung once sprung, an ambusher lying dark is hard to spot, and its quarry is not told the fight has started. (3) `UnitPos` gave one point for every ship docked at a world. Combat now uses `CombatSpace.PosOf`.
- ✅ **Looks:** the hull banks into turns and the nose leads them. Engine glow follows the real burn (no glow floor in combat). A brief afterburner fires on attack-run entry. RCS puffs show on the side that fires. Dev Mode Inspector shows a "Flight" line with the current manoeuvre and the hull's handling.
- ✅ **Compiles** against the project's references with Unity's own Roslyn: 0 errors. Not yet run in Unity.
- ❌→🔧 **First Unity play-test failed (coordinator, on a719f96), so the change was taken out of main. Fixes on the branch:**
  - **Handling read all zeros** apart from main thrust, on every standard design. Standard layouts carry only aft drives, and the parts catalogue has no RCS block. Profiles now add three things every hull steers with: attitude jets (a 0.24–0.07 share of the main drive, from corvette down to titan), gimballed mains (lever arm aft of the centre of mass) and differential thrust (drives spread across the beam). Checked offline against all 14 standard designs: RCS ranges from 0.79 (fighter) to 0.32 (titan).
  - **Positions gap was 0:** `PosOf` took any transform, including a model or token made that frame, which sits on the world's centre. Now it uses only a hull the renderer has placed (`UnitModelRenderer.TryPlacedCentre`), else the anchorage spot.
  - **Fights stalled or never started:** pilots only took over once a gun was already in range, so fleets docked around a big world could orbit out of reach for ever. A contact scan every 0.5 s (a coarse grid, no new O(n²)) now has warships that can see a hostile within reach × 1.3 fly to meet it. Concealed ambushers are seen only close in. RivalTactics no longer moves the marker of a ship its pilot is fighting (the two layers were working against each other). HOLD steps out to bring its guns into reach. An ambusher whose quarry stays out of the trap stalks slowly toward it.
  - **Damage fell about 10x in the mirror match:** pilots are now guns-first. With the target in reach the nose stays on the guns' bearing and the ship moves only on its jets. Engage and Broadside hold a range band with a slow drift. Attack runs are only for agile hulls (agility ≥ 0.6), and the extend stays inside reach. The jink radius is back to the old weave's (0.75). Dispersion is charged only for the jink and breaks plus 20% of the rest, since a steady course is led anyway.
  - **Round 2 (Unity, 351e395):** handling, positions and damage gaps were fixed, but the mirror match hit only 15%. The cause was range. Pilots held at 0.7 × *effective* reach, and a catalogue frigate's effective reach is its missiles' 40. At 28 units its pulse lasers (24) and autocannons (18), half its firepower, were out of range, and at 17 a pulse laser hits about half the time. Fix: `CombatSpace.AccurateRange` is the furthest range where the loadout's attack-weighted hit chance, P = min(1, (atan(hitRadius/d) / cone)²), is still 75%. Every stand-off is capped there and Engage holds a tighter band (0.7–1.05 × range). Offline values: Frigate 12 (was 28), Fighter 13.5, Cruiser 10, Carrier 13, Dreadnought 19. `FlightSim.Mirror` / `Gunnery` print the cone by cause (base, range, jink, motion) and predicted against actual hit rate. `AllDoctrines` takes a species list and a per-fight cap. The Ambush test starts the player 2× the ambushers' reach out (30–58) in open space, and ambushers stalk from up to 62.
  - **Tune pass (branch `flight-tune-2026-12-14`, from 13e5f24):** round 2 passed, but the mirror's shots averaged 16–17 out against an accurate range of 12 (predicted 48%, actual 38%), so fights ran past 150 s. Changes:
    - Evasive breaks are rarer (chance 0.15 + 0.3 × rcs), shorter (0.45–0.9 s), slower (0.6 × top) and further apart (every 5–8 s). A hull outside its band breaks inward.
    - Pilots keep guns-first facing only within 1.2 × the accurate range. Beyond it they close at full speed.
    - The tether always allows reaching the band (it used 0.6 × effective reach, which pinned frigates 20+ out when a fight drifted off its station).
    - Piloted ships' target choice is penalised 1.5 per unit beyond 1.1 × accurate range, so focus fire no longer drags the fleet onto a target up to 40 away.
    - The gunnery log now reports the share of shots fired from inside the band.
  - **Even-mirror fix (branch `flight-even-2026-12-15`):** the tuned mirror was won 6 of 6 times by the player, who also fired 7–36% more shots and hit about 5 points more. Cause: `PilotStyle` gave races real edges in a fight, and in the mirror the two sides fly different races (the player's own race against the rival's). The edges were speed (×0.8–1.15), jink amplitude and break chance (×0.5–1.2), and control gain (1.4–2.8). The jink normalisation also ignored its along-the-line and vertical weights. Now every race flies at the hull's own speed, with one control gain (2.2) and equal break chance; race jink style changes the shape only, at the same peak speed. Race still shows in manoeuvre choice, orbit and pass direction, wing discipline, jink shape and engine glow. Offline model over 20 seeds: Terran vs Sylvan styles won 14–5 before, race-neutral 11–9 after; mean fight length unchanged (~108 s). FlightSim.Mirror now prints both sides' flight races and the rival's targeting habit.
  - Dev inspector and FlightSim now show why each manoeuvre was picked. The test hook `RaceDoctrine.ForceStance` (null in play) lets the Ambush test force the stance.
- 📋 **To check in Unity:** `AgentScripts/FlightSim.cs` in the worktree (not committed): `Positions`, `Handling`, `Doctrine` for species 0–4 (no stretch over 15 s without damage), and `Ambush` (Cryithn hold fire while the player closes, then spring). Then the `BattleSim` mirror matrix, because crossing speeds and evasion have changed. Also check perf with `CombatFlight.Fly` in the slow-frame log.

### In flight (parallel worktrees; each merges after Claude compiles and play-tests it)
- `combat-fx-2026-12-14`: staged ship explosions, damage looks by health, coherent repair with visuals.
- `race-identity-2026-12-14`: race tech and mechanic audit and fixes, per-race palette, HUD accents, weapon tints.
- `designer-pieces-2026-12-14`: full parts catalogue (wings, plates, guns, engines…), real piece meshes, race shape variants, true 3D in-game models.
- `menu-genesis-2026-12-14`: title screen, galaxy-creation cinematic, planet look and generation, context-aware music.
- Combat balance and tech effects: Claude, using the battle simulator, after the fx branch lands.
- `ship-synergy-2026-12-14`: how ship components work together, per race (below). Built and checked with an offline Roslyn compile of every runtime script (0 errors, 0 warnings in the new code); not yet compiled or played in the Unity Editor.

### Ship synergy (branch `ship-synergy-2026-12-14`)
Jacob: "really work on the mechanics and visuals of how different ship components work together and synergize … think about how this would work from race to race."
- ✅ **Rule book** `Assets/Scripts/Data/ShipSynergy.cs`. Rules read where blocks are placed: touching, in line, spread out, on the hull surface or buried, against armour, on the keel. Each rule has a name, a one-line description, an exact condition, a small effect and a cap.
  - **Generic bonuses:** Armour-braced blocks, Targeting cluster, Clear view, Shield lattice *or* Shield focus (coverage vs strength), Balanced drives, Manoeuvring jets, Ordnance store, Flight-deck support, Keel-aligned and Charged spinal, Braced mount. ShipLayout's Reactor feed, Shield tap and Fire control now appear in the same list, with links.
  - **Warnings:** Reactor exposed, Volatile ordnance, Bridge exposed (these raise the chance of a core strike, up to 20%), Buried sensor, Spinal off the keel.
  - **Race rules** (scaled ×1.12 per own civ tech, up to ×1.36):
    - Terran: Standard pattern, Redundant power.
    - Aquarii: Brood cluster, Living tissue, Shoal darting.
    - Pyrothian: Forge heart, Heat vents.
    - Cryithn: Long gun line, Cold reactors, Lens triangulation.
    - Sylvan: Root network, Heartwood.
- ✅ **Wired into the real numbers:**
  - `ShipDesignStats.Of` evaluates the rules once per call and applies them to each gun's damage, fire rate, accuracy and range (so Damage/Day and the built-ship snapshot include them), and to shields, regen, evasion, armour, sensors, self-repair, strike-craft re-grow and turning.
  - In combat: core strikes (`CombatManager.ResolveHit`, ×1.5 hull damage), braced blocks are knocked out last (`ShipDamage.Pick`), magazines and capacitor (`Magazines`).
- ✅ **Rivals and catalogue ships:** a catalogue warship flies its race's standard design for its hull (`RaceDesigns.Generate`), generated once per race and class and re-evaluated when research changes. It gets that design's attack and defence (capped at +12% and +10%), core-strike chance, magazine and capacitor. `RivalFleets` builds this when it lays a ship down (perf section `Rival.SynergyWarm`).
- ✅ **Visuals:**
  - Designer: a "Synergies" section in Performance (race line, bonuses, race rules, warnings, core-strike chance, a "why" tooltip on every line); the hovered piece's synergies (and "Braced"); glowing links and markers in the 3D build view (green bonus, race glow, red warning).
  - In game, on generated hulls: race-coloured power conduits from reactor to wired guns and to shield emitters, a shield web, an Aquarii brood line. Built once with the model; they breathe and hide under 40 px.
- ⚠️ **To verify in Unity:** compile in the Editor; check the build-view links are readable; check conduits sit on the hull for both generators (flat hull-shell and lattice pieces); run the BattleSim matrix with synergy on vs off; check the first-time generation cost of race standard designs (`Rival.SynergyWarm`).
