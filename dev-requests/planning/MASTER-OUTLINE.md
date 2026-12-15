# Master Outline: 4X Space Strategy

> Jacob's design reference, pasted 2026-12-14 ("complete and current as of the latest updates").
> Where this and older plan docs or code disagree, see `2026-12-14-master-outline-gap-audit.md` for what was decided.

## 1. Art Style & Visual Generation
- Full 3D art style. Planet surfaces use 3D geometry with underlying grid logic. Supports future ground battles, cities visible from orbit, and fully custom player ships and settlements.
- Ships and stations: no pre-made models. Visuals are generated from the 3D component layout when a design is saved.
- Buildings: 3D models or generated/modular visuals (species variants via materials, colors, or modular pieces).
- LOD streams appropriately for each zoom level.
- Long-term goal: unlimited custom designs without excessive art or memory cost.

## 2. Camera, Zoom Levels & View Hierarchy
At least four seamless zoom levels. Camera freedom increases with zoom. Soft zoom resistance prevents accidental level changes.

Levels: Galaxy View · Solar System View · Local Gravity Well View (includes moons with their own wells) · World Surface View

**World Surface View**
- Camera locked to world center, kept in line with the surface.
- Closest zoom shows buildings; a single city can fill the screen (build-mode level).
- No roll. A/D: east/west rotation. W/S: north/south panning along the surface.
- Pitch around world center (stops at poles). W/S respects the limit.
- All surface build tools, range, storage, power, and roads operate here.

**Local Gravity Well View**
- Free camera with pan + persistent tilt. Primary space-battle scale with dramatic angles.
- Moons have independent gravity wells.

**Galaxy & Solar System Views**
- Default tilt. Middle-mouse hold = tilt/aim; smooth return to default on release.

**Soft Zoom Resistance**
- Blocks small accidental wheel nudges across boundaries while allowing deliberate smooth transitions.
- Strength adjustable in dev-mode tools (tools themselves need organization).

## 3. Logistics, Roads & Surface Connectivity
Physical movement of goods and people. Roads enable full stockpile sharing and speed bonuses.
- Roads use grid borders for paths; do not occupy grid cells.
- Vehicles follow border paths and cannot pass through buildings.
- Same-type complexes force routes around; mixed types allow shorter paths.
- Priority links from capital; high-traffic pairs get direct connections.
- Road-connected cities fully merge stockpiles into one shared pool (like linked power grids). Vehicles must still physically travel the interstate roads to move resources.
- Sharing ends if connecting roads (or relevant nodes) are destroyed or deconstructed.
- Speed: 50% rough terrain, 100% roads, 150% interstate highways.

## 4. Planetary Buildings, Capital Range, Storage, Power & Build Tools
**Capital & Range**
- Default 6-tile hard range + power supply. Minor Society techs: +1 tile each.
- Outside range: –20% efficiency per grid beyond boundary (warnings given; building still allowed).

**Storage**
- Capital: 2000 material + 500 energy.
- Storage facilities (1×1): +1k material, +1 Labor each. Energy buildings do not increase storage capacity.
- Capacitors: 1500 energy storage, +1 Labor each.

**Power & Placement**
- Power nodes: 3-grid circular power range (building allowed inside).
- Building allowed most places with confirmation + warnings for efficiency loss or no power.

**Toolbox**
- Bottom-right: bulldozer + single expandable Paint Brush button (shape/size options inside).
- Topographical overlay removed. Road tools accessible here.

## 5. Planet Types, Surface Modifiers & Terraforming
- Base: temperature + 2–3 dominant tiles.
- Modifiers: Water/Ice and Biosphere (change more easily than base terrain; control related indexes).
- Water movable between worlds. Terraforming takes in-game years.
- Indexes (Water, Fertility, etc.) update based on active terraforming.
- Higher sensors enable anomaly re-surveys (yellow highlight + notification).

## 6. Celestial Body Resources & Health Points
- World Material (mass-linked), Water, optional Biomass. HP from mass.
- Only planet-busters meaningfully damage planet HP.
- Surface bombardment damages cities/buildings and chips planet HP slightly.
- Severe damage can slightly reduce World Material permanently. HP regenerates outside combat.
- Deep Core Mining harvests World Material.

## 7. Indexes & Overlays (Index 2.0)
- Multipliers 0.75–1.25 in 0.05 steps. 1.0 = exact base output.
- Colors: 1.0 white; >1 greener; <1 yellow → orange → red.
- Symbol left of number; multiples stack vertically. Lightweight single-layer or simple gradients. Overlapping colors where useful.
- Nested toggles: Natural Resources parent (Geothermal, Solar, Wind); Surface Ecology parent (Water, Fertility — both control changeable modifier tiles).
- Toggles appear only if the index currently exists; re-checked against active (years-long) terraforming.
- Worlds may lack Mineral, Geothermal, Water, Solar, Weather, etc.
- Tectonic plates: separate Voronoi-style overlay with pressure/shear.

