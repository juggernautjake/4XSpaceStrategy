# Project Log — 4X Space Strategy

The running record of every objective, what was found in testing, and what has been completed.
Newest day on top. Status keys: ✅ done · 🔧 in progress · 📋 planned · ❓ needs a decision · ⚠️ found, not yet fixed.

Related docs: `MASTER-OUTLINE.md` and the gap audit in `dev-requests/planning/`, `CODEBASE_GUIDE.md` (how the code is organised).

---

## Roadmap — passes

Each pass ends the same way: compile in Unity → play-test every area it touched → screenshots and perf numbers recorded below → fixes → merge → Raptok build. One pass's findings feed the next. Tick items here as they land.

### Pass A — Build (2026-12-14, in flight)
- [ ] Combat FX: explosions by hull size and weapon class, damage looks by health, repair mechanic and visuals
- [ ] Race identity: per-race mechanics and tech audit, per-race palettes, HUD accents, weapon tints
- [ ] Designer: full parts catalogue, piece meshes, race shape variants, real rotation, true 3D in-game models
- [ ] Menu and genesis: title screen, creation cinematic, lit planets in system view, planet palettes, context music
- [ ] Perf: name the cause of the rare 270–1366 ms `Core.RivalFleets` spike; spread out the first thumbnail render
- [ ] UI: Research and Designer windows scale to the screen (readable at 720p and 1080p)

### Pass B — Verify and balance (after Pass A merges)
- [ ] Unity compile of all four branches merged together; 0 errors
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
| 11 | Explosion animations; ships look damaged; ships can be repaired | 🔧 | branch `combat-fx-2026-12-14` (agent) |
| 12 | Each race's techs and mechanics fit its vibe; race-specific visuals | 🔧 | branch `race-identity-2026-12-14` (agent) |
| 13 | Home menu, galaxy generation, planet generation look cool; music fits | 🔧 | branch `menu-genesis-2026-12-14` (agent) |
| 14 | Ship designer: lattice, every tech/part/hull/wing/gun/engine represented, race-varied visuals | 🔧 | branch `designer-pieces-2026-12-14` (agent) |
| 15 | Keep a complete log of objectives and completed work | ✅ | this file |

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

### Completed today (commits)
- a266235 — perf: the CoreSystemsTicker stall fix and per-step perf sections (from 12-13; verified)
- f1795aa — Outline pass 1 (perf tools, planet view tools, zoom resistance, sandbox, designer basics)
- 40ee789 — Outline pass 2 (range penalty, hull sizes, 3D lattice, city stock and freight)
- 7824f09 — designer compile fix from the first real Unity compile
- cc885a2 — the cached rival capitol-seat search, plus rival perf sections

### In flight (parallel worktrees; each merges after Claude compiles and play-tests it)
- `combat-fx-2026-12-14`: staged ship explosions, damage looks by health, coherent repair with visuals.
- `race-identity-2026-12-14`: race tech and mechanic audit and fixes, per-race palette, HUD accents, weapon tints.
- `designer-pieces-2026-12-14`: full parts catalogue (wings, plates, guns, engines…), real piece meshes, race shape variants, true 3D in-game models.
- `menu-genesis-2026-12-14`: title screen, galaxy-creation cinematic, planet look and generation, context-aware music.
- Combat balance and tech effects: Claude, using the battle simulator, after the fx branch lands.
