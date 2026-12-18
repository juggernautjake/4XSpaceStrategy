# Raptok's answers, 2026-12-18

Answers to the 11 questions in `notes/questions-for-jacob-and-raptok-2026-12-18.txt` (sent on Discord, 1:57 PM).
Items marked **Build now** are being built; the combat items wait for the battle-instance work
(`docs/combat-instance-design.md`).

## Building and testing

1. **Power Infrastructure (Q19).** Allow placement; efficiency is strained until the building is fully out of
   range. *This is how it works already. No change.*
2. **Sandbox vs Dev Mode.** Sandbox Mode has no research tree: everything is unlocked. Normal play with Dev Mode
   on only allows what is unlocked (Dev Mode can unlock anything easily). **Build now:** the dev "spawn every
   hull" button spawns only unlocked hulls in normal play and no longer triggers secret discoveries.
3. **Load time.** Speed it up now. Compress saves as much as possible without losing any data. **Build now.**
4. **2D map lines across cube seams.** Fix it if it's unintended. **Build now** (it is unintended).
5. **Travel speed.** Current speeds are fine. Research unlocks give small buffs, 5–10% each, to sublight
   propulsion and to FTL charge and travel times. Which apply depends on the FTL method (a jump drive only
   has a charge time). **Build now.**

## Combat as its own battle (design; built with the battle instance)

6. **Take command / Auto-resolve.** Ask every time at first. Give the player an option to be offered a battle
   only above a ship size, set in Settings or with a fleet behaviour button shown when an owned fleet is
   selected.
7. **No time limit; a fleet supply limit.** A side that runs out of supply or ships loses, and some losing
   ships may try to flee. Battle HUD: a big two-colour bar at the top as in War Thunder. Each team has a
   main bar (blue for your team, red for the enemy) for total ship health, with a green supply bar under it.
8. **Scale.** As many ships on screen as possible. Low LODs at a distance, higher LODs on the ships the
   camera is zoomed in on. With several players, each player's machine renders the ships that player is
   looking at, at that player's graphics settings.
9. **Ground units.** Designed in a designer, for equipment and vehicles. Infantry kit: primary and secondary
   weapons, support (heavy) weapons, armour and battle equipment (deployables such as a shield or an
   artillery weapon platform). Vehicles are designed too: light armoured fighting vehicles, heavy tanks,
   artillery platforms, and mechs with leg and arm parts. Some species may build spider-legged tanks.
10. **Boarding and capture.** Later.
11. **Reinforcements.** Yes, with a notice at the top of the screen (voice lines maybe later).

## Extra notes

- **Unit caps.** If ships or ground units must be capped in a battle, the rest wait in reserves; only a set
  number operate in the battle at once.
- **Control.** A player in a battle can control units directly, or command them top-down like an RTS
  (StarCraft, Warhammer RTS): e.g. give an infantry battalion a formation, a fighting stance and where to go.
- **Sandbox Mode start.** Don't generate a whole galaxy. Load into a basic star system with no planets. The
  player adds planets or other star systems as needed, and can spawn ships, friendly and hostile
  (2 rival teams). **Build now.**

## Built and tested (2026-12-18, Editor play mode, 0 console errors)

- **Loads:** world surfaces are rebuilt on every CPU core. A cube-world save loads in 3.7 s instead of 12.8 s, and
  every world is cell-for-cell identical (`PlanetTerrainGenerator.CompareParallelToSerial`).
- **Saves:** GZip inside a small `4XSZ` container with a readable header; 467 KB of JSON became 142 KB. Each save
  is checked by decompressing before it's written. Old plain-JSON saves still load. Older game builds can't
  open new saves.
- **Sandbox Mode:** starts in one star system with no planets; all 240 techs researched; Research hidden; Dev
  Mode on. The Sandbox window adds planets and star systems and spawns ships for Friendly or Hostile (Vurl
  Dominion). Test: 14 hulls a side fought. Save and reload kept the Sandbox flag.
- **Dev spawns in normal play:** only unlocked hulls (4 of 14 at the start); no hidden-tech notices.
- **Travel buffs:** +5–10% per propulsion tech (sublight +45% with all of them), charge −5–10% per reactor tech
  (Jump/Warp), hyperlane/warp/fling travel +5–10%; new tech Beacon Ballistics. Table: docs/tech-tree-v2.md §2.9.
  **Still open:** the older FTL II–V techs give much bigger steps (up to −50% charge and 2× speed). Should they
  shrink to fit "small 5–10% buffs"?
- **2D map lines:** power wires, hauler route dots, craft and road cars now break or wrap at cube face edges
  instead of jumping across the map.
