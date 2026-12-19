# Co-op plan (2026-12-18)

**Status:** stage 0 groundwork started 2026-12-19 (see section 6: command bus, stable ids, LocalPlayer). Still no
networking package and no networking code.
**Asked by:** Raptok, "Co-op: as soon as possible" (`docs/decisions-2026-12-18b.md` answer 6).
**Related:** `docs/combat-instance-design.md` (Coop section: every player agrees to join a battle, or the game
stays paused while anyone is in one), `docs/ground-warfare-design.md` (a second player joins the side they
are allied to), `docs/sphere-surface-questions.md` Q16 (the world keeps turning for everyone).

---

## 1. How the simulation runs today (survey of `Assets/Scripts`, 538 files, ~237,000 lines)

| Area | What the code does | What it means for co-op |
|---|---|---|
| **Managers** | 114 MonoBehaviour singletons (`public static X Instance`) and 320 static classes. Most game state lives in statics: `UnitManager`, `PlayerEconomy`, `TechManager`, `Fleets`, `Squadrons`, `ControlGroups`, `ShipRepair`, `Magazines`, `FleetSupply`, `RivalTactics`, `FactionAI`... | There is one copy of the world per process. A host can run it unchanged; a client cannot run a second copy that stays in step without a lot of work. |
| **The clock** | `GameCalendar.Advance(Time.deltaTime)` (1 game day = 1 second at 1x). `TimeController` scales `Time.timeScale`. Every system ticks from its own `Update` with a **variable** frame `dt`: CombatManager, CombatFlight, Magazines, Shields, RivalTactics, SquadronAI, StanceAI each read `Time.deltaTime`; `CoreSystemsTicker` turns calendar days into a capped `dt` for the slower systems. There is no `FixedUpdate` anywhere. | Results depend on the frame rate. Two machines running the same game diverge within seconds. |
| **Real-time in the simulation** | Several gameplay caches run on **unscaled** time: `ShipRepair` (re-evaluated twice a real second), `FleetLogistics` (once a real second), `FleetSupply` (twice a real second), `CoreSystemsTicker` tech reveals, `RivalTactics` (`Time.time` cooldowns). | Harmless if only one machine simulates. Fatal for lockstep. |
| **Randomness** | 612 `UnityEngine.Random` calls in 84 files and 52 `new System.Random` in 30 files. Most are visual (effects, audio, music), but gameplay uses them too: `FactionAI`, `RivalFleets`, `CityGrowth`, `CombatFlight`, `ShipDamage`, `EarthquakeManager`, `CometManager`, galaxy generation. They share the one global `UnityEngine.Random` stream with the visuals. | Any visual effect drawn on one machine and not the other shifts every later gameplay roll. Lockstep would need every gameplay roll moved to its own seeded stream. |
| **Threads** | `Parallel.For` in terrain generation, cloud maps and the sky. These are written to be identical to the serial result. | Fine either way. |
| **"The player"** | `FactionManager.Player` appears 283 times in 106 files. The economy (`PlayerEconomy`, `ColonyManager`, `CityStock`) is player-only; rival economies are abstract (`FactionAI`). | One human faction is assumed everywhere. A *shared* empire needs none of this changed. *Separate* human empires need it all changed. |
| **Saves** | `GameStateSerializer.Capture` builds a complete `SaveGame` object; `Apply` rebuilds the whole game from it. Compressed (`4XSZ`, GZip): a mid-game save is ~142 KB. Runtime-only state is deliberately not saved (magazines, gun cooldowns, rival posts, repair caches). | The ideal **join / resync** message already exists. `Apply` rebuilds every visual (seconds), so it is for joining and rare resyncs, not for continuous sync. |
| **IDs** | `Unit.id` is unique. Body ids are unique **only within a system** (`UnitDTO.locationSys1` exists for this). Buildings are found by cell. | Every network message needs a stable global id for what it names: (system index, body id), unit id, (body, cell) for buildings. |
| **Player actions** | UI code calls the simulation directly: `UnitManager.IssueMove/IssueMovePoint`, `SurfaceBuildManager` placement, `TechManager` queue, `PlayerEconomy.Spend`, Fleets/Squadrons setters, `SendToWindow`, `FleetCommandBar`... | There is no single place where "the player did X" passes through. This is the main thing to build first. |
| **Packages** | Unity 6000.2.7f2, URP 17.2. `com.unity.multiplayer.center` is installed (the hub only); no Netcode, Transport, Relay or Lobby. | Nothing to remove. |

