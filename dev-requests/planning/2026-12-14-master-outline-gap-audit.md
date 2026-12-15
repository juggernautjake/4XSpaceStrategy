# Master Outline vs. code: gap audit (2026-12-14)

Compares `MASTER-OUTLINE.md` with the code on `main` at `a266235`. Four read-only audit agents went through it bullet by bullet. Paths are under `Assets/Scripts/`.

**Status key:** **Done**, **Partial**, **Missing**, **Conflicts** (the code or a recorded past decision deliberately does something else, so Jacob has to choose).

## Being built now (pass 1, no decision needed)

| # | Outline item | Branch |
|---|---|---|
| 1 | Dev Mode bare **R** wiped the galaxy (`SystemTester.cs`); now Ctrl+Shift+R | outline-perf |
| 2 | Perf timing for loading, ship thumbnails, fog reveal, voice synthesis; a log entry for any frame over 100 ms that names what ran | outline-perf |
| 3 | Fog reveal staggered (every body polled in the same frame); cold ship thumbnails capped at 1 per frame | outline-perf |
| 4 | §4 Topographic overlay button removed | outline-planetview |
| 5 | §4 One expandable Paint Brush button (size/shape/area inside) | outline-planetview |
| 6 | §7 Index symbol left of each stacked number | outline-planetview |
| 7 | §7 Nested toggles: Natural Resources (Geothermal/Solar/Wind), Surface Ecology (Water/Fertility) | outline-planetview |
| 8 | §5 Planet layer coverage shown in the Inspector (the readout existed but was never called) | outline-planetview |
| 9 | §2 Soft zoom resistance + Sandbox slider | outline-camera-menu |
| 10 | §3 Haul "by road" now requires the *same* road network (bug) | outline-camera-menu |
| 11 | §8 Crystalline armor also reachable from wrecks | outline-camera-menu |
| 12 | §12 Sandbox button on the main menu | outline-camera-menu |
| 13 | §12 Settings tabs; Audio has Master Volume at the top | outline-camera-menu |
| 14 | §9 Big "+ New Design", forward-arrow toggle, Construct Recenter, fine nudge (arrow keys), name pools by role, View 3D middle-mouse/WASD orbit | outline-designer |

## Already done (no work)
- **§1:** LOD per zoom level; designed ships generated from their layout and cached.
- **§4:** capital 6-tile range + Society techs +1; storage facility +1k +1 Labor; building allowed inside node range.
- **§5:** temperature + top-3 tiles; indexes follow terraforming; anomaly re-survey (yellow + notification).
- **§6:** all of it: World Material/HP from mass, planet-busters, bombardment chip, permanent loss, regen, deep core.
- **§8:** three pools + top bar + hover; hidden techs; only-unlocked visible; early choices; fog dark/frozen; weapon traits; Fission→ZPE and Chemical→Plasma chains; debris research; fleet logistics.
- **§9:** ≥1 design per hull and one always kept; components left / live stats right; firing arcs; hangars cruiser+; exposure rules; no overlap; validation; fighter/bomber size 1; roles; visuals from the layout.
- **§11:** needs-based AI research, builds, expands, personality.

## Jacob's answers (2026-12-14)
- **D6 designer → REBUILD AS A TRUE 3D LATTICE**, as the outline says.
- **D1 range → ALLOW OUTSIDE THE LIMITS**: −20% per tile, "and the penalty should increase the further away you get from what is needed, to the point of non-function" (so the penalty steepens with distance and reaches zero output).
- **D7 hull sizes → SWITCH** to Destroyer 8, Cruiser 18, Battleship 30, Dreadnought 42, Titan 60 (retune HP/thresholds to match).
- **D4/D5 logistics → REAL TRANSPORT**: "resources actually have to use roads and transportation methods to move around. If a city is trying to build something and doesn't have the resources, but other cities around it do have the combined resources, those resources will be transported in some manner to that location... this might allow for new techs revolving around transportation for different speeds."
- Still open: D2, D3, D8–D17.

