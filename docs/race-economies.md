# Race economies: five ways to run a civilisation

Status: **design proposal, 2026-12-10.** Waiting on Jacob and Raptok to review. Sylvans (§6) are already being built as the first race, on the shared framework in §8.

## 0. The idea in one paragraph

Today every race plays the same economy: mines make metal, power plants make energy, farms set a food ceiling, and everything costs metal + energy. Races differ in climate, art, and a couple of unique buildings. The proposal: each race runs a **different economic loop** grounded in its biology:

- what keeps its people alive;
- what it builds with;
- where its power comes from;
- how its industry turns one into the other;
- how its society grows and decides.

All five share the same map, tiles and indexes. The differences live in one per-species profile (§8), so the game stays one game, but a Pyrothian world and a Sylvan world should *play* differently, not just look different.

Design rules I held myself to:
1. **Each loop comes from the race's biology.** If you can't say why a race works this way from its description, it's wrong.
2. **One new thing to learn per race, not five.** Each race gets one signature resource and one signature mechanic. Everything else is the shared economy with different weights.
3. **Every strength has a matching weakness on the map.** It should push the race toward different worlds, different indexes and different expansion shapes.
4. **The race techs we already have (TR_/AQ_/PY_/CR_/SY_, tech-tree-v2 §2.4) stay valid.** This design gives them more to hook into.
5. **Save-safe:** enums append-only, new fields default to "behaves like today".

## 1. Side-by-side

| | Terrans | Aquarii | Pyrothians | Cryithn | Sylvans |
|---|---|---|---|---|---|
| **Body** | carbon, warm, water | amphibious, gilled | silicon crystal | ammonia, cryogenic | photosynthetic plant |
| **Life need (per pop)** | Food + Water | Food + *wet world* | **Heat** (no food, no water) | very little Food; must stay cold | Light + Water (Food is their stockpile) |
| **Builds with** | Metal → **Alloys** | Metal + **Nacre** (grown reef shell) | Metal + **Crystal** (grown lattice) | **Ice** (volatiles) + Metal | **Biomass** (= Food) + a little Metal |
| **Power from** | the grid: combustion → fission → fusion | tide, ocean heat (OTEC), hydro | magma and vents: geothermal *is* their power | radio-thermal decay + superconductors: low draw rather than high output | sunlight: Sun Groves, Solar Index |
| **Industry** | factories, refining, specialised worlds | wet chemistry, seafloor dredging | forges and smelting, no power needed | slow precision fabrication underground | growing vats: buildings and ships are grown |
| **Society** | republic: happiness drives output | brood clans: population *is* the economy | castes: few, near-immortal workers | gerontocracy: elders grow wiser and more productive | root network: worlds share, the collective decides |
| **Signature resource** | Alloys | Nacre | Crystal | Ice | Biomass (the Food stockpile) |
| **Signature mechanic** | World Specialisation | Spawning Seasons and Crowding | Heat Budget | Elder Wisdom | Maturing Growth (buildings grow up) |
| **Wants worlds with** | temperate, mixed indexes | water coverage, Hydro Index | Geothermal Index, hot volcanic | cold, ice, dark outer system | Solar Index, Fertile ground |
| **Weak at** | nothing outstanding, nothing terrible | dry worlds, heavy industry | breeding, cold, research in Society | breeding, heat, speed of everything | dark systems, minerals, fire |
| **Ships** | modular, repairable, balanced | water-filled, self-sealing, Water as propellant | heavy armour, slow, magma reactors | efficient, long range, precise | grown hulls that regenerate, cheap seed-pod weapons |

## 2. The shared base (what all races keep)

- **Resources everyone has:**
  - Metal, Energy, Water, Research (3 pools), Labor, Industry, Storage.
  - **Food becomes a stockpile for everyone**, so it can be spent. Each world's surplus (made − eaten) flows in, it's capped by Storage, and it's saved.
  - Races that don't eat (Pyrothians) simply don't use it.