## 2. Recommended architecture: host-authoritative, command-driven

**One machine (the host) runs the simulation. Other players send commands and receive state.**

- **Why not lockstep.** Lockstep (every machine runs the full simulation from the same inputs) needs a
  bit-identical simulation: a fixed tick instead of `Time.deltaTime`, every gameplay roll on its own seeded
  stream, no unscaled-time caches, no frame-rate-dependent ordering, and identical float results on every
  machine. That is a rewrite of most of the 27 ticking systems plus a desync hunt that never fully ends. It
  pays off for thousands of units with tiny bandwidth, which co-op for 2–4 friends does not need.
- **Why host-authoritative fits this game.** The simulation can run on the host **unchanged**, singletons and
  all. Clients become viewers plus a command sender. The randomness, real-time caches and variable `dt` stop
  mattering, because only one machine rolls the dice.
- **Transport:** Unity **Netcode for GameObjects** (NGO) for the session, connection approval and messages
  (named/custom messages and RPCs), over **Unity Transport** with **Relay** (no port forwarding) and **Lobby**
  for join codes. The 4X layer does **not** put a `NetworkObject` on every ship and world: hundreds of
  objects whose state lives in static classes map badly onto NetworkVariables. It uses its own compact
  messages (below). The real-time **battle instance** is a better fit for per-ship `NetworkObject`s and
  NGO's transform sync, and can use them when it gets co-op (stage 4).
- **What crosses the wire:**
  1. **Join / resync:** the host's compressed `SaveGame` (~150 KB), applied with the existing `Apply`.
  2. **Commands, client → host:** small serialisable records (`MoveCommand{units, target, point, ftl}`,
     `PlaceBuildingCommand{body, cell, type, rotation}`, `QueueResearch{tech}`, `SetFleetStance{fleet,
     stance}`...). The host validates and runs each one exactly as a local click would.
  3. **State, host → clients:** events for discrete changes (a building placed, a tech researched, a ship
     built or destroyed, ownership changed, a notification) sent reliably, plus a few-Hz stream of what moves
     continuously (ship hit points and shields in combat, economy totals once a second). Ship **positions are
     not streamed**: a travel leg (`travelFrom`, `travelTo`, `travelElapsed`, `travelDuration`, FTL phase) is
     sent when it starts, and the client computes the position from the shared clock, the same way
     `UnitManager` does. Orbits are already a pure function of the calendar.
  4. **The clock:** the host owns `GameCalendar.TotalDays`, the speed and pause; clients correct drift
     smoothly.
- **Bandwidth estimate:** a large battle with 100 ships changing hull and shields at 5 Hz is about 100 × 8 bytes
  × 5 = 4 KB/s. Events and travel legs are a few hundred bytes a second. A join is one ~150 KB download.
- **Desync safety net:** every 10 s the host sends a cheap hash of key state (unit count, sum of hit points,
  stockpiles, owned worlds). A client whose hash differs asks for a resync (the snapshot).

**First co-op mode: a shared empire.** Both players command the **same** faction (like playing one empire
together). This skips the hardest change, turning `FactionManager.Player` into several human factions with
their own economies, and it can ship much sooner. Separate allied empires come later (stage 5).

## 3. What must change first, so new systems are co-op-ready

These rules cost little now and a great deal to retrofit. They apply to the battle instance, ground war, fleet
supply and everything else being built from here on.

1. **A command boundary.** Add `GameCommands.Issue(cmd)`: in single-player it runs the command at once; in
   co-op a client sends it to the host. Every **new** player action is written as a command from day one.
   Existing actions move over one at a time, starting with the busiest (move, build, research, fleet orders,
   cancel). **Test without a network:** a debug switch that round-trips every command through bytes
   (serialise → deserialise → run) shows at once which commands hold live references.
