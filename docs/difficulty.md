# Difficulty: one start, rival sliders (2026-12-18b)

From Raptok's answers of 2026-12-18 (part 2), "Difficulty" section:

- One player start. The starting world's habitability for your species *is* the difficulty, and higher
  habitability gives higher resource output.
- The second habitable world must not be the homeworld's own moon. A habitable moon is only allowed for
  sizable moons, such as those around a gas giant.
- AI difficulty is set at game creation with an **Economy** slider, an **Aggression** slider and the number
  of AI empires. The sliders guarantee that a good portion of empires behave that way, not all of them. Both
  sliders in the middle is Normal, and one high plus one low averages out. The resulting difficulty is shown.
  Each slider has nodes and snaps to them.

## The New Game window

    WHO YOU ARE                  | IDENTITY AND START                | PREVIEW
    faction name                 | colours & mark                    | species card
    species (5)                  | starting weapon | starting FTL    | galaxy sketch
    START                        | RIVALS        Resulting: Normal   |
      Starting world habitability|   Economy     [.|.|:|.|.]         |
      [Harsh|Marginal|Good|Par.] |   Aggression  [.|.|:|.|.]         |
      note: difficulty, output   |   AI empires  [1 .. 5]            |
    GALAXY                       |   note                            |

Every slider snaps to its nodes while it is dragged (`Slider.wholeNumbers`). A tick is drawn at each node, and
the middle (Normal) tick is brighter. The readout names the level ("High"), not a number. The footer summary
reads, for example, "Terrans · 85% start · 5 rivals, Normal · ...".

## The start (`GameConfig`, `GalaxyGenerator.ForceHomeWorld`)

| Level | Habitability | Difficulty | Output (`HabitabilityYield`) |
|---|---|---|---|
| Paradise | 100% | Easy | ×1.15 |
| Good (default) | 85% | Normal | ×1.00 |
| Marginal | 70% | Hard | ×0.90 |
| Harsh | 55% | Very Hard | ×0.80 |

- The cradle is still physically built for the species. Its rating is **set** to the chosen level and locked
  (`habitabilityLocked`). Before this change it was `max(real, floor)`, so Easy and Medium came out almost
  the same.
- **Production hook:** `Data/HabitabilityYield.cs`, a piecewise-linear curve through the table above.
  Since the population pass (docs/population.md) it is the output of a **staffed** building on any inhabited
  world: `Workforce.OutputMult` blends from automated (×0.6) to this curve by how staffed the world is, and
  `SurfaceOutput.Run` / `SurfaceOutput.Energy` (Systems/Industry.cs) multiply every job building's metal,
  water, research, energy and Industry by it. Buildings with no jobs (housing, storage, relays, roads) ignore
  it. A Normal start is fully staffed, so it still opens at ×1.00. The Inspector's Habitability line and the
  planet panel show "· output ×1.15".
- Starting stock, research speed, starting research and cradle deposits are fixed at the old Medium values
  (`GameConfig` constants).
- **Second option:** 50% of starts on every level (`GameConfig.SecondOptionChance`). It is rated 5–15 points
  below the cradle and never below 45%, so it is never the better start. It is either another planet in the
  species' zone or a **sizable gas-giant moon** (`GalaxyGenerator.IsSizableStartMoon`: parent is a gas giant,
  mass ≥ 0.3, never a moon of the cradle). The old last resort, the cradle's own largest moon, is gone.
  Moons of rocky worlds are also excluded. If neither kind of world exists, there is no second option.

## Rivals (`Systems/AIDifficulty.cs`)

Five nodes per axis, stored as levels −2..+2:

