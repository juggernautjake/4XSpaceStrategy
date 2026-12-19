# Population: people, workers and growth (2026-12-18b)

From Raptok's answers of 2026-12-18 (part 2), "Difficulty": *"Higher habitability gives higher resource
output. Population mechanics need work; this is the hook for it."*

Every number below lives in **`Systems/PopulationRules.cs`**. One population unit is 100,000 people
(`Population.PerUnit`), and one game second is one day.

## What already existed

The game already had most of the parts:

- `Population` (birth rate, starting populations, formatting).
- `Carrying` (three ceilings: land, housing and food, plus starvation).
- `Satisfaction` (multiplies births and can stop them).
- `CityGrowth` (settlements appear and grow as the population rises).
- `WaterSupply` (thirst).
- `SurfaceLabor` (construction crews: the "Labor" on build cards).

This pass adds what was missing and puts the numbers in one place:

- a workforce that staffs buildings;
- habitability output on every inhabited world;
- the full set of ways a world loses people;
- migration;
- per-city population;
- the growth arrow and tooltip;
- shared rules for rival empires;
- save migration;
- an audit.

## The model in one screen

**People.** `CelestialBody.population` is in units. A world grows toward its **ceiling**, which is the
smallest of three limits (`Carrying.Limit`):

- **Land:** surface size × how livable the world is.
- **Housing:** cities, habitats, city blocks and the seat.
- **Food:** farms, plus subsistence.

**Births per day** (`Population.BirthRate`) multiply these factors, so any one of them can stop growth:

| Factor | Range | Source |
|---|---|---|
| housing growth | sum of buildings' growth | `Population.Infrastructure` (capitol 1.4, farm 1.8, city block 1.7, habitat 1.2 … × siting) |
| satisfaction | 0 below 25%, ×0.25 .. ×1.6 | `Satisfaction.GrowthMultiplier` (amenities) |
| habitability | ×0.2 at 45% .. ×1.4 at 100% | `HabGrowthMin/Max` |
| food surplus | 0 when exactly fed, ×1 at a 35% surplus | `FoodRatioForFullGrowth` |
| room | (1 − pop/ceiling)^0.65 | `CrowdingExponent` |
| fertility, research | ×0.7 .. ×1.45; tech | species stat; `TechEffects.PopGrowthMult` |
| scale | 0.02 | `GrowthScale` |

No births happen in these cases:

- the world is at or below 45% habitability;
- it is starving or thirsty;
- satisfaction is under 25%;
- it was bombarded in the last 3 days.

**Losses per day** (`Population.DeclineParts`) are added together:

| Loss | Rate | When |
|---|---|---|
| starvation | pop × shortfall × 0.004 | food below need (`Carrying.StarvationRate`) |
| thirst | `WaterSupply.DehydrationRate` | a long drought (Terrans) |
| bombardment | pop × 0.003 | struck in the last 3 days (`PlanetHealth.DaysSinceHit`); the strikes themselves also kill people (`PlanetHealth.DamageSurface`) |
| hostile world | pop × 0.01 | habitability fell below 45% (terraforming undone, a world conquered from another race) |
| overcrowding | excess × 0.02 | more people than the ceiling (housing destroyed, land shrank) |

`ColonyManager.TickColony` adds births and subtracts losses in one fractional carry (`popAccum`, now
saved).

## Workforce (`Systems/Workforce.cs`)

This is separate from construction **Labor** (`SurfaceLabor`). Construction Labor is the crews a build ties
up while it goes up. The workforce is the people who run a building once it stands.

- **Workers** = population × **0.7**.
- **Jobs** = per building, jobs per tile × tiles.

| Class | Jobs / tile |
|---|---|
| Farm | 0.35 |
| Mine, Deep Core Mine, Refinery | 0.4 |
| Factory, Magma Forge | 0.7 |
| Labs, Research Centre, science buildings | 0.7 |
| Fission, Fusion | 0.7 |
| Combustion, Steam, Geothermal | 0.4 |
| Solar, Wind, Hydro, Tidal, Sun Grove | 0.15 |
| Desalination, Hydro Pump | 0.2 |
| anything else that makes metal / energy / water / research | 0.4 |
| housing, seats, storage, roads, relays, support buildings, shipyards | 0: **automated** |

- **Farms are staffed first.** The rest of the workforce fills every other job. Staffing is one share per
  tier on a world (farms %, other %), so it is one figure to read rather than a puzzle. Staffing farms first
  also stops a famine from shrinking the workforce that grows the food.
- **Output** = Lerp(**automated ×0.6**, staffed yield, staffed share).
  - Staffed yield is `HabitabilityYield`: ×0.80 at 55% or below, ×1.00 at 85%, ×1.15 at 100%. It is never
    below automated.
  - Farms use ×1 instead of the habitability yield, because habitability already shapes food through
    subsistence and the Fertile index.
- **Where it applies:** in `SurfaceOutput.Run` and `SurfaceOutput.Energy`, so the economy tick, the world's
  books, the income bar and Industry all agree. Farm food uses it in `Carrying.FarmFood`.
- **Outposts are not crushed.**
  - A building with no jobs always runs at ×1.
  - A job building with nobody to staff it runs automated at ×0.6. It never runs at the barren rock's
    near-0% habitability.
  - `HabitabilityYield.AppliesTo` now covers every settled world with people, plus the locked starting
    worlds.