2. **Commands name things by stable id, never by object reference.** Unit id; (system index, body id) for a
   world; (world, cell) for a building; tech id strings. Add a global body key now
   (`BodyKey = sysIndex * 65536 + id` or similar) and use it in new code and new save fields.
3. **Simulation state lives in data, presentation reads it.** Gameplay must never read the camera, LOD,
   visibility of a renderer, or what is selected (selection is per player). New systems keep their state on
   data objects (`Unit`, `CelestialBody`, DTOs) as fleet supply does (`Unit.crewSupplyUsed` /
   `combatSupplyUsed`), and visuals read it.
4. **Everything a client needs is either saved or recomputable.** A joining player gets the save. If a new
   system has runtime state that changes what players see or can do (not caches), save it.
5. **Local vs shared settings.** Graphics, audio, camera, UI layout and hotkeys stay local (PlayerPrefs).
   Gameplay rules that change outcomes (`BattlePrompt` defaults, auto-roads default, difficulty) must be
   part of the save or the session, set by the host.
6. **Separate "who is looking" from "who owns".** New code should not use `FactionManager.Player` to mean
   "the person at this screen". Add `LocalPlayer.Faction` now (today it returns `FactionManager.Player`) and
   use it for fog, notifications and UI filters.
7. **Notifications are events.** `NotificationManager.Push` calls in the simulation become events the host
   sends to the players of that faction. A thin wrapper now (`GameEvents.Notify(faction, ...)`) makes this
   mechanical later.
8. **Gameplay randomness on named streams** (`GameRng.For("combat")`) in new code. Not needed for
   host-authority, but it makes battle replays and tests repeatable and keeps a later lockstep battle
   instance possible.
9. **The battle instance:** keep `BattleResult` pure data (as designed), build the battle's actions as
   commands, and keep its per-side readouts (hull bar, `FleetSupply.SideFraction` supply bar) computed from
   data so every player's HUD shows the same numbers.

## 4. Staged plan

| Stage | What | Needs | Rough size |
|---|---|---|---|
| **0. Groundwork (no networking)** | `GameCommands` with loopback serialisation; move/build/research/fleet commands; `BodyKey`; `LocalPlayer.Faction`; `GameEvents.Notify`; rules above for new systems. | Nothing new installed. | 1–2 weeks |
| **1. Spectator** | Add NGO + Unity Transport + Relay/Lobby. Host and join with a code. The client downloads the save, applies it and watches: shared clock, travel legs, events, the combat stream, the resync hash. | Packages: `com.unity.netcode.gameobjects`, `com.unity.services.multiplayer` (Relay + Lobby). | 1–2 weeks |
| **2. Shared-empire co-op** | Clients send commands; the host validates and runs them. Each player keeps their own camera, selection, windows and graphics. Pause and speed: host-owned, with a "request pause" button. Autosave on the host. | Stage 0 commands covering every player action. | 2–3 weeks |
| **3. Battles in co-op** | The battle prompt asks every player involved; the 4X game pauses for everyone while any battle runs (combat-instance-design). Players not in the battle can watch. The battle instance uses NGO `NetworkObject`s for ships. | The single-player battle instance (combat-instance-design stages 1–3). | with the battle work |
| **4. Polish** | Reconnect (rejoin = resync), host leaves = everyone gets the last autosave, chat/pings on the map, latency smoothing for ship movement. | | 1 week |
| **5. Separate allied empires** | Several human factions: per-faction economy, research, fog and notifications; diplomacy between humans; joining "the side they're allied to" (ground-warfare design). This is the big refactor of `FactionManager.Player` (283 uses) and the player-only economy. | Stages 0–2. | 4–8 weeks |

**The quickest playable co-op is stage 2 (shared empire), about 4–7 weeks of focused work,** most of it the
stage 0 command boundary, which also tidies the single-player code.

## 5. Risks and open questions

- **Command coverage.** Any UI path that mutates the simulation directly and is missed in stage 0 works for
  the host and silently does nothing (or desyncs) for a client. The loopback switch and a grep for direct
  calls (`IssueMove`, `PlayerEconomy.Spend`, `SurfaceBuildManager.`) from UI code are the guard.
