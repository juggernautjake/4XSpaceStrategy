# Combat as its own instance: design (draft, 2026-12-18)

**Source:** Jacob's answer to Q10 in `docs/sphere-surface-questions.md` (2026-12-17):

> Player-controlled space AND ground combat run as their own game instance while the 4X game pauses: save the
> 4X state, load a combat scene built from the area, reload the 4X state when it ends. Coop (later): all
> players agree to join, or the game stays paused while anyone is in a battle. No collision damage except
> ramming by a much faster ship (ramming tactics possible). Rocks block shots and ships must steer round
> them (cover and ambushes).

**Status:** design only. No code has been written. The questions at the end need answers from Jacob and Raptok
before stage 1 starts.

## What exists today

- Combat is **proximity-based and runs inside the 4X world** (`Systems/CombatManager.cs`, `CombatFlight`,
  `CombatOrders`, `CombatSpace`). Ships fire on any hostile in range. There is no attack order and no battle
  screen. Firing arcs, lead aiming, magazines, shields, point defence, damage and wrecks (`ShipDamage`,
  `ShipWrecks`, `DebrisManager`) are all built.
- **Ground combat does not exist.** There are no troops, invasions or garrisons on surfaces.
- Saving is `GameStateSerializer.Capture` (whole game to a `SaveGame` object) and `Apply` (rebuild from one).
  `SaveSystem` writes it to disk.

## The battle loop

1. **Trigger.** A battle starts when hostile forces meet and at least one side belongs to a human player:
   - **Space:** two hostile groups come within engagement range of each other, in the same way
     `CombatManager` groups units by locality today.
   - **Ground:** an invasion lands on a world, or troops attack a city. Ground combat needs its own units
     first (see stage 4).
2. **Choose.** The 4X game pauses and asks: **Take command** (play the battle) or **Auto-resolve** (it runs
   in the 4X world as it does today). AI-only battles always auto-resolve. A setting can make one choice the
   default, so routine skirmishes don't keep interrupting play.
3. **Snapshot.** `GameStateSerializer.Capture` stores the whole 4X game in memory. An autosave is also
   written to disk, so a crash during the battle loses nothing.
4. **Build the battlefield** from the area around the fight (next section).
5. **Fight.** The battle runs at real time with its own controls, camera and pause. It reuses the same
   ship models, weapons, `CombatManager` rules, damage and effects as the 4X game. Nothing is rewritten
   for the battle.
6. **Result.** When the battle ends (one side is destroyed, retreats or surrenders, or a time limit
   passes), a `BattleResult` records what changed (next sections).
7. **Restore.** The battle scene unloads, the 4X state comes back from the snapshot, and the
   `BattleResult` is applied on top of it. The game stays paused until the player unpauses.

**Implementation (recommended):** load the battle as an **additive scene**, and switch off the 4X scene's
root objects and clock while it runs. This keeps "save the 4X state, load a combat scene, reload it after".
The in-memory snapshot is the safety net and the source of truth for anything the battle touches.
Rebuilding the whole galaxy from a save after every fight would take several seconds, so it is only
used if the additive scene proves too tangled.

## Building the battlefield

