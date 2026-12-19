# Rival AI audit (2026-12-19)

Play-test (Editor, default new game: 5 systems, 5 AI empires, Normal sliders, five game years at 5x):

| Empire | Worlds | Pop | Ships |
|---|---|---|---|
| The Concord | 1 | 142 | 6 |
| Vurl Dominion | 0 | 0 | 0 |
| Ashen Legion | 0 | 0 | 0 |
| Free Traders | 2 | 355 | 5 |
| The Hollow Court | 1 | 60 | 3 |

There were 14 units in the galaxy. A frame took about 5 ms, so there was room for more activity.

## Root causes

1. **Homeless empires.** A rival never settles the player's home system, so a 5-system galaxy leaves 4
   systems for 5 rivals. `FactionAI.SeedHomeworlds` also required a world rated 40%+ for the rival's own
   race. A rival with no such world got nothing and stayed a profile with 0 worlds forever. The New Game
   default was 5 systems with every rival (5).
2. **No colonies.** `FactionAI.TryExpand` settled instantly, but only on planets (moons were never
   allowed) rated at the race's hardiness (25-50%) or better. A small galaxy often had none. When nothing
   qualified, the 30-90 day clock just reset, which is why the empires sat on one world for five years.
3. **A fixed, tiny garrison.** `RivalFleets` built 2 + 1 ship per world, capped at 8, one every 25 days.
   It built warships only: no colony ships, scouts or stations. Every ship stayed docked at a world.
   Economy and aggression did not change the fleet's size.
4. **One kind of war.** Only Enemy empires raided, only the player's nearest world, and with 1-2 ships
   kept home. Allies never struck back, and no rival world could change hands.

## What changed

### Every empire gets a home
- **New Game (`UI/GenerationMenu.cs`):** the systems slider defaults to `AIDifficulty.RecommendedSystems`,
  which is rivals + 3 (8 for 5 rivals). Raising the AI empire count grows the galaxy to that size.
  Shrinking the galaxy lowers the empire count to `MaxEmpiresFor` (systems − 1). The rival note under
  the sliders says how many systems the rivals want, warns about a tight galaxy, and names the floor.
- **Generation floor (`GameManager`):** at least `AIDifficulty.MinSystems` (rivals + 1). The quick
  start (`GenerateStartingSystem`) uses the recommended count.
- **Homes in tiers (`FactionAI.PlaceHome`):** the search tries each tier in turn:
  1. a 40%+ world in a free system;
  2. a 40%+ world anywhere;
  3. a world at the race's own hardiness in a free system;
  4. the best settleable world left.

  Only an empire that finds no settleable world at all is removed (`NewGame(galaxy, dropHomeless)`). The
  Sandbox keeps its races.
- **Old saves (`FactionAI.RepairHomeless`, called from `GameStateSerializer.Apply` after the fleet loads):**
  a rival with no world and no ship gets a home by the same tiers, or is removed cleanly. A rival that has
  ships but no worlds is a war remnant and is left alone.

### Rivals have a strategy (`Systems/RivalStrategy.cs`, new)
Each empire takes one decision pass every 3 game days. The passes are staggered, so at most one empire
thinks per frame; RivalAudit.Simulate lets them all think.

- **Budget:** build points per day = EconomyMult × (0.35 + 0.15 per world + 0.003 per pop). A hull costs
  its `buildTime` × the race's yard time and cost (`RaceMilitary`). An empire that wants nothing caps
  its budget at 120.
- **Colonies are real Colony Ships.** FactionAI's clock now runs every 200-330 days on Normal (it was 30-90
  days of instant settling) and calls `RivalStrategy.ColonyDue`. The strategy then builds a Colony Ship
  at the capital and flies it to `FactionAI.PickColonyTarget`, a world in a system the empire has charted,
  nearer systems first. On arrival the ship is spent and the world settled. A colony needs 30 people in
  the empire per world it already holds or is flying to. Expansionist races fly 2 colony ships at once,
  the others 1. A ship whose target is taken is re-tasked, and so is one still in flight after 720 days.
- **Colony targets:** sizable gas-giant moons now count (mass 0.3+, the same rule as the player's second
  start). When no world reaches the race's hardiness, the empire settles a marginal world down to
  AiHabFloor + 10 (30%), with a heavy score penalty.
- **Survey ships:** 1 per empire, or 2 for an expansionist empire or a galaxy of more than 8 systems.
  They chart the nearest uncharted system, then revisit charted systems at random. A survey ship goes
  home when its crew supply falls below 30%. Colony targets come from the charted set: the empire's own
  systems, the nearest 2-4 systems to each of them, and every system its scouts have visited.
