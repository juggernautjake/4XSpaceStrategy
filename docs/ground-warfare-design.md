# Ground warfare: design (draft, 2026-12-18)

**Asked by:** Jacob, 2026-12-18:
> I want you to start working on the ground warfare too. How would that work? How would we zoom into battle and join the fray? What does that look like on different planets and in different and mixed terrain types and biomes? What does that look like near and in cities or near farms? How do we represent the cities and the farms and other utilities on the ground if a battle happens near something like that? How would it play differently between invading forces and defending forces? Maybe there would be battle on asteroids, or even boarding parties for larger ships and space stations… fight on the outside of a space station and make your way in. Would there be objectives for who would win the battles, or would it just be who could kill all of or a certain percentage of the enemy's units?

**Builds on:**
- `docs/combat-instance-design.md`: battles run as their own instance while the 4X game pauses.
- `docs/decisions-2026-12-18.md`:
  - Ground units and vehicles are built in designers.
  - Battles have no time limit but have a supply limit.
  - Health bars are blue/red, with green supply bars under them.
  - Units over the cap wait in reserves.
  - Players can use RTS command or direct control.
  - Reinforcements join with a notice.
  - Boarding comes later.

**Status:** design only. Section 13 lists the questions to settle. Section 12 gives the build order; stage G1 works without any battle scene.

---

## 1. What already exists to build on

| Exists today | Used for |
|---|---|
| Cube-sphere surface grid: each cell has a terrain type (49 types), a ground under any cover, elevation, and temperature (`PlanetTemperature.CelsiusAt`) | The battlefield is cut from these cells |
| Buildings with footprint cells, level and `health` (60 + 25 per cell) | Cities, farms and plants become 3D structures on the battlefield, and their damage is written back |
| Power network: seat, nodes and Power Infrastructure range | Defences need power. Cutting a plant or node turns off shields and turrets in its range |
| Bombardment (`PlanetHealth`, Bombard/PlanetBuster weapons) | Orbital fire support during a battle, with collateral damage |
| AutoRoads terrain cost table (plains 1, forest 1.6, swamp 2.5, mountains 6, water impassable) | The starting point for ground movement costs |
| Species stats: durability, adaptability, temperature tolerance, air range, cradle mass, aquatic | Each race fights better or worse in different environments |
| Ship designs: a 40×28 canvas, z layers −6..+6, interior and exterior tiles already computed, components (Command = bridge, Power, Bay…) | Station and ship boarding maps, inside and on the hull |
| Asteroids are full bodies with small surface grids (10–50 cells wide) | Asteroid battles reuse the planet pipeline |
| Battle instance plan, BattlePrompt, fleet stances, supply-limit decision | The same battle loop serves ground and boarding |

Missing today: troops, transports, invasion, garrisons, defensive buildings, any way for a world to change owner by force, and interiors.

---

## 2. The loop: from the galaxy into the fight

### 2.1 Getting there (4X layer)
1. **Troop transports** are a ship role. Cargo and Construction hulls get a *Troop Bay* component, which holds formations by size. Bigger hulls carry more.
2. **Orbit first.** A fleet with transports arrives at an enemy world. Landing needs *orbital control*:
   - no armed enemy ships or stations in orbit;
   - no planetary shield, or the shield is down.
   The space battle (instance or auto-resolve) settles this first.
3. **Plan the landing.** An *Invade* order opens the planet map (globe or 2D) in a landing mode:
   - **Enemy defences:** cities, defences, power and garrisons, as far as your survey and sensors reveal them.
   - **Landing zones (LZ):** you pick 1–3. Each shows its terrain, its distance to objectives, and how many ground batteries cover it.
   - **Landing method per formation:**
     - **Drop pods:** fast, can land inside a city, but scatter and carry no vehicles.
     - **Dropships:** need a clear, flat LZ and carry vehicles. Ground batteries can shoot them down on the way in.
     - **Spaceport capture:** if the spaceport has fallen, dropships land there safely.
4. **The prompt.** A battle starts and the Take command / Auto-resolve prompt appears, using the same BattlePrompt rules as space battles.