- **Load time on join.** `Apply` rebuilds every visual. Lazy faces and clouds (`docs/performance-2026-12-18.md`)
  help; a join mid-game should take about as long as loading the save locally.
- **Host performance.** The host simulates and renders; clients only render. On Raptok's machine (the
  strongest, `docs/lod-and-graphics.md`) the host role fits.
- **Questions for Jacob and Raptok:** (1) Is a shared empire acceptable as the first co-op mode? (2) How many
  players: 2, or up to 4? (3) Who may pause: anyone, or the host only with a request button? (4) Should a
  player be able to drop in to an existing save, or only start co-op games together?

---

## 6. Stage 0 progress (2026-12-19): command layer, stable ids, local player

No networking was added and gameplay is unchanged: every routed button calls exactly the method it called
before, with its objects resolved back from ids. Code lives in `Assets/Scripts/Coop/`.

### What exists now

| Piece | File | What it does |
|---|---|---|
| **Stable ids** | `EntityIds.cs` | One id per kind of thing a command can name, all surviving save/load: faction `Faction.id`; star system = index in `Galaxy.systems`; body **`BodyKey = (system index + 1) << 16 \| body id`**; unit `Unit.id`; building = (BodyKey, origin x, y); build site = (BodyKey, first cell); squadron 1..9 / fleet 1..6; ship order `BuildOrder.id` (**now saved**: `BuildOrderDTO.id`, older saves renumbered); research = tech id; terraform job = (BodyKey, project type); ship design = name (+ library index hint). Lookups are cached and self-checking, so a dead ship or a reloaded galaxy never returns a stale object. |
| **Command** | `GameCommand.cs` | `[Serializable]` record: `type`, `player`, `faction`, `seq`, `day`, and an id-only payload (`units[]`, `body`, `a..d`, `flag`, `f`, `s`, `point`, `points[]`, `cells[]`). `CommandType` is serialised by number: **append only**. |
| **Bus** | `CommandBus.cs` | `Issue(cmd)` → `Validate` (ids resolve, host-only rules, ownership counted) → `Execute` (the old direct call) on the local simulation. Ring-buffer log (256), per-type counters, `OnExecuted` event (the future host broadcast hook). |
| **UI wrappers** | `PlayerCommands.cs` | Same shape as the old calls (`PlayerCommands.IssueMove(group, body, queue)`), so each UI edit is one token. Return values the UI used (a queued `SurfaceBuildJob`, refusal text, a withdrawal count) come back through `CommandResult.local/message` (local only, never networked). |
| **Local player** | `LocalPlayer.cs` | `LocalPlayer.Id` (0 = host), `LocalPlayer.Faction` (today = `FactionManager.Player`), `IsHost`, `Owns(...)`. Used for "is this mine / what do I show" checks in the UI files touched (FleetCommandBar, UnitInfoPanel, InspectorUnitTabs, FleetMovementController, SendToWindow, FleetBehaviourPopup). |

**Dev checks** (call from a console or a pipeline eval):
- `CommandBus.Report()`: commands per type this session, refusals, ships commanded that the issuing faction
  does not own, and every **bypass** seen.
- `CommandBus.Replay()`: re-runs **validation only** (never execution) of every logged command against the
  current state and round-trips each through JSON. "Stale" is normal (the ship has since died); "no route"
  or a round-trip difference is a command-layer bug.
- `CommandBus.Loopback = true`: every command goes JSON → object before it runs (the no-network test that a
  command holds no live reference). Off by default.
- `CommandBus.StrictOwnership` (off): when on, commands naming ships the faction does not own are refused.
  Off today so Dev Mode can still command anything; a host turns it on for client commands.
- **Bypass instrumentation:** `CommandBus.NoteDirect(site)` at the top of player-only simulation entry points
  counts any call that did not come through the bus (and warns once per site in Dev Mode, with a stack):
  `TechManager.MoveOrder/PlanTech/SetOrderPaused/SetPaused`, `UnitManager.QueueDesign/QueueBuild/QueueRefit/
  CancelOrder/SetOrderPaused/SetReinforceSquadron`, `Squadrons.SetFormation/SetProtocol/SetPatrol/SetRally`,
  `FleetStance.SetFleet`, `BattlePrompt.SetFleet`, `SurfaceBuildManager.Upgrade/UpgradeLevel`,
  `SurfaceBuildQueue.SetPaused/Reorder`, `TerraformManager.Begin`, `ControlGroups.Assign`. None of these has a
  simulation caller today, so any hit is a UI path still to route.