- **Fleet:** wants (4 + 3 per world + pop/60) warships × `AIDifficulty.FleetSizeMult` (0.7 / 0.85 / 1 /
  1.2 / 1.4) × race doctrine ÷ hull cost, clamped to 3-48. The hull class comes from the old picker
  (`RivalFleets.PickWarship`: research, race hull habit, preferred role). The spending order is:
  1. 2 guards;
  2. a colony ship (it saves up for one);
  3. survey ships;
  4. warships up to the target;
  5. stations.
- **Stations:** a Battle Station over the capital after day 360, a Supply Station at the capital once the
  empire holds 3+ worlds, and a Battle Station over each colony of 40+ people after day 720. An empire
  holds at most 2 + worlds/2 stations.
- **Posture:** 40% of the free warships guard the capital (at least 2). When the fleet can spare them, each
  colony gets 1 guard. The rest patrol the empire's worlds in rotation, moving to the next world every
  20 days. When hostile warships enter one of the empire's systems, every patrol and every other guard
  turns out to that world. Posts are set through `RivalTactics.SetPost`, so each race still fights by its
  own doctrine, and ships low on supply still break off to resupply (`FleetSupply`).

### War (`Systems/RivalTactics.cs`)
- **Who raids:** Ally empires now raid the Enemy empires, the same two sides `CombatManager.AreHostile`
  already fights on. Neutral empires never start a fight. The raid grace, interval and chance are
  unchanged.
- **Target:** the band goes for the weaker neighbour. Every settled world of a hostile empire is scored by
  its distance + 40 × the power defending it.
- **Who goes:** a band takes only topped-up warships, never colony ships or scouts. A share always stays
  home: 1 − clamp(AttackShare × 1.6, 0.25, 0.8), which is 44% on Normal. The band's size scales with
  `AIDifficulty.AttackShare` (0 / 0.2 / 0.35 / 0.45 / 0.6), and Normal gives the old share. Against
  another empire's world, every race checks that the band outguns the defence by `RaidStrengthMargin`.
- **Conquest:** a band of 3+ ships that holds a rival world unopposed for 9 days takes it, by the same
  `Conquest.Conquer` that ground war uses. A player world still falls only through ground war.

## Expected numbers (Normal / Normal, 8 systems, five years)
These numbers are expected, not measured: the change was compiled offline and has not been played yet.
- **Worlds:** 3-6 per rival. The 200-330 day colony clock, the 30-people-per-world gate and flight times
  set the pace. A colony ship takes about 60 days to build, plus 60-125 days of sublight travel to
  another system.
- **Warships:** 10-25. A 4-world empire of 250 people wants about 20, × its race's doctrine (0.75-1.5).
- **Other ships:** 1-2 survey ships, 0-2 colony ships at any moment, and 1-3 stations after the first
  year.
- **Hard (High / High):** economy ×1.25 runs every clock faster and fleets come out ×1.2 larger, so
  expect roughly 5-8 worlds and 20-35 warships.
- **Galaxy:** around 100-150 units in the galaxy, against 14 before.

## How to check
- `RivalAudit.Report()` logs each empire:
  - its profile (race, temperament, economy and aggression);
  - worlds, pop and cities;
  - its ships by role and by class, and how many are raiding or need resupply;
  - its goal, budget, income, fleet target and charted systems;
  - its last 10 decisions (colony ships launched, colonies founded, systems charted, war-bands, worlds
    taken or lost).
- `RivalAudit.Simulate(1800)` fast-forwards the rivals by 1,800 days (five years) and returns the report.
  It runs the calendar, FactionResearch, FactionAI, RivalStrategy, war-bands and rival ship travel,
  using UnitManager's own travel step through reflection. It does not run combat, the player's economy or
  rival surface building. Run it on a fresh game in Dev Mode, because it changes the current game.
- **Real time:** `TimeControl.Set(TimeControl.Max)` runs at 5×, 5 game days a second, so five years
  takes about 6 minutes. Then call `RivalAudit.Report()`. The PerfOverlay line `Rival.Strategy` times the
  decision pass.
- **What to look for:**
  - no rival reads "not in this game" on default settings;
  - every rival has 1+ worlds on day 1;
  - colony ships and survey ships fly between systems;
  - warships move between worlds (patrols), not only docked;
  - the Vurl and Ashen bands hit the Concord as well as you;
  - `Rival.Strategy` stays well under 1 ms.
