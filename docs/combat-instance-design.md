# Combat as its own instance: design (draft, 2026-12-18)

**Source:** Jacob's answer to Q10 in `docs/sphere-surface-questions.md` (2026-12-17):

> Player-controlled space AND ground combat run as their own game instance while the 4X game pauses: save the
> 4X state, load a combat scene built from the area, reload the 4X state when it ends. Coop (later): all
> players agree to join, or the game stays paused while anyone is in a battle. No collision damage except
> ramming by a much faster ship (ramming tactics possible). Rocks block shots and ships must steer round
> them (cover and ambushes).

**Status (2026-12-18):** the **space** battle instance is built (see "Strategic battle instance (built
2026-12-18)" below): the prompt, the arena with the real ships, the battle HUD, RTS orders and direct
control, reserves and reinforcements, and the write-back. It compiles offline with 0 errors and has **not
yet been run in Unity**. Ground battles wait (Raptok: space first). The sections between here and that one
are the original design; where the build differs, the build section says so.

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
blue/red health bar (decisions item 7). The battle instance (built later the same day, below) uses
the same rule per ship (min of crew and combat supply, hull-weighted), drains it as ships fire, and a side at 0
is out of supply. `Fleets.ConditionOf(ships)` is the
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

## Strategic battle instance (built 2026-12-18)

Raptok: space battles first (`docs/decisions-2026-12-18b.md` answer 3), with the rules in
`docs/decisions-2026-12-18.md` items 6–8, 11 and the extra notes. Code: `SpaceBattle/StrategicBattle.cs` (the
loop, write-back, test API, the prompt window) and `SpaceBattle/StrategicBattleView.cs` (RTS layer `SbCommand`,
HUD `SbStrategicHud`). It reuses the space battle sandbox's arena (`SpaceBattleSandbox.StartStrategic`), ships,
AI, weapons and effects. Compiles offline with 0 errors; **not yet run in Unity**.