### Routed through the bus

- **Ship orders:** move to a body / to a point (with dock), survey / deep survey / **colonise** / **terraform**
  orders, move via a chosen FTL method, send home, stop all, pause/resume queue, remove a queued order,
  self-destruct / scrap, refit. (FleetMovementController right-click + context menu, SendToWindow,
  UnitInfoPanel, InspectorUnitTabs.)
- **Combat orders:** focus fire (ships / squadron / fleet), release focus, hold position, withdraw
  (FleetCommandBar, FleetMovementController, ControlGroups hotkeys).
- **Squadrons and fleets:** formation, protocol, patrol route / clear / loop mode, rally / clear, rename
  squadron and fleet, **squadron membership** (assign Ctrl+N, add, detach, form/split, disband), fleet and
  per-ship **stance**, fleet and per-ship **battle-prompt rule**, the global prompt rule (host-only), shipyard
  reinforce target.
- **Research:** queue, remove / abandon, reorder, pause all, pause one project, plan, unplan, reorder plan
  (ResearchWindow, InspectorFacilityTabs).
- **Shipyards:** build hull type, build design (at a yard or anywhere), cancel (incl. "cancel all"), pause,
  reorder (ShipyardWindow, InspectorFacilityTabs).
- **Surface building:** drawn jobs (BuildPlacement, stamps, pylon fill), fixed structures (PlanetViewWindow,
  PlanetViewToolbox, SurfaceToolsUI's normal path — a one-line edit), instant settle placements (colony
  landing, founding capitol) in PlanetViewWindow, cancel / hold / reorder a site (incl. Ctrl+Z undo of a
  stroke), **demolish** (BuildDemolition keeps the painted selection as local UI state; Confirm issues a
  `SurfaceDemolish{body, cells}` command run by the new `BuildDemolition.Execute`), upgrade type, level up,
  repair, repair all.
