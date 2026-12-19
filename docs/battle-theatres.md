# Battle theatres: space, ground, stations, asteroids, underwater (draft, 2026-12-18)

Jacob: "Please keep working on the assets and stuff for the space game. Think through the space battles and
ground battles and the space station battles and asteroid battles, and maybe even under water battles."

This document ties together `combat-instance-design.md` (the battle instance, space side) and
`ground-warfare-design.md` (the ground side). It sets out what each **theatre** plays like, what makes it
different, and the **assets** each one needs. The aim is that the theatres share one engine (units,
orders, the blue/red/green bars, `BattleResult`) and differ only in their medium, their map and their
pieces.

---

## 0. One battle engine, five media

| | Space | Ground | Station / boarding | Asteroid | Underwater |
|---|---|---|---|---|---|
| Medium | vacuum, 3D | air (or none), 2.5D on terrain | vacuum outside, air inside | vacuum, micro-g, wraps round | water, 3D in depth bands |
| Map from | the system around the fight | a region of the planet grid (G3) | the station or ship **design** | the whole rock's grid | a sea region of the planet grid |
| Seeing | sensors, star glare, nebulae | line of sight, weather, night | line of sight, doors | sun side / dark side | **sonar**, light dies with depth |
| Moving | thrust, inertia | terrain cost table | magnetic boots, corridors | jet-pack bounds, tethers | buoyancy, currents, depth limit |
| Cover | rocks, planets, wrecks | terrain, buildings | hull fittings, bulkheads | craters, tunnels | trenches, kelp, thermoclines |
| Win by | supply out, rout, objectives | capture points, break point | bridge, reactor, hold out | outpost, drills, landing pad | domes, cables, convoy |

Every theatre uses the same pieces:
- **Bars:** blue (us) and red (them) strength bars with green supply bars under them (Raptok's War Thunder
  ask). The break point is about 30% (ground §6). Supply out means you lose.
- **Orders:** RTS command (select, formation, stance, move/attack/capture) plus direct control.
- **Reserves and reinforcements:** units over the cap wait in reserve. Reinforcements arrive with a notice
  at the top of the screen.
- **`BattleResult`:** losses, what changed hands, damage written back to the 4X world.
- **Asset swap table:** every model comes from one table (type → generator). Procedural placeholders are
  built first, and artist models drop in later without code changes. Building models already work this
  way (`BuildingModels`).

---

## 1. Space battles

**Play.** Fleets meet inside an engagement volume around the contact point. The map holds the real things
nearby:
- planets and moons (obstacles, with gravity wells that bend fast movers);
- a belt or ring section (physical rocks: cover and ambush);
- stations and their guns;
- wrecks from earlier fights (they persist as a debris field).

Stances (Aggressive / Defensive / Evasive / Hold fire) already exist and drive the AI.

**What makes it play well:**
- **Ranges and roles:**
  - Long-range lances and railguns at the back; brawlers and carriers in the middle.
  - Fighters and bombers swarm, and point defence and flak counter them.
  - Torpedoes are slow and lethal, so you dodge or shoot them down.
- **Facing matters:**
  - Shields and armour are set per side; turrets have arcs (built).
  - Turning to bring broadsides to bear is a real decision.
- **Sensors:**
  - Star glare blinds a ship facing the star, and a nebula cuts the sensor range.
  - A ship running cold (engines off) is hard to see.
  - This gives ambushes behind moons.
- **Leaving:** a jump-out vector (FTL charge time) means retreat is a decision, not a button. Supply is the
  clock.
- **Ramming and boarding hooks:** a disabled hull can be rammed or boarded (§3).

**Assets needed:**
- Weapon effects per family:
  - laser beam with heat shimmer;
  - railgun tracer with a muzzle flash and recoil;
  - missile and torpedo with exhaust trails;
  - flak bursts; PD tracers;
  - plasma bolts; ion arcs.
- Hit effects:
  - a shield hex ripple at the hit point (exists as `ShieldBubble`; needs a ripple);
  - armour sparks and molten scars that stay on the hull;
  - hull breaches that vent atmosphere and flicker the lights;
  - fires inside breaches (they burn out in vacuum).
- Death effects:
  - Small ships pop; capital ships break up into sections (wreck pieces exist), followed by a reactor
    flash, a shockwave ring and a lingering glow.
  - Escape pods fly out of dying ships. They can be rescued or captured later.