**How it differs from the design above.** No additive scene and no in-memory save snapshot: the arena is
built far below the galaxy (y = −60000) while the galaxy is paused, the same isolation the sandbox uses. The 4X
state is never torn down, so there is nothing to reload; the result is written straight onto the Units. Saving
is **disabled** while a battle (or its prompt) is open (`Autosave.CanSaveNow`, the save menu), with the reason
shown. The arena does not copy the map's geometry: both sides start in battle lines, and the local system is
the backdrop only (its star's colour, and the gas giant / moon only if the system has worlds). Planets, stations
as terrain, and rocks from real belts are not in it yet (stage 2).

**Flow.**
1. **Trigger.** `CombatManager.Update` calls `StrategicBattle.OnEngage(ship, target)` when a ship is about to
   open fire (after the hold-fire checks, so an ambush lying dark is not given away). A player-side ship
   (yours or an ally's) meeting an enemy or unowned one, with at least one of **your** ships within
   `GatherRadius` (40) of the exchange, gathers every hostile and friendly hull in that radius. AI-only fights
   always auto-resolve.
2. **Ask?** `BattlePrompt.ShouldAsk` (Always ask, ask at a ship size, or Never; per ship, per fleet, or the
   Settings default). No: the fight goes on on the map as before.
3. **Prompt.** The game pauses and a window shows both sides by size class, the estimated odds and the rule
   in force: **Take command** (Enter) or **Auto-resolve** (A). Auto-resolve is today's map combat, unchanged;
   that area is not asked about again until it has been quiet for 20 game seconds.
4. **Build.** Each Unit becomes one craft by size class: Squadron → fighter (interceptor for Fighter III,
   bomber for bombers), Light → gunboat, Medium/Destroyer → frigate (unarmed: freighter), Cruiser and up →
   the cruiser hull, stations → the station hull. The sandbox models are used (`SbModels`); the strategic
   meshes (ProceduralShips / ShipLOD) are not, because the arena's hit spheres and subsystems are tied to the
   sandbox layouts. Hulls are tinted with the faction's colour over the side's blue / red. No craft launches
   fighters from a hangar: every craft is a real ship.
5. **Fight.** No time limit. A side **loses** when it has no ships left (dead, fled, none in reserve) or its
   combat supply reaches 0; then it **routs**: all its ships run for the edge (30 s at most). Badly hurt ships
   (hull below 25%) of a side holding under 35% of the health in the battle may break off on their own (35%
   chance every 5 s). **Stalemate:** after the first 75 s, if no ship anywhere loses hull for 40 s, the side
   with less strength left (firepower × its ships' battle hull and shields, through armour) routs, with a
   notice, so every battle ends. **Unit cap** `UnitCap` = 40 a side: the biggest ships make the opening line, the rest
   wait in **reserve** and enter from their side's edge as slots free (one every 1.5 s), with a notice.
   **Reinforcements:** a ship whose trip ends in the area within the battle's elapsed time (the galaxy clock
   is stopped, so this is when it would have arrived) joins from its edge with a notice at the top
   ("REINFORCEMENTS: 3 friendly ships arriving").
6. **Result.** Written back exactly (`Apply`): hull and shield as fractions of the Unit's own maximum;
   destroyed ships die through the map's own death (`CombatManager.DestroyFromBattle`: debris, notices,
   experience); the share of ordnance fired is taken off every magazine (`Magazines.SpendOrdnanceShare`);
   combat supply spent is added to `Unit.combatSupplyUsed`; ships that fled, and the whole losing side
   (reserves included), are moved to a retreat point 70 units out on their own side (beyond the map's 48
   weapon reach), idle. A late arrival that joined is set down as arrived. Leaving early (Backspace or
   `End()`) writes back the damage so far and the rest is fought on the map. The game then resumes at the
   speed it had, and a notice gives the summary.

**Comparable strength (Take command vs Auto-resolve).** The battle uses the map fight's numbers: hull =
`EffectiveHealth` × 10, shields = `MaxShield` × 10, armour = `Armor` as `CombatManager.ArmouredDamage`'s share
(penetration 1) on every hull hit, and each craft's guns are scaled so its nominal damage per second is
`EffectiveAttack` × 10 (`dmgK`; ordnance counts half, the spinal lance 30%). Every craft keeps its strategic
ratio of damage to toughness. The prompt and `Predict()` show the Lanchester estimate (firepower × toughness)
that both share. Not yet measured: arcade accuracy differs by hull (fighters miss more than batteries), so the
two may drift; `Pace` and `HpScale` are the constants to tune once both have been run side by side.

**Play-test fixes (2026-12-19, first Editor run).** DevStart 5 v 6 ran to t = 210 s without ending: fighter
duels never killed anything (shield regeneration outpaced the few shots that land) and enemy frigates sat
"holding" once no capital ship of yours was left. Now: battle shields refill only 2% a second once unhurt (the
map's shields do not refill in combat at all); small craft's damage was ×3 (`SmallCraftAccuracyK`, replaced 2026-12-19 by the accuracy table below: they land far
fewer shots than batteries); a capital ship with no capital target closes on the nearest enemy craft and circles
it at flak range (`SbBrain.ThinkCapital`, sandbox too); the stalemate rule above. `Predict()` / Status now say
"Odds at the start" (the prompt's estimate) and "Odds now" (ships still in the fight, their battle hull and
shields) separately. The galaxy's screen HUD (every enabled screen-space root canvas: top bar, income bars,
tutorial banner, notices) is switched off for the battle and exactly those back on after. The backdrop: the
star sits just below the horizon ahead-left, where the command camera (now pitched 32°) sees it, and lights
the hulls from there; a fuller, brighter starfield; with no planets in the system the moon is still shown
low on the horizon; the clear colour is a faint blue-black.

**Backdrop drawn as a skybox (2026-12-19).** The sky was still black in the second play-test. It used to sit at
its true distances (stars on a 30 km sphere, the sun's glow at 29 km, the gas giant ~31 km out) and be sorted
with the fight. Now `SbSky` scales every piece about the camera into a shell at `SbSky.SkyK` (0.05) of its
true distance. Scaling about the eye keeps the same direction, angular size and parallax. The pieces draw
first: Background queue, their own material instances, no depth written. The worlds use the new
`FX/SkyBody` shader (`Resources/Shaders/SkyBody.shader`), lit by hand from the sun direction, with Cull
Back and ZWrite Off. So the sky no longer depends on the far plane, on transparent sorting against the
fight, or on scene lights. Ships, rocks and effects always land on top. The sky is placed in LateUpdate
and again in `beginCameraRendering` for the arena camera. `RenderOrigin` now stays off while
`SpaceBattleSandbox.OwnsCamera` (any arena). This applies to the sandbox and the asteroid surface too.
`StrategicBattle.SkyStatus()` (= `SpaceBattleSandbox.SkyStatus()`) lists each sky renderer: active,
enabled, layer, shader and queue, distance, in-frustum and drawn-last-frame.

**Balance vs auto-resolve (2026-12-19).** `StrategicBattle.Compare(seed, runs[, "name"])` runs five scenarios
(8 v 8 Fighter Mk II, 4 v 4 frigates, 2 cruisers v 11 fighters, the DevStart 5 v 6, a 10 v 10 mix) on fresh
detached Units (neutral owner, rank 0, full) both ways: (a) the real arena, headless (`SbWorld.headless`: no
views), both sides AI, 50 Hz; (b) a model of the map fight with the geometry taken out (Weaponry loadouts,
cooldowns, magazines and capacitors, `CombatSpace.HitChance` at the shooter's `AccurateRange`, map point
defence, shields, `DesignDefence`, armour with each weapon's penetration, threat + focus targeting; no regen).
It reports wins, ships and hull left, length, how often the winners agree and the difference in losses (target:
same winner, ±1 ship), and a DELIVERY table — damage landed per nominal attack-second for cap/small shooters
on cap/small targets in each sim, with the accuracy-table value that would make the arena match the map.
`StrategicBattle.Constants()` prints the tuning. Not run yet (no Editor in that session); the numbers below are
reasoned from the formulas:
- **Accuracy table** (replaces the flat ×3 on small craft): a craft's damage ×`AccSmallVsSmall` 4,
  `AccSmallVsCap` 1.25, `AccCapVsSmall` 5, `AccCapVsCap` 1 by (its size, the target's size). The map lands
  ~75–95% of rounds on anything (ships hold where their guns hit); the arena lands most rounds on a 180–420 m
  hull but few in a dogfight or from a battery tracking a fighter. The old ×3 also tripled fighters against
  capital ships, the likeliest reason the DevStart side with more small craft won 5 – 1.
- **Map point defence** (`MirrorPointDefence`): on the map PD kills every interceptable round (missiles,
  torpedoes, plasma) aimed at a ship carrying it. In the arena a craft whose Unit has PD now takes only the
  shooter's non-interceptable share (a frigate ×0.48, a cruiser ×0.6, a bomber ×0.3 against it).
- **Shield regeneration** 2% → 0.5% a second (`ShieldRegenShare`; the map has none in combat).
- `HpScale` 10 and `Pace` 1 unchanged (they scale the whole fight's length, not who wins); all of these are now
  static fields, tunable live.

**Real ship looks (2026-12-19).** Each craft is drawn as its Unit's own ship (`SbRealHull`): a designed ship's
generated model in its civ's style (`ShipModelCache`, shared with the map), else its civ's class art (with its
LOD levels), with the map's livery (`HullMaterials`: owner tint, the player's `CivLivery`), scaled so its
longest side is the size class's hull length and centred. Engine glows sit on its nozzles (`ShipHardpoints`),
else across the stern; gun mounts move to its gun hardpoints (fixed guns to the forward-most, turrets to the
nearest on their side), else onto the hull's box. Hit spheres, subsystems and flight stay the size class's, so
gameplay is unchanged; subsystems have no drawn part on a real hull. No mesh → the SbModels model as before.
`StrategicBattle.RealHulls = false` turns it off.

**Polish (2026-12-19).** The gas giant sat ahead-left almost in front of the star, so the command camera saw
its night side: it now sits ahead-right and the worlds are lit from between the star and the viewer
(`SbSky.FaceBodiesToViewer`, gibbous, lit limb toward the star). Ship health bars follow the zoom (as wide as
the ship on screen, 12–420 px, thicker as they grow; were clamped to 24–90 px).

**Supply.** Each craft brings min(crew, combat) supply (the green bar's rule). Ordnance costs 25% per full
magazine fired (a torpedo rearm between runs is paid the same way, and refused at 0); energy fire costs 0.17%
per second of continuous fire (about ten minutes from full); below 25% the guns slow (×1 → ×1.6, as on the map).

**HUD.** Top centre: blue (yours) and red (enemy) total-health bars meeting at the middle, a green supply bar
under each (red below 25%), ships in the arena and in reserve, the battle clock; notices under them. Command
view: a marker and a small hull / shield bar on each ship, brackets on the selection, the box, order markers, a
selection panel (hull, shield, supply, order) and the controls line. Flying: the sandbox's flight HUD, plus
the bars.

**Controls.** Command view (default): WASD / arrows pan, Q / E turn, wheel zoom, middle-drag orbit, C centre on
the selection. Left click / drag a box to select (Shift adds, Ctrl+A all, Tab next). Right click an enemy =
**attack**; right click space = **move** there (formation kept). **H** hold (fight only near the spot), **G**
engage freely, **R** retreat (off the nearest edge). **F** flies the first selected ship with the sandbox's
controls; **X** returns. Space / Esc pause, Backspace leaves (auto-resolve the rest). Allies fight by
themselves and cannot be ordered.

**Test API** (Editor / unity-pipeline):
- `StrategicBattle.DevStart()`: spawns a hostile fleet (cruiser, 2 frigates, 3 fighters) where the camera looks,
  and a squadron of yours if none is near, and starts the battle. `DevStart(true)` opens the prompt instead.
- `StrategicBattle.Choose(true|false)`: answer an open prompt.
- `StrategicBattle.Status()`: sides, bars, every craft (hull, shield, dmgK, armour, order, supply, ammo).
- `StrategicBattle.Simulate(60f)`: steps the battle 60 s at 50 Hz; finishes and writes back if it ends.
- `StrategicBattle.Order("hold" | "engage" | "retreat" | "attack" | "move x z" | "fly" | "command")`: on all your ships.
- `StrategicBattle.Reinforce(true, 3)`: 3 hostile (false: friendly) ships arrive and join.
- `StrategicBattle.Predict()`, `StrategicBattle.End()`.
- `StrategicBattle.SkyStatus()`: the backdrop's renderers and the camera, one line each.
- Sandbox window (TEST section, under the space battle rows): "Strategic battle: spawn hostiles + take
  command", "Via prompt", "End".
- `StrategicBattle.Enabled = false` turns the prompt off (every fight auto-resolves).

**Files touched outside the new ones:** `SbShip` (per-craft scales: `maxHp`, `dmgK`, `armourK`, `regenK`,
`fireK`, `tag`), `SbWorld` (`PostStep`, `Rearm` hooks; the scales in damage and cooldowns), `SbBrain` (RTS
orders `SbCmd`; a retreating craft may cross the edge), `SpaceBattleSandbox` (`StartStrategic`, `Strategic`,
`Stopped`; the sandbox's spawning keys are off in a strategic battle), `SbHud` (stands aside in the command
view), `SbSky` (`Backdrop`), `CombatManager` (the hook, `DestroyFromBattle`), `CombatFlight.Forget`,
`Magazines.SpendOrdnanceShare`, `Autosave` / `SaveLoadMenu` (saving disabled), `BattlePrompt` (header),
`SandboxWindow` (the dev row). With nobody using it, the sandbox behaves exactly as before (all scales 1).

**Open / next:**
- Run it in the Editor: DevStart, Simulate, check the write-back on the map, then a real fleet meeting.
- Run `StrategicBattle.Compare(1, 5)` in the Editor and feed the DELIVERY table's suggestions back into the
  accuracy table; re-run until every scenario says OK.
- Hit spheres derived from the real meshes (the look is in; gameplay still uses the size-class layouts).
- Planets, stations and real asteroid belts from the area as terrain (stage 2); LOD per player (item 8).
- Capital ships are slow to turn and leave: a retreat order on a cruiser takes about two minutes.
- Formations and stances beyond hold / engage / retreat; control groups.