### 2.2 Zooming in and joining the fray
"Take command" plays one continuous camera move. The 4X game pauses, then:
- The camera dives through the planet's air shell, as `SurfaceCamera` already does.
- It sweeps down to the landing zone while the dropships' trails fall past it.
- At the bottom, it hands over to the battle scene, built from the same cells, so the ground under the camera is the same ground.
- The battle loads behind that move. Leaving the battle plays the move in reverse, back up to orbit.

**Joining a battle already running.** You can watch, and drop in between waves:
- An auto-resolved battle can be taken over at its next wave.
- A second player in co-op joins the side they're allied to.
- New ships arriving in orbit show a top-of-screen notice: *"Reinforcements: 2 dropships inbound, 40 s"*.

### 2.3 A planet is a campaign, not one battle
A world is too big for one fight. Each world is split into **regions**:
- one region around each seat: the Capitol, City Center or founded Town, plus its Power Infrastructure range;
- the countryside between seats is split into regions of about 20 cells across.

A battle is fought over **one region**. The planet map shows a front line between battles: every cell is owned, contested or held by the enemy.

- **Conquest:** the world changes owner when the attacker holds the Capitol region and any remaining defenders can no longer resist. The planet's garrison and militia strength drops below a threshold, and it can surrender.
- **Occupation:** a conquered world gets *occupation unrest* for a time, scaled by how much was destroyed and how many people died, before it produces normally.

---

## 3. Building the battlefield from the planet

### 3.1 Scale
- A battle region is about **24×24 surface cells**.
- Each cell becomes a **16×16 tile** patch of battle ground (one tile is about 2 m, so a cell is about 32 m and the field about 770 m square). The scale is a single constant to tune.
- **Height** is interpolated smoothly from the cells' elevation, plus local detail noise in the style of that terrain: dunes ripple, mountains get crags, hills roll.
- **Neighbouring biomes blend across a noisy edge** (§3.3), so there is no checkerboard.

### 3.2 What each terrain becomes

| Terrain (examples) | On the field | Infantry | Wheeled | Tracked | Walker/mech | Hover | Cover / sight |
|---|---|---|---|---|---|---|---|
| Plains, Grassland, Steppe, Savanna | Open ground, scattered rocks | 1 | 1 | 1 | 1 | 1 | Little cover; long sight lines (tank country) |
| Forest, Taiga, Jungle | Trees with trunks and canopy; jungle is dense | 1.2 | 3 / no (jungle) | 1.8 | 1.4 | 2 | Heavy concealment; trees block shots and can burn |
| Hills, Highlands | Slopes and ridges | 1.4 | 1.8 | 1.5 | 1.2 | 1.3 | Reverse slopes, high ground gives range and sight |
| Mountains, Canyon | Cliffs and passes | 2.5 | no | no | 2 | 3 | Choke points; cliffs fully block |
| Swamp | Shallow water and reeds | 2 | no | 2.5 | 1.6 | 1 | Concealment; heavy vehicles bog down |
| Desert, Dunes, SaltFlat | Sand ridges; salt flats are glassy | 1.3 | 1.5 (dunes 2) | 1.2 | 1.3 | 1 | Dunes give hull-down cover; heat haze cuts sight at range |
| Tundra, Snow, Glacier | Snowfields; crevasses on glaciers | 1.6 | 2 | 1.3 | 1.5 | 1 | Glacier crevasses are hazards |
| FrozenSea, Ice | Ice sheet | 1.3 | 1.5 | 1.5 | 1.5 | 1 | Ice cracks under heavy vehicles (weight check) |
| Ocean, Lake, Reef | Deep water | no (yes for aquatic races) | no | no | no | 1.2 | Amphibious units and hovercraft only |
| River | Shallow fords, deep channels | 2 at fords | bridges only | fords | 1.5 | 1 | Bridges are objectives |
| Beach, Island | Landing beaches | 1.2 | 1.3 | 1.2 | 1.2 | 1 | Open; classic amphibious assault |
| Volcanic (AshWaste, LavaRock, ObsidianFlat, Cracked) | Ash plains, black glass | 1.3 | 1.5 | 1.3 | 1.3 | 1 | Ash clouds cut sight; heat hazard |
| MagmaField, MoltenRock, Volcano | Lava channels | no | no | no | no | heat damage | Lava flows move during a battle (slowly) |
| GeyserField, CryoVolcano | Vents that erupt on a timer | 1.2 | 1.5 | 1.3 | 1.2 | 1 | Eruptions damage and hide |
| CrystalField, MetallicCrust | Crystal spires, metal plates | 1.3 | 1.5 | 1.3 | 1.2 | 1 | Crystals reflect energy weapons; metal crust blocks sensors |
| Crater, Regolith, Barren | Craters and rims | 1.2 | 1.4 | 1.2 | 1.2 | 1 | Crater rims are natural fortifications |
| Storm, GasClouds | Moving weather fronts | +sight penalty | | | | | Storms sweep the field, cutting sight and flying |