- Fighters, bombers, boarding pods, mines and sensor buoys (small hull models).
- Jump-in and jump-out flashes per FTL type (jump drive flash, hyperlane streak, wormhole iris).
- The battle HUD:
  - the bars; the reinforcement banner;
  - a minimap of the volume with height stalks;
  - a target lead marker; arcs on the selected ship.

---

## 2. Ground battles

Fully designed in `ground-warfare-design.md`. G1 (invasion loop) and G3 (battlefield builder) are built.
The open asset list for the ground:
- **Units, as models:**
  - Infantry by kit (light, medium, heavy, sealed, powered armour) and by species silhouette.
  - Vehicles by chassis: wheeled, tracked, hover, walker/mech, spider legs.
  - Artillery, AA, transports, drop pods, dropships.
  - Squad banners in faction colour for the far LOD.
- **Buildings as cover and objectives:** the shared building library (`BuildingModels`, in progress), with
  damaged and rubble stages.
- **Battle marks:**
  - craters that stay on the terrain; scorched ground; burning fields;
  - smoke columns visible from far away; tracks in mud and snow.
- **Weather in battle:** rain and snow particles, sandstorms that cut sight, lightning that lights the
  field.

---

## 3. Station battles (and boarding big ships)

A station fight has **three phases**, and you can stop after any of them:

1. **Siege (space).**
   - The station's guns, shields and defence platforms against your fleet; this is §1 with a fortress in
     it.
   - Knocking out the shield generators and point defence opens the way for boarding.
2. **On the hull (vacuum).**
   - Boarding pods and shuttles land on the hull. The hull map is the design's **exterior tiles** (ground
     §7.2): a walkable skin in magnetic boots.
   - Cover and objectives come from the design itself:
     - radiators and solar wings;
     - antennae and sensor dishes;
     - turrets that are still firing;
     - docking arms and trusses.
   - It's silent (sound only through the boots). The planet turns overhead, and the station's spin moves
     the sun across the sky, so a shadow line sweeps over the fight.
   - Breaching points: airlocks, hangar doors, or charges on weak plates.