## Decisions for Jacob (outline vs. what's built)

| # | Outline says | Built now (and why) | Options |
|---|---|---|---|
| D1 | Outside range: −20% per tile, still allowed with a warning | Refused outside the limits; soft band 0 (decided 12-09); limits = power grid (12-13) | Keep / switch to −20% per tile (and are those buildings powered?) |
| D2 | Power node range 3 | 4 (your 12-13 "maybe 4 grids") | 3 / 4 |
| D3 | Capital 2000 material + 500 energy; capacitor 1500 energy + 1 Labor | Capitol 5,000 shared ceiling for all resources; capacitor = 240 grid buffer, 3 tiles | Switch to outline numbers (separate energy ceiling) / keep |
| D4 | Roads connect cities → merged stockpile; cut road splits it; vehicles carry goods | One empire-wide pool; roads give haul speed + build bonus (open Decision 3) | Big job: per-city stockpiles + real cargo / keep |
| D5 | Roads on grid *borders*, vehicles path around buildings, auto-roads from capital, interstates 150% | Roads are 1×1 tiles; haul speed 25%/100%, no interstate | Interstates + speeds only (medium) / full border-road rewrite (very large) |
| D6 | Ship designer is a 3D lattice: layers, X/Y/Z mirror planes, Blueprint Box, magnetic snap | 2D top-down canvas → generated 3D model | Keep 2D (add fore/aft mirror, deck layers later) / rebuild as 3D (very large) |
| D7 | Hull sizes Destroyer 8, Cruiser 18, Battleship 30, Dreadnought 42, Titan 60 | 6 / 10 / 16 / 24 / 30 (old outline "word for word") | Switch (HP and size thresholds need retuning; old designs go out of range) / keep |
| D8 | Military / Civilian / Station sections (red/blue/green) | Hull stepper only; stations not designable | Military/Civilian sections (medium) / + designable stations (large) |
| D9 | Direct flight controls (WASD, Q/E yaw, Space, Ctrl, Shift boost) | None; Space=pause, Q=focus, E=dev key, WASD=camera already taken | Build with a mode switch that rebinds keys / later |
| D10 | Index 2.0: 0.75–1.25 multipliers, white/green/yellow→red | 0–100% scores with floors, ground below floor refuses building | Rework (large, rebalances economy) / keep |
| D11 | Tectonic plates as their own overlay | Deliberately merged into Geothermal (recorded) | Split back out / keep merged |
| D12 | Terraforming takes in-game years | 35–240 days, "about a minute" for a late empire (deliberate) | Scale to years / keep |
| D13 | Middle-mouse tilt with smooth return (galaxy/system); free tilt in gravity well | Pitch fixed at 55° deliberately (LOD maths); middle-drag = yaw | Visual-only tilt that springs back, yaw moves to another button / keep |
| D14 | Surface view is a 3D globe camera; cities visible from orbit | 2D map window; buildings are 2D pixel art | Very large / later |
| D15 | Sandbox as its own mode, place bodies/empires freely | Dev-mode window; can't create empires | Main-menu button done in pass 1; free placement + create empire next? |
| D16 | Sphere-grid comparison toggle | Not built | Build (medium) / skip if the 2D map stays |
| D17 | Controls tab, rebindable keys with per-mode conflict check | ~60 hard-coded keys in 23 files | Build a keybind registry (large, but needed before D9) |

## Other missing items (no conflict, not in pass 1)
- Moon gravity wells drawn, and ships parked at a moon shown under the moon.
- Moving water between worlds: pick the source world, and dry up its surface.
- Limited high-tier buildings: planetary abilities (sensor ping, shield); AI targeting them.
- Rivals bombard the player's worlds (only one-way today).
- Lattice toggle, fade and valid-point dots in the designer; fore/aft mirror with coloured axes.
- Dev tools in one hub (16 tools across ~14 files, 6 hotkey-only).
- Save loading spread over frames behind the loading screen (likely the 3 s frame).
