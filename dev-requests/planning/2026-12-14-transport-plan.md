# Resource transport on planets — plan (2026-12-14)

Jacob: "resources and stuff actually have to use roads and transportation methods to move the resources
around. If a city is trying to build something and doesn't have the resources, but other cities around it
do have the combined resources ... those resources will be transported in some manner to that location."
Outline §3 / §10: road-connected cities share; vehicles physically travel; severed roads split; speeds
50% rough terrain, 100% roads, 150% interstate highways.

## Before this branch
- One empire-wide pool (`PlayerEconomy.stock`). Cities had a storage CAPACITY (CityLogistics) but held
  nothing of their own; "where the stock is" was a proportional fiction (`CityLogistics.StockShare`).
- `MaterialDelivery` added a haul DELAY to surface build jobs; nothing moved.
- `SurfaceTraffic` convoys were cosmetic.

## The model

### P1 — per-city stockpiles (`Systems/CityStock.cs`)
- A LEDGER per city (seat, Town/City/Settlement, City Center), keyed (world, city origin cell) so it
  survives save/load and in-place upgrades (CityGrowth mutates `type`, never `x,y`).
- Two special ledgers: a world's LOOSE ledger (a world with storage but no city yet), and the empire
  RESERVE (before any city stands; also where migrated / orphaned stock waits).
- `PlayerEconomy` keeps its API. `Get(t)` = sum of all ledgers, so the top bar, `CanAfford` and every
  "do I have enough" check keep meaning exactly what they meant.
- INCOME is located: surface production goes into its district city's ledger (CityLogistics.DistrictOf).
  A full city spills into other cities on the SAME ROAD NETWORK with room (the outline's "road-connected
  cities share"); past that it waits in the yard as OVERFLOW and is trucked (a real CityFreight surplus
  shipment) to the nearest city on the world with room. Only income no city on the world has room for is
  lost, as income past the old empire ceiling was.
- UNLOCATED income (comets, anomalies, station effects, salvage, food surplus, Dev grants, refunds with no
  site) lands at the CAPITAL city (the home world's seat) — or the reserve before one stands.
- SPENDING without a site draws: capital city, rest of the capital world, then every other world, reserve
  last. With a site (body, cell): that world's cities nearest-first, then the same fallback.
- OFF-PLANET COSTS (ships, stations, FTL, trade routes, terraforming, research-side purchases) stay
  instant and empire-wide: interplanetary freight is abstracted as it always was. Where the caller knows
  the world (a yard's world, a terraformed world) it is passed so the draw starts there.
- Housekeeping each frame: a ledger whose city is gone moves to the nearest city on that world (or the
  world's loose ledger); a world the player no longer owns sends its stock to the reserve (NOT destroyed —
  a design choice, see below); the reserve is split across all cities by storage, the capital taking the
  remainder.

### P2 — shipments (`Systems/CityFreight.cs`)
- A surface build job at site S (Enqueue / EnqueueFixed) pays with a located draw. What came from S's own
  city is on hand. What came from OTHER cities on the same world becomes SHIPMENTS (one per source city)
  that travel from the source city to the site. What came from other worlds is an IMPORT (the existing
  `importDays` delay, scaled by the imported fraction, Cargo Haulers tech still -25%).
- Build work starts only when every shipment for the job has arrived (MaterialDelivery holds the job in
  its delivery phase while `CityFreight.PendingDays(job) > 0`).
- Route: Dijkstra over the world grid (8-neighbour, x wraps). Per tile: off-road = 50% speed, road =
  100%, interstate = 150% (both ends of an orthogonal step must be road / interstate). Base speed
  `DesignBalance.freightRoadSpeed` tiles/day; tech multipliers on top. Plus a loading time:
  cargo / (`freightLoadRate` x capacity multiplier) days. Routes are worked out at DEPARTURE, so a road
  cut after that does not reroute a truck already on its way; new shipments see the new roads.
- Cancelling a job: trucks already on the road keep going and unload into the site's city; the refund is
  what was paid minus that cargo, credited to the site's city. Nothing is duplicated or lost.
- A shipment whose job is gone (cancelled, failed, or a save loaded) unloads into its destination city.

### P3 — visuals
- `SurfaceTraffic` gets FREIGHT vehicles bound to real shipments on the viewed world: position = the
  shipment's real progress along its real route. Hover says "Freight: 120 metal, Capitol → site, by road,
  1.4 days". Cosmetic traffic stays as it was.

### P4 — interstate + techs
- `SurfaceBuildingType.Interstate` (appended), painted from the toolbox like Road, unlocked by the new
  tech "Interstate Highways". Counts as road everywhere roads count (networks, power, traffic).
- "Freight Logistics" (+25% shipment speed) and "Containerised Freight" (x1.5 load capacity).

### P5 — save / load
- Saves carry every ledger (world id, city cell, 4 amounts) and every in-flight shipment (world, source,
  destination, cargo, elapsed, duration; the route is re-derived on load). `stockVersion = 1`.
- Older saves (no ledgers): the old pool goes into the reserve and is split across cities by storage,
  the capital gets the remainder.

### UI
- Planet view resources/cities panel: each city's own stock (metal/energy/water/food) against its
  storage, its network, and the shipments under way on this world.

## Design choices for Jacob
1. A captured / abandoned world's stock is moved to your other cities rather than destroyed.
2. Off-world purchases (ships, stations, FTL...) are paid instantly from anywhere — only surface builds
   wait for trucks. Interplanetary freight is the next step if wanted.
3. Vehicles do not route around buildings yet (the outline's "vehicles cannot pass through buildings");
   water tiles count as rough terrain (barges), so every city on a world can always be reached.
4. Drinking water, factory metal and other empire-wide upkeep draw capital-first, not per world.
5. The network spill of a full city's income is instant (the pool is "merged"); only surplus going to a
   city OFF the network is trucked. Easy to make every spill a truck later if wanted.
6. The local "storage point -> site" haul that existed before (MaterialDelivery) is kept for the part of
   a job paid from its own city.
