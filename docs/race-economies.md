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
- **Power:** sunlight. Sun Groves (exists) are their power plant and read the Solar Index. Combustion is unavailable to them (they don't burn their own kind). Fission arrives late and costs them extra.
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