3. **Inside (air, until it isn't).**
   - Decks come from the design's z layers, and rooms from its components:
     - Command is the bridge, Power the reactor, Bay the hangar;
     - weapons get magazines, habitats get quarters;
     - cargo bays are wide open rooms.
   - Corridors join the rooms, with lifts and ladders between decks.
   - Close-quarters play:
     - doors and bulkheads, held or welded;
     - vent a section (open the outer door: everything not sealed is blown out);
     - cut the power (lights fail, turrets go dark, and night-vision kits matter);
     - gravity plating can fail, so the fight goes weightless.
   - **Objectives:** take the bridge (capture), overload the reactor and get out before it blows (destroy),
     or hold out until relief arrives (defender).

**Assets needed:**
- A station module kit:
  - habitat ring segments, spokes, docking ports and arms;
  - truss lattices; solar wings and radiators;
  - gun and missile platforms; shield emitters;
  - a hangar mouth; a command spire; reactor domes.
- Hull surface dressing: panel lines, hand rails, tether points, hatches, warning stripes, lights.
- An interior kit:
  - corridor pieces (straight, corner, T, cross, lift shaft);
  - door and bulkhead (open, closed, welded, blown);
  - room dressings: bridge consoles, a reactor core, hangar gantries, cargo crates, bunks, mess tables,
    and a medbay.
- Effects:
  - breach charge; vent-out (debris and bodies sucked out, a frost plume);
  - sparks from cut power lines; emergency red lighting; zero-g drifting debris.

---

## 4. Asteroid battles

**Play.**
- **The whole rock is the map.** It's small enough to walk round: a 10–50 cell grid, wrapping round, so
  the horizon is close.
- **Micro-gravity:**
  - Infantry move in long jet-pack bounds; a missed bound drifts off (recover it or lose the unit).
  - Vehicles are tethered walkers or hover sleds. Heavy guns push the firer back.
- **No air:** sealed suits, no smoke, no fire. Explosions throw dust that hangs in the air for a long time
  and blocks sight (this becomes cover).
- **Spin:** the star rises and sets every few minutes. Facing the sun blinds sensors, and the night side
  is pitch black, which suits ambushes.
- **Underground:** mining tunnels and caverns are a second layer, joined by shafts.
- **Targets:** mining outposts, refineries, the landing pad (hold it to bring in reinforcements), the
  drills (wreck the economy without taking the rock).

**Assets needed:**
- The asteroid itself: the existing `AsteroidMesh` shapes and `AsteroidRock` shader at battle scale, with
  a crater field, boulders, regolith dust and ice patches on cold rocks.
- An outpost kit:
  - habitat domes and pressurised tubes; drill rigs;
  - conveyors and ore silos; a refinery; landing pads with lights;
  - tether masts with lines between them; antenna masts; floodlights.
- Tunnels: tunnel mouths, braced shafts, cavern lights, rail carts.
- Effects: jet-pack puffs, hanging dust plumes, a tether line snapping, sun glare flare.

---

## 5. Underwater battles (new)

Where they happen:
- ocean worlds and the sea regions of any world with an ocean;
- under the ice of frozen moons (an ocean under a shell, Europa-style);
- methane or ammonia seas on alien worlds, with the same rules and different colours.

**Play.** The sea has **depth bands**: surface, shallows (to about 50 m), mid-water, deep, and trench.
Units live in a band and change bands over time. What makes it its own game:
- **Sonar, not sight:**
  - Light fades with depth (red goes first, then everything), so below the shallows you fight on sonar
    contacts.
  - **Active sonar** (a ping) shows everyone near you, and also shows you to them. Passive listening is
    quiet but vague.
  - A **thermocline** (a layer of water at a different temperature) bends sound: hide under it.
- **Pressure:** every hull has a crush depth. Divers and light craft stay shallow, and armoured subs go
  deep. Aquatic species (the swimming races) ignore some of this. They are the natural defenders, and
  their cities are on the seabed.
- **Currents** push slow units. Kelp forests and reefs block sonar and line of sight. Trenches are cover.
- **The surface is a front:**
  - Surface ships and aircraft fight from above with depth charges and torpedoes; subs fire up at them.
  - Orbital fire can't reach the deep, so the sea is the last refuge of a conquered world.
- **Targets:**
  - domed seabed cities and farms (kelp farms, fish pens);
  - power and data **cables** along the seabed (cut them to black out a coastal city);
  - geothermal vents (power);
  - harbours and sub pens on the coast;
  - convoys crossing the region.

**Units (start with templates; the vehicle designer gains a "hull: submersible" chassis later):**
- divers with scooters; mini-subs; attack subs; a heavy "boomer" sub with missiles;
- surface patrol boats; a hover transport that crosses from land to sea;
- mines, sonar buoys, torpedo turrets on the seabed;
- aquatic species infantry: they swim at full speed and fight without suits.

**The battlefield** is the G3 builder's region with the ocean cells turned inside out:
- The seabed is the terrain mesh. Depth comes from the elevation below sea level, scaled by depth bands.
- The surface is a ceiling seen from below: a bright moving sheet, with the sun's disc blurred through it
  (Snell's window).
- Coast cells become beaches and cliffs rising out of the water: amphibious landings link the land and
  sea battles.
- Buildings on ocean cells become seabed structures: domes, pens, kelp farms, cable runs.

**Assets needed:**
- Seabed: sand ripples, rock, silt; caustic light patterns that fade with depth.
- Props:
  - kelp (sways with the current); coral and reef shelves; sea grass;
  - boulders, vents with shimmering plumes, wrecks (sunk ships, crashed starships);
  - alien versions (glowing fronds, crystal reefs).
- Water volume:
  - depth fog (colour by the world's sea colour, darkening with depth);
  - god rays from the surface; drifting particles (marine snow); bubbles from units and vents;
  - the surface ceiling from below.
- Structures: pressure domes with lit windows, tube corridors, sub pens, a kelp farm grid, fish pens,
  cable lines with junction boxes, sonar towers.
- Effects: torpedo bubble trail, a depth charge's slow boom and its pressure ring, sonar ping rings
  (gameplay overlay), a crushed hull's implosion, a sub's ballast blow.
- **Life:** fish schools that scatter from explosions, and big creatures far off (a leviathan in the
  murk). Ambient, not units.

---

## 6. Build order (assets first, then the playable instance)

| Stage | What | Depends on |
|---|---|---|
| A1 | Shared building library (in progress) | G3 |
| A2 | Ground unit models: infantry by kit and species, vehicles by chassis, transports and pods, plus a unit gallery | — |
| A3 | Underwater battlefield mode in the G3 viewer: seabed, caustics, depth fog, kelp and coral, domes, the surface from below. **First pass built 2026-12-18** (see below) | G3 |
| A4 | Asteroid battlefield (whole rock, wraps round) with the outpost kit, and the station hull battlefield from a ship or station design | G3, ship designs |
| A5 | Space battle effects: shield ripple, breaches and venting, capital ship break-up, escape pods, jump flashes (**built 2026-12-18**: `SpaceFx`, `SpaceFxFamilies`, `SpaceFxShowcase`, hex ripple in `ShieldBubble`) | `ShipCombatFx` |
| A6 | Station module kit and interior kit (decks from a design) | A4 |
| G4+ | The battle instance (`combat-instance-design.md` stages 1–3, ground G4), then G5–G8 | above |

**A3 as built (2026-12-18).**
- Seabed: ocean depth comes from the cell's elevation below sea level (`BattlefieldBuilder.SeaDepthMetres`), capped by a shelf ramp near land; sand ripples, rock, silt swells, deep trenches and stepped reef shelves (`SeabedDetail`).
- Props and structures: `BattlefieldSeabed.cs` (kelp, sea grass, coral, reef shelves, boulders, vents with plumes, wrecks; alien fronds and crystal reefs). Buildings on ocean cells become domes with tube corridors, kelp farms, fish pens and power hubs, with cables to the coast. `StampDemo` stamps a colony where none is built.
- Going under: `BattlefieldUnderwater.cs` adds sea-coloured depth fog, dimming light, light shafts, marine snow, bubbles, fish schools and a creature in the murk. The terrain and sea-life shaders draw caustics, and the water shader's underside pass draws Snell's window.
- Dev: Sandbox "Sea battlefield + dive", `BattlefieldViewer.OpenSea(body)`, `BattlefieldViewer.Dive(metres)`. Z/X sink and rise.

**Station takeover progression fix (2026-12-18).** Test runs stalled after one of the two control nodes. There were three causes:
- The garrison's endless waves appeared at the north spine junction. That is one corridor from Node B and on the only road to it.
- Squads under fire all sat in cover in their own room, waiting until no enemy was in sight.
- In stage 2, waves appeared inside the bridge's capture ring.

Changes, all in `StationAssault`:
- The garrison now has a finite reserve (12; waves only while fewer than 12 red are alive).
- Waves muster only in a corridor near the bridge door, with no boarder within 28 m. In stage 2 they muster in the bridge until a boarder gets in.
- Waves muster 10 s slower for each control node lost.
- Interior squads bound forward under fire (`GcSquad.pushUnderFire`) and take cover inside the ring of the point they are taking.
- Points from a finished stage stop drawing squads back (`GcObjectives.Point.bias`).
- Rebalance after the first Editor soak (0 of 4 runs past the nodes; red fielded 35–38 against blue's 22–29). Changes:
  - Blue gets 24 tickets, plus 6 more and an immediate wave for each stage taken.
  - Blue waves come every 20 s while fewer than 9 AI boarders are alive.
  - A captured node's security sentry turns to blue.
  - Red waves reinforce the current stage's red-held point and counter-attack only when it has fallen.
  - The reactor has a guard of 4 and one sentry, and a 30 s hold.
  - Defeat comes when tickets are gone and 3 or fewer boarders are standing.
- Movement passes (third and fourth soaks):
  - Soldiers inside a station route through doorways instead of steering straight at targets behind a wall.
  - A squad that hasn't gained 2 m along its path in 15 s re-plans; the second time, it heads straight for the point and rushes.
  - A squad moves on once half its members reach a waypoint.
  - No wiggle-jumps in low gravity, and vaults are scaled to local gravity.
  - Blue reinforcements arrive beside the boarder nearest the current objective.
  - `Soak` now defaults to 420 s and reports stage durations and where each squad ended.

Test hooks:
- `Simulate` lists timed events: captures, stage changes and waves.
- From the siege, `Simulate` launches the boarding run and carries on inside after the breach.
- `StationAssault.Soak(runs, seconds, phase)` runs fixed-seed takeovers and reports the stage each one reached.

## 7. Questions for Jacob and Raptok
1. **Underwater:** worth a full theatre (subs, sonar, seabed cities), or just underwater *terrain* inside
   ground battles (shallow crossings, amphibious landings)?
2. **Aquatic species:** should their cities be on the seabed by default, so an invasion of a water race
   *must* go underwater?
3. **Escape pods:** a real thing to rescue or capture (prisoners, crew experience), or effect only?
4. **Station phases:** can a player stop after the siege and just destroy the station, or should capture
   always be offered first?
5. **Weightless interiors:** when the gravity plating fails, should the fight turn fully 3D (walls and
   ceilings), or stay on the deck with "floaty" movement?
