# Galaxy scale: can 4xspacegame have hundreds of star systems?

*Written 2026-12-13 in answer to: "Is it possible in this engine to have hundreds of star systems in galaxy shapes (Disc, Spiral Arms, etc.)? If not, what would make it possible?"*

## Short answer

**Yes, Unity can do it.** Large Unity 4X games ship with hundreds to a thousand systems. **The game cannot do it yet, and the engine is not what stops it.** Three things in the game's own design stop it:

1. **Every world's surface is generated at new-game time.** Every planet and moon gets its full tile grid up front. Each tile is a `TerrainTile` class object, so it is a separate heap allocation of about 50–60 bytes, and the elevation, climate and ore passes run per tile. That cost grows with the number of worlds, not the number the player looks at.
2. **Every system is instantiated as GameObjects.** Stars, planets, moons, rings, belt rocks, orbit lines, detection rings and grid lines are all built at once (`SystemVisualizer.AddSystem`). With hundreds of systems that is tens of thousands of GameObjects and Renderers, and orbit motion is computed for all of them every frame.
3. **The simulation ticks everything every frame.** Colonies, AI factions, fleets, surface traffic and power grids are all updated at full detail wherever they are.

`GalaxyGenerator.ClampSystems` currently caps a game at **12 systems** (default 5) for exactly these reasons.

## Galaxy shapes: done

The New Game menu now has a **Shape** button: Disc (the original layout), Spiral Arms, Elliptical and Ring. Each shape is a layout function that places N systems with a minimum spacing, and the outer radius grows with √N, so the shapes already work at any count. The limit is the per-system cost above, not the layout.

## What would make hundreds of systems possible, in priority order

| # | Change | What it buys | Size |
|---|---|---|---|
| 1 | **Generate surfaces lazily.** Keep only the seed and summary numbers (type, habitability, temperature, majority terrain, ore totals) until a world is surveyed or opened. The surface is already "NOT SAVED — rebuilt from the body's seed on load", so the design is ready for this. | New-game time and memory become roughly flat in system count. This is the biggest win. | Large: every reader of `surface` must cope with null or force generation. |
| 2 | **Turn `TerrainTile` into a struct array** (or parallel arrays: `byte type`, `byte ground`, `half elevation`, …). | About 5–10× less memory per surface, no GC pressure, Burst-able. | Medium–large. |
| 3 | **Instantiate only the focused system**, plus a cheap galaxy-map icon (GPU-instanced quads, one draw call) for every other one. Build a system's GameObjects when the player zooms in and pool them when they leave. | GameObject count becomes flat; per-frame orbit work only for what is on screen. | Medium. `GalaxyLOD` already does part of this. |
| 4 | **Simulation LOD.** Systems with nothing of the player's tick every N frames, staggered so 1/N of them run each frame. Fleets out of sight move on an abstract route (position = f(time)) instead of being stepped. AI factions think in turn-sized steps, not per frame. | CPU per frame becomes flat in system count. | Medium. |
| 5 | **Jobs + Burst for terrain generation**: elevation, climate and ore per tile. | Surveying a world or opening a surface takes a frame or two, not a stall. | Medium. Needs #2 first. |
| 6 | Raise `ClampSystems` in steps (24 → 60 → 150 → 300), measuring with the new performance overlay at each step. | Confidence, not guesswork. | Small, per step. |

A realistic path is **#3 + #4 + #6 to about 40–60 systems**, then **#1 + #2 + #5 for hundreds**.

## Monthly earnings: would it help?

**No, not by itself.** Moving the economy from per-frame to a monthly tick does not reduce the total work. It moves all of it into one frame per month, which turns a smooth cost into a visible hitch, and the hitch grows with the galaxy. The tool that scales is **staggered ticking**: each colony updates on its own slot every N frames, with the elapsed time passed in, so the totals are identical and the cost is spread evenly. That is #4 above.

A monthly *statement* (a "this month you earned X" summary) is a good UI idea on its own, and it can be built from the per-frame numbers.

## Making the loading screen more interesting (suggestions)

- **A galaxy mini-map filling in** at the bottom corner as the background systems are generated: a dot per system in the chosen shape.
- **Facts about the forming star**, using the real data being generated, e.g. "Mirfak-6 — K-type, 0.8 solar masses, 4.1 billion years". The caption already names the stages.
- **Species and lore tips** that rotate every few seconds: the cradle species' traits, a line of history.
- **Named beats**: "First planet: a gas giant, 2.3 Jupiter masses."
- **A skippable "Press Esc to skip"** prompt; skipping already exists.

## Late-game performance plan

1. **Measure first.** Turn on the new Performance overlay (Settings). It shows game speed, frame time and the biggest per-system costs, and writes a `[Perf]` line to the log every 10 s. Take readings at 1×, 5× and max speed on a late save.
2. Fix the biggest costs it reports, which are likely colony ticks, AI factions, surface traffic and building animation, using staggering (#4) and caching before anything else.
3. Animations: keep them, but switch them off for surfaces that are not on screen and for buildings far from the camera. Only remove them if the overlay shows them as a real cost.
4. Then lazy surfaces (#1), which also shrinks save and load time.