## Colonisation and migration

- **Homeworld:** about 10 units (one million people) × fertility and longevity (`Population.HomeStart`).
  Terrans start at 11.
- **Colony ship:** 2 × fertility + 0.1 × world size (`Population.ColonyStart`), about 4 units for Terrans
  on a size-16 world. Rival colonies now use the same rule; they started at 6–16 units before.
- **Migration** (`Systems/Migration.cs`): within each empire, people move toward the most appealing world
  that has room.
  - **Player appeal:** habitability 40%, satisfaction 30%, food 15% and room 15%. It is 0 while the world is
    bombarded, starving or hostile.
  - **Rival appeal:** habitability for their race 60% and room 40%.
  - **Flow** = source population × 0.004 × appeal gap per day. People only move when the gap is at least
    0.2. A source keeps at least 3 units.
  - Whole units move, with a fractional carry per route, so no one is created or lost.

## Cities

`Population.OfCity` shares a world's people across its cities (`CityLogistics`). Each city's share comes
from the housing in its district: its own seat, plus the habitats and blocks nearest to it. This is derived,
never stored.

## Rival empires (`FactionAI.GrowWorlds`)

Rival worlds have no farms or housing to read, so they keep the abstract ceiling (`CapacityFor`). Their
growth goes through `PopulationRules.AiGrowthPerDay`:

- the same logistic + crawl as before, scaled by habitability for their race;
- no births and people fleeing while bombarded;
- hostile-world and overcrowding losses;
- migration between their worlds.

On a quiet world the numbers are the same as before, so their economy (`FactionResearch` income
1 + pop/50, `RivalFleets` development 3 + pop/15) is unchanged.

## Showing it

- **Planet income bar** (`UI/PlanetIncomeBar.cs`): `[people] 2.3M ▲ +12K/day` after the world's name.
- **Hovering the bar** shows `Population.Explain`:
  - people of ceiling, and which ceiling binds;
  - every birth factor with its value;
  - every loss;
  - migration;
  - workforce and staffing.
- **The drop-down** shows each city's share of the people and a workforce line.
- **Inspector, Society tab** (`UI/InspectorBodyTabs.cs`):
  - People with the growth arrow;
  - a Workforce line;
  - the full explanation under the satisfaction breakdown.
- **Planet panel** (`UI/PlanetUI.cs`): Population (of ceiling, arrow) and Workforce on your inhabited
  worlds.
- **Build cards** (`UI/BuildCardInfo.cs`): "[people] 40K staff" among the running costs.

## Saves

- `BodyDTO.popAccum` saves the fractional carry. An older save reads 0, which is harmless.
- `CoreSystemsDTO.popVersion` is 0 in older saves. On load, `CoreSystems.MigratePopulation` gives every
  settled, owned world that has no people a starting population (`Population.DeriveStart`):
  - **player worlds:** half their housing, at least a colony's beachhead, at most their ceiling;
  - **rival worlds:** 6 + 20 per extra city.

  Worlds that already have people keep them.
- Staffing, migration rates and per-city population are derived, never stored.

## Balance (PopulationAudit)

Run `PopulationAudit.Report(days = 720)` from Sandbox → TEST → "Population audit (console)", or call it
directly. It simulates a model world and lists your live worlds.

The model world is size 16 with 85% siting and 70 satisfaction, for a Terran empire at tech level 1. It
starts with a seat, a 3-tile farm, a 4-tile mine, a 2-tile lab, a 4-tile geothermal plant and a 3-tile
factory. It adds 2 tiles of housing at day 60 and at day 180, and housing, a farm and a mine at day 365.

| Start | Hab | Day 0 | Day 30 | Day 90 | Day 720 | Staffed output | Output at day 0 |
|---|---|---|---|---|---|---|---|
| Colony | 55% | 4 | 5.2 | 8.3 | 51 (land) | ×0.80 | ×0.65 (26% staffed) |
| Colony | 70% | 4 | 6.1 | 11.3 | 78 | ×0.90 | ×0.68 |
| Colony | 85% | 4 | 6.9 | 14.1 | 86 | ×1.00 | ×0.70; fully staffed by about day 75 |
| Colony | 100% | 4 | 7.7 | 16.8 | 92 | ×1.15 | ×0.74 |
| Homeworld | 55% | 11 | 12.5 | 16.0 | 55 (land) | ×0.80 | staffed from day 0 |
| Homeworld | 85% | 11 | 14.7 | 23.3 | 88 | ×1.00 | staffed from day 0 |
| Homeworld | 100% | 11 | 15.8 | 26.8 | 94 | ×1.15 | staffed from day 0 |

- At exactly 45% (the founding threshold), liveability is 0 and nothing is born. This was already the
  rule. A world one point higher crawls.
- Mid-game worlds usually have more workers than jobs (60 workers for 10 jobs in the model). Staffing
  matters most for **new colonies** and for a world that is **building faster than it grows**. Raise the
  jobs per tile if it should bite harder.

## Not in this pass

- Rival worlds have no farms or housing, so their food and housing stay abstract.
- Construction Labor still comes from buildings (`SurfaceLabor`), not from people.
- Migration has no transport cost or spaceport requirement.