- **Terraforming:** begin, abandon, pause (TerraformWindow).
- **Battle prompt:** Take command / Auto-resolve (keys and buttons in StrategicBattle's prompt window).
- **Clock (host-only):** HUD speed slider, HUD Pause, Space-bar pause.
- Diplomacy: there is no player diplomacy action in the game yet, so nothing to route.

### Not routed yet (next, in this order)

1. **SurfaceToolsUI** instant settle placement (`SurfaceBuildManager.Place`, line ~477) — left alone because
   another agent owns that file; `PlayerCommands.Place` is ready.
2. **ColonyWindow / InspectorBodyTabs** colony construction: `StartShipyardUpgrade`, `StartLabUpgrade`,
   `StartEstablishCity`, `CancelConstruction`, `ToggleTerraform`.
3. **Colony landing site choice / homeworld onboarding** flows (ColonyLanding, HomeworldOnboarding UI).
4. **Escape menu / save-load / start menu pauses** — these are *local* menu pauses; in co-op they must
   become "request pause" (host decides) rather than commands.
5. **Battle-instance orders** (`StrategicBattle.Command/Order`, SpaceBattle UI) and **station assault /
   ground war** actions — build as commands when those systems settle (other agents' areas).
6. Ship designer (create / edit / delete designs: library edits are shared state), auto-roads toggles,
   sandbox / Dev Mode tools (dev-only; can stay local or become host-only commands), fleet membership
   (`Fleets.Assign/Detach/Disband` exist but no UI calls them yet).
7. Points in commands are **render-space** `Vector3`s today. Before networking, send them relative to their
   star system (`ShipRoster.SystemAt`) so the floating origin (RenderOrigin) cannot shift them.

### Migration list: remaining `FactionManager.Player` uses (290 in 105 files, after this pass)

Rule: **UI / presentation** ("whose screen is this", fog drawn, selection filters, labels) moves to
`LocalPlayer.Faction`. **Simulation** ("the human empire's economy and rules") stays on
`FactionManager.Player` until separate empires (stage 5), then becomes "the faction this command / world /
ship belongs to".

- **UI (move to LocalPlayer next), UI/ 55 in 22 files:** PlanetViewWindow 12, InspectorBodyTabs 7,
  InspectorOrbitalSection 4, ShipRosterUI 4, OrbitalPlacementTool 4, ColonyWindow 3, InspectorGalaxyTabs 2,
  NameplateManager 2, PlanetUI 2, PlanetViewAutoRoads 2, SandboxWindow 2, ShipStatusBillboards 2,
  ShipStatusIcons 2, SystemSummaryWindow 2, BuildingArtSpecies, CompactBodyPanel, FleetWindow,
  GenerationMenu, PlanetIncomeBar, ShipDesignerWindow.View3D, ShipyardWindow, SurveyProgressUI,
  WorldModifierBadges (1 each).
- **UI, Visual/ 18 in 12 files:** GalaxyLOD 2, ShipMarkers 2, UnitModelRenderer 2, BoxSelectController,
  FogGhosts, FogTint, FtlVisuals, OrbitalStructureVisuals, ShipThumbnails, UnitTokenRenderer, ZoomField (1 each).
- **UI, camera:** Managers/CameraController 1 (GameManager's 4 are new-game setup: simulation).
- **Presentation living in Systems/ (move to LocalPlayer, per player):** fog and knowledge — SystemPresence 6,
  Visibility 5, Survey 3, SystemFog 1, FogOwnerRings 1; selection — ShipSelect 3; audio/music — MusicDirector 1,
  SimpleAudio 1. (Fog becomes per-player state in co-op, not just a filter.)
- **Simulation (stay on FactionManager.Player until stage 5), Systems/ 152 in 49 files:** UnitManager 23,
  OrbitalStructures 10, ColonyManager 9, DevCheats 8, CoreSystems 7, TechDiscovery 6, Claim 5, Hyperlanes 5,
  SurfaceBuildManager 5, DebrisManager 4, FacilityPower 4, FtlRules 4, FtlTravel 4, CityStock 3, Population 3,
  RivalTactics 3, and 1–2 each in AutoRoads, CapitalRange, CombatManager, CometManager, EarthquakeManager,
  HomeworldOnboarding, Ionization, Migration, PlanetHealth, PlanetProfile, RivalFleets, RouteResearch,
  ShipRoster, SpeciesEconomy, TerraformManager, WaterSupply, BuildDemolition, CityFreight, CityGrowth,
  ControlGroups, FleetSupply, Magazines, PlayerEconomy, PopulationAudit, RaceResources, ResearchManager,
  Satisfaction, StationEffects, SupportBuildings, Tech, TechContent, TradeRoutes, WorldEconomy.
- **Simulation, other folders:** Ground/ 22 (GroundWar 11, Garrison 3, Conquest 2, GroundWarMenu 2 *(UI)*,
  Invasion 2, GroundUnitGallery 1 *(UI)*, VehicleCatalog 1), SpaceBattle/StrategicBattle 8, SaveLoad/
  GameStateSerializer 5, Managers/GameManager 4, Data/CelestialBody 2, Data/SurfaceBuilding 1,
  Generation/GalaxyGenerator 1.

Regenerate the counts with `grep -rc "FactionManager.Player" --include=*.cs Assets/Scripts | grep -v ":0$"`.

### Next steps

1. Route the "not routed yet" list above; then turn the bypass warnings into an Editor-only error so a new
   unrouted button fails loudly in testing.
2. Play a session with `CommandBus.Loopback = true` and check `Report()` / `Replay()` show no bypasses, no
   "no route" and no round-trip differences.
3. Move the UI rows of the migration list to `LocalPlayer.Faction` (mechanical, file by file).
4. `GameEvents.Notify(faction, ...)` wrapper for notifications (section 3 rule 7).
5. Make command points system-relative (above), then stage 1 (spectator: NGO + Relay/Lobby, save as the join
   message, `OnExecuted` as the broadcast hook).
