# Raptok's answers and feedback, 2026-12-18 (part 2)

Answers to `notes/questions-and-ideas-2026-12-18.txt`, then play-test feedback (7:30 PM and 10:02 PM) and Jacob's notes.

## Answers

1. **FTL II–V:** keep them as big milestone upgrades, named as breakthroughs ("Breakthrough in FTL tech").
   The small 5–10% research buffs stay as they are.
2. **Species tech:** only your own species' tech, buildings and ship parts are available (Sandbox too). A
   species toggle (Sandbox/Dev) switches all available tech, buildings and ships to the newly picked species.
3. **Battles:** space battles first. Ground battles need more time to design.
4. **Fleet supply:** fleets cannot stay out forever; they return to resupply. Split into two parts, kept simple:
   - **Combat supply:** ammunition and repair materials. Ammo uses the most.
   - **Crew supply:** food, fuel and other crew needs.
5. **Models:** (not answered; Jacob asks for good, iconic city and utility models.)
6. **Co-op:** as soon as possible.

## Difficulty

- **Player start:** remove the several start-difficulty options; one start only. The starting world's
  habitability for your species *is* the difficulty level. Higher habitability gives higher resource output.
  (Population mechanics need work; this is the hook for it.)
- Today "Medium" often spawns a very habitable world with several mineral/fertility modifiers plus a habitable
  moon. **The second habitable world must not be the homeworld's own moon.** A cradle moon is only for sizable
  moons, such as those around a gas giant.
- **AI difficulty** is the game-creation difficulty: an **economy bonus** slider, an **aggression** slider and
  **how many AI empires** spawn.
  - The sliders don't make every AI behave that way; they guarantee a good portion do (diplomacy needs some
    calmer empires even on hard).
  - Middle of both sliders = Normal. Low = easier. One high and one low averages out. Show the resulting
    difficulty to the player.
  - Each slider has nodes (definite levels) and snaps to the nearest node while dragging.

## Ideas list

- Fleet behaviour button: do it. Graphics settings (clouds/particles follow quality): implement. Load time
  (lazy planet visuals): do it, as long as it looks good.

## Play-test feedback

- **Jitter:** lots of jitter at full zoom; the hover selection under the mouse jitters too. The surface view
  must be stable, even at high game speed. City placement and the selection squares feel finicky (Jacob).
  Cause found: planets are ~1 unit wide but ~2,500 units from the origin, and float precision there is
  ~0.00024 units, about 4% of the camera height at full zoom.
- **Wedge tiles:** placed badly. They should smooth biome transitions so a coastline or biome edge reads as one
  continuous line, not saw teeth.
- **Build panel:** bring back the 2D build-mode building buttons into the 3D surface panel. Picture = a coloured
  square until art exists. Slim info: what it is, what it makes, what it takes, build cost and labour. Use
  resource icons; `+`/`-` with green and red text for gains and costs.
- **Zoom:** zooming in on planets is not smooth; the cradle world still opens the 2D map when zooming in.
- **Planet income bar:** a second bar like the top-middle income, under it, shown only when zoomed in on a
  settled world: that world's resource generation. Clicking it drops down a list per city.
- **Tutorial:** rework the tutorial's building steps for the new surface view.
- **Power:** slim the power generation options. The most primitive (Combustion Plant etc.) belong to
  Pre-Space Age civilisations (AI empires that haven't reached space; may be added later).
- **Tech consolidation:** nuclear techs (fission, fusion, ...) unlock both surface buildings and ship
  components. Merge any duplicate unlocks of the same discovery.
- **Grid types:** a key (`` ` ``) toggles between the planet surface grid types, to compare them.