The numbers are a movement-cost multiplier ("no" = impassable). They start from the AutoRoads costs and become one data table, `GroundTerrainRules`. Roads multiply movement by 0.5 for every class.

### 3.3 Mixed terrain
- Every battle tile reads its nearest cell. Near a cell edge, a noise field decides which of the two neighbouring cells the tile belongs to. A forest meeting grassland makes a ragged treeline with outlying copses, not a square edge.
- Split cells (the existing `CellSplit` diagonals) keep their diagonal edges.
- Cover types are shown by **props**, not just by ground colour. Placeholder primitives come first; real models can be swapped in at one point, the way `SurfaceBuildings3D.Shape()` works today.

### 3.4 Different worlds play differently

| World condition (from the 4X data) | Effect in battle |
|---|---|
| Gravity (body mass vs the species' cradle mass) | Heavy worlds: slower infantry, shorter jumps, shorter artillery range, and vehicles need more power. Light worlds: long jumps, longer artillery range, and wreckage flies. A race far from its cradle mass tires (a stamina penalty) |
| Air (`atmospheres`) | None or thin: sealed suits required (unsealed units can't deploy), no fire spread, no smoke screens, lasers stay sharp, no aircraft. Thick: slower shells, aircraft fly better, smoke lasts, sound carries |
| Temperature (per cell) | Outside the species' tolerance band, units lose stamina and morale over time unless their armour is environmental. Night and day come from the planet's spin and tidal lock |
| Ocean worlds | Island-hopping and amphibious landings. Aquatic races move through water and can hide in it |
| Volcanic worlds | Lava hazards, geysers and ash storms. Pyrothians ignore the heat |
| Ice worlds | Cracking ice, whiteouts and crevasses. Cryithn tunnel |
| Asteroids | See §7.1 |
| Gas giants | No ground. Only floating stations and cloud cities (later; uses the boarding rules in §7.2) |
| Biosphere active | Living ground: forests regrow between battles, and some species' plants fight back (Sylvans) |

**Species on the ground** (from their existing stats):
- Pyrothians (durability 10): heavy, slow, fireproof shock troops.
- Aquarii: amphibious; strongest on ocean worlds.
- Cryithn: burrow under the battlefield and come up behind lines.
- Sylvans: forest camouflage, and forests regrow and heal them.
- Terrans: balanced, the best vehicle crews.

---

## 4. Cities, farms and utilities on the battlefield

Every building already on the planet stands on the battlefield, at its footprint cells, scaled up.

| On the planet | On the battlefield | Why it matters |
|---|---|---|
| City / CityBlock / Town / Settlement | Streets on a grid, built from the footprint cells, with buildings of several storeys. A City is dense and tall, a Settlement low and sparse | Buildings can be garrisoned (infantry fire from windows), block sight, and can be destroyed into rubble, which is still cover. Vehicles are channelled into streets, so a city is an infantry fight |
| Capitol / CityCenter / PlanetaryAdministration | A plaza with a landmark building | The main objective. Holding it is what conquers a region |
| Farm (painted fields), IrrigationHub, HydroPump | Crop rows, irrigation canals, silos | Tall crops conceal; canals are trenches. Fields can be burned (smoke, then a famine penalty afterwards) |
| Mines, DeepCoreMine | Pit, headframe, tunnel entrances | Tunnels link points across the map, giving defenders hidden routes. Cryithn use them best |
| Power plants (fission, fusion, geothermal, solar, wind) | Plant buildings, cooling towers, panel fields, turbines | Objectives. Destroying or capturing one turns off every defence in its Power Infrastructure range. A fission or fusion plant can melt down (a hazard area, and a big penalty for the attacker after the battle) |
| PowerNode, power lines | Pylons and cables | Cutting a node drops power downstream (shown live on the battlefield) |
| Roads, Interstate | Paved roads | Fast movement; bridges are objectives |
| Spaceport | Landing pads and a control tower | Captured, it is a safe landing zone for the attacker's dropships |
| StorageDepot / StorageFacility / LogisticsHub | Warehouses | The defender's supply. Capturing one gives its supply to the attacker |
| Factory, Refinery, Shipyard | Industrial blocks | Hard cover. Damage costs output after the battle |
| Research buildings | Labs | Capturing them may steal one tech (a small chance) |
| New military buildings (§5) | Bunkers, batteries, shield domes, walls | The defence itself |

**Civilians.** Population sits in city buildings. Fighting in a city costs population, written back as `population` loss and unrest, and the town visibly evacuates (columns of civilians on the roads at the start of a battle). Bombarding a city from orbit wins fights but costs the attacker the world's productivity and loyalty afterwards.

**Damage is written back** to the 4X world: building `health`, population, burned farms, a destroyed bridge (which breaks the road), and a melted reactor (a ruined area that needs cleanup).

---

## 5. Invaders and defenders play differently

| | Attacker (invader) | Defender |
|---|---|---|
| Forces | Only what the transports carried, plus reinforcement waves from orbit | A garrison from barracks, militia raised from the population (more people means more militia; scaled by durability), plus everything already built |
| Supply | The supply landed with the force, drawn down by firing, moving and healing. More drops refill it. It runs out, which is the attacker's clock | Drawn from the planet's storage depots while they are connected to the fight. Effectively plentiful unless the depots fall |
| Knowledge | Sees only what scouts, orbital recon and sensors reveal (fog of war) | Sees its whole territory and knows the ground |
| Fire support | Orbital strikes from ships in orbit with Bombard weapons: powerful, delayed, and causing collateral damage | Ground batteries, artillery parks and shield domes, all needing power |
| Positions | Lands in the open and must make its own cover | Prepared: bunkers, trenches and walls, all built in the 4X layer before the war |
| Goal | Take objectives before supply runs out | Hold out, break the landing, or make the attack too costly |
| Typical play | Fast, aggressive: cut power, take the spaceport, then the capitol | Patient: hold choke points, counter-attack landing zones, starve the attacker |

**New defensive buildings** (a new military category with techs; part of G2):
- **Barracks:** raises and holds the garrison; more barracks mean a bigger garrison.
- **Ground Battery:** shoots transports and dropships on the way in, and ships in low orbit.
- **Planetary Shield Generator:** a dome over its Power Infrastructure range that blocks bombardment and drop pods, and must be taken down from the ground (or broken by enough fire from orbit).
- **Bunker / Fortified Position / Wall:** hard cover and a strongpoint.
- **Militia Armoury:** more and better militia.
- These need power, and depend on the Power Infrastructure network already built.

---

## 6. How a battle is won: objectives, not just kill counts

Battles use Raptok's bars:
- **Blue / Red main bars:** each side's total strength (unit health).
- **Green bar under each:** that side's supply.
- **No time limit.**

**A side loses when any of these happens:**
1. Its strength bar is empty, or below its **break point**: about 30% of its starting strength (morale; the units rout).
2. Its supply bar is empty (out of ammunition, fuel and medical supplies). Units fall back or surrender; some try to flee to a dropship or the countryside.
3. The other side completes the **objective victory** for this battle type (below).

**Objectives per battle type:**

| Battle | Attacker wins by | Defender wins by |
|---|---|---|
| Landing (first battle) | Holding the LZ for a time while its supply holds up, which makes a beachhead | Destroying or forcing back the landing |
| City assault | Holding the seat plaza plus a majority of the capture points (power plant, spaceport, depot) for a time | Holding the seat until the attacker breaks or runs out of supply |
| Countryside | Holding a majority of the region's capture points | The same |
| Raid / sabotage (small forces) | Destroying a named target (shield generator, reactor, battery) | Defending it |
| Station / ship boarding | Holding the bridge for a time, or destroying the reactor | Clearing the boarders |

- **Capture points** are taken by standing in them uncontested, and fill a ring.
- **Units rout before they die to the last soldier.** Routed units flee toward their spawn or retreat point. Encircled routed units can **surrender** and become prisoners: they can be traded back or ransomed, and hold some intelligence value.
- **Partial results are normal.** A beachhead that holds but doesn't take the city makes the region *contested* on the planet map, and the next battle starts from those lines.

**Auto-resolve** uses the same factors: strength, supply, terrain, fortifications, power, species fit and objectives. The result is the same kind of `BattleResult` (losses, regions changing hands, buildings damaged, population lost), so both paths feed the 4X world the same way.

---

## 7. Beyond planets

### 7.1 Asteroids
- Small surface grids (10–50 cells) mean a whole asteroid can be one battlefield, small enough to wrap round. The horizon is close, and you can walk round the rock.
- Micro-gravity: infantry move in long jet-pack bounds; ground vehicles must be tethered walkers or hover sleds; a missed jump drifts away.
- No air: sealed suits only, no smoke, no fire, and sound only through the ground (the audio design can play with this).
- Mining outposts and asteroid bases are the targets. Tunnels through the rock make an underground layer.
- Spin: the rock's rotation brings the star over the horizon. Facing the sun blinds sensors, and the dark side is pitch black.

### 7.2 Boarding ships and stations: outside on the hull, then inside
This was decided as *later* (decisions item 10), but the design is here so the pieces fit:

1. **Disable first.** A ship or station can be boarded when its shields are down and either its engines are disabled or it is a station.
2. **Boarding craft.** Boarding pods (fired from a Bay component) or assault shuttles dock or punch through.
3. **Hull map.** It is built from the **ship design itself**:
   - The exterior tiles (already computed by the designer's flood fill) make a walkable hull surface in magnetic boots.
   - Turrets, sensors, thrusters and armour plates become cover and objectives. Disabling the point defence lets more boarders land.
   - Breaching is done through airlocks, hangar bays, or breaching charges on weak plates.
   - **Fighting on the outside of a station and working your way in** is exactly this layer: vacuum, no sound, the planet turning below, and enemy boarders coming over the horizon of the hull.
4. **Interior map.** Built from the design's **interior tiles per z layer**:
   - Each layer is a deck.
   - Components become rooms: Command is the bridge, Power the reactor, Bay the hangar, Weapon the turret rooms.
   - Corridors are generated between rooms, and ladders or lifts between decks.
   - It is close-quarters fighting: doors, bulkheads, and depressurising a section (blowing a door vents its compartment).
5. **Objectives.** Take the bridge (capture the ship or station), or overload the reactor and get out (destroy it), or hold out until rescue (the defender).
6. **Result.** A captured ship joins your fleet, damaged. A captured station changes owner.

This makes the ship and station designers do double duty: how you lay out a station shapes how it defends against boarders. A bridge buried deep inside is harder to take.

---

## 8. Controlling the fight
Both modes are on at once (decisions "Control"):
- **RTS command:** select squads, platoons and battalions; give formation (line, column, wedge, spread), stance (assault, hold, defensive, skirmish, hold fire) and move/attack/capture orders. Waypoints and queued orders work like StarCraft or the Warhammer RTS games.
- **Direct control:** possess one unit, such as a soldier in third person or a tank, mech or artillery spotter. Nearby squads follow your lead. Leave it at any time.
- **Pause and slow motion** (single-player) for orders.
- **Unit caps:** units over the cap wait in reserve and are called down as others fall, with a notice.

---

## 9. Ground units (summary; designers in G5)
From decisions item 9:
- **Infantry kits** (designer): primary and secondary weapons, a support (heavy) weapon, armour (light, medium, heavy, sealed, powered), and a battle-equipment slot (deployable shield, weapon platform or artillery tripod, sensor drone, jump pack).
- **Vehicles** (designer): pick a chassis, then add parts.
  - Chassis types: wheeled, tracked, hover, walker/mech with leg and arm parts, spider legs for some species; aircraft and VTOL later.
  - Parts: turret and weapons, armour by facing, engine, sensors, transport bay.
- **Formations:** squads (about 8 infantry or 1 vehicle), platoons and companies. A **division** is the 4X unit that rides in a transport bay. It is a template of companies.
- **Starter templates per race** let G1–G4 work before the designers exist.

---

## 10. Persistence and the 4X side
- Per world, saved: region control (owned / contested / enemy), each region's garrison and militia strength, defences, and occupation unrest.
- `BattleResult` (ground): losses per side, capture points held, regions changing hands, building damage, population loss, burned fields, a ruined reactor area, and prisoners.
- The planet map gets a **front line lens**, and an invasion status in the planet panel.

## 11. Performance
- One battle region, about 770 m square, built from about 576 cells, is cheap to generate.
- Unit LODs: full models near the camera, impostors and squad icons far away (decisions item 8).
- Per-player rendering in co-op follows each player's graphics settings.
- Props are GPU-instanced per type (trees, rocks, crops).
- Buildings come from the same placeholder-first pipeline as `SurfaceBuildings3D`.

## 12. Build order
| Stage | What | Needs a battle scene? |
|---|---|---|
| **G1** Invasion loop (4X) | Troop Bay component; division templates per race; garrison and militia per world; Invade order with landing-zone pick; orbital-control check; **auto-resolved** ground battles over regions; conquest changes a world's owner, with occupation unrest. Playable end to end with auto-resolve | No |
| **G2** Defences | Barracks, Ground Battery, Shield Generator, Bunker, Militia Armoury, with techs and power hookup; batteries fire on transports | No |
| **G3** Battlefield builder | Region → 3D battle ground (height, terrain blend, props, buildings as structures); a dev viewer to fly over it | Builds it |
| **G4** Battle scene, RTS | Instance load and return, units, movement over the terrain cost table, combat, capture points, blue/red/green bars, rout and surrender, reinforcements and notices | Yes |
| **G5** Designers | Infantry kit designer and vehicle designer (chassis, legs, turrets) | Yes |
| **G6** Direct control | Possess a unit (third person, vehicle) | Yes |
| **G7** Asteroids | Micro-gravity movement, tunnels, sun-blind | Yes |
| **G8** Boarding | Hull map and interior decks from ship designs; boarding pods; capture | Yes |

G1 and G2 make invasion a real part of the 4X game right away. G3 and G4 add the battles Jacob described.

## 13. Questions for Jacob and Raptok
1. **Battle scale:** is a region of about 770 m square (24×24 cells) the right size for a battle, or should a battle cover a whole city's area (bigger, longer battles)?
2. **Conquest:** take the Capitol region and break organised resistance, or require every city?
3. **Civilians:** should population fight as militia by default, or only with a policy or tech? How harsh should the penalties for civilian deaths and burning farms be?
4. **Orbital strikes during a ground battle:** allowed freely (at a collateral cost), or only on targets your units have spotted?
5. **Prisoners:** keep surrender and prisoners (trade, ransom), or just rout and retreat?
6. **Asteroid and boarding battles:** asteroids with G7 after the planet battles, and boarding (G8) last, as decided?
7. **Aircraft:** should ground battles have aircraft and VTOLs (gunships, transports), and in which stage?
8. **Direct control:** third person only, or first person too?