| | Very Low | Low | Normal | High | Very High | Used in |
|---|---|---|---|---|---|---|
| Economy ×  | 0.55 | 0.75 | 1 | 1.25 | 1.5 | FactionResearch income, FactionAI growth and colonisation pace, RivalFleets ship building and world development |
| Raid grace × | 2.0 | 1.5 | 1 | 0.75 | 0.5 | RivalTactics (120-day opening) |
| Raid interval × | 1.8 | 1.4 | 1 | 0.8 | 0.6 | RivalTactics |
| Raid chance × | 0.35 | 0.6 | 1 | 1.25 | 1.5 | RivalTactics (race raidDrive × this) |
| Raid strength margin | 1.8 | 1.5 | 1.3 | 1.15 | 1.0 | RivalTactics (cautious races) |
| Garrison × (average of both) | 0.6 | 0.75 | 1 | 1.3 | 1.6 | Ground/Garrison |
| Fleet size × (2026-12-19) | 0.7 | 0.85 | 1 | 1.2 | 1.4 | RivalStrategy (warships wanted) |
| Attack share (2026-12-19) | 0 | 0.2 | 0.35 | 0.45 | 0.6 | RivalTactics (war-band size, ships kept home) |

- **Resulting difficulty** = the average of the two sliders: Very Easy, Easy, Normal, Hard, Very Hard, or
  "Between X and Y" for a half step. High economy with Low aggression reads Normal.
- **Per empire:** each rival's `FactionAI.Profile` has its own `economyLevel` and `aggressionLevel`, and every
  effect is read per faction. `AIDifficulty.Mix` deals the levels: ⌈60%⌉ of the empires (3 of 5, 3 of 4,
  2 of 3) take exactly the chosen pair. The rest get −1..+1 on each axis, never the chosen pair, so even on
  Very Hard some empires are calmer. The deal is deterministic from the galaxy seed and uses its own
  `System.Random`, so the generation stream is untouched.
- **Galaxy room (2026-12-19, docs/rival-ai.md):** every rival needs a system of its own beside the player's.
  The wizard defaults to rivals + 3 systems and couples the two sliders; generation enforces rivals + 1.
- **Empire count** (1..5, default all): `AIDifficulty.PickEmpires` picks which of the fixed roster spawn, by
  seed. One empire at war with the player is always included. A faction without a profile is skipped by
  every rival system.
- **A Normal level is exactly the old game** (every multiplier is 1, and the raid chance is the race's own
  drive). On default settings, though, only 3 of the 5 empires are Normal/Normal. The other two vary by one
  step, which is the point of the mix.
- **Dev Mode:** the System Summary's civ line adds "[Dev] Economy High · Aggression Low" for each rival
  (`FactionAI.Describe`).

## Saves

- New fields: `SaveGame.startHabitability`, `aiSliders`, `aiEconomy`, `aiAggression`, `aiEmpires`, plus
  `FactionAIDTO.economyLevel`, `aggressionLevel` and `difficultySet`.
- **Older saves:** `difficulty` 0/1/2 maps to a 100/85/70 start level. The cradle keeps the rating it was
  saved with, and its output multiplier follows that rating. The old rival dial (Easy/Normal/Hard/Brutal)
  becomes Low/Normal/High/Very High on **both** sliders and for **every** empire. These nodes carry the old
  multipliers, so an old game plays as it did. The empire count is "all".
- The legacy `difficulty` and `aiDifficulty` ints are still written, so an older build can read a new save.

## Checking it

- `DifficultyAudit.Report(seed)` (Systems/DifficultyAudit.cs) logs:
  - the profile mix for seven settings × 1–5 empires × 25 seeds: the exact share, range and determinism;
  - the PickEmpires rules;
  - the resulting label and the legacy mapping;
  - six home systems at each start level, with the second option forced on. It counts homeworld-moon second
    worlds (must be 0), undersized or non-giant moon options, options rated above the cradle, and cradles
    not at the dial.

  Run it from the main menu, because it resets the name registry.
- EditMode `WorldConsistencyTests.EveryDifficultyStartsInTheZone` now sweeps the four start levels and
  asserts the new second-option rules.