## 8. Technology Tree & Research System
- Three pools (Physics, Society, Engineering) with icons and top-bar total (hover for breakdown). Specialization rewarded. Hidden rares only on conditions. Only unlocked techs visible.
- Early choices: basic corvette, starting weapon, starting FTL, basics for mining/farming/power/capital/colony/roads/science/sensors.
- Sensors & Fog: improve range, survey speed, anomaly scans. Dark fog outside sensors; lighter frozen tint on previously viewed areas.
- Weapons: Kinetics (higher damage on hit), Lasers (better tracking/accuracy), Missiles/Torpedoes, Hangar Bays (cruiser-size+ only).
- Power / Thrusters / Armor: Fission→Fusion→Antimatter→Z.P.E.; Chemical→…→Plasma; tech armor + rare crystalline via anomaly/debris.
- Debris: science ships gain % progress or points from wrecks.
- Fleet Logistics: raise support capacity and designer interior space. Unlock larger support roles later.
- Limited high-tier research buildings: strong buffs, high-value targets, planetary abilities.

## 9. Ship Design System (3D)
3D lattice placement. Visuals generated on save. Capacity grows via tech only. Category chosen by section.

**Designer opening & flow**
- Unlocked hulls show defaults in three sections: Military (faded red), Civilian (faded blue), Station (faded green).
- Each section has ≥1 design per hull and a large "+ New Design" button.
- Flow: choose section → choose hull type → place components → save. At least one design always remains per hull.

**Editor UI**: components left, live Stats right. Camera focused on grid center; middle-mouse or WASD rotate (no roll).

**Toolkit**
- Layered Build Mode (default axis: horizontal) + X/Y/Z axis toggles + layer step controls.
- Mirror toggles with semitransparent planes (X=red, Y=green, Z=blue) and draggable corner tabs. Mirrors can sit through cell centers or between cells. Includes forward-backward.
- Blueprint Box toggle: surrounding box with white orthographic outlines of placed components only, on all inner faces (floor top-down, sides, ceiling, front, back). Double edge lines for blueprint look. Updates only on place/move/delete.
- Firing arcs, Construct Recenter (re-centers off-center builds), lattice toggle (transparent, fades when idle; dots on valid points while placing), magnetic snap strength, forward arrow (ships only, on by default).
- Fine nudge (optional single-cell precision).

**Component rules**
- Cubes need no rotation. Directional pieces (armor wedges, maneuvering thrusters) rotate in 90° steps.
- Hangars only on cruiser-size+. Exposure rules for weapons. No overlap. Magnetic snap + validation.

**Hull sizes & roles (modest bonuses)**
- Fighters/Bombers: Hangar Class, size 1 (from cruiser+).
- Corvette 2, Missile/Torpedo Boat 4, Gunship 4, Destroyer 8, Cruiser 18, Battleship 30, Dreadnought 42, Titan 60.
- Roles as previously defined (Scout, Carrier, Firepower, Bulwark, etc.). Flavored name pools matching type/role (optional if costly).

**Flight controls (direct mode)**
- No roll; can yaw and translate while level.
- W forward, S reverse, A/D strafe, Q/E yaw, Space up, LCtrl down, Shift boost (recharge from power).
- Smooth shift between RTS orders and direct control.

## 10. Material Transportation & Economy
Physical items. Full stockpile merge on road connection with required vehicle travel. Severing roads splits pools. Storage and Labor rules as above.

## 11. Empire AI
Needs-based research across three pools. Builds, expands, exploits. Personality bias optional. Sandbox for testing.

## 12. Sandbox / Creative Mode & Settings
- Separate mode. Sandbox button on main menu under New Game / Load Game.
- Place bodies, empires, debris; tune values; create defaults; test systems.
- Temporary sphere-grid toggle (Surface View key) for comparison; remove after choice.
- Audio tab: Master Volume at top, then organized sliders for music, ambience, SFX, etc.
- Controls tab: all keybinds organized by mode (Galaxy, Surface, Flight, Designer, etc.). Rebindable without conflicts in the same mode. Universal L-click select / R-click action, with mode-specific behavior.
- Dev-mode tools need organization.

## 13. Sphere-Grid Mapping
Temporary Surface-View inspection toggle only. Compare polar squish, offset rows, variable size, cubed-sphere, etc. Lock one and remove the rest. Light polar distortion acceptable.