- **One signature resource per race**, shown in the HUD's sixth slot with that race's name and icon. It is one stockpile field whose *meaning* depends on species. This avoids adding five resources that four races ignore.
- **Costs go through one conversion** (`SpeciesEconomy.Cost`). A building or ship has a base "value" (today's metal + energy). Each race's profile splits that value across its own materials. Terrans' split equals today's numbers exactly, so nothing changes for them until we choose to change it.
- **Indexes stay shared:** Solar, Wind, Geothermal, Fertile, Hydro, minerals. Each race just *weights* them differently, because each race builds different things on them.

## 3. Terrans: the generalists who specialise

**Fantasy:** a flexible, curious, technological republic. The reference economy that every other race is a deviation from.

- **Need:** Food + Water (the existing WaterSupply; Terrans already drink).
- **Build with:** Metal and Energy. From mid-game, **Alloys**: a Factory turns Metal into Alloys. Alloys are what advanced buildings, big hulls and high-tier blocks cost. This is the Terran signature resource: industry is a real chain (ore → metal → alloys), not one step.
- **Power:** the full grid we already have: Combustion → Steam → Fission → Fusion, with Power Distribution adjacency. Terrans get the best version of it (+10% grid output). Other races get alternatives instead of upgrades.
- **Signature mechanic: World Specialisation.** Any colonised world can be designated *Industrial*, *Research*, *Agricultural* or *Fortress* in its Planet View.
  - A designated world gets +25% to that category and −10% to others.
  - Changing a designation takes 30 days.
  - This is the "intelligence" fantasy: they don't change their bodies, they organise.
- **Society:** a republic. Satisfaction above 70% gives +10% to all output. Below 40% costs output and slows research. Terrans are the race for whom happiness matters most, and their unique buildings support it: Arcology (dense housing + Satisfaction) and a new **Civic Forum** (Satisfaction + Society research).
- **Tech:** best general research (+8% via TR_METHOD already). Their race techs push grid, alloys, modular repairable ships.
- **Ships:** modular plating, fast repair, Alloys for big hulls and advanced blocks.
- **Plays like:** the familiar 4X economy, with a smart layer (specialisation) on top. Good first race.

## 4. Aquarii: the tide that fills every basin

**Fantasy:** amphibious brood clans. They win by *numbers* and by owning the water.

- **Need:** Food, plus a **wet world**. A world's water coverage (or a Hydro Pump / Desalination Plant on a dry world) caps how many Aquarii it can hold. They don't drink from the stockpile; they *live in* the water.
- **Build with:** Metal + **Nacre**. Nacre is mother-of-pearl shell grown on **Spawning Reefs and Nacre Beds** (new, painted on shallow water like a farm, read off the Hydro Index). Nacre replaces most of the Metal in their buildings, because their cities are grown reef. Metal still comes from **Seafloor Dredges**: a mine that sits on water tiles and reads ocean depth instead of mineral ground.
- **Power:** **Tidal Generators** (exists; a moon makes them stronger), **OTEC plants** (ocean thermal: water tiles between a warm surface and cold deep, so best on temperate ocean worlds) and hydro. Solar and combustion work but at −25%, because their cities are underwater.
- **Signature mechanic: Spawning Seasons and Crowding.**
  - Every ~60 days a world spawns: a burst of population growth.
  - Population above a world's comfortable level gives **Crowding**: extra Labor (more hands), but falling Satisfaction and food pressure.
  - The release valve is *expansion*: colony ships are cheap for them, and colonising from a crowded world takes its excess.
  - This creates the Aquarii rhythm: breed, crowd, spill outward.
- **Society:** brood clans. Labor-rich, output-per-pop lower (−15%), population much higher. Their best buildings use *Labor* rather than *Energy*.
- **Industry:** wet chemistry. Refinery equivalents are cheap. Heavy industry (Factory, Orbital Foundry) costs them +25%.
- **Tech:** biology, hydraulics, sonar (AQ_ techs exist). Weaker Physics (−10%).
- **Ships:** water-filled hulls that self-seal. **Water is their propellant**: FTL and long moves draw from the Water stockpile, so Desalination matters even though they don't drink.
- **Weak:** dry and hot worlds (a desert world is nearly worthless without pumps), heavy industry.
- **Plays like:** a wide, fast, population-driven empire on the oceans.

## 5. Pyrothians: the furnace

**Fantasy:** crystalline silicon life that eats heat and builds things that last forever.

- **Need: Heat, not Food or Water.**
  - Each world has a **Heat Budget**: its temperature plus its Geothermal Index plus the heat buildings tap.
  - Population ceiling comes from Heat, not farms.
  - Pyrothians never build farms, and never need water. Farms are hidden for them and replaced by **Magma Nurseries** (below).
  - This is the biggest change in the whole design. It makes a Pyrothian empire's map completely different: volcanic and close-to-star worlds are prime, temperate worlds are poor.
- **Build with:** Metal (lots of it: mining is their farming) + **Crystal**.
  - Crystal is grown in **Resonance Spires** (exists) and **Crystal Gardens** (new, painted on Geothermal ground).
  - Their buildings cost more and take longer to build (+30% time) but have +60% HP and never decay.
- **Power:** heat *is* power. Geothermal Plants and Magma Forges need no power and produce it. Pyrothian geothermal plants get +30%. Solar −20% (they cluster on cloudy hot worlds anyway). Fission and fusion are available but they rarely need them.
- **Signature mechanic: Heat Budget.**
  - Every world shows heat available vs heat used (population + forges).
  - Heat can be **raised**: deep bores, magma taps, and terraforming *hotter*, which reverses the usual direction.
  - Heat can also be **overdrawn**, which cools the world, slows growth, and eventually makes forges go cold.
  - The planning puzzle is "how much of my heat goes to people vs industry".
- **Society:** castes. Very slow breeding: a **Magma Nursery** is where new Pyrothians are budded, and population only grows near one. Each individual lives for centuries, so a pop works at +25%. Losing population is expensive and slow to recover, so war losses hurt.
- **Industry:** forges and smelting, the best in the game: Magma Forge (exists) and refining at +25%. Weak Society research (−15%).
- **Tech:** materials, armour, magma reactors (PY_ techs exist).
- **Ships:** slow, very heavy armour, magma reactors, short sensor range. Expensive in Metal and Crystal, almost free in Energy.
- **Weak:** cold worlds (heat deficit), wet worlds, slow growth.
- **Plays like:** a tall, industrial, nearly unkillable empire that grows slowly and digs deep.

## 6. Sylvans: the forest that walks (in progress)

**Fantasy:** a plant collective. Their people, cities and ships are grown. They harvest growth, not rock.

- **Need:** Light and Water. A world's Solar Index scales their growth. Food is not eaten in the usual sense; the **Food stockpile is their Biomass**, and it is what they *build with*.
- **Build with:** **Biomass (Food) + Energy**, a small Metal share. Large buildings (4+ tiles), ships and space structures carry a higher Metal share. Every Sylvan building also *makes* a little Food.
- **Power:** solar first, then wind and water: the clean, living kinds of power.
  - Solar Arrays become **Leaf Arrays**: fields of light-harvesting leaves, the strongest Sylvan boost (×1.4).
  - Wind Farms become **Whisper Reeds** (×1.2).
  - Hydro Plants become **Root Weirs** (×1.2).
  - Sun Groves (exists) are their all-round power plant.
  - Combustion is unavailable to them (they don't burn their own kind).
  - Leaf, reed and root techs (§11.5) push this much further.
- **Signature mechanic: Maturing Growth.** Sylvan buildings are grown, so they **mature**: they finish construction at ~70% output and grow to 100% over ~60 days (up to 110% with SY_ROOTS). The capitol is the **Mother Tree**. Towns are **Great Seedlings** that mature into **Great Trees**, lesser Mother Trees with their own growth aura. Patience is rewarded; demolishing and rebuilding is punished.
- **Society:** root network. Sylvan worlds connected by trade routes or hyperlanes share a fraction of their Food and growth (SY_ROOTS raises it). Adjacent plant buildings boost each other (a grove next to a grove).
- **Industry:** growth vats instead of factories. Mines at −30%. Farms (Grove Gardens) at +40%.
- **Tech:** biology and terraforming (SY_GAIA). Their terraforming is faster and greener.
- **Ships:** grown hulls that regenerate (SY_BARK), seed-pod launchers, photon sails. Cheap in Metal, costly in Biomass.
- **Weak:** dark outer systems (no light means no growth), minerals, fire and energy weapons (planned vsE weakness on bark).
- **Plays like:** a slow-burn, beautiful, self-feeding empire that gets stronger the longer each world stands.

## 7. Cryithn: the long patience under the ice

**Fantasy:** ancient, slow, wise burrowers of the cold dark. Few in number, and each one counts.

- **Need:** very little Food (×0.3: slow metabolism) and **cold**. A world above their comfort temperature loses output. Their farms are **Fungal Galleries**: chemosynthetic, underground, *no sunlight needed*. That makes dark outer worlds, which every other race avoids, fully productive for them.
- **Build with:** **Ice** (volatiles) + Metal. Ice is their concrete: cut from ice and frozen-ground tiles by **Ice Quarries**, and it is what most of their buildings cost. On a cold world they're rich. On a warm one, their buildings slowly lose HP.
- **Power:** they need *less* rather than make more. Every Cryithn building draws −40% power (superconducting in the cold). Power comes from **Radio-Thermal Cores**: small, steady, index-free, good on dark worlds. Solar is −40% (they live far from stars).
- **Signature mechanic: Elder Wisdom.**
  - Each world's population has an **age**: the average time its people have lived there.
  - Output and research rise with age, up to +40% after a long time.
  - New colonies start "young" and weak. Moving or losing population resets it.
  - Together with tiny breeding (Fertility 3), this makes every Cryithn world a long investment, and makes war on them devastating.
- **Society:** gerontocracy. Research is their strength (+15% all pools; Deep Archive exists). Long projects are cheaper: research items over 200 cost −10% (CR_LONGCOUNT extends it). Their buildings are **underground**: immune to surface weather, quakes and orbital bombardment damage at −50%.
- **Industry:** slow precision. Build times +25%, quality high: their blocks get small accuracy and efficiency bonuses (CR_LENS, CR_SUPERCOOL exist).
- **Storage:** cold doesn't spoil. Storage +50% (Cryo Vault exists) and stockpiles never decay.
- **Ships:** efficient, long range, precise, lightly armoured. Low upkeep.
- **Weak:** heat (warm worlds are hostile), slow everything, tiny population.
- **Plays like:** the tall research empire of the outer dark, with almost no competition for the worlds it wants.

## 8. The framework (how it's built)

One profile per species: `Data/SpeciesEconomy.cs`. Everything below is data in that profile, read at one place each. Most of the per-race work is filling in the profile, plus one signature mechanic.

| Profile part | What it holds | Read in |
|---|---|---|
| **Cost split** | how a base cost is split into Metal / Energy / Food / Signature, plus extra Metal share for large buildings and ships, plus a build-time multiplier | one `SpeciesEconomy.Cost(...)` used by the build tray, placement, shipyard, colony/claim costs |
| **Names and art** | per building type (and Settlement/Town/City/Capitol): display name, description line, art style key | one lookup the UI and BuildingArtScript use |
| **Output weights** | multiplier per building category / type (Sylvan farms ×1.4, mines ×0.7, …) | building output, one multiply (next to the tech `BuildingTechMult`) |
| **Availability** | buildings hidden for a race (Pyrothian farms, Sylvan combustion) and race-only buildings | `SurfaceBuildManager.OfferedOn` (the gate that already exists for species buildings) |
| **Life need** | Food per pop, Water per pop, Heat per pop, cold/wet requirement | Carrying (population ceiling), WaterSupply |
| **Signature resource** | name, icon, the buildings that produce it | HUD slot 6, stockpile field |
| **Signature mechanic** | one small system per race (Specialisation, Spawning, Heat Budget, Elder Wisdom, Maturing) | its own file, one hook each |
| **Ship profile** | cost split for hulls/blocks, propellant (Water for Aquarii), HP/regen multipliers | ShipPerformance, Shipyard |
| **Research weights** | per-pool research multiplier | ResearchManager |

Terrans' profile equals today's game exactly, so implementing the framework changes nothing until a race's profile is filled in.

**Rival AI** reads the same profiles, so rival empires play their race's economy too. This also resolves the open "rival ships use class art" question: rivals use their race's designs and costs.

## 9. Order of work

| Phase | Content | Size |
|---|---|---|
| E0 | Framework (§8) + generic Food stockpile + HUD slot 6. **In progress with Sylvans.** | M |
| E1 | **Sylvans**: names and art, costs, maturing growth, Mother Tree capitol, Great Seedling → Great Tree. **In progress.** | M |
| E2 | **Pyrothians**: Heat Budget (replaces Food), Magma Nursery, Crystal, farms hidden. Biggest change, so done second while the framework is fresh. | L |
| E3 | **Cryithn**: Ice and Ice Quarries, Fungal Galleries, Elder Wisdom, low power draw, underground buildings. | M |
| E4 | **Aquarii**: Nacre Beds, Seafloor Dredge, OTEC, Spawning Seasons and Crowding, Water propellant. | M |
| E5 | **Terrans**: Alloys chain, World Specialisation, Civic Forum. | M |
| E6 | Rival AI uses profiles; rival ships use race designs. | M |
| E7 | Ships and space structures: per-race cost splits, art (some exists via ship design v3), propellant. | M |
| E8 | Race techs extended: 2–3 new techs per race hooking the signature mechanic (e.g. Pyrothian "Deep Bores" raises Heat; Cryithn "Ancestral Halls" ages new colonies faster). | S |

Each phase is playable on its own; balance numbers live in `DesignBalance.cs`.

## 10. Questions for Jacob and Raptok

1. **One signature resource per race** (Alloys / Nacre / Crystal / Ice / Biomass) in a shared HUD slot: yes, or keep to shared resources only?
2. **Pyrothians not eating** (Heat replaces Food, no farms): this is the most radical change. Go, or tone it down (they eat, just less)?
3. **Terran World Specialisation**: Terrans only, or a shared mechanic with Terrans getting the strongest version?
4. **Order:** Pyrothians next (biggest change), or Terrans first (smallest change, sets the baseline)?
5. Anything in a race's identity here that doesn't match how you imagine them?

## 11. Race technology catalogues

Each race's biology opens technologies no other race would think of. The 39 race techs that exist (tech-tree-v2 §2.4) are the first branch of each catalogue. These lists are the full **pool** to build from over phases E2–E8, not one big drop.

**How to read the tables:**
- **T** is the tier (1 early, 4 late).
- **Hook** says how it plugs into the game:
  - *boost*: building output multiplier (exists)
  - *block*: ship block (exists)
  - *bldg*: new building
  - *profile*: a race-profile number (§8)
  - *mech*: touches the race's signature mechanic
  - *new*: needs a small new system
- *(exists)* marks techs already in the game.

Each race has the same six lines, so the trees look alike in shape but differ in content:
1. **Power**
2. **Materials**
3. **Life & Growth**
4. **Society & Mind**
5. **Ships**
6. **Space & Mega-projects**

### 11.1 Terrans: technology as a second body

Terrans can't change their bodies, so they build better tools. Their catalogue is about refining and organising: the industrial chain and the institutions.

| Line | T | Tech | What it does | Hook |
|---|---|---|---|---|
| Power | 1 | Grid Synchronisation | Power Distribution adjacency +50% | boost |
| Power | 2 | Orbital Solar Satellites | Orbital structure that beams +8 energy to the world below, ignoring night and weather | bldg (orbital) |
| Power | 3 | Tokamak Arrays | Fusion Reactors +30%, cheaper fuel | boost |
| Power | 4 | Antimatter Containment | Antimatter Plant: enormous output, catastrophic if destroyed | bldg |
| Materials | 1 | Alloy Metallurgy | Factory makes Alloys from Metal (the Terran chain begins) | mech |
| Materials | 2 | Nanocomposites | Alloy-costed buildings −20% Alloys, +20% HP | profile |
| Materials | 3 | Metamaterials | Unlocks stealth plating and adaptive armour blocks | block |
| Life | 1 | Water Reclamation *(exists)* | Water need −30% | profile |
| Life | 2 | Vertical Farming | Farms can be built in cities (City Block gains a small food output) | boost |
| Life | 3 | Gene Therapy | Habitability +0.1 on Barren / Ice (pairs with Pressure Domes) | profile |
| Society | 1 | Scientific Method *(exists)* | +8% research | profile |
| Society | 2 | World Charters | Unlocks World Specialisation (§3) | mech |
| Society | 2 | Civic Forum | Building: Satisfaction + Society research | bldg |
| Society | 3 | Interstellar Commerce | Trade routes +25%, Exchange building turns surplus into any resource at a rate | new |
| Society | 4 | United Directorate *(exists)* | Capital range +1, sharing +5% | profile |
| Ships | 1 | Modular Plating *(exists)* | Fast-repair armour | block |
| Ships | 2 | Coilgun Batteries *(exists)* | Railgun line | block |
| Ships | 2 | Drone Bays | Small automated fighters, no crew | block |
| Ships | 3 | Integrated Command *(exists)* | Fleet logistics +1 | block |
| Ships | 3 | Point-Defence Networks | Shared PD between ships in formation | block + new |
| Space | 3 | Orbital Ring | Mega-structure around a world: +housing, +shipyard capacity | bldg (orbital) |
| Space | 4 | Space Elevator | Halves the cost of launching anything from that world | bldg |

### 11.2 Aquarii: the ocean is a machine

The ocean is the Aquarii's farm, mine, power plant and highway. Their technology works *with* water: pressure, current, salt, shell, and living sea-things they breed.

| Line | T | Tech | What it does | Hook |
|---|---|---|---|---|
| Power | 1 | Tidal Harmonics *(exists)* | Tidal Generator +30% | boost |
| Power | 1 | Current Turbines | Building: seafloor turbines in ocean currents, steady power on any ocean tile | bldg |
| Power | 2 | Thermal Gradient (OTEC) | OTEC Plant: power from warm-surface / cold-deep difference | bldg |
| Power | 2 | Voltaic Reefs | Bred electric reef organisms: a reef tile makes a little power *and* Nacre | bldg |
| Power | 3 | Hydrothermal Gardens | Seafloor geothermal vents: power + food together | bldg |
| Materials | 1 | Nacre Culture | Nacre Beds (signature resource) | mech |
| Materials | 2 | Seafloor Dredging | Metal from water tiles by depth, not mineral ground | bldg |
| Materials | 2 | Pressure Forging | Deep-sea forges make denser metal: deep-ocean worlds give Metal +25% | profile |
| Materials | 3 | Brine Chemistry | Desalination also yields salts → small Metal + research | boost |
| Life | 1 | Kelp Cultivation *(exists)* | Farms +15% | boost |
| Life | 2 | Brood Currents *(exists)* | Spawning Reef +25%, growth +5% | boost |
| Life | 2 | Tide Calendars | Spawning Seasons can be timed (choose the world that spawns) | mech |
| Life | 3 | Pelagic Colonisation *(exists)* | Ice / Ocean habitability up | profile |
| Life | 3 | Deep Habitats | Crowding threshold +25% on ocean worlds (they live in the deep too) | mech |
| Society | 1 | Echo-Location Arrays *(exists)* | Sonar sensor block | block |
| Society | 2 | Song Lines | Whale-song relay network: connected Aquarii worlds share Satisfaction and research | new |
| Society | 3 | Clan Moots | Crowding unrest halved; crowded worlds give +Labor instead | mech |
| Ships | 1 | Bio-Hydraulic Armour *(exists)* | Self-sealing armour | block |
| Ships | 2 | Water-Film Shields *(exists)* | Shield block | block |
| Ships | 2 | Pressure Torpedoes | Slow, devastating vs. armour, can be intercepted | block |
| Ships | 2 | Ink Clouds | Countermeasure block: one-shot cloud, enemy accuracy −30% for 10 s | block |
| Ships | 3 | Hydro-Jet Drives | Water-propellant engines: fast, fuelled from the Water stockpile | block + mech |
| Ships | 3 | Leviathan Broods *(exists)* | Regrowing squadrons | block |
| Ships | 4 | Void Leviathans | Bred living capital ship: regenerates, grows stronger with age | new |
| Space | 3 | Orbital Oceans | Water-filled orbital habitat: housing for Aquarii anywhere | bldg (orbital) |
| Space | 4 | Comet Seeding | Steer ice comets into a dry world: raises its water coverage (Aquarii terraforming) | new |

### 11.3 Pyrothians: the furnace that thinks

Pyrothian technology is heat, pressure and crystal. They cast instead of assemble, sing to crystals instead of wiring them, and treat a planet's core as a resource.

| Line | T | Tech | What it does | Hook |
|---|---|---|---|---|
| Power | 1 | Vent Mining *(exists)* | Geothermal +20%, ore yield +5% | boost |
| Power | 1 | Thermoelectric Skins | Every Pyrothian building makes a little power from its own heat | profile |
| Power | 2 | Magma Taps | Building: power + Heat on high-Geothermal tiles | bldg |
| Power | 2 | Solar Furnaces | Mirror fields focus sunlight into heat; best on worlds close to the star | bldg |
| Power | 3 | Mantle Bores | Raise a world's Heat Budget permanently (slow, expensive) | mech |
| Power | 4 | Core Tap | Draw on the planet's core: huge power + Heat, raises quake risk | bldg + mech |
| Materials | 1 | Basalt Casting | Buildings poured from lava: −30% Metal on volcanic tiles | profile |
| Materials | 1 | Crystal Gardens | Grow Crystal (signature resource) | mech |
| Materials | 2 | Obsidian Glassworks | Volcanic glass: armour block and building HP +25% | block + profile |
| Materials | 3 | Diamond Presses | Building on high-pressure worlds: Crystal + research | bldg |
| Materials | 3 | Living Crystal | Pyrothian buildings and armour slowly self-repair | profile |
| Life | 1 | Magma Nursery | Where new Pyrothians are budded (population only grows near one) | mech |
| Life | 2 | Crushing-Air Habitats *(exists)* | Rocky / Barren habitability up | profile |
| Life | 3 | Thermal Bloom | Nurseries bud faster when the world has spare Heat | mech |
| Society | 1 | Resonance Spires | Crystal research towers *(building exists)* | — |
| Society | 2 | Harmonic Lattices *(exists)* | Resonance Spire +30% | boost |
| Society | 2 | Ancestor Geodes | Fallen Pyrothians crystallise into memory stones: losses become research instead of only loss | new |
| Society | 3 | Caste Forges | Choose a world's caste (miners / smiths / singers): +30% to one category | mech |
| Ships | 1 | Slag Plating *(exists)* | Heavy armour | block |
| Ships | 2 | Cast Hulls | Hulls poured from basalt: very tough, slow to build, cheap in Energy | profile + block |
| Ships | 2 | Magma Reactors *(exists)* | Power block | block |
| Ships | 2 | Magma Cannon | Molten slugs: hit damage + burning damage over time | block |
| Ships | 3 | Heat Lance | Vents the ship's own reactor heat as a beam: stronger the more power it has spare | block |
| Ships | 3 | Resonance Cannon *(exists)* | Crystal energy weapon, good vs. shields | block |
| Ships | 3 | Crystal Shard Flak | Point defence that shatters missiles and fighters | block |
| Ships | 4 | Thermal Carapace *(exists)* | Top-tier armour | block |
| Space | 3 | Stellar Forges | Orbital forge skimming close to the star: big Metal + Crystal | bldg (orbital) |
| Space | 4 | World Ignition | Reverse terraforming: reheat a dead, cold world into a Pyrothian one | new |

### 11.4 Cryithn: patience made into machines

Cold is the Cryithn's advantage. Superconductors work, nothing spoils, and time is cheap for them. Their technology is about efficiency, storage, sleep and very long timescales.

| Line | T | Tech | What it does | Hook |
|---|---|---|---|---|
| Power | 1 | Radio-Thermal Cores | Building: small steady power anywhere, no index needed | bldg |
| Power | 2 | Superconducting Grids | Power draw −40% → −55%, no transmission loss | profile |
| Power | 2 | Cryo-Batteries | Power storage that never drains: Capacitor ×3 | boost |
| Power | 3 | Aurora Harvesters | Draw power from a world's magnetosphere: strong near gas giants and active stars | bldg |
| Power | 3 | Superconducting Cores *(exists)* | Ship power block | block |
| Materials | 1 | Ice Quarries | Cut Ice (signature resource) | mech |
| Materials | 2 | Ice-Crete | Ice reinforced with fibre: Cryithn buildings +40% HP on cold worlds | profile |
| Materials | 3 | Metallic Hydrogen | Extracted from gas giants: a dense fuel and armour material | new |
| Life | 1 | Fungal Galleries | Underground farms that need no light | bldg |
| Life | 2 | Burrow Cities *(exists)* | Barren / Moon / Asteroid habitability | profile |
| Life | 2 | Hibernation Halls | Part of the population sleeps: no food, no output, but ages (Elder Wisdom) safely | mech |
| Life | 3 | Long Sleep | Hibernating colonists for new colonies: new worlds start "older" | mech |
| Society | 1 | Deep Cold Storage *(exists)* | Cryo Vault +25% | boost |
| Society | 2 | Ancestral Memory *(exists)* | Deep Archive +30% | boost |
| Society | 2 | Elder Lore *(exists)* | Ruin schematics, secret-tech hints | — |
| Society | 3 | The Long Count *(exists)* | Research capacity +1 | profile |
| Society | 3 | Memory Crystals | Knowledge survives death: losing population keeps half its Elder Wisdom | mech |
| Ships | 1 | Crystal Lenses *(exists)* | Precise sensors | block |
| Ships | 2 | Cryo-Focused Lasers *(exists)* | Precise laser | block |
| Ships | 2 | Comet Hulls | Ice-armoured hulls: armour ablates under fire and refreezes over time | block |
| Ships | 3 | Cryo Lances | Freezing beam: target's speed and fire rate drop | block |
| Ships | 3 | Sleeper Crews | Crew hibernate between orders: huge range, almost no supply use | profile |
| Space | 3 | Comet Harvesters | Catch comets for Ice + Water in orbit | bldg (orbital) |
| Space | 4 | Oort Archives | Outer-system vault station: research and an empire-wide storage bonus | bldg (orbital) |

### 11.5 Sylvans: leaf, bark, root, seed (and the hive)

A Sylvan isn't one plant but a collective, and their technology grows. Leaves capture light better than any panel. Bark and chitin become armour. Roots carry water, power and thought. **Insect symbionts** (pollinators, hive-workers, chitin-shell beetles) are their hands. Everything is alive, so it heals, grows, and gets better with age.

| Line | T | Tech | What it does | Hook |
|---|---|---|---|---|
| Power | 1 | Canopy Engineering *(exists)* | Sun Grove +25% | boost |
| Power | 1 | Photon Leaves | Leaf Arrays: leaves tuned to every colour of light, Solar +20% more | boost |
| Power | 2 | Quantum Chloroplasts | Near-perfect light capture: Solar output gets a floor, so dim stars and night hurt half as much | profile |
| Power | 2 | Whisper Reed Beds | Wind: reeds that flex and generate, +25%, plus food | boost |
| Power | 2 | Root Weirs | Living dams of root and silt: Hydro +25%, and they raise the Hydro Index next to them | boost + new |
| Power | 3 | Transpiration Spires | Giant trees that pull water up: produce Water *and* power on Fertile ground | bldg |
| Power | 3 | Mycelial Grid | Fungal threads replace power lines: power range +2, no Power Nodes needed | profile |
| Power | 4 | Starlight Bloom | Leaves that feed on starlight alone: Sylvans can grow in the dark outer system | profile |
| Materials | 1 | Heartwood | Buildings grown from heartwood: +20% HP, Biomass instead of Metal | profile |
| Materials | 2 | Ironbark | Bark that takes up trace metals from the soil: buildings' Metal cost −30% | profile |
| Materials | 2 | Amber Resin | Resin as glue and seal: Amber Vaults (storage), ship breach sealant | bldg + block |
| Materials | 2 | Root Taps | Slow mining *anywhere*: roots draw trace minerals without a Mineral Index | bldg |
| Materials | 3 | Petrified Heartwood | Wood turned part stone: large buildings and hulls need less Metal | profile |
| Life | 1 | Grove Gardens | Farms ×1.4 (the Sylvan staple) | profile |
| Life | 1 | Pollinator Swarms | Insect symbionts: adjacent farms and groves +10% each | new (adjacency) |
| Life | 2 | Hive Symbiosis | Beetle and ant workers: +Labor on every Sylvan world | profile |
| Life | 2 | Seed Vaults | New colonies start with a Great Seedling and stored Biomass | mech |
| Life | 2 | Spore Colonies *(exists)* | Ice habitability, faster terraforming | profile |
| Life | 3 | Accelerated Maturity | Buildings mature in half the time (Maturing Growth) | mech |
| Society | 2 | Root Networks *(exists)* | Sharing +5%, Mother Tree +20% | boost |
| Society | 2 | Dreaming Grove | The collective dreams through the mycelium: Society research building | bldg |
| Society | 3 | Canopy Council | Consensus government: Satisfaction can't fall below 50% on worlds with a Great Tree | mech |
| Society | 4 | Gaian Accord *(exists)* | Terraforming ceiling and speed, growth | profile |
| Ships | 1 | Photon Sails *(exists)* | Light-driven thrusters, no fuel | block |
| Ships | 1 | Seed Yards | Ships are *grown*, not built: Biomass cost, longer build, regenerate | profile |
| Ships | 2 | Grown Hulls (bark) *(exists)* | Regenerating bark armour | block |
| Ships | 2 | Chitin Carapace | Beetle-shell hull plating: light, strong vs. kinetic, regrows | block |
| Ships | 2 | Seed-Pod Launchers *(exists)* | Cheap missiles | block |
| Ships | 2 | Thorn Lances | Fires hardened wooden spikes: kinetic weapon, no power, cheap | block |
| Ships | 3 | Sunlance | A leaf-mirror array focuses captured light into a beam: stronger the closer to a star | block |
| Ships | 3 | Spore Clouds | Area weapon: slow damage to everything in a cloud, great vs. fighters | block |
| Ships | 3 | Strangler Vines | Grappling vines: hold an enemy ship in place (no evasion, no retreat) for a while | block |
| Ships | 4 | Heartwood Keels | Capital hulls grown around a living keel: +HP and fast regeneration | block |
| Space | 3 | Orbital Groves | Leaf-sail stations in orbit: big energy from unfiltered starlight | bldg (orbital) |
| Space | 3 | World-Tree Elevator | A tree grown up into orbit: cheap launches, a huge Great Tree aura | bldg |
| Space | 4 | World Seed | Plant a seed on a dead world; over years it becomes a living Sylvan garden world | new |
| Space | 4 | Dyson Canopy | A leaf-swarm around a star: the Sylvan mega-project, enormous energy | new |

### 11.6 Shared rules for the catalogues

- **Same shape, different content.** Every race has the same six lines and a similar count (20–35), so no race's tree is bigger. Each line's tier-1 tech is cheap and visible from the start.
- **Hooks stay few.** Most entries reuse *boost*, *block* or *profile*. The *new* entries are the ones to cost carefully: they are where a race gets a system nobody else has. Each race should have 3–5 of them across the whole catalogue.
- **Counters are built in:**
  - Sylvan bark burns (energy and Magma Cannon hurt it).
  - Pyrothian armour shrugs off energy but is slow.
  - Cryithn armour melts near stars and in Heat Lances.
  - Aquarii ink and torpedoes punish heavy armour.
  - Terran point defence counters seed pods and torpedoes.

  Races meeting each other should feel like different matchups, not mirror matches.
- **Ship art follows the tech.** Chitin Carapace, Cast Hulls and Comet Hulls each give the hull mesher (ship design v3) a new skin. That's the natural home for P5 "paint" and the per-race module kits (P2).