**Space** (everything within the engagement radius, plus a margin):
- Both sides' units, with their current hull, shields, ammo and heading.
- Planets, moons and stations as large obstacles. Their own defences take part in the battle.
- **Rocks:** a ring section, an asteroid belt or a debris field near the fight becomes physical
  asteroids. Shots need a clear line of sight (a raycast against the rocks), and ship pathing steers
  round them. That gives cover and ambushes (Q10 b). The rock count scales with the graphics preset
  (Q13: High on Raptok's 3060 Ti, Low on an RTX 2060).
- The star's light comes from the right direction, and the background shows the real system.

**Ground:**
- A patch of the planet's cube-sphere grid around the target (for example 64 x 64 cells), with its
  terrain, height and the structures on it. Cities, walls and power plants are targets and give cover.
- The world's gravity, atmosphere and day/night come from the 4X world.

## Rules new to the battle

- **No collision damage**, except **ramming**: a ship that hits another at a closing speed above a
  threshold, while much faster than its target, deals damage based on its mass × closing speed². It takes
  part of that damage itself. That makes ramming a deliberate tactic, for example fast, heavily armoured
  rams against slow capital ships.
- **Line of sight:** rocks and planets block direct-fire shots. Guided missiles can path round cover.
- **Retreat:** a side can withdraw from the edge of the battlefield. Retreating ships come back to the 4X
  world where they were, with the damage they took.

## What comes back to the 4X game (`BattleResult`)

- For each unit: destroyed or alive; hull, shields, magazines and crew/morale if those exist; and a
  position offset if it retreated.
- New wrecks and debris fields (`DebrisManager`) where ships died.
- Captured ships or stations, if boarding is added later.
- Ground: structures destroyed or damaged, cells that changed hands, and the population lost.
- The battle report (`CombatTally`) for the notices panel.

## Coop (later)

- When a battle involves several human players, each one is asked to join. The battle starts when all of
  them accept. A player who declines gets their forces auto-resolved inside the battle by the AI.
- While **any** player is in a battle, the whole 4X game stays paused for everyone. Players not in the
  battle can watch it.
- This needs networking that the game doesn't have yet, so it comes after single-player battles work.

## Build stages

1. **Space battle shell:** trigger and choice, snapshot, an additive battle scene with the units only,
   `BattleResult` applied back, and Auto-resolve unchanged. Prove the round trip first.
2. **Battlefield from the area:** planets, stations and lighting; then rocks with line of sight and
   pathing.
3. **Battle controls:** camera, selection, orders, formations, retreat, and ramming.
4. **Ground units:** troops and vehicles as designable units. They need a design pass of their own
   first: transport, landing, and what a "ground design" is.
5. **Ground battle scene** on a cube-sphere grid patch.
6. **Coop** consent and the shared pause, once multiplayer exists.

## Answers (Raptok, 2026-12-18)

The questions below were answered; the full answers are in `docs/decisions-2026-12-18.md` (items 6–11 and
the extra notes). In short: ask every time, with an optional ship-size threshold (Settings or a fleet
behaviour button); no time limit but a supply limit, losers may flee; War Thunder style blue/red health bars
with green supply bars under them; as many ships as possible with per-player LODs; ground equipment and
vehicles (including mechs and spider-legged tanks) built in designers; boarding later; reinforcements join
with a notice; reserves if unit caps are needed; direct control or RTS-style command.

## Fleet supply (built 2026-12-18)

Raptok: "fleets cannot stay out forever; they return to resupply", split into **combat supply** (ammunition and
repair materials; ammo uses the most) and **crew supply** (food, fuel and other crew needs)
(`docs/decisions-2026-12-18b.md` answer 4). Built in `Systems/FleetSupply.cs`. Compiles offline with 0 errors;
not yet run in Unity.

**Who carries it:** armed, mobile ships (attack > 0, not stations). Survey, colony and cargo ships do not.
Each ship stores two numbers, the share of each supply used (`Unit.crewSupplyUsed`, `Unit.combatSupplyUsed`;
0 = full). A fleet's, squadron's or battle side's supply is the hull-weighted mean of its ships.

**Where a ship is** (re-checked twice a second):

| State | Where | Effect |
|---|---|---|
| Supplied | Stopped at one of its owner's settled worlds, or within 26 of a friendly station, or within 14 of a stocked supply carrier (the same places `Magazines` rearms) | Crew +25% a day, combat +10% a day |
| Friendly | In a star system its owner holds, or near a friendly station or carrier while moving | Nothing drains, nothing refills |
| Away | Anywhere else | Crew −1/720 a day stopped, −1/360 a day moving (2×); tuned 12-18 so a fleet can reach the next system (60–125 days sublight), hold and return |

**Combat supply drains with use** (anywhere, even when supplied, where the refill outpaces it):
- each ordnance trigger pull: 25% of combat supply per full magazine fired (about four magazines away from home);
- each energy shot: 1.5% per full capacitor fired;
- field repairs (`ShipRepair` source "in the field"): 50% per full hull mended.

Away from supply, a ship now refills its **magazines from its own holds** (stopped, out of combat), at 30% of
the in-supply rate, while combat supply is above 0. In supply, magazines rearm as before.

A **supply carrier** pays a quarter of what it hands out from its own stock and stops handing out below 15%.
It refills at a world or station.

**Low supply** (below 25%, scaling to the full effect at 0):
- combat supply: main-gun cooldowns ×1 → ×1.6 (point defence is untouched), no field repairs, no rearming
  from the holds at 0;
- crew supply: travel speed ×1 → ×0.6, morale (attack) ×1 → ×0.8.

**UI:** the Order of Battle (`FleetRosterPanel`) draws two short upright bars on every fleet, squadron and ship
row (combat green, crew tan, red below 25%), a **LOW SUPPLY** tag on fleets and squadrons, and the numbers in
the tooltips. The Fleet window (`FleetWindow`) draws the same two bars and tag on each place heading. When a
player's ship drops below 25% one notice names it (one notice per tick, however many ships).

**AI:** a rival warship below 20% on either supply breaks off for its faction's nearest settled world and goes
back out when both are at least 80% and its hull is at least 85% (`RivalTactics`, the existing withdraw flag).

**Save/load:** `UnitDTO.crewUsed` / `combatUsed`. Older saves read 0 = full.

**Battle HUD hook:** `FleetSupply.SideFraction(ships)` is one side's supply, 0–1 (the hull-weighted mean of each
ship's lower supply), or −1 when no ship on that side carries supply. This is the green bar under each side's
blue/red health bar (decisions item 7). No strategic battle HUD exists yet: combat still runs in the 4X world,
and the space battle sandbox (`SpaceBattle/SbHud`) runs its own ships, not `Unit`s. The battle instance should
read `SideFraction` for each side, and a side at 0 counts as out of supply. `Fleets.ConditionOf(ships)` is the
matching hull fraction for the main bar.

**Tuning:** every number is a constant at the top of `FleetSupply` (and `Magazines.FieldRearmMult`).

## Questions for Jacob and Raptok

1. Should **Take command / Auto-resolve** be asked every time, or should a setting choose a default
   (for example "always ask for fights bigger than N ships")?
2. Should a battle have a **time limit**? If it does, what happens when it runs out: both sides stay
   where they are, or the defender holds the field?
3. **Scale:** what's the largest fight the battle scene must handle smoothly (for example 50, 150 or
   300 ships), on High on Raptok's machine?
4. **Ground units:** should they be designed in a designer like ships, or come as fixed types per race
   (infantry, armour, artillery)?
5. **Boarding and capture:** in or out for the first version?
6. **Reinforcements:** can ships that arrive in the area during a battle join it?
