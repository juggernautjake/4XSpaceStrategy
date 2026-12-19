# Tech Tree v2: Audit and Design

*2026-12-10. This document covers the audit and the design only. No game code was changed.*

Inputs:
- The tree: `Systems/Tech.cs` (61 original nodes, TechManager, TechEffects) and `Systems/TechContent.cs` (core-systems nodes, twins, hidden techs).
- Species: `Data/Species.cs`, plus the species-unique buildings in `Data/SurfaceBuilding.cs`.
- The UI: `UI/ResearchWindow.cs`, `UI/TechIcons.cs` and `tools/tech-icons-preview.mjs`.
- Ships: `Data/ShipComponents.cs`, `Data/ShipBlockStyle.cs`, `UI/ShipBlockArt.cs`, `Visual/ShipModelGen/*`.
- Discovery systems: derelicts, anomalies and POIs, AncientLore, AncientClues, debris, comets, survey, earthquakes, combat.

Scratch data (not in the repo; regenerate with the scripts):
- `C:\Users\jacob\AppData\Local\Temp\claude\s\877676160472\scratchpad\techaudit\audit.mjs` parses both tech files and writes `techs.json`, `techs.tsv` and `report.txt`.
- `C:\Users\jacob\AppData\Local\Temp\claude\s\877676160472\scratchpad\techaudit\iconcheck.mjs` (glyph per tech) and `C:\Users\jacob\AppData\Local\Temp\claude\s\877676160472\scratchpad\techaudit\layout.mjs` (a JS port of `ResearchWindow.LayoutTree`).
- `C:\Users\jacob\AppData\Local\Temp\claude\s\877676160472\scratchpad\techaudit\table.mjs` produced the full table in Appendix A.
- `C:\Users\jacob\AppData\Local\Temp\claude\s\877676160472\scratchpad\techaudit\icons.png` is the contact sheet of all 162 icons (from `tools/tech-icons-preview.mjs`).

Work in flight that this plan builds on rather than replaces:
- Another agent is editing TechContent.cs and the FTL files (FtlRules, FtlTravel, FtlStructures).
- Another agent is adding a **Research Plan** to Tech.cs and ResearchWindow.cs: an ordered, saved list, "Plan path", auto-promotion into the queue, a plan panel, numbered plan badges and a dashed path on the tree.
- Another agent is changing `Data/ShipDesign.cs` default layouts.

---

## 1. Audit

### 1.1 Counts

| | |
|---|---|
| Techs | **162**: 61 in Tech.cs and 101 in TechContent.cs (including 22 from numbered loops and 7 `Hidden(...)`) |
| By pool | Engineering 60, Physics 58, Society 44 |
| By tier | T1 39, T2 62, T3 61. Society has only 7 T1 techs; Engineering has 18 |
| By prerequisite depth | 1:19, 2:31, 3:26, 4:27, 5:28, 6:18, 7:9, 8:3, 9:1. Longest chain: X12 Shellworld Architecture |
| Branches (16) | Foundations 4, Warfare 6, Science 8, Expansion 17, Exploration 7, Industry 18, Doctrine 10, Ancients 4, Logistics 16, Hulls 16, Weapons 12, Defense 9, Propulsion 17, Power 5, Sensors 6, Hidden 7 |
| Starting (granted free) | 9: SO_ROADS, SO_STORAGE, EN_HULL1, EN_ARMOR1, EN_CONBAY, PH_THR_CHEM, PH_PWR_FISSION, PH_SCIENCE, PH_SENS1. Plus one weapon tech and one FTL tech chosen at setup |
| Hidden (`hidden = true`) | 7: HID_CRYSTAL, HID_LIVING, HID_LUMEN, HID_MONOLITH, HID_STEALTH, HID_ZPELINK, HID_ALIEN |
| Schematic-gated (Ancients) | 8: A1 (1 schematic), A2 (2), A3 (2), A4 (3), X13 (1), X9 (2), X16 (2), X12 (3) |
| Ore-gated (`reqOre`) | 12: W5, S4, S7, X3, X8, X10, X11, X9, E4, E7, I4, I7 |
| Twin pairs | 9: W1=EN_AUTOCANNON, W3=PH_SHIELD1, W4=PH_PD, F2=PH_PWR_FUSION, E1=PH_THR_ION, S1=PH_SENS2, E4=PH_FTL_JUMP, E7=PH_FTL_WORM, EN_CARGOBAY=SO_CARGOBAY |
| Leaves (nothing depends on them) | 71 |
| **Civ-specific techs** | **0 for every species.** `Tech` has no species field. Species identity lives only in 9 species-unique buildings (`SurfaceBuildingInfo.requiredSpecies`), gated by generic techs or none (table below) |

| Species (index) | Signature | Unique techs | Unique buildings, and the tech that gates them |
|---|---|---|---|
| Terrans (0) | Intelligence; Sol home star; drinks water (`waterNeed` 1) | 0 | Arcology (SO_CITYCENTER) |
| Aquarii (1) | Fertility; aquatic (builds on water) | 0 | Tidal Generator (none), Spawning Reef (none) |
| Pyrothians (2) | Durability; 4–7 atm; volcanic | 0 | Magma Forge (I2), Resonance Spire (S2) |
| Cryithn (3) | Longevity; cold; burrowers | 0 | Deep Archive (SO_INSTITUTE), Cryo Vault (SO_STORAGE) |
| Sylvans (4) | Adaptability; photosynthetic | 0 | Sun Grove (none), Mother Tree (none) |

### 1.2 Effect audit: does every tech actually do something?

Method:
1. Every numeric `Tech` field folds into `TechEffects` in `TechManager.Recompute`. I grepped each `TechEffects.*` field for readers outside Tech.cs.
2. Every tech id was grepped as a string literal across `Assets/Scripts`. This finds component gates (`ComponentDef.tech`), building gates (`requiredTech`), terraform projects, DesignBalance hull and role gates, FtlRules, DebrisManager, FactionResearch and explicit `IsResearched("…")` checks.
3. Each tech's unlock text was compared against what is actually read.

Field readers. Every aggregated field has at least one live reader:
- `ResearchRateMult`: ResearchManager, ColonyManager, StationEffects, UI.
- `BuildCostMult`: BuildScaling, ColonyManager, Terraforming.
- `BuildTimeMult`: UnitManager, SurfaceBuildQueue, OrbitalStructures, UI.
- `TerraformCeilingBonus`: ColonyManager, TerraformVisuals.
- `TerraformSpeedMult`: Terraforming.
- `OreYieldMult`: Industry, SurfaceBuildManager.
- `SurveySpeedMult`: Survey.
- `ShipyardPowerBonus` and `ResearchCapacityBonus`: FacilityPower.
- `CapitalRangeBonus` / `CivicTechs`: CapitalRange, CityLogistics.
- `ShareBonus`: CityLogistics.
- `SensorRangeMult`: ShipDesign, FogTint.
- `SensorTier`: PlanetProfile (re-survey).
- `FleetLogisticsLevel`: ShipDesign.
- `ShipUpgrades.TechRange` (rangeMult): FtlRules jump reach and `UnitManager` unit range.

So **no numeric field is dead**. Death and half-death come from unlock *text* that nothing implements, from component stats nobody reads, and from gates that can never open.

Status totals, from Appendix A:

| Status | Count | Meaning |
|---|---|---|
| LIVE | 127 | The effect is read in gameplay |
| PARTLY | 12 | Some of the promised effect works and some is text only |
| TWIN | 3 | No effect of its own; it exists to complete or discount its twin (W1, W3, SO_CARGOBAY) |
| GATE | 1 | Only a prerequisite; no effect at all (W2 Armour Plating) |
| DEAD | 1 | W5 Antimatter Warheads: no effect field, no reader, and nothing requires it |
| BLOCKED | 18 | Can never be researched in normal play (next section) |

**BLOCKED: 19 techs are unreachable while ores are switched off.**
- `OreGenerator.Enabled = false` (`Generation/OreGenerator.cs:89`), so `ResearchManager.Discover` never fires.
- Every `reqOre` tech therefore fails `CanQueue`, and so does everything behind it: W5, S4, S7, X3, X8, X10, X11, X9, E4, E7, I4, I7, X5, X7, X13, X15, X16, X12, EN_DEEPCORE. (Appendix A labels W5 DEAD, so it shows 18 BLOCKED.)
- This also kills HID_CRYSTAL's reveal (it needs Xenocryst), the Deep Core Mine and most of the terraforming project list.
- E4 and E7 can still be marked complete through their twins (`Has`), but `CompleteTwin` only gives them insight, because `RequirementsMet` includes the ore.
- The locked node draws as "Reachable" (see §1.6), so the player sees an almost-available tech that can never open.

**Dead or partly dead, with the fix for each:**

| Tech | Problem | Fix |
|---|---|---|
| W5 Antimatter Warheads | No effect; "Dreadnought main battery" was never built; ore-gated | **Rework** as an in-place explosive upgrade: +20% explosive damage via `ShipDesign.FamilyTechMult`. Unlocks block `torpedo_am`. Prereqs EN_TORPEDO + PH_PWR_AM; drop `reqOre`; Engineering pool. |
| W2 Armour Plating | Pure gate: unlock text only ("Opens War Doctrine") | **Merge** into EN_ARMOR1, which is a starting tech: rewire D_WAR, W3 and W4 to EN_ARMOR1, then deprecate W2 (§2.6). |
| W1, W3 (twins) | Duplicate nodes | **Merge** into EN_AUTOCANNON and PH_SHIELD1 (§2.6) |
| W4 Point-Defence Grids | "Hardens against strike craft" not wired; the −6% cost works | Merge into PH_PD (its twin), carrying the −6% cost. Wire "strike-craft hardening": +25% `pdValue` vs squadrons, in `CombatManager` PD resolution. |
| F4 Orbital Construction | "Enables medium hulls" is stale | Rewrite the text to "−10% build time; prerequisite of Modular Shipyards". Optionally gate the Station role on it. |
| E1 / E3 / I1 / I2 / X5 / I4 | Promise the Scout Mk II, Explorer, Miner, Hauler, Colony Ship Mk II and Mk III refits; nothing reads the ids | Delete the stale sentences, **or** add `CatalogueTechFor` entries (Explorer→E3, Miner→I1, Hauler→I2). The second is preferred because it gives those techs a visible unlock. |
| E6 Self-Sufficient Hulls | "endure on hostile worlds" not wired | Wire it: designed ships' supply upkeep −15% out of supply range (`ShipDesignStats.supply`), or drop the sentence |
| PH_ION Ion Cannons | `ion.vsShields = 2` is never read | Read `vsShields` in the shield-damage step (`CombatManager` / `Shields`): damage absorbed by shields × vsShields |
| HID_STEALTH Phase Cloaking | `stealth` is summed but only shown as "Cloaked"; nothing hides the ship | Feed `ShipDesignStats.stealth` into `Visibility` (rival sensor range against this unit × (1 − 0.5·stealth)). The evasion part already works. |
| EN_FLEET2 (Fleet Coordination Net) | `command_net.tracking` +0.05 is never summed for non-weapon blocks | Sum command-block tracking into a fleet aura in `FleetLogistics.AttackFactor`, or move it to `r.tracking` |
| HID_CRYSTAL | Reveal needs Xenocryst, which can never be discovered | Re-key to the "Unidentified Ore" mystery POI (§2.3, SEC list) |
| PH_LASER2 | Works, but the unlock text omits the Spinal Lance it unlocks | Add it to the text |
| All 19 BLOCKED | Ore gate | Short-term: `TechManager.OreGateActive => OreGenerator.Enabled`. `CanQueue`, `CanResearch`, `RequirementsMet` and the UI skip `reqOre` when it is off. Long-term: re-gate on exotic materials (docs/ship-building-v2.md §4) or on discoveries (§2.3). |

One balance sanity check, not a bug. The stacks are large: range +3.84 (non-FTL), research +2.38, terraform ceiling +193, build-cost cut 0.88 (clamped to 0.6). Nine techs carry research rate. v2 should not add more flat research-rate techs. The civ and secret techs below use other channels.

One rival leak to check: `ShipDesign.FamilyTechMult` reads `TechManager.IsResearched` (the player's set). If rival designs go through it, rival ships get the player's weapon upgrades. Route it through the design owner's research (`FactionResearch.Has`).

### 1.3 Duplicates and conflicts

- **Twins appear as two selectable nodes.** All 9 pairs are drawn as separate nodes in different wedges. To the player that is 18 nodes for 9 discoveries, which is exactly the "duplicate techs to choose from" complaint. Some pairs carry different effects: F2 has −5% cost, PH_PWR_FUSION has none; E1 has +12% range, PH_THR_ION a thruster; S1 has research and survey, PH_SENS2 sensors. That makes merging them slightly more than a hide (§2.6).
- **Confusable names that are not twins:**
  - E3 "Warp Coils" (a range boost) vs PH_FTL_WARP "Warp Drive" vs the "Warp Coil" component vs PH_FTLD3 "Warp Miniaturisation".
  - E2 "Long-Range Scanners" vs the Sensors I–IV line.
  - E4 "Jump Drives" vs PH_FTL_JUMP "Jump Drive" (twins, one letter apart).
  - F2 "Fusion Power" vs "Fusion Reactors".
  - W4 "Point-Defence Grids" vs EN_PDC "Point Defense Cannons" vs PH_PD "Tracking Point Defense".
  - SO_CARGO "Cargo Haulers" vs EN_CARGOBAY "Cargo Bays" vs SO_CARGOBAY "Freight Haulage".
- **Same effect from two places** (not wrong, but undifferentiated):
  - Research rate: F3, S2, S3, S4, D_SCI, D_SCI2, S1, E5, S6, S7, A4.
  - Range: E1, E2, E3, E4, E6, E7, D_EXP, D_EXP2, A2 and all five FTL methods.
  - Build cost: F2, W4, I2, I4, D_WAR2, D_PROS, D_PROS2, A1.
- **Same unlock from two techs:** EN_CARGOBAY and SO_CARGOBAY (twins). SO_CITYCENTER unlocks both the City Center and the Terran Arcology.
- **Mutually exclusive choices presented confusingly:**
  - Doctrines say "you can afford to follow only one or two", but nothing limits them; all 10 can be researched.
  - The FTL methods' range bonus doesn't stack (only the best counts, `Recompute`), and the tree doesn't say so.
  - The armour trio (Reactive / Ablative / Spaced) are sidegrades but are presented as a ladder.
- **Dangling prereqs:** 0. **Cycles:** 0.
- **Cost inversions:** S1 (70) is cheaper than its prereq F3 (90); E1 (60) is cheaper than F2 (80).
- **Hidden techs have no prereqs**, so once revealed they land on ring 1 next to the centre, among the starting techs.

### 1.4 Thin techs (description under 45 characters, or vague)

45 techs have a description under 45 characters. The worst:
- "Mass-driver weaponry." (W1); "Layered hull plating." (EN_ARMOR1); "More power per tonne." (PH_PWR_FUSION).
- "Better chemistry, same idea." (PH_THR_ROCKET); "A small factory that travels." (EN_FACTBAY).
- "Fall in any direction you like." (PH_THR_GRAV); "Power from the vacuum itself." (PH_PWR_ZPE).
- All 8 thrusters, all 4 reactors, all 7 hulls, all 4 Support Efficiency nodes (shared text), and HID_LIVING.

Effects are usually stated only as "Designer: X" with no numbers. Template for v2 text:
- **desc**: one or two sentences of flavour.
- **unlock**: every concrete effect, with its number. Generate it from the ComponentDef (`ResearchWindow.UnlocksFor` already lists components; extend it to print the block's key stat line) rather than hand-writing it.

### 1.5 Icons

The JS preview's `RULES`, `FALLBACK` and `MODIFIERS` match `TechIcons.cs` line for line (checked). The contact sheet shows all 162 icons; frames, levels and badges read well. Problems:

| Problem | Techs | Cause | Fix |
|---|---|---|---|
| Generic fallback | SO_CARGOBAY → Network; PH_FTLD2 → Thruster | No keyword hit | Add rules `freight`→Trade, `ftl`→Warp |
| FTL drawn as a rocket nozzle | E4 Jump Drives, PH_FTL_JUMP Jump Drive, PH_FTL_WARP Warp Drive | `" drive"`→Thruster comes **before** `jump`/`warp` in `Rules` | Move `jump`, `wormhole`, `fling`, `hyperlane`, `warp`, `ftl` above `" drive"` |
| Precursor drawn as a nozzle | A2 Precursor Drives | Same ordering | Move `precursor`→Rune above `" drive"`, or give it an explicit override |
| Wrong theme | E6 Self-Sufficient Hulls → Hull (it is life support and range) | `hull` rule | Add rule `self-sufficient`→Leaf |
| Wrong theme | HID_LUMEN Lumen Hulls → Hull (it is shield emitters) | `hull` rule | `lumen`→Shield, above `hull` |
| Weak theme | HID_ALIEN Xeno-Derived Components → Helix (a DNA icon for a weapon mount) | `xeno` rule | Explicit override: Beam glyph with a Rune badge |
| Weak theme | PH_SCIENCE Science Modules → Flask (it unlocks Survey Scopes) | `science` rule | Override to Sensor, or a new Scope glyph |
| 9 identical banners | D_WAR … D_PROS2 | All match `doctrine`/… → Banner | Per-doctrine badge override: War=Kinetic, Science=Flask, Exploration=Sensor, Expansion=Planet, Prosperity=Trade |
| Crowded glyph | 14 techs share Thruster | FTL and drives fall into it | Fixed by the reorder above (leaves 8 real thrusters) |

v2 needs new glyphs for the new content: Wave (Aquarii), Magma (Pyrothian), Snowflake (Cryithn), Tree (Sylvan), Laurel or Sol (Terran), **Question** (mystery node), and Sigil (Vael and precursor secrets). Add `Tech.icon` (a glyph name; overrides the keyword match) and `Tech.badge`, so content authors can fix any icon without touching rule order. The JS mirror must gain the same fields.

### 1.6 Layout: why it feels too spread out

Constants (`ResearchWindow.cs:30–41`): `IconSize` 56, `RingSize` 74, `LabelW` 150, **`NodeSpacing` 150, `RingGap` 150, `FirstRing` 210**, `WedgeHalfDeg` 60 (three fixed 120° wedges), zoom 0.25–1.6.

How it works:
- Ring = longest prerequisite chain (depth). Every depth gets its own ring.
- A ring's radius is the larger of `prev + RingGap` and the size needed for **the most crowded wedge** to fit at `NodeSpacing` along a 120° arc.

Measured with the JS port, for the 151 visible techs (no hidden, no Ancients):

| Ring (depth) | Nodes (Phy / Soc / Eng) | Radius | Radius set by |
|---|---|---|---|
| 1 | 4 / 3 / 5 | 358 | Engineering crowding |
| 2 | 11 / 3 / **17** | **1218** | Engineering's 17 depth-2 nodes |
| 3 | 11 / 5 / 9 (+1 boundary) | 1368 | RingGap |
| 4 | 12 / 8 / 4 | 1518 | RingGap |
| 5 | 5 / 10 / 10 | 1668 | RingGap |
| 6 | 5 / 5 / 6 | 1818 | RingGap |
| 7 | 2 / 2 / 2 | 1968 | RingGap |
| 8 | 0 / 2 / 0 (+1) | 2118 | RingGap |
| 9 | 1 boundary node | 2268 | RingGap |

- Tree radius is **2268 px**, and `treeContent` is 2·(R+320) = **5175 × 5175 px** (26.8 Mpx²) at zoom 1.
- The nodes' footprint (150 × 110 each) is 2.49 Mpx², so the canvas is **9.3% node, 90.7% empty**; the disc inside the last ring is 15% node.
- Arc available per node averages **473 px against a 150 px target**, about 3× too sparse. It ranges from 150 px (Engineering, ring 2) to **2,000+ px** (rings 7–8).

Why, in order of impact:
1. **One crowded wedge sets the radius for all three.** Ring 2 jumps by 860 px because Engineering has 17 depth-2 nodes (hull, bay, weapon and support chains all start from EN_HULL1 or F1). Society's 3 depth-2 nodes then sit 850 px apart on the same ring.
2. **Fixed 120° wedges** regardless of pool size (Society 44 nodes, Engineering 60).
3. **One ring per depth, always `RingGap` further out.** The long thin chains (Sensors IV, Titan, Shellworld, FTL V) add a 150 px ring each for 1–3 nodes. Rings 6–9 hold 28 nodes across the outer 600 px of radius, the most expensive real estate on the canvas.
4. **Depth is global longest-chain.** A tech with one deep prereq is pushed far out even if it is conceptually early (e.g. EN_PLANETBUSTER at depth 6).
5. **`NodeSpacing` = 150 = `LabelW`** reserves room for a full one-line label at every node, even at zoom 0.25 where labels are unreadable.
6. Revealed hidden techs and roots with no prereqs (AG_IRRIGATION, the starting weapons) all crowd ring 1, which pushes it out too.

The same port with spacing 110 / ring gap 100 / first ring 150 only gets to radius 1593 (canvas 3826²). **Shrinking constants alone is not enough; the per-depth ring model is the problem.** §2.1 replaces it.

### 1.7 Node states, and what clicking a locked tech does

`RefreshNodes` decides the state; `ApplyState` draws it (ResearchWindow.cs ~1100–1185):

| State | When | Ring / shape | Icon tint | Glow | Name |
|---|---|---|---|---|---|
| Locked | A prereq is neither researched nor queued | Dim **hexagon** outline, alpha 0.35 | 0.40 grey | none | grey 75% |
| Reachable | Prereqs met or queued, but `CanQueue` fails for **any** other reason | Pool ring at 40% | 0.74 grey | none | grey |
| Available | `CanQueue` true | Bright pool ring | white | **pulsing** 0.6 | white |
| Queued | In the queue | Blue ring + number badge + progress | white | still blue 0.25 | light blue |
| Researching | Active | Radial progress + spinner | white | pulsing | green |
| Done | Researched | Pool ring 85% | white | still 0.30 | **bold** white |

What's wrong:
- **Done and Available look nearly the same.** Both have white icons, bright pool rings and a glow; the only differences are the pulse and a bold name. There is no check mark.
- **"Reachable" mixes three different situations:** "can't afford yet" (wait), "blocked by ore, Empire level, capacity or schematics" (may be impossible), and "prereq queued". An ore-blocked tech looks one step from available.
- Locked and Reachable differ mostly in shape (hexagon vs ring) at low alpha. At zoom < 0.5 they are hard to tell apart.

**Clicking a locked tech now** selects it, and the side panel's detail card shows:
- "Requires:", each prereq coloured green or red (a hidden prereq is named "an undiscovered technology");
- Empire Tech level, ore discovered, schematics;
- the cost line with any shortfall.

What's missing:
- The prereqs aren't clickable and can't jump to the node.
- Research capacity isn't listed (only in `CanQueue`'s reason string).
- "This ore doesn't exist in this galaxy" is never said.
- There is no species, building or mutual-exclusion reason, because none exist yet.
- There is no search, filter, minimap or keyboard shortcut.
- Leak: `TechManager.PrereqNames`, used in `CanQueue`/`CanResearch` reason strings, names hidden prereqs (`pt.name`) without checking `IsVisible`. It is harmless today (no hidden tech is a prereq) but must be fixed before secret techs become prereqs.

### 1.8 Discovery hooks that exist today

Only **debris study** feeds the hidden-tech machinery (`DebrisManager.Complete` → `TechManager.AddInsight`). Every other discovery grants points, resources or a Vael fragment and never touches tech:

| Discovery | Hook (file:line, method) | Data available | Tech link today |
|---|---|---|---|
| Derelict studied | `UI/AnomalyWindow.cs:161 StudyDerelict()` | `d.orbit` (FarOut, DeadSpace, StarHugging, BlackHole), `d.clueIndex`, `d.systemIndex` | none (points, or a Vael fragment) |
| POI / ruins / mystery researched | `Systems/ResearchTaskManager.cs:98 Complete(task)` | `t.body`, `t.poi.type` (AncientRuins, Settlement, SpecialResource, Mystery), `poi.kind` (Wreckage, Cavern, Unidentified Ore, Signal, Monolith, Probe, Cache, Laboratory, Crater, Bloom, Re-survey find), `poi.yieldsSchematic` | `AncientLore.Recover(1)` only |
| Ruins found by survey | `Systems/AncientLore.cs:27 SurveyBody(b)` (from `UnitManager.CompleteGround`) | body | notice only |
| Vael fragment | `Systems/AncientClues.cs:97 RevealIndex(idx, source)` | index 0..9 and its title | at 10/10, the Vael Legacy bonus in `Recompute` |
| Comet studied | `Systems/CometManager.cs:161 Study(c)` | `c.payload` (Nothing, Materials, Technology, EasterEgg, Lore) | points only |
| Level-1 / deep survey | `UnitManager.CompleteGround` (1658) / `CompleteDeep` (1713) | body, star system, body flags | none |
| Re-survey find | `Systems/PlanetProfile.cs:177 AnomalyResurvey.AddFind(b)` | body | none |
| Debris studied | `Systems/DebrisManager.cs:177 Complete(f)` | `f.tech`, `f.source` | `AddInsight` 25% |
| Ship destroyed | `Systems/CombatManager.cs:758 Destroy(victim, killer)` | victim owner, type, station flag | via debris |
| Earthquake | `Systems/EarthquakeManager.cs:200 Strike(b, severity)` | body, Small/Moderate/Major | none |
| First contact | **does not exist.** Nearest: the one-shot `RivalFleets.Tick` "are arming" warning | — | — |

Lore already in the code:
- **The Vael** (`AncientClues.CivName`): ten fragments, "Vael glass", "Vael gold".
- Ten ruin civilisations (`POIGenerator.AncientNames`): the Velari, the Themis Compact, Old Kadesh, the Sunken Choir, the Iron Prophets, the Umbral Dynasty, the First Builders, the Ashen Court, the Lattice Kings, the Pale Synod. The name is baked into `poi.title` ("Ruins of X"); no field stores it.

### 1.9 Ship blocks today (for §2.8)

- 52 ComponentDefs. Tech gates via `ComponentDef.tech` and `ShipComponents.Unlocked` (TechContent.Has).
- **No tier or mark concept.** `ShipBlockStyle.level` is the *deck height* (0 = frame or conduit, 1 = raised), **not** a tech level. Adding a tier must use a new field.
- 2D art (`ShipBlockArt`) has **no** race dependence.
- 3D (`CivShipStyle` + `ShipModuleKit`) already differs per civ in hull shape, colours and stage-5 decoration (deck houses, blisters, slag stacks, crystal clusters, seed pods). Modules (guns, reactors) are the same for every civ.
- In-place upgrade techs that exist: EN_KINETIC2, PH_LASER2 and EN_WARHEAD2 (+15% via `FamilyTechMult`), HID_LUMEN (+10% energy), and FTL II–V (FtlRules). None has a visual tell.
- docs/ship-building-v2.md §4 already plans 14 exotic-material blocks with `EX_*` hidden techs. v2 below does not reuse those ids or duplicate those blocks.

---

## 2. Design for v2

### 2.1 Layout: "constellation clusters" in pool sectors

Keep what the owner likes: the three pool sectors round a centre, the linked lines, and hover tracing the chain. Replace the global per-depth rings with **one compact cluster per constellation (branch)**, each laid out locally, packed into its pool's sector.

```
                         ENGINEERING (sector sized by node count)
              [Hulls]*-*-*-*-*-*     [Weapons]*-*-*    [Defense]*-*
                 \ /                     |  \              |
            [Bays]*-*-*          [Industry]*-*-*-*-*   [Ship-yards]*-*
                       \              /
     [Logistics]*-*-*---( START )---*-*[Sensors]-*-*
    SOCIETY   [Cities]*-*-*   |    \  [Power]*-*-*-*      PHYSICS
       [Terraform]*-*-*-*-*   |     [Propulsion]*-*-*-*-*
          [Doctrine]*-*  [Species: Sylvan]   [FTL]*-*-*-*-*   [? Ancients]
```

**Algorithm (replaces `LayoutTree`):**
1. **Constellations.** Group by display constellation, not raw `TechBranch`.

   | Pool | Constellations |
   |---|---|
   | Engineering | Hulls & Fleet, Weapons, Defense, Bays & Mining, Industry & Yards |
   | Physics | Sensors & Science, Power, Propulsion, FTL, Energy Weapons & Shields |
   | Society | Logistics, Cities & Admin, Terraforming, Expansion & Life, Doctrine |
   | Cross-pool (in the player's pool colour) | Species (the player's civ techs), Ancients & Secrets |

   Mapping: a new `Tech.constellation` string, defaulted from branch plus id prefix, so no hand-tagging of 162 nodes.
2. **Local layout per cluster.** A layered (Sugiyama-lite) layout:
   - column = depth *within the cluster* (an in-cluster prereq adds 1; a cross-cluster prereq adds 0);
   - row order by barycentre of parents, 2 sweeps;
   - pitch **112 px between columns and 96 px between rows**.

   Ring 74 px gives 22–38 px of air. Labels are 2 lines × 104 px, centred under the node; at the 96 px row pitch they need the 22 px label offset, so stagger odd rows by half a column. A cluster of 10 nodes is about 450 × 300 px.
3. **Sector sizing.** Each pool's angle = 360° × pool nodes / total, clamped to 100–140°, instead of a fixed 120°.
4. **Cluster placement.**
   - Inside its sector, each cluster's radius = 260 px + 420 px × (mean tier − 1), so T1-heavy clusters sit near the centre.
   - The cluster is rotated so its depth axis points outward.
   - Then run 30 iterations of rectangle-repulsion relaxation (minimum gap 40 px between cluster boxes), with a spring toward the cluster's target angle.
   - Cross-cluster links draw as before (the constellation lines). Their cost is minimised by an optional swap pass over cluster order inside the sector.
5. **Boundary techs** (prereqs from two pools) keep the owner's rule: they sit on the sector boundary. They are placed after the clusters, at the mean of their parents, then nudged out of overlaps.
6. **Hidden or secret nodes** have an `anchor` (the constellation they belong to). They take their cluster slot, so a revealed secret never lands on ring 1.

**Target numbers:**

| | Now | v2 target |
|---|---|---|
| Visible nodes at start | 151 | ~151 general + 7–8 own-civ + ~6 mystery |
| Canvas at zoom 1 | 5175² (26.8 Mpx²) | **≈ 2300 × 2100** (≈ 4.8 Mpx²), 5.5× less area |
| Node fill | 9.3% | **40–50%** |
| Mean neighbour distance | 473 px of arc | **≤ 130 px** |
| Fit-all zoom (1600 × 900 viewport minus a 400 px panel) | 0.23, below MinZoom | ≈ **0.45**. Set MinZoom 0.35 |

**Zoom and pan:**
- Wheel zoom eases about the cursor (exists).
- **Semantic zoom:** below 0.6, node labels fade and **cluster titles** fade in (16 pt, pool-coloured, with "7/12 researched"). Below 0.45, link streaks are hidden and only straight lines remain (cheaper too).
- `F` / Home = fit all.
- Double-click empty space inside a cluster = zoom to that cluster (0.95).
- **Minimap**, 180 × 160, bottom-left of the tree:
  - cluster boxes in pool colours, researched fraction as fill;
  - a viewport rectangle; click or drag to pan;
  - a dot for each available tech (pulses), and the plan path from the Research Plan as a thin dashed line.

### 2.2 Node states and the "why" panel

Six visible states plus two secret states. Every state is distinguishable by **two channels** (shape or border *and* saturation or brightness), never by hue alone:

| State | Frame | Icon | Glow / motion | Corner mark | Name |
|---|---|---|---|---|---|
| **Researched** | Solid filled disc in pool colour (35%) + pool ring 100% | Full colour | Soft still glow | **Check mark** (bottom-right, green) | White, regular |
| **Available** (affordable, all requirements met) | Bright ring, 2 px thicker | Full colour | **Pulse** + slow rotating dashed outer ring | — | White, bold |
| **Waiting for points** (requirements met, can't afford yet) | Pool ring 60% | Full colour at 85% | none | Small pool-coloured **coin** showing time to afford ("~6 d") | Light grey |
| **Queued / Planned / Researching** | As now (blue ring, numbered badge, progress), plus the Research Plan's plan badge | Full | As now | Number | As now |
| **Locked: prereqs missing** | Hexagon outline at 45% | **Desaturated** 40% | none | — | Grey |
| **Blocked: other requirement** (species, ore, Empire level, capacity, building, exclusive) | Hexagon outline, **red-amber** at 60% | Desaturated 40% | none | **Padlock** (amber) | Grey |
| **Mystery (secret, unrevealed)** | Dashed hexagon, violet at 40% | **"?" glyph** (TechIcons `Question`) on a dark plate | Faint shimmer (UV scroll) | — | "Unknown" (italic) |
| **Secret, revealed** | As its real state, plus a thin **gold outer ring** | Real icon | One-time reveal burst | Small sigil (top-left) | Real name |

Links:
- Researched-to-researched: solid in pool colour.
- Frontier: flowing (as now).
- Into a locked node: dotted grey.
- **Into a mystery node: no line at all**, so the node gives away nothing about its prereqs.

**Click a locked or blocked node:** the side panel shows a **"Why can't I research this?"** block at the top of the detail card, with one row per unmet requirement, in this order:
1. **Missing prerequisites.** Each one is a chip (icon, name, state). **Clicking a chip pans and zooms the tree to that node and flashes it.** Shift-click = "Plan path" (the Research Plan feature). A hidden prereq is shown as "an undiscovered technology" and is not clickable.
2. **Wrong species**: "Pyrothian technology. Your people are Terrans." This only shows when the player opts in to the "Other civilisations" filter, because other species' techs are hidden by default.
3. **Needs a discovery** (mystery node): only the lore hint, never the trigger or the reward (§2.3).
4. **Needs a building / resource / ore**:
   - "Requires a Magma Forge on any of your worlds" (new `reqBuilding`);
   - "Requires Neutronium discovered". If `!OreGenerator.Enabled` the gate is skipped (§1.2), so this never shows an impossible goal.
5. **Empire Tech level** N (have M), with a link to the Empire Tech card.
6. **Research capacity**: needs N, your labs total M. Links to the Build tray's Research category.
7. **Mutually exclusive**: "You follow War and Science doctrines (2 of 2 slots). Abandoning a doctrine is not possible." Each excluding tech is listed as a clickable chip.
8. **Cost**: have / need, plus time to afford at current income.

### 2.3 Secret techs

**Data:** a new `Tech.secret` with `hiddenMode`. These extend the existing `hidden` / `revealWhen` / `revealHint`; they don't replace them.

```csharp
public enum SecretMode { None, Hidden, Mystery }
public SecretMode hiddenMode;   // None = ordinary tech (hidden still works as today)
public string mysteryHint;      // the vague lore line a Mystery node shows ("Something ancient lies dormant…")
public string discoveryKey;     // the event key that reveals it (TechDiscovery below), e.g. "derelict:BlackHole"
public string anchor;           // constellation (and optional neighbour id) its slot sits beside
```

**Owner rule:** secret techs show "?" or appear only once discovered in their intended way. So:
- **Hidden** techs do not exist in the tree, the search, the filters, the minimap, tooltips, "Leads to" lists, or prerequisite lists until revealed.
- **Mystery** techs show a dim "?" node in their constellation slot:
  - Hover: only `mysteryHint`.
  - Click: the side panel shows the "?" emblem, the hint, and "Discovered in the field, not in the laboratory." Never the trigger, cost, effects or prereqs.
  - Not queueable or plannable. The Research Plan must refuse them, and "Plan path" must skip them.
- **On discovery:** `TechManager.Reveal(t, because)` (exists). Then:
  - a notification names the discovery, e.g. "Studying the black-hole derelict revealed **Event Horizon Mechanics**";
  - if the window is open, a reveal animation plays: the "?" plate cracks into 6 shards (0.5 s), the real icon scales from 0.6 to 1.15 to 1, and there is a gold ring burst. A Hidden node fades in over 0.6 s with the same burst. A reveal while the window was shut plays on next open, once;
  - after that, the node shows its normal state (Available, or Blocked with reasons).
- **No leaks:**
  - `PrereqNames`, `LiveHoverTip`, the "Leads to" list, the search index, the filter counts, the minimap and the Sandbox AI view all go through `TechManager.IsVisible`.
  - Mystery nodes count as "?" in cluster totals ("7/12 + ?").
- **Rivals:**
  - `FactionResearch.Choose` already skips `t.hidden` and schematic techs. Extend it to skip `hiddenMode != None` and techs of other species.
  - The revealed set is player-only (`TechManager.revealed`), so rivals neither see nor get the player's secrets.
  - Rivals may get *their own* secret equivalents later via a per-faction revealed set. Out of scope here.

**Hook plumbing:** one small new static class, `Systems/TechDiscovery.cs`:

```csharp
public static class TechDiscovery {
    // Called from the discovery sites below with a key; reveals every secret whose discoveryKey matches,
    // optionally with starting insight. Counts are kept (saved) for keys that need N occurrences.
    public static void Fire(string key, string because, float insight = 0f);
    public static int Count(string key);
}
```

Each call site is one line, added after the existing reward code. Keys are strings, so new secrets need no new hook. Save `TechDiscovery` counts in `CoreSystemsDTO` (list of key/count pairs).

**Lore.** The galaxy is a graveyard of earlier spacefaring peoples. The code already names them; v2 gives each a speciality that matches one of today's species, so a ruin can whisper to the right people.

| Precursor | Lore | Speciality / matching species |
|---|---|---|
| **The Vael** | The last and greatest. Left ten fragments and an "invitation" (AncientClues). | Everything; FTL and the "Threshold" |
| **The First Builders** | The oldest. Their tools still work. | Construction, worldshaping (Terrans) |
| **The Sunken Choir** | An ocean people who sang to navigate. | Sonar, tides (Aquarii) |
| **The Ashen Court** | A furnace aristocracy. | Magma metallurgy (Pyrothians) |
| **The Pale Synod** | Cold archivists who slept for millennia. | Memory, cryogenics (Cryithn) |
| **The Lattice Kings** | Crystal minds. | Computation (research capacity) |
| **The Umbral Dynasty** | Hid from something. | Stealth |
| **The Iron Prophets** | Machine cultists. | Automata (build power) |

Minimal data hook: add `int civ = -1` to `PointOfInterest`, set by `POIGenerator` when it picks from `AncientNames`. For old saves, parse it from `poi.title` ("Ruins of X") on load.

**The secret techs (18).** Cost and pool are listed; "Insight" = study already credited on reveal (`AddInsight`).

| # | Id | Name | Mode / anchor | Reveal hook (key) | Mystery hint | Effect (existing hooks unless noted) |
|---|---|---|---|---|---|---|
| 1 | SEC_VAEL_GLASS | Vael Glass Optics | Mystery / Sensors | `AncientClues.RevealIndex`, first fragment (`vael:fragment`, count ≥ 1) | "A shard of something that was not glass." | Physics 220. sensorRange +0.10. Block `sensor_vael` (sensor 60, anomaly +0.05) |
| 2 | SEC_THRESHOLD | The Threshold Engine | Mystery / FTL | Fragment index 6 "The Threshold" (`vael:6`) | "A door described as if it were a road." | Physics 420. rangeMult +0.20. **New hook:** `TechEffects.FtlChargeCut` 0.15, read in `FtlRules` charge time |
| 3 | SEC_VAEL_HEART | Heart of the Vael | Hidden / Ancients | 5 fragments found (`vael:fragment` ≥ 5) | — | Physics 480. Block `pwr_vael_heart` (power −30, supply 0, unique per design). Coordinate with ship-building-v2's EX_VAEL: this is the no-material version, weaker |
| 4 | SEC_HORIZON | Event Horizon Mechanics | Mystery / Propulsion | `StudyDerelict`, `d.orbit == BlackHole` (`derelict:BlackHole`) | "Light bends near the old wreck. So does time." | Physics 360. +50% insight into PH_THR_GRAV. sensorRange +0.10 |
| 5 | SEC_CORONA | Corona Shielding | Mystery / Defense | `StudyDerelict`, StarHugging (`derelict:StarHugging`) | "It survived the star. How?" | Physics 300. Block `shield_corona` (shield 60, regen 4, power 4) |
| 6 | SEC_SILENCE | Silent Running | Mystery / Sensors | `StudyDerelict`, DeadSpace (`derelict:DeadSpace`) | "No one saw it die out here." | Physics 280. +50% insight into HID_STEALTH. Phase Cloak stealth +0.25 (needs the stealth wiring, §1.2) |
| 7 | SEC_LONGDARK | Long Dark Navigation | Hidden / Exploration | `StudyDerelict`, FarOut (`derelict:FarOut`) | — | Physics 200. rangeMult +0.15, surveySpeed +0.10 |
| 8 | SEC_CHOIR | Songs of the Sunken Choir | Mystery / Sensors | `ResearchTaskManager.Complete`, ruins of the Sunken Choir (`ruins:3`) | "The ruins hum when the tide is in." | Society 240. surveySpeed +0.15. Aquarii: also +25% Tidal Generator (`buildingBoost`, §2.4) |
| 9 | SEC_ASHEN | Furnaces of the Ashen Court | Mystery / Industry | Ruins of the Ashen Court (`ruins:7`) | "The slag here is warmer than it should be." | Engineering 260. oreYield +0.10, buildCostCut +0.04. Pyrothians: Magma Forge +25% |
| 10 | SEC_SYNOD | Pale Synod Cryostasis | Mystery / Science | Ruins of the Pale Synod (`ruins:9`) | "Someone left the lights on. Ten thousand years ago." | Society 260. researchCap +1. Cryithn: Deep Archive +25% |
| 11 | SEC_LATTICE | Lattice Kings' Geometry | Hidden / Science | Ruins of the Lattice Kings (`ruins:8`) **and** HID_CRYSTAL researched | — | Physics 340. researchRate +0.08. Crystalline Armor +15% armour (new upgrade, §2.8) |
| 12 | SEC_IRON | Iron Prophets' Automata | Mystery / Industry | Ruins of the Iron Prophets (`ruins:4`) | "The statues are all facing the same way." | Engineering 300. shipyardPower +1 |
| 13 | SEC_BUILDERS | First Builders' Toolkit | Mystery / Terraforming | Ruins of the First Builders, 2 sites (`ruins:6` ≥ 2) | "The tools fit no hand you know." | Society 380. terraCeiling +8, terraSpeed +0.20. Terrans: Arcology +25% |
| 14 | SEC_MONOLITH | Monolith Resonance | Mystery / Science | Mystery POI kind "Monolith" completed (`poi:Monolith`) | "It is perfectly smooth, and it is listening." | Physics 260. researchRate +0.06, anomaly chance +0.05 (Survey Scopes) |
| 15 | SEC_SIGNAL | The Signal | Mystery / Sensors | Mystery POI kind "Signal" (`poi:Signal`) | "A repeating pattern. It is counting down." | Physics 300. sensorRange +0.15. **New:** reveals the hidden "Undiscovered" worlds within 2 systems of each owned system (`Visibility` HideReason.Undiscovered; `GalaxyGenerator.SeedUndiscoveredWorlds` already hides them and nothing reveals them) |
| 16 | SEC_BLOOM | Bloom Biology | Mystery / Expansion | Mystery POI kind "Bloom" (`poi:Bloom`) | "Something is growing on the rocks." | Society 240. +50% insight into HID_LIVING. **New hook:** `TechEffects.PopGrowthMult` +0.10 |
| 17 | SEC_COMET | Cometary Chemistry | Hidden / Terraforming | `CometManager.Study`, payload Technology (`comet:Technology`) | — | Society 200. +50% insight into X7. terraSpeed +0.10 |
| 18 | SEC_QUAKE | Seismic Forecasting | Hidden / Cities | `EarthquakeManager.Strike` on a player world, Major (`quake:Major`) | — | Society 160. **New hook:** `TechEffects.QuakeDamageCut` 0.5, read in `Strike` |

The existing hidden techs fold into the same scheme. Their ids stay; they are not discoveries in the field, so they become "insight" mysteries:

| Id | v2 mode / anchor | Reveal | Hint |
|---|---|---|---|
| HID_CRYSTAL | Mystery / Defense | **Re-keyed:** POI kind "Unidentified Ore" completed (`poi:Unidentified Ore`), or Xenocryst discovered once ores return | "Ore that grows back." |
| HID_LIVING | Mystery / Defense | As now (X14 + EN_ARMOR3), or SEC_BLOOM insight | "Your ecologists keep visiting the armourers." |
| HID_LUMEN | Mystery / Energy | As now (4 of 5 shield and energy techs) | "Light that refuses to leave the hull." |
| HID_MONOLITH | Hidden / Defense | As now (own a Dreadnought) | — |
| HID_STEALTH | Mystery / Sensors | As now (PH_SENS4), or SEC_SILENCE insight | "If they can be seen, they can be unseen." |
| HID_ZPELINK | Hidden / Power | As now (PH_PWR_ZPE) | — |
| HID_ALIEN | Mystery / Weapons | As now (debris from an alien wreck) | "Their guns are not like ours." |

Plus two new keys for the remaining hooks:
- **First contact** (minimal new hook). In `Visibility`, the first time a rival faction's unit or world is visible to the player, call `FirstContact.Met(f)`: a saved `HashSet<int>`, a "First contact: The Concord" notification, and `TechDiscovery.Fire("contact:species:"+idx)`.
  - The key gives **+25% insight into one civ tech of that rival's species** (§2.4, "Xeno-cultural study"). It is the only way to see another species' tech, and it stays Blocked ("Your people are Terrans") unless an XENO_ tech opens it.
  - **Deferred.** It adds a cross-species gate; ship it only after the civ techs are in.
- **Re-survey finds:** `AnomalyResurvey.AddFind` fires `resurvey:find`. Three finds reveal **SEC_BURIED "Buried Architecture"** (Hidden, Industry, Engineering 220, buildTimeCut +0.05).

### Secret techs v2: discovery

*(2026-12-10, phase A5. Supersedes the "Reveal" column of the §2.3 table where they differ: a secret is no longer one event, it is a short investigation. Code: `Systems/TechContentSecrets.cs` (the routes), `Systems/TechDiscovery.cs` (the state), `UI/ResearchWindowSecrets.cs` (the "?" nodes and Dev view).)*

The owner asked for secrets that show up as question marks or only once found "in the unique way they are meant to be discovered", with clues that hint at what the tech does and what it needs. So each secret is **discovered in stages**, and every stage tells you a little more.

**Stages** (per faction, saved, never go backwards):

| Stage | Reached at | The player sees |
|---|---|---|
| Unknown | 0 points | Nothing. |
| Rumour | 1 point | A violet "?" node (Mystery mode only), named "Unknown", with a cryptic line ("The ruins hum when the tide is in.") and a lead pointing at the next clue. |
| Fragment | `fragmentAt` points | The "?" gains a badge showing the real tech's glyph, the node is named "Unknown survey technology", and the card says what kind of tech it is and **one** thing it still needs. |
| Understood | `understoodAt` points **and** every step met | The real node. A **Research** secret is revealed and researched normally (its prerequisites are ordinary techs, so it hangs off the normal tree). An **Instant** secret is granted on the spot: it is standalone, and the discovery was the research. |

Hidden-mode secrets skip the "?" entirely. Nothing shows and nothing is announced until they are understood, and then they arrive as a surprise ("Secret technology mastered").

**Clues and steps.**
- A clue is an event key with points and a maximum number of hits. Some keys are fired by the game: `ruins:synod`, `derelict:BlackHole`, `deep:IcePlanet`, `kill:species:3`, `quake:Major`, `comet:Technology`, `poi:Monolith`. Others are polled states: `tech:PH_SENS3`, `species:3`, `contact:1`, `colony:VolcanicPlanet`, `building:MagmaForge`, `stage:SEC_VAEL_GLASS:3`.
- A step is "any one of these clues, completed". Points get a secret to Fragment; steps are the specific deeds it insists on. That is how a route becomes a chain ("find the Vael voice, *and* understand the glass, *and* stand at a door").
- Every clue has its own journal line when it lands, plus a hint shown before it lands. A secret's card keeps the journal ("Clues found: …") and up to three leads.

**Two kinds.**
- *Prerequisite secrets* (Research): understood in the field, then researched in the lab once their ordinary prerequisites are done. Examples: SEC_SYNOD after SO_INSTITUTE, SEC_THRESHOLD after PH_FTL_JUMP.
- *Standalone secrets* (Instant): SEC_VAEL_HEART, SEC_LONGDARK, SEC_MONOLITH, SEC_COMET, SEC_QUAKE, SEC_BURIED. These have no prerequisites and unlock the moment they are understood.

**Making the routes distinct.** No two secrets ask for the same thing:
- **Chains:** Vael Glass, then the Threshold Engine, then the Heart of the Vael. Bloom Biology feeds Living Armor, and Silent Running feeds Phase Cloaking.
- **Places:**
  - The black-hole derelict or any black-hole system (Event Horizon).
  - The star-hugging derelict (Corona) and the dead-space derelict (Silence).
  - Lonely asteroids (Long Dark), ocean worlds (Choir) and frozen worlds (Synod).
- **Combinations of systems:**
  - Earthquakes plus a Magma Forge (Ashen Court).
  - Terraforming plus ruins (First Builders).
  - A Signal or Probe POI plus first contact (The Signal).
- **Combat and wrecks:**
  - Destroying ancient hulls (Silence, Iron Prophets).
  - Studying battle debris (Iron Prophets, Alien Weaponry).
  - Destroying Cryithn ships (Synod).
  - Salvage from any rival who knows a secret.

**Race interactions.**
- Most ruin and anomaly secrets have a *native* species, the people most like the vanished civilisation:
  - Aquarii: the Sunken Choir and comets.
  - Pyrothians: the Ashen Court, corona and quakes.
  - Cryithn: the Pale Synod, Vael Glass and buried architecture.
  - Sylvans: the Bloom.
  - Terrans: the First Builders.
- The native species:
  - earns **double points** from every clue;
  - gets its own Rumour line ("…in a key your own people still sing to their young");
  - usually has a `species:N` shortcut through one step.
- Civ techs from TechContentSpecies (CR_LENS, AQ_SONAR, PY_FORGE, TR_ARCO …) are extra clues, never the only route.
- **Pale Synod Cryostasis** is the showcase:
  - A Cryithn understands it from one Synod ruin (or three frozen-world deep surveys) plus who they are.
  - Every other race needs the ruin, **three** frozen-world deep surveys, *and* something learned from the Cryithn themselves: meet them, destroy two of their ships, or recover two schematics.
- Rivals study the secrets of their own people slowly (every 20 game days, a 12% chance of +1 point). When they understand one, they are granted it once they hold its prerequisites.
- After that the player can pick it up second-hand:
  - `rival:<id>`: a rumour, once you have met that people.
  - `salvage:<id>`: wreckage of their ships carries a working piece.

**Constraints kept.**
- Ores are off, so no route needs an ore. Every step has a landable key for every species without rival help (the audit checks this).
- Effects are modest, real `Tech` fields read by existing systems:
  - `ftlChargeCut` (FtlRules)
  - `quakeDamageCut` (EarthquakeManager)
  - `buildingBoost`, `popGrowth`, `waterNeedCut`
  - sensors, range, survey, build cuts
- Ids and clue keys are saved, so they are append-only. The save stores hits by clue **key**, so adding clues later never shifts a count.
- The seven older HID techs join the same stages. Their old reveal rules still work: the `revealed:<id>` clue follows `TechManager.IsRevealed`. They gain rumours and, where the doc asked, a field route:
  - HID_CRYSTAL: an Unidentified Ore anomaly.
  - HID_LIVING: Bloom Biology.
  - HID_STEALTH: Silent Running.

**No leaks.**
- A "?" never shows its name, effect or prerequisites: it draws no links, its tooltip is the rumour and leads only, and it cannot be queued or planned.
- A tech whose prerequisite is unrevealed still says "an undiscovered technology".

**Dev Mode** (top-right of the research tree, view only; your species never changes):
- **Tree as: <race>** cycles the five species' civ techs onto the tree, following the ship designer's "Design as". Dev Mode already lets you queue anything on the tree, so researching one there is a dev-only grant to your own empire.
- **Secrets: shown in full / as discovered.** "Shown" (the default, and the old Dev behaviour) puts every secret on the tree. Its card then shows the whole route (every clue key, its points and hits, every step) and a **Dev: advance discovery one stage** button. "As discovered" shows exactly what a player would see.

### 2.4 Civ-specific techs

**Data:** `Tech.species` (int, −1 = everyone, else the SpeciesDatabase index). Gates:
- `TechManager.IsVisible`: other species' techs are invisible to the player (unless the "Other civilisations" filter is on, where they show as Blocked).
- `CanQueue` / `RequirementsMet`: blocked unless `species == SpeciesManager.CurrentIndex`.
- `FactionResearch.Choose`: a rival only considers `species == FactionAI.SpeciesOf(f)` index.

They live in a new `Systems/TechContentSpecies.cs` (one `AddTo(all)` call from `TechContent.AddTo`), so they don't collide with TechContent.cs edits. Ids are prefixed per species (TR_, AQ_, PY_, CR_, SY_). They are drawn in the **"Species" constellation**, a cluster in the sector of each tech's own pool, tinted with the species colour (`Species.color`) for the frame's inner ring.

New small hooks (all on `Tech`, folded in `Recompute`, read in one place each):

| Field | TechEffects | Read in | Notes |
|---|---|---|---|
| `int species` | — | IsVisible, CanQueue, FactionResearch | gate |
| `(SurfaceBuildingType type, float mult) buildingBoost` | `BuildingTechMult(type)` | Building output (`SurfaceOutput` / `TickOutput`), one multiply | ×output (energy, metal, research, growth, storage) of that type |
| `float popGrowth` | `PopGrowthMult` | `Population` / `CityGrowth` growth step | |
| `(CelestialBodyType type, float add) affinity` | `AffinityBonus(type)` | `Habitability.Rate` (player species only) | +ceiling for a world type |
| `float waterNeedCut` | `WaterNeedCut` | `WaterSupply` (waterNeed × (1 − cut)) | Terrans only drink today |
| `string reqBuilding` | — | CanQueue / why panel | "needs a X on any world" |

Each species gets 7–8 techs across tiers. Every one either unlocks a block or building, or uses an existing or listed hook. None duplicates a general tech.

**Terrans (0): Intelligence, Sol, water-drinkers, Arcology.** Icon theme: Sol glyph or Laurel badge.

| Id | Name | Pool / T / cost | Prereqs | Effect | Icon keyword |
|---|---|---|---|---|---|
| TR_MODULAR | Modular Plating | Eng / 1 / 70 | EN_ARMOR1 | Block `arm_tr_modular` (armour 9, HP 24, 1.1/1.1/1.1, repairs +50% faster in `ShipRepair`) | "plating" → Armor + Sol badge |
| TR_RECLAIM | Water Reclamation | Soc / 1 / 60 | SO_STORAGE | waterNeedCut 0.30 | "reclamation" → Droplet |
| TR_DOMES | Pressure Domes | Soc / 2 / 160 | X1 | affinity Barren +0.10, Moon +0.10 (Terrans' weakest) | "dome" → Shell |
| TR_COILGUN | Coilgun Batteries | Eng / 2 / 200 | EN_RAILGUN | Block `rail_tr_coil` (dmg 18, rate 3, acc 0.78, tracking 0.18, range 50; a normal-arc railgun) | "coilgun" → Kinetic |
| TR_METHOD | Scientific Method | Phy / 2 / 220 | S2 | researchRate +0.08; Survey Scopes anomaly +0.03 | "method" → Flask |
| TR_ARCO | Vertical Cities | Soc / 2 / 220 | SO_CITYCENTER | buildingBoost Arcology ×1.35; +1 Arcology housing tier (text) | "cities" → City |
| TR_COMMAND | Integrated Command | Eng / 3 / 320 | EN_FLEET2 | fleetLogistics +1; block `command_tr_cic` (control 2, command 2, tracking 0.05 summed per §1.2 fix) | "command" → Fleet |
| TR_DIRECTORATE | United Directorate | Soc / 3 / 340 | SO_ADMIN | capitalRange +1 (existing field), shareBonus +0.05 | "directorate" → Civic |

**Aquarii (1): Fertility, aquatic, Tidal Generator, Spawning Reef.** Glyph: Wave.

| Id | Name | Pool / T / cost | Prereqs | Effect | Icon |
|---|---|---|---|---|---|
| AQ_KELP | Kelp Cultivation | Soc / 1 / 60 | AG_IRRIGATION | buildingBoost Farmland ×1.15 (on water tiles it is kelp already) | "kelp" → Leaf + Wave |
| AQ_SONAR | Echo-Location Arrays | Phy / 1 / 90 | PH_SENS1 | Block `sensor_aq_sonar` (sensor 40, survey 0.10); sensorRange +0.05 | "sonar" → Sensor |
| AQ_HYDRAULICS | Bio-Hydraulic Armour | Eng / 1 / 80 | EN_ARMOR1 | Block `arm_aq_hydraulic` (armour 8, HP 26, vsK 1.35, vsX 1.1; self-seals 1%/day in `ShipRepair`) | "hydraulic" → Armor + Wave |
| AQ_TIDES | Tidal Harmonics | Phy / 2 / 160 | PH_GRIDDIST | buildingBoost TidalGenerator ×1.30 | "tidal" → Wave |
| AQ_BROOD | Brood Currents | Soc / 2 / 180 | AQ_KELP | buildingBoost SpawningReef ×1.25; popGrowth +0.05 | "brood" → Helix |
| AQ_FILM | Water-Film Shields | Phy / 2 / 200 | PH_SHIELD1 | Block `shield_aq_film` (shield 45, regen 5, power 3) | "shield" → Shield |
| AQ_PELAGIC | Pelagic Colonisation | Soc / 2 / 220 | X1 | affinity Ice +0.10, Ocean +0.05; terraSpeed +0.10 | "pelagic" → Droplet |
| AQ_LEVIATHAN | Leviathan Broods | Eng / 3 / 380 | EN_HANGAR | Block `hangar_aq_brood` (hangar 1.3; squadrons re-grow 2× faster) | "hangar" → Hangar |

**Pyrothians (2): Durability, furnace worlds, Magma Forge, Resonance Spire.** Glyph: Magma.

| Id | Name | Pool / T / cost | Prereqs | Effect | Icon |
|---|---|---|---|---|---|
| PY_VENT | Vent Mining | Eng / 1 / 70 | EN_GEOTHERMAL | buildingBoost GeothermalPlant ×1.20; oreYield +0.05 | "vent" → Flame |
| PY_SLAG | Slag Plating | Eng / 1 / 70 | EN_ARMOR1 | Block `arm_py_slag` (armour 12, HP 26, vsE 1.3, mass ×1.3) | "slag" → Armor + Magma |
| PY_FORGE | Deep Forge Rites | Eng / 2 / 170 | I2 | buildingBoost MagmaForge ×1.30 | "forge" → Dock → **override Magma** |
| PY_HARMONICS | Harmonic Lattices | Phy / 2 / 180 | S2 | buildingBoost ResonanceSpire ×1.30 | "harmonic" → Crystal |
| PY_MAGMA | Magma Reactors | Phy / 2 / 200 | PH_PWR_FISSION, EN_GEOTHERMAL | Block `pwr_py_magma` (power −16, supply 0.05; fusion-class output, cheaper fuel) | "reactor" → Reactor + Magma |
| PY_PRESSURE | Crushing-Air Habitats | Soc / 2 / 200 | X2 | affinity Rocky +0.10, Barren +0.10 | "habitat" → Planet |
| PY_RESONANCE | Resonance Cannon | Phy / 3 / 320 | PH_ION, PY_HARMONICS | Block `py_resonance` (energy; dmg 22, rate 1.5, acc 0.9, range 45; vsShields 1.5 once read) | "cannon" → Beam + Crystal |
| PY_CARAPACE | Thermal Carapace | Eng / 3 / 340 | PY_SLAG, EN_ARMOR3 | Block `arm_py_carapace` (armour 16, HP 36, vsE 1.8) | "carapace" → Armor |

**Cryithn (3): Longevity, cold, burrowers, Deep Archive, Cryo Vault.** Glyph: Snowflake.

| Id | Name | Pool / T / cost | Prereqs | Effect | Icon |
|---|---|---|---|---|---|
| CR_VAULT | Deep Cold Storage | Soc / 1 / 60 | SO_STORAGE | buildingBoost CryoVault ×1.25 (storage) | "storage" → Crate + Snowflake |
| CR_LENS | Crystal Lenses | Phy / 1 / 90 | PH_SENS1 | Block `sensor_cr_lens` (sensor 45, accuracy +0.02 to the ship's energy weapons) | "lens" → Sensor + Crystal |
| CR_BURROW | Burrow Cities | Soc / 2 / 170 | SO_CIVIC1 | affinity Barren +0.10, Moon +0.10, Asteroid +0.10 | "burrow" → Strata |
| CR_MEMORY | Ancestral Memory | Soc / 2 / 200 | SO_INSTITUTE | buildingBoost DeepArchive ×1.30 | "memory" → Civic + Snowflake |
| CR_ICELASER | Cryo-Focused Lasers | Phy / 2 / 200 | PH_LASER | Block `laser_cr_ice` (dmg 9, rate 4, acc 0.98, range 45, power 3) | "laser" → Beam |
| CR_LONGCOUNT | The Long Count | Soc / 3 / 300 | S5 | researchCap +1 (longevity: long projects) | "count" → Chip |
| CR_ELDERS | Elder Lore | Phy / 2 / 180 | S3 | Ruins give +1 schematic chance (20%) in `ResearchTaskManager.Complete`; reveals the *mystery hints* of all SEC_ ruin techs as map markers | "lore" → Rune |
| CR_SUPERCOOL | Superconducting Cores | Phy / 3 / 340 | PH_PWR_FUSION | Block `pwr_cr_supercool` (power −20, supply 0.05; no heat once heat exists) | "superconduct" → Reactor + Snowflake |

**Sylvans (4): Adaptability, photosynthetic, Sun Grove, Mother Tree.** Glyph: Tree.

| Id | Name | Pool / T / cost | Prereqs | Effect | Icon |
|---|---|---|---|---|---|
| SY_CANOPY | Canopy Engineering | Soc / 1 / 70 | AG_IRRIGATION | buildingBoost SunGrove ×1.25 | "canopy" → Tree |
| SY_SAIL | Photon Sails | Phy / 1 / 90 | PH_THR_CHEM | Block `thr_sy_sail` (thrust 2.8, evasion 0.05, supply 0, power 0) | "sail" → Thruster + Sun |
| SY_ROOTS | Root Networks | Soc / 2 / 180 | SO_LOGI1 | shareBonus +0.05; buildingBoost MotherTree ×1.20 | "root" → Network + Tree |
| SY_BARK | Grown Hulls | Eng / 2 / 200 | EN_HULL2 | Block `arm_sy_bark` (armour 9, HP 30, regenerates 2%/day like Living Armor, weaker) | "grown hull" → **override Tree** |
| SY_SEEDPOD | Seed-Pod Launchers | Eng / 2 / 180 | EN_MISSILE | Block `sy_seedpod` (explosive; dmg 10, rate 3, tracking 0.75, range 55; cheap, no power) | "seed" → Missile + Leaf |
| SY_SPORES | Spore Colonies | Soc / 2 / 220 | X1 | affinity Ice +0.10 (they wither in the dark), terraSpeed +0.15 | "spore" → Leaf |
| SY_GAIA | Gaian Accord | Soc / 3 / 400 | X14 | terraCeiling +10, terraSpeed +0.20, popGrowth +0.05 | "gaian" → Planet + Tree |

That is 39 civ techs. Each player sees only their own 7–8; the visible tree grows by about 5%.

**Building gates** (save-safe: the gate applies to building, not running). Keep the current building techs. Optionally move the three un-gated species buildings onto their civ techs:
- TidalGenerator → AQ_TIDES
- SpawningReef → AQ_BROOD
- SunGrove → SY_CANOPY

Or leave them free and let the techs boost them; this is the recommended option, because it removes nothing a player had.

### 2.5 Fleshing out the general tree

Gaps per constellation, with the new general techs (all ordinary, every pool):

| Constellation | New tech (id, name, pool / T / cost, prereqs) | Effect |
|---|---|---|
| Weapons (Kinetic) | EN_GAUSS Gauss Accelerators (E / 3 / 320, EN_RAILGUN + PH_PWR_FUSION) | Block `gauss` (T3 kinetic, §2.8) |
| Weapons (Kinetic) | EN_KINETIC3 Depleted-Core Rounds (E / 3 / 280, EN_KINETIC2) | Kinetic +15% (FamilyTechMult); visual tell |
| Energy | PH_LASER3 X-Ray Lasers (P / 3 / 300, PH_LASER2 + PH_PWR_AM) | Energy +15%; visual tell |
| Energy | PH_PLASMA Plasma Cannons (P / 3 / 360, PH_ION + PH_PWR_AM) | Block `plasma_cannon` |
| Explosive | EN_SWARM Swarm Missiles (E / 3 / 300, EN_TORPEDO) | Block `missile_swarm` |
| Explosive | W5 Antimatter Warheads (reworked, §1.2) | +20% explosive; block `torpedo_am` |
| Hangar | EN_HANGAR2 Flight-Deck Automation (E / 3 / 340, EN_HANGAR + EN_FLEET2) | Block `hangar_heavy` (hangar 1.6) |
| Defense | EN_ARMOR_HARD1/2 Hardened Plating I–II (E / 2,3 / 180, 300) | +10% armour on all plates each; visual stripe |
| Defense | EN_ARMOR5 Adaptive Composite (E / 3 / 320, EN_ARMOR2 + EN_ARMOR3 + EN_ARMOR4) | Block `arm_adaptive` (13 / 28 / 1.2 all) |
| Defense | PH_SHIELD3 Phased Barriers (P / 3 / 340, PH_SHIELD2 + PH_PWR_AM) | Block `shield_phased` (shield 90, regen 4, power 5) |
| Defense | PH_PD2 Phased Point Defense (P / 3 / 260, PH_PD + PH_LASER2) | Block `pd_laser` (pdValue 10, power 2) |
| Power | PH_PWR_CONTAIN Containment Fields (P / 2 / 200, PH_PWR_FUSION) | Every reactor +10% output; extra containment ring (visual) |
| Sensors | PH_SENS_ARRAY Phased Sensor Arrays (P / 3 / 300, PH_SENS3) | Block `sensor_array` (sensor 110) |
| Science | E5 (existing) also unlocks `scope_drone` | Block `scope_drone` (survey 0.45, anomaly 0.08) |
| Bays | EN_DEEPCORE (existing) also unlocks `bay_core_drill` | mining 2 |
| Bays | SO_TRADE (existing) also unlocks `bay_container` | cargo 1.5 |
| Command | EN_FLEET3 (existing) also unlocks `command_nexus` | command 3, flagship only |
| Society T1 (only 7 today) | SO_CENSUS Colonial Census (S / 1 / 60, none) | Planet panel shows growth forecast; popGrowth +0.03 |
| Society T1 | SO_MEDIA Public Broadcasts (S / 1 / 70, SO_ROADS) | Satisfaction +5% (`Satisfaction`, one add) |
| Doctrine | `exclusiveGroup = "doctrine"`, cap 2 | §2.6 |

New blocks may be added to ShipComponents with their tech ids before the techs exist. `ShipComponents.Unlocked` treats an unknown id as unresearched, so the blocks stay hidden. That lets track B run in parallel (§3).

### 2.6 Merge, remove and rename, save-compatibly

Rules:
- **Never delete an id.** Add `Tech.deprecated` (bool) and `Tech.mergedInto` (id).
- Deprecated techs are never drawn, searched, queued or planned, and rivals skip them.
- `TechManager.Import` (and `GrantWithPrereqs`): if a save has a deprecated id researched, grant `mergedInto` (no refund, no notification) and **keep** the old id in the set, so any stray `Has("W1")` still holds.
- A queued deprecated project is converted to its survivor with its paid points kept, or refunded if the survivor is already researched.
- `Recompute` **skips deprecated ids**, and the survivor carries the merged effects, so nothing is counted twice.
- Prereq lists that name a deprecated id are rewritten to the survivor at `TechDatabase.Build` (one pass), so content authors can't reintroduce it.

| Deprecated | Survivor | Effects carried to the survivor |
|---|---|---|
| W1 Ballistics | EN_AUTOCANNON | — |
| W2 Armour Plating | EN_ARMOR1 | — (rewire D_WAR, W3/W4 children) |
| W3 Energy Shields | PH_SHIELD1 | — |
| W4 Point-Defence Grids | PH_PD | buildCostCut 0.06 + strike-craft hardening |
| F2 Fusion Power | PH_PWR_FUSION | buildCostCut 0.05 |
| E1 Ion Drives | PH_THR_ION | rangeMult 0.12 |
| S1 Deep Sensors | PH_SENS2 | researchRate 0.05, surveySpeed 0.15 |
| E4 Jump Drives | PH_FTL_JUMP | rangeMult 0.60 → **not** a method bonus. Move it to PH_FTLD3 (an FTL tier, applies to every method), so jump players don't get the range alone |
| E7 Wormhole Cartography | PH_FTL_WORM | rangeMult 0.80 → move to PH_FTLD5 |
| PH_DEEPARRAY Deep Space Array (2026-12-18) | PH_SENS_ARRAY Phased Sensor Arrays | — (the survivor unlocks the Deep Space Array building; cost 300 → 360). See §2.10 |
| SO_CARGOBAY Freight Haulage | EN_CARGOBAY | — (EN_CARGOBAY keeps its Engineering pool; Society players lose a cheap duplicate) |

Then retire `TechContent.Twins` (keep the array for `Has` back-compat until a save version bump). The cost inversions (S1, E1) disappear with the merge.

Renames (ids kept): E2 → "Stellar Cartography"; E3 → "Long-Haul Drive Theory"; I3 "Modular Shipyards" stays. FTL tiers drop the "(FTL II)" suffix from names and show the tier as a badge (the icon's `LevelOf` already reads Roman suffixes, so set `Tech.level` explicitly).

Doctrines:
- `exclusiveGroup = "doctrine"` with `ExclusiveCap("doctrine") = 2` on D_WAR, D_SCI, D_EXP, D_TER and D_PROS. Their second tiers inherit (they need their own first tier).
- Saves with more than 2 keep them (grandfathered); the panel says "3/2 (founded before the limit)".
- The why panel lists the doctrines taken. Each doctrine node shows "Doctrine 1/2" in its tooltip.

Ore gates: as §1.2. Optionally switch the 12 `reqOre` techs to the exotic-material reveals of ship-building-v2 once those land.

### 2.7 Interaction

- **Hover** (exists): chain trace and dimming. Add:
  - the "why" summary line in the tip for locked nodes;
  - Mystery tips show only the hint;
  - on cluster titles, hover highlights the whole cluster.
- **Click**: select; the detail card shows the why block first.
  - Double-click or right-click = queue or unqueue (exists).
  - **Shift-click = Plan path** (Research Plan agent's feature).
  - Ctrl-click = add to the end of the plan.
  - Alt-click a prerequisite chip = jump to it.
- **Search** (Ctrl+F or `/`): a text box over the tree. Matches name, unlock text and block names, among visible techs only. Non-matches dim to 20%; Enter cycles matches and centres each one.
- **Filter chips** (toggle row): pool (3); state (Researched / Available / Locked / Planned / Secret); constellation dropdown; "My civilisation"; "Other civilisations" (off by default; shows them Blocked); "Secrets" (revealed only). Counts never include undiscovered secrets.
- **Keyboard**:

  | Key | Action |
  |---|---|
  | Esc | Close |
  | F / Home | Fit all |
  | + / − | Zoom |
  | Arrows / WASD | Pan |
  | Tab / Shift-Tab | Cycle available techs |
  | Enter or Q | Queue the selected tech |
  | P | Plan path to the selected tech |
  | 1 / 2 / 3 | Centre on Engineering / Society / Physics |
  | Backspace | Go back to the previous selection |

  Check `TimeControl` for conflicts: Space is likely pause, so leave it alone.
- **Animations**:
  - available pulse (exists); completion burst (exists);
  - mystery shimmer, reveal shatter (§2.3);
  - a "requirement met" ping when a node turns Locked → Available while the window is open (a small ring, 0.4 s);
  - chip-jump camera ease (0.35 s, ease-out);
  - semantic-zoom fades. Cap simultaneous effects at 6 (as now).

### 2.8 Ship blocks: tiers by tech, visuals, and race variants

**New fields:**
- `ComponentDef.mark` (1–4, the block's tier in its family).
- `ComponentDef.species` (−1 or the species index).
- `ComponentDef.upgradeFamily` (e.g. `"kinetic"`, `"plating"`): in-place upgrade techs raise the drawn tier.
- `ShipBlockStyle.tier` (**new**; do not reuse `level`, which is deck height).
- `ShipBlockStyle.civ` (0–4).

Drawn tier = `mark` + the number of researched in-place upgrades for its `upgradeFamily`, read from the **design owner's** research (player: TechManager; rival: FactionResearch), clamped to 1–5.

2D (`ShipBlockArt`):
- `TileKey` gains `tier` and `civ` bytes, both part of the cache key.
- Per-motif tier tells (below), then a race skin pass.

3D:
- `BlueprintSystem` gains `tier` and `civ`.
- `ShipModuleKit` reads them in `Guns`, `Reactors`, `Armour`, `Shields`, `Sensors` and `Thrusters`.
- Stage-5 civ decoration stays as is.

Generic tier rules (same in 2D and 3D):
- T2: second accent band.
- T3: emissive +40% and a glow halo.
- T4: extra sub-part (barrel, ring, fin).
- T5: animated emissive (2D: a 2-frame shimmer in the cached atlas; 3D: emissive pulse on the shared material).

| Family | T1 | T2 | T3 | T4 / upgrades | 2D tell per tier | 3D tell per tier |
|---|---|---|---|---|---|---|
| Kinetic | autocannon (EN_AUTOCANNON) | railgun, spinal_rail (EN_RAILGUN) | **gauss** (EN_GAUSS): dmg 20, rate 3, acc 0.8, tracking 0.2, range 50, power 4 | EN_KINETIC2 / EN_KINETIC3 (+15% each, in place) | Twin barrels; then long rails with coil bands; then triple barrels with capacitor rings; upgrades add a brass muzzle band, then a red tracer glow at the muzzle | Barrel count 2 → 2 long → 3; muzzle brake at upgrade 1, glowing muzzle at 2 |
| Energy | laser (PH_LASER) | ion (PH_ION); spinal_lance (PH_LASER2) | **plasma_cannon** (PH_PLASMA): dmg 30, rate 1.5, acc 0.9, tracking 0.4, range 40, power 8 | PH_LASER2 / PH_LASER3 / HID_LUMEN (in place) | Lens colour goes pink → white-pink (LASER2) → violet-white (LASER3); Lumen adds a gold rim | Emissive colour shift on the lens material; a second focusing ring at LASER3 |
| Explosive | missile (EN_MISSILE) | torpedo (EN_TORPEDO) | **missile_swarm** (EN_SWARM): dmg 6, rate 6, tracking 0.8, range 55; **torpedo_am** (W5): dmg 90, rate 0.4 | EN_WARHEAD2, W5 (in place) | Cells 2×2 → 3×3 lids; warhead tips go orange (WARHEAD2) → magenta (W5) | Lid count; tip emissive colour |
| Hangar | hangar (EN_HANGAR) | **hangar_heavy** (EN_HANGAR2): hangar 1.6 | — | — | One door → two doors and deck lights | Second door, runway light strip |
| Armour | composite (EN_ARMOR1) | reactive / ablative / spaced (EN_ARMOR2–4; sidegrades) | **arm_adaptive** (EN_ARMOR5) | EN_ARMOR_HARD1/2 (+10% armour each, in place); secret plates (crystal, living, monolith) | **One plating stripe per Hardened level** (the owner's example); adaptive = hex inlay | Raised rivet rows / chamfered plate edges per level; hex-inlay normal pattern |
| Shields | shield_gen (PH_SHIELD1) | shield_cap (PH_SHIELD2) | **shield_phased** (PH_SHIELD3) | — | One dome arc → two arcs → hex lattice | Dome emitter rings 1 / 2 / lattice cage |
| Reactors | fission | fusion | antimatter | ZPE, ZPE-link; PH_PWR_CONTAIN (in place) | Existing variant colours (green / amber / magenta / violet); core circle radius +1 px per mark; containment adds an outer ring | Core sphere radius ×(1 + 0.12·mark); ring count = mark; extra ring with Containment |
| Drives | chem / rocket | ntr / elec / ion | plasma / AM | gravitic | Bell count 1 → 2 → 2 with a cooling collar → gravitic disc; exhaust colour as today | Bell count and length; gravitic = ring plate, no bell |
| Sensors | sensor (PH_SENS1) | sensor_deep (PH_SENS3) | **sensor_array** (PH_SENS_ARRAY) | TechEffects.SensorTier (Sensors I–IV, in place) | Mast → dish → flat phased panel; +1 dish ring per Sensors tier | Dish radius; ring count |
| Scopes | science_lab (PH_SCIENCE) | **scope_drone** (E5) | — | — | Telescope → telescope + 2 drone pods | Pods |
| FTL | hyper / jump / warp (PH_FTL_*) | — | — | FTL II–V (in place) | Warp core: +1 ring per FTL tier; emissive brightens | Core height +0.05 per tier; ring count |
| Bays | construction / mining / factory / cargo | **bay_core_drill** (EN_DEEPCORE); **bay_container** (SO_TRADE) | — | — | Drill bit doubles; stacked containers | Drill head size; container stack |
| Control | control_room (none) | command_bridge (EN_HULL4) | command_net (EN_FLEET2) | **command_nexus** (EN_FLEET3) | Consoles 1 → 2 + gold trim → antenna → antenna + dish | Tower height, antenna count |
| PD | tracking / flak / pdc | **pd_laser** (PH_PD2) | — | — | Ball turret → lens turret | Lens instead of barrels |

**Race dependence:**

1. **Exclusive blocks** come from civ techs (§2.4):

   | Species | Exclusive blocks |
   |---|---|
   | Terrans | `arm_tr_modular`, `rail_tr_coil`, `command_tr_cic` |
   | Aquarii | `arm_aq_hydraulic`, `sensor_aq_sonar`, `shield_aq_film`, `hangar_aq_brood` |
   | Pyrothians | `arm_py_slag`, `pwr_py_magma`, `py_resonance`, `arm_py_carapace` |
   | Cryithn | `sensor_cr_lens`, `laser_cr_ice`, `pwr_cr_supercool` |
   | Sylvans | `arm_sy_bark`, `thr_sy_sail`, `sy_seedpod` |

   `ComponentDef.species` hides them from other species in the designer (`ShipComponents.Unlocked`). A rival builds its own species' blocks through `FactionResearch` (RivalFleets designs).
2. **Stat flavours on shared blocks.** One small table, `SpeciesBlockFlavour[5]`, applied in `ShipDesignStats` by the design owner's species:
   - Terran: −5% metal on every block.
   - Aquarii: shields +10% regen.
   - Pyrothian: armour +10% HP, thrusters −10% thrust.
   - Cryithn: sensors +15%, energy accuracy +2%.
   - Sylvan: thrusters −20% supply, armour −5%.

   Shown in the designer's stat breakdown as "Species: …".
3. **2D race look** (`ShipBlockArt`), a skin pass after casing, keyed by `civ`:

   | Species | Skin |
   |---|---|
   | Terran | Panel lines + rivets (current look) |
   | Aquarii | Rounded casing corners, bubble highlights, teal sheen |
   | Pyrothian | Dark casing, glowing seam cracks in the emissive colour |
   | Cryithn | Faceted bevel (two-tone diagonal highlight), violet edge glint |
   | Sylvan | Bark grain on casings, leaf-vein accent lines |

   The palette is the casing ramp tinted 25% toward `CivShipStyle.hull` / `accent`, so 2D and 3D agree.
4. **3D race look.** `CivShipStyle` already shapes the hull. Add per-civ **module recipes** in `ShipModuleKit` keyed by `st.decoration`:

   | Species | Barrels | Reactors | Armour |
   |---|---|---|---|
   | Terran | Square | Boxed | Bevelled |
   | Aquarii | Rounded, with organic sleeves | Bulb | Smooth swell |
   | Pyrothian | Jagged muzzles | Exposed lava core (emissive orange) | Slag shards |
   | Cryithn | Crystal-lens tips | Faceted prism | Prism shards |
   | Sylvan | Pod launchers | Seed-pod core | Bark ridges |

### 2.9 Propulsion and FTL research buffs (2026-12-18)

Design call: base speeds stay as they are; research gives small stacking buffs (5-10% a tech) to sublight speed and to FTL charge and travel times, only where a method has that part. Each tech's buffs show on its card and tooltip ("Effects:" line, `ResearchWindow.EffectSummary`). They apply per owner, to the player and every rival alike (`TechHooks`, rivals via `FactionResearch`).

Which FTL methods have what:

| Method | Charge | Travel | Gets |
|---|---|---|---|
| Hyperlane (Hyper Drive) | no | lane transit (`FtlRules.LaneSpeed`) | lane speed |
| Jump (Jump Drive) | yes (`FtlRules.ChargeDays`) | none: it teleports | charge only |
| Warp (Warp Coil) | yes | warp transit (`FtlRules.WarpSpeed`) | charge and warp speed |
| Wormhole (gates) | no | none: an instant step | nothing FTL-specific; its sublight approach legs get the thruster buffs |
| Fling (beacons) | no | the throw (`FtlTravel.FlingSpeed`) | fling speed |

What each tech now gives (sums are additive within a kind):

| Tech | Buff |
|---|---|
| PH_THR_ROCKET Improved Rocketry | +5% sublight speed |
| PH_THR_ELEC Electrothermal Thrusters | +5% sublight speed |
| PH_THR_NTR Nuclear Thermal Rockets | +5% sublight speed |
| PH_THR_ION Ion Thrusters | +5% sublight speed |
| PH_THR_PLASMA Plasma Thrusters | +7% sublight speed |
| PH_THR_AM Antimatter Drive | +8% sublight speed |
| PH_THR_GRAV Gravitic Drive | +10% sublight speed, +5% warp travel speed |
| PH_PWR_FUSION Fusion Reactors | -5% FTL charge time (Jump, Warp) |
| PH_PWR_CONTAIN Containment Fields | -5% FTL charge time (Jump, Warp) |
| PH_PWR_AM Antimatter Reactors | -5% FTL charge time (Jump, Warp) |
| PH_PWR_ZPE Zero Point Energy | -10% FTL charge time (Jump, Warp) |
| E2 Stellar Cartography | +5% hyperlane travel speed |
| PH_SENS3 Sensors III | +5% hyperlane travel speed |
| PH_FLING_BALLISTICS Beacon Ballistics (new; Physics, tier 3, 260 RP, after Fling Beacons; FTL constellation) | +10% fling travel speed |
| SEC_THRESHOLD The Threshold Engine (secret, unchanged) | -15% FTL charge time (Jump, Warp) |

All of it together: sublight +45%; charge -25% (-40% with the Threshold Engine; research cuts are capped at -75%); lanes +10%; warp +5% travel; fling +10%.

These stack on top of the FTL tiers (PH_FTLD2..5, `DesignBalance.ftlChargeMult` / `ftlSpeedMult`), which still give their larger per-tier steps to every method; those were not changed.

Code:
- Fields: `Tech.sublightSpeed`, `laneSpeed`, `warpSpeed`, `flingSpeed`, and the existing `ftlChargeCut` (now per owner). Set with `TechContent.Move(...)`.
- Summed per owner in `TechHooks.Compute` (cached, re-read when any research changes): `SublightMult`, `LaneSpeedMult`, `WarpSpeedMult`, `FlingSpeedMult`, `ChargeCut(owner, method)`.
- Sublight: `Unit.TravelSpeed` (a float, so +5% on a speed-5 hull isn't rounded away) feeds `UnitManager.TravelTime` (now takes a float speed), `FtlTravel.SublightDays`, approach legs and the ETA previews. `Unit.Speed`, the displayed rating, is unchanged; the Inspector's Speed line shows the research bonus beside it.
- FTL: `FtlRules.ChargeDays` (charge, Jump and Warp only), `FtlRules.LaneSpeed`, `FtlRules.WarpSpeed`, `FtlTravel.FlingSpeed`.

### 2.10 Milestones, one discovery per unlock, the power ladder and species-only tech (2026-12-18)

From `docs/decisions-2026-12-18b.md` (Answers 1–2, "Power", "Tech consolidation").

**FTL milestones.** The FTL II–V tiers keep their big steps (they were not shrunk to the 5–10% buffs of §2.9, which stay as they are). They are now *milestones*: `Tech.milestone` (set with `.Milestone()`), drawn in the research window with a gold double halo, a gold "MILESTONE" tag and a gold-tinted name, with a MILESTONE line in the tooltip and detail card. Researching one posts **"BREAKTHROUGH: <name>"** with the victory sound instead of "Researched:" (`TechManager.MarkResearched`). Ids unchanged.

| Id | Name now | Was | Effect (unchanged) |
|---|---|---|---|
| PH_FTLD2 | Breakthrough in FTL Tech: Field Efficiency II | FTL Field Efficiency | drive tiles ×1.25, charge −10%, lanes/warp +20% |
| PH_FTLD3 | Breakthrough in FTL Tech: Warp Miniaturisation III | Warp Miniaturisation | drive tiles ×1.5, charge −20%, lanes/warp +40%, range +60% |
| PH_FTLD4 | Breakthrough in FTL Tech: Integrated Warp Fields IV | Integrated Warp Fields | charge −35%, lanes/warp +70% |
| PH_FTLD5 | Breakthrough in FTL Tech: Deep Jump Coils V | Deep Jump Coils | drive tiles ×1.75, charge −50%, lanes/warp ×2, range +80% |

**One discovery, both places.** A discovery that has a surface building and a ship component unlocks both from one node. State of every such pair:

| Discovery (tech) | Ship component(s) | Surface building(s) | Change 2026-12-18 |
|---|---|---|---|
| PH_PWR_FISSION Fission Reactors (starting) | Fission Reactor | Fission Reactor | Building gate moved from F1 Applied Materials to PH_PWR_FISSION |
| PH_PWR_FUSION Fusion Reactors | Fusion Reactor | Fusion Reactor | None (F2 Fusion Power merged here 2026-12-10) |
| PH_PWR_CONTAIN Containment Fields | every reactor +10% | Fusion Reactor +10% (`buildingBoost`) | Surface boost added |
| PH_SENS_ARRAY Phased Sensor Arrays | Phased Sensor Array | Deep Space Array (limited) | PH_DEEPARRAY **merged** into it (cost 360) |
| EN_DEEPCORE Deep Core Mining | Core Drill Bay | Deep Core Mine | None (already one node) |
| PH_PWR_AM Antimatter Reactors, PH_PWR_ZPE Zero Point Energy | Antimatter Reactor, Z.P.E. Core | none | No surface building exists, so no duplicate |

Every merge so far (all ids kept as deprecated nodes; see §2.6 for the mechanism):

| Merged id | Survivor | Date |
|---|---|---|
| W1, W2, W3, W4, F2, E1, S1, E4, E7, SO_CARGOBAY | EN_AUTOCANNON, EN_ARMOR1, PH_SHIELD1, PH_PD, PH_PWR_FUSION, PH_THR_ION, PH_SENS2, PH_FTL_JUMP, PH_FTL_WORM, EN_CARGOBAY | 2026-12-10 |
| PH_DEEPARRAY | PH_SENS_ARRAY | 2026-12-18 |

Looked at and kept apart (different things, not one discovery): the antimatter line (reactor, drive, warheads), Nuclear Thermal Rockets (an application of fission, not the reactor), Switchyards vs Power Transmission, Containerised Freight vs the Container Hold (moving the hold's gate would lock it for saves that have Trade Routes but not Containerised Freight).

**Save compatibility.** Old saves never lose a tech. The alias table is `Tech.deprecated` + `Tech.mergedInto` on the kept node; `TechDatabase.Resolve(id)` follows it. `TechManager.Import`, `ImportQueue`, `ImportPlan`, `ImportHidden` and `FactionResearch.Import` map a merged id to its survivor (`TechDatabase.SyncMerged` keeps both ids in the set, so any stray `IsResearched("PH_DEEPARRAY")` still holds); a queued merged project becomes its survivor with its points kept, or is refunded if the survivor is known. A save that had the Deep Space Array tech therefore also gets the Phased Sensor Array block. Placed buildings are unaffected: gates are checked on placement, never on running.

**The power ladder (space age).** Near-duplicates are gone from the player's tray; the most primitive plants are Pre-Space Age only.

| Step | Building | Gate | Siting | Power/s |
|---|---|---|---|---|
| Early | Solar Array | free | Solar Index | 1.5 |
| Early | Wind Farm | free | Weather Index | 1.3 |
| Early | Hydro Plant | free | Hydro Index | 2.1 |
| Early | Geothermal Plant | EN_GEOTHERMAL (50 RP) | Geothermal Index | 2.6 |
| Reactor | Fission Reactor | PH_PWR_FISSION (starting) | any ground | 2.4 |
| Reactor | Fusion Reactor | PH_PWR_FUSION (+10% with PH_PWR_CONTAIN) | any ground | 4.0 |
| Species | Tidal Generator (Aquarii), Sun Grove (Sylvans) | species-unique | Hydro / Solar Index | 3.2 / 1.2 |
| **Pre-Space Age only** | Combustion Plant, Steam Turbine | `preSpaceAgeOnly` | Mineral / Hydro Index | 1.2 / 1.8 |

Pre-Space Age: `Faction.era` (`CivEra.SpaceAge` default, `CivEra.PreSpaceAge`) and `SurfaceBuildingInfo.preSpaceAgeOnly`. `SurfaceBuildingDatabase.EraAllows(info, faction)` is read by `SurfaceBuildManager.OfferedOn` and `CanPlaceType` (Dev Mode included), so the player and every space-age rival can't build them. Rival worlds now build a Fission Reactor where they built a Combustion Plant (`RivalFleets.DevOrder`; a Pre-Space Age owner swaps it back). A founding city gets a Hydro Plant, else a Fission Reactor (`FoundStartingCity`). The tutorial's power step asks for the first of Geothermal, Wind, Solar, Hydro, Fission the world can take. `Faction.era` is not saved yet (every faction is space-age); a future pre-space civilisation must save it.

**Species-only tech (Sandbox too).** Only your own species' tech, buildings and ship parts:

| What | Gate | Dev Mode / Sandbox |
|---|---|---|
| Civ techs (`Tech.species`) | `TechManager.IsVisible` / `CanQueue` (`SpeciesMet`) | Now enforced in Dev Mode too. `Recompute` ignores another species' researched techs |
| Sandbox "everything researched" | `SandboxMode.UnlockEverything` → `TechDatabase.AllIdsFor(species)` | General tree + own civ techs only (the Dev "all tech" grant too) |
| Species buildings (`requiredSpecies`, `SpeciesEconomy.unavailable`) | `OfferedOn` / `CanPlaceType` | Already enforced in Dev Mode |
| Species blocks (`ComponentDef.species`) | `ShipComponents.UnlockedFor` | Dev Mode no longer lifts it; a design with another race's blocks reads "contains X blocks (another species' parts)" and won't build |

The **species toggle** (Sandbox window, "Species: <name>" row; Dev Mode or Sandbox) calls `SandboxMode.SwitchSpecies(i)`: `SpeciesManager.Select`, then the new species' tree (Sandbox re-grant, or the Dev all-tech grant re-done, else a plain Recompute), and `RaceDesigns.RestyleStandard()` to regenerate the standard designs in the new race's style and blocks. The player's own designs are kept. The research window's Dev "Tree as" switch stays a view only.

**Self-check.** `TechAudit.Report()` (Sandbox window → TEST → "Tech audit (console)") prints counts (techs live / merged / milestones / starting / secret, by pool and species; buildings gated / species / Pre-Space Age; components gated / species / legacy; the space-age power ladder) and lists **any building or component unlocked by two different techs**: by its gate followed through merges, or by a tech's unlock text ("Unlocks the X", "Designer: X"), with a surface building and a ship component of the same name counted as one item. It also lists gates on merged or missing ids and live twin pairs. Expected result: 0 duplicate unlocks, 0 gates on merged ids (components that name future techs are listed as such).

---

## 3. Implementation phases

Order matters: TechContent.cs, Tech.cs and ResearchWindow.cs are touched by agents working one after another. **Track A** (tree) is sequential. **Track B** (ship blocks) touches different files and can run in parallel once A1 has defined the tech ids, because blocks can carry future tech ids.

Prerequisites:
- The current TechContent/FTL edits and the **Research Plan** work (Tech.cs, ResearchWindow.cs) must land first.
- `Data/ShipDesign.cs` is being edited (default layouts), so B5 waits for it.
- `Data/ShipComponents.cs` is currently modified in the working tree; start B1 only after that change is committed.

| Phase | Scope | Files | Risks / checks |
|---|---|---|---|
| **A1 Data model** | `Tech` fields: `species`, `hiddenMode`, `mysteryHint`, `discoveryKey`, `anchor`, `constellation`, `icon`, `badge`, `level`, `deprecated`, `mergedInto`, `exclusiveGroup`, `reqBuilding`, `buildingBoost`, `popGrowth`, `affinity`, `waterNeedCut`. Matching `TechEffects` fields and `Recompute` (skip deprecated). TechManager: IsVisible (species, secret), CanQueue / RequirementsMet / CanResearch (species, exclusive, reqBuilding, `OreGateActive`), `PrereqNames` visibility fix, Import migration (deprecated → survivor), deprecated prereq rewrite in `TechDatabase.Build`. `FactionResearch.Choose` filters (species, secret, deprecated). | Systems/Tech.cs, Systems/FactionResearch.cs | Save compat: ids unchanged; check researched, queue and plan lists with deprecated ids. The Research Plan must refuse mystery or deprecated ids. Don't use `Tech.With` on new nodes. |
| **A2 Tree cleanup** | Twin merges (§2.6), W2/W5 rework, renames, unlock-text fixes, `CatalogueTechFor` additions (Explorer, Miner, Hauler), doctrine exclusive group, thin descriptions rewritten, the new general techs of §2.5, constellation tags. | Systems/TechContent.cs, Systems/Tech.cs (node data only) | Rival AI score shifts; rerun `tools/check-*.mjs`; recheck `build-placement-audit.mjs` (reads TechContent ids). |
| **A3 Effect wiring** | New hooks: building boost (SurfaceOutput), PopGrowthMult (Population / CityGrowth), AffinityBonus (Habitability.Rate), WaterNeedCut (WaterSupply), FtlChargeCut (FtlRules: **after** the FTL reviewer), QuakeDamageCut (EarthquakeManager), ion vsShields (CombatManager / Shields), stealth → Visibility, W4 PD vs squadrons. | Systems/SurfaceBuildManager or WorldEconomy, Population, Habitability, WaterSupply, FtlRules, EarthquakeManager, CombatManager, Shields, Visibility | Each hook is one multiply in one place. Habitability affects colonisation balance, so cap affinity bonuses at +0.2. |
| **A4 Civ techs** | `Systems/TechContentSpecies.cs` (39 techs) and the one-line call from TechContent.AddTo. | new file, TechContent.cs (1 line) | Rivals by species; test each species start. |
| **A5 Secret techs** (done 2026-12-10: staged discovery, see "Secret techs v2: discovery"; 19 SEC + 7 HID routes, 7 event hooks, the poll in CoreSystemsTicker, `SaveGame.secretDiscovery`, "?" nodes and the Dev "Tree as" / "Secrets" switches in UI/ResearchWindowSecrets.cs. The civ name is parsed from the ruin title, so `PointOfInterest.civ` was not needed) | `Systems/TechContentSecrets.cs` (18 + re-keyed HID_*). `Systems/TechDiscovery.cs` (Fire / Count, saved). One-line calls in: AnomalyWindow.StudyDerelict, ResearchTaskManager.Complete, AncientClues.RevealIndex, CometManager.Study, UnitManager.CompleteDeep, AnomalyResurvey.AddFind, EarthquakeManager.Strike, DebrisManager.Complete. `PointOfInterest.civ` + POIGenerator + load fallback from the title. SaveData: TechDiscovery counts. | new files, plus 8 one-liners, Data/PointOfInterest.cs, Generation/POIGenerator.cs, SaveLoad/SaveData.cs | SaveData.cs is in the modified list: merge carefully. The leak checks of §2.3 are the acceptance test. |
| **A6 Icons** | Rule reorder (FTL and precursor before " drive"), new rules (freight, ftl, self-sufficient, lumen), `Tech.icon` / `badge` overrides, new glyphs (Wave, Magma, Snowflake, Tree, Sol, Question, Sigil), doctrine badges. Mirror everything in the JS preview; render the contact sheet and review it. | UI/TechIcons.cs, tools/tech-icons-preview.mjs | Keep the C# and JS in lockstep (same order). |
| **A7 Layout v2** | Constellation-cluster layout (§2.1), sector sizing, anchors, semantic zoom, fit-all, MinZoom 0.35, cluster titles. | UI/ResearchWindow.cs | Build on the Research Plan's dashed path and badges (they read node positions). Performance: the layout runs on rebuild only. |
| **A8 States + why panel + secrets UI** | §2.2 visuals (check mark, padlock, coin, mystery "?"), why block with jump chips, mystery click panel, reveal animation, "requirement met" ping. | UI/ResearchWindow.cs, UI/TechIcons.cs (check, padlock, coin sprites) | No leaks (§2.3). |
| **A9 Search, filters, keys, minimap** | §2.7. | UI/ResearchWindow.cs | Key conflicts with TimeControl and GameHUD. |
| **B1 Block data** | `ComponentDef.mark`, `species`, `upgradeFamily`; the new blocks of §2.5 and §2.8 (gated by tech id strings, hidden until the techs exist); `Unlocked` species check. | Data/ShipComponents.cs | Starts after the in-flight ShipComponents change. Ids are permanent once in saved layouts. |
| **B2 Style tier + civ** | `ShipBlockStyle.tier`, `civ`; Resolve for the new ids; `ForOwner(def, owner)` computes the drawn tier from the owner's research. | Data/ShipBlockStyle.cs | Thread safety: tier is computed on the main thread and passed in, never looked up from a worker. |
| **B3 2D art** | `TileKey` tier and civ; per-motif tier tells; race skin pass. | UI/ShipBlockArt.cs | Cache size grows ×(tiers × civs); key only by what is drawn. |
| **B4 3D kit** | `BlueprintSystem.tier` / `civ`; module tier tells; per-civ module recipes. | Visual/ShipModelGen/ShipBlueprint.cs, ShipModuleKit.cs, (CivShipStyle.cs: no change) | `ShipModelCache` key must include tier and civ; LOD detail drop order. |
| **B5 Stats** | `SpeciesBlockFlavour`, in-place upgrade multipliers per owner (fix the `FamilyTechMult` player-only read), command-net tracking aura, repair and regen flags for the new plates. | Data/ShipDesign.cs, Systems/FleetLogistics.cs, CoreSystems (ShipRepair) | **Wait for the default-layouts agent** to finish ShipDesign.cs. |

Suggested agent order:
- Track A: A1 → A2 → (A3 ∥ A6) → A4 → A5 → A7 → A8 → A9.
- Track B: B1 → B2 → (B3 ∥ B4) → B5. B1 can start right after A1/A2 fix the tech ids.

---

## Appendix A: Every tech (generated)

Columns:
- **flags**: S starting, H hidden, A*n* schematics, O ore-gated.
- **icon**: glyph + badge from the JS mirror of TechIcons.
- **effect read by**: the numeric TechEffects channels it feeds, plus the files that reference its id. F1–F4 also match key-name strings in some UI files; those are false positives.
- **status**: as in §1.2.

| id | name | pool/branch | T | cost | prereqs | twin | flags | icon | effect read by | status | note |
|---|---|---|---|---|---|---|---|---|---|---|---|
| F1 | Applied Materials | E/Foundations | 1 | 60 | - |  |  | Ingot | oreYield, SurfaceBuilding, InspectorStarTabs, OrbitControlPanel, SandboxWindow, UIFactory | LIVE |  |
| F2 | Fusion Power | P/Foundations | 1 | 80 | F1 | PH_PWR_FUSION |  | Reactor+Ingot | buildCostCut, SurfaceBuilding, InspectorStarTabs, OrbitControlPanel, PlanetViewWindow, SandboxWindow, SettingsWindow | LIVE |  |
| F3 | Computing Cores | P/Foundations | 1 | 90 | F1 |  |  | Chip+Ingot | researchRate, SandboxWindow | LIVE |  |
| F4 | Orbital Construction | E/Foundations | 2 | 120 | F1 F2 |  |  | Station+Ingot | buildTimeCut | PARTLY | "Enables medium hulls" text is stale (hull gates are EN_HULL*); -10% build time works |
| W1 | Ballistics | E/Warfare | 1 | 70 | F1 | EN_AUTOCANNON |  | Kinetic+Ingot | - | TWIN | no effect of its own: twin of EN_AUTOCANNON |
| W2 | Armour Plating | E/Warfare | 1 | 90 | W1 |  |  | Armor+Kinetic | - | GATE | pure gate: no effect, only prereq of W3/D_WAR |
| W3 | Energy Shields | E/Warfare | 2 | 140 | W2 F2 | PH_SHIELD1 |  | Shield+Armor | - | TWIN | no effect of its own: twin of PH_SHIELD1 |
| W4 | Point-Defence Grids | E/Warfare | 2 | 160 | W3 | PH_PD |  | Reticle+Shield | buildCostCut | PARTLY | "Hardens against strike craft" not wired; -6% build cost works |
| W5 | Antimatter Warheads | E/Warfare | 3 | 300 | W3 |  | O | Missile+Shield | - | DEAD | no effect, no reader; "Dreadnought main battery" never built; also ore-blocked |
| W6 | Adaptive Damage Control | E/Warfare | 3 | 260 | W4 I3 |  |  | Wrench+Reticle | buildTimeCut, CoreSystems | LIVE |  |
| S1 | Deep Sensors | P/Science | 1 | 70 | F3 | PH_SENS2 |  | Sensor+Chip | researchRate+surveySpeed | LIVE |  |
| S2 | Laboratory Networks | P/Science | 2 | 110 | F3 |  |  | Flask+Chip | researchRate, SurfaceBuilding | LIVE |  |
| S3 | Xenoarchaeology | P/Science | 2 | 150 | S1 |  |  | Rune+Sensor | researchRate, InspectorFacilityTabs, ResearchWindow | LIVE |  |
| S4 | Exotic Matter Studies | P/Science | 3 | 220 | S2 |  | O | Atom+Flask | researchRate | BLOCKED | needs Neutronium (ores off) |
| S5 | Parallel Research Wings | P/Science | 2 | 170 | S2 |  |  | Flask+Fleet | researchCap | LIVE |  |
| S6 | Distributed Cognition | P/Science | 3 | 280 | S5 |  |  | Chip+Flask | researchCap+researchRate | LIVE |  |
| S7 | Quantum Think-Tanks | P/Science | 3 | 400 | S6 S4 |  | O | Chip+Atom | researchCap+researchRate | BLOCKED | needs Neutronium (ores off) |
| X1 | Closed-Loop Life Support | S/Expansion | 1 | 80 | F2 |  |  | Leaf+Reactor | terraCeiling | LIVE |  |
| X2 | Atmospheric Processing | S/Expansion | 2 | 130 | X1 |  |  | Planet+Leaf | terraCeiling, Terraforming, LoadingScreen | LIVE |  |
| X3 | Hydrosphere Seeding | S/Expansion | 2 | 150 | X2 |  | O | Droplet+Planet | terraCeiling, Terraforming | BLOCKED | needs Cryonite (ores off) |
| X4 | Climate Engineering | S/Expansion | 2 | 190 | X2 |  |  | Thermometer+Planet | terraCeiling+terraSpeed, Terraforming | LIVE |  |
| X5 | Xeno-Adaptation | S/Expansion | 3 | 260 | X3 X4 |  |  | Helix+Droplet | terraCeiling+terraSpeed | BLOCKED | "Colony Ship Mk II" stale (and ore-blocked chain) |
| X6 | Orbital Solar Management | S/Expansion | 2 | 150 | X2 |  |  | Mirror+Planet | terraCeiling, Terraforming | LIVE |  |
| X7 | Cometary Redirection | S/Expansion | 2 | 180 | X3 |  |  | Comet+Droplet | terraSpeed, Terraforming | BLOCKED | needs an ore-gated prereq (ores off) |
| X8 | Deep Crust Engineering | S/Expansion | 2 | 210 | X4 |  | O | Strata+Thermometer | terraCeiling, Terraforming | BLOCKED | needs Adamantine (ores off) |
| X14 | Directed Ecopoiesis | S/Expansion | 2 | 230 | X2 S1 |  |  | Leaf+Planet | terraCeiling+terraSpeed, TechContent, Terraforming | LIVE |  |
| X10 | Rotational Engineering | S/Expansion | 3 | 300 | X8 |  | O | Rotation+Strata | terraCeiling, Terraforming | BLOCKED | needs Neutronium (ores off) |
| X11 | Magnetospheric Engineering | S/Expansion | 3 | 340 | X8 F2 |  | O | Magnet+Strata | terraCeiling, Terraforming | BLOCKED | needs Neutronium (ores off) |
| X13 | Moon Engineering | S/Expansion | 3 | 380 | X10 |  | A1 | Moon+Rotation | terraCeiling, Terraforming | BLOCKED | needs an ore-gated prereq (ores off) |
| X9 | Stellar Engineering | S/Expansion | 3 | 520 | X10 E3 |  | A2O | Sun+Rotation | terraCeiling+terraSpeed, Terraforming | BLOCKED | needs Neutronium (ores off) |
| X15 | Planetary Desiccation | S/Expansion | 3 | 280 | X7 X4 |  |  | Desert+Comet | terraCeiling, Terraforming | BLOCKED | needs an ore-gated prereq (ores off) |
| X16 | Planetary Remodelling | S/Expansion | 3 | 560 | X15 X11 X14 |  | A2 | Planet+Desert | terraCeiling+terraSpeed, Terraforming | BLOCKED | needs an ore-gated prereq (ores off) |
| X12 | Shellworld Architecture | S/Expansion | 3 | 620 | X9 I4 |  | A3 | Shell+Sun | terraCeiling, Terraforming | BLOCKED | needs an ore-gated prereq (ores off) |
| E1 | Ion Drives | P/Exploration | 1 | 60 | F2 | PH_THR_ION |  | Thruster+Reactor | rangeMult | PARTLY | "Scout Mk II" text stale; range works |
| E2 | Long-Range Scanners | P/Exploration | 1 | 90 | E1 |  |  | Sensor+Thruster | rangeMult | LIVE |  |
| E3 | Warp Coils | P/Exploration | 2 | 160 | E1 |  |  | Warp+Thruster | rangeMult | PARTLY | "Explorer" text stale; range works |
| E4 | Jump Drives | P/Exploration | 3 | 280 | E3 | PH_FTL_JUMP | O | Thruster+Warp | rangeMult | BLOCKED | needs Helium3 (ores off) |
| E5 | Autonomous Survey Drones | P/Exploration | 2 | 140 | E2 S1 |  |  | Drone+Sensor | researchRate+surveySpeed | LIVE |  |
| E6 | Self-Sufficient Hulls | P/Exploration | 2 | 190 | E3 X1 |  |  | Hull+Warp | rangeMult | PARTLY | "endure on hostile worlds" not wired; range works |
| E7 | Wormhole Cartography | P/Exploration | 3 | 420 | E4 | PH_FTL_WORM | O | Wormhole+Thruster | rangeMult | BLOCKED | needs Neutronium (ores off) |
| I1 | Automated Mining | E/Industry | 1 | 70 | F1 |  |  | Pickaxe+Ingot | oreYield | PARTLY | "Miner ship" text stale; ore yield works |
| I2 | Refineries | E/Industry | 1 | 110 | I1 |  |  | Ingot+Pickaxe | buildCostCut, SurfaceBuilding | PARTLY | "Hauler" text stale; refinery + cost cut work |
| I3 | Modular Shipyards | E/Industry | 2 | 150 | I2 F4 |  |  | Dock+Ingot | buildTimeCut | LIVE |  |
| I4 | Nanofabrication | E/Industry | 3 | 240 | I3 |  | O | Gear+Dock | buildCostCut+buildTimeCut | BLOCKED | "Mk III refits" stale (and ore-blocked) |
| I5 | Parallel Slipways | E/Industry | 2 | 160 | I3 |  |  | Dock+Fleet | shipyardPower | LIVE |  |
| I6 | Robotic Assembly Swarms | E/Industry | 3 | 260 | I5 |  |  | Gear+Dock | buildTimeCut+shipyardPower | LIVE |  |
| I7 | Autonomous Drydocks | E/Industry | 3 | 380 | I6 I4 |  | O | Dock+Gear | shipyardPower | BLOCKED | needs Adamantine (ores off) |
| D_WAR | War Doctrine | S/Doctrine | 2 | 200 | W2 |  |  | Banner+Armor | buildTimeCut | LIVE |  |
| D_WAR2 | Total-War Mobilization | S/Doctrine | 3 | 340 | D_WAR |  |  | Banner | buildCostCut+buildTimeCut | LIVE |  |
| D_SCI | Science Doctrine | S/Doctrine | 2 | 200 | S2 |  |  | Banner+Flask | researchRate | LIVE |  |
| D_SCI2 | Grand Unified Theory | S/Doctrine | 3 | 340 | D_SCI |  |  | Banner | researchRate | LIVE |  |
| D_EXP | Exploration Doctrine | S/Doctrine | 2 | 200 | E2 |  |  | Banner+Sensor | rangeMult | LIVE |  |
| D_EXP2 | Boundless Frontier | S/Doctrine | 3 | 340 | D_EXP |  |  | Banner | rangeMult | LIVE |  |
| D_TER | Expansion Doctrine | S/Doctrine | 2 | 200 | X2 |  |  | Banner+Planet | terraCeiling+terraSpeed | LIVE |  |
| D_TER2 | Worldshaping | S/Doctrine | 3 | 340 | D_TER |  |  | Planet+Banner | terraCeiling+terraSpeed | LIVE |  |
| D_PROS | Prosperity Doctrine | S/Doctrine | 2 | 200 | I2 |  |  | Banner+Ingot | buildCostCut+oreYield | LIVE |  |
| D_PROS2 | Post-Scarcity Economy | S/Doctrine | 3 | 340 | D_PROS |  |  | Banner | buildCostCut+oreYield | LIVE |  |
| A1 | Precursor Alloys | P/Ancients | 2 | 220 | S3 |  | A1 | Rune | buildCostCut+oreYield | LIVE |  |
| A2 | Precursor Drives | P/Ancients | 3 | 300 | A1 E3 |  | A2 | Thruster+Rune | rangeMult | LIVE |  |
| A3 | Precursor Ecoforming | P/Ancients | 3 | 300 | A1 X4 |  | A2 | Leaf+Rune | terraCeiling+terraSpeed | LIVE |  |
| A4 | Precursor Ascendancy | P/Ancients | 3 | 480 | A2 A3 |  | A3 | Rune+Thruster | oreYield+rangeMult+researchRate+terraSpeed | LIVE |  |
| SO_ROADS | Surface Roads | S/Logistics | 1 | 40 | - |  | S | Road | SurfaceBuilding | LIVE |  |
| SO_STORAGE | Bulk Storage | S/Logistics | 1 | 50 | - |  | S | Crate | SurfaceBuilding, FactionResearch | LIVE |  |
| SO_HUB | Logistics Hubs | S/Logistics | 2 | 120 | SO_CIVIC1 SO_STORAGE |  |  | Network+Pylon | SurfaceBuilding | LIVE |  |
| SO_CARGO | Cargo Haulers | S/Logistics | 2 | 130 | SO_LOGI1 |  |  | Trade+Network | MaterialDelivery | LIVE |  |
| SO_TRADE | Interstellar Trade Routes | S/Logistics | 3 | 240 | SO_CARGO SO_LOGI2 |  |  | Trade+Network | TradeRoutes | LIVE |  |
| SO_ADMIN | Planetary Administration | S/Logistics | 3 | 320 | SO_CIVIC3 SO_LOGI2 |  |  | Civic+Pylon | SurfaceBuilding | LIVE |  |
| SO_CITYCENTER | Urban Charters | S/Logistics | 2 | 200 | SO_CIVIC2 |  |  | City+Pylon | SurfaceBuilding | LIVE |  |
| EN_HULL1 | Corvette Hulls | E/Hulls | 1 | 40 | - |  | S | Hull | DesignBalance | LIVE |  |
| EN_HULL2 | Light Combat Hulls | E/Hulls | 1 | 90 | EN_HULL1 |  |  | Hull | DesignBalance | LIVE |  |
| EN_HULL3 | Destroyer Hulls | E/Hulls | 2 | 140 | EN_HULL2 |  |  | Hull | DesignBalance, DebrisManager, RivalFleets | LIVE |  |
| EN_HULL4 | Cruiser Hulls | E/Hulls | 2 | 200 | EN_HULL3 |  |  | Hull | DesignBalance, ShipComponents, DebrisManager, RivalFleets | LIVE |  |
| EN_HULL5 | Battleship Hulls | E/Hulls | 3 | 300 | EN_HULL4 |  |  | Hull | DesignBalance, RivalFleets | LIVE |  |
| EN_HULL6 | Dreadnought Hulls | E/Hulls | 3 | 420 | EN_HULL5 |  |  | Hull | DesignBalance, DebrisManager, RivalFleets | LIVE |  |
| EN_HULL7 | Titan Hulls | E/Hulls | 3 | 600 | EN_HULL6 EN_FLEET2 |  |  | Hull+Fleet | DesignBalance | LIVE |  |
| EN_FOUNDRY | Orbital Foundry Complex | E/Hulls | 3 | 360 | EN_HULL4 I3 |  |  | Dock+Hull | SurfaceBuilding, DebrisManager | LIVE |  |
| EN_AUTOCANNON | Autocannons | E/Weapons | 1 | 60 | - | W1 |  | Kinetic | ShipComponents, EmpireStart, FactionResearch | LIVE |  |
| EN_RAILGUN | Railguns | E/Weapons | 2 | 160 | EN_AUTOCANNON |  |  | Kinetic | ShipComponents, FactionResearch | LIVE |  |
| EN_KINETIC2 | Hardened Penetrators | E/Weapons | 2 | 150 | EN_AUTOCANNON |  |  | Kinetic | ShipDesign, FactionResearch | LIVE |  |
| EN_MISSILE | Missiles | E/Weapons | 1 | 60 | - |  |  | Missile | ShipComponents, EmpireStart, FactionResearch | LIVE |  |
| EN_TORPEDO | Torpedoes | E/Weapons | 2 | 170 | EN_MISSILE |  |  | Missile | DesignBalance, ShipComponents | LIVE |  |
| EN_WARHEAD2 | Shaped Warheads | E/Weapons | 2 | 150 | EN_MISSILE |  |  | Missile+Burst | ShipDesign | LIVE |  |
| EN_HANGAR | Hangar Bays | E/Weapons | 2 | 190 | EN_HULL4 |  |  | Hangar+Hull | DesignBalance, ShipComponents, DebrisManager | LIVE |  |
| EN_PLANETBUSTER | Planetcracker Ordnance | E/Weapons | 3 | 520 | EN_TORPEDO EN_HULL5 |  |  | PlanetCrack+Missile | ShipComponents | LIVE |  |
| EN_BOMBARD | Orbital Bombardment | E/Weapons | 2 | 180 | EN_RAILGUN |  |  | PlanetCrack+Kinetic | ShipComponents | LIVE |  |
| EN_FLAK | Flak Batteries | E/Defense | 1 | 80 | EN_AUTOCANNON |  |  | Reticle+Kinetic | ShipComponents | LIVE |  |
| EN_PDC | Point Defense Cannons | E/Defense | 2 | 120 | EN_FLAK |  |  | Reticle | ShipComponents | LIVE |  |
| EN_ARMOR1 | Composite Armor | E/Defense | 1 | 40 | - |  | S | Armor | ShipComponents, DebrisManager | LIVE |  |
| EN_ARMOR2 | Reactive Armor | E/Defense | 2 | 140 | EN_ARMOR1 |  |  | Armor+Burst | ShipComponents, DebrisManager | LIVE |  |
| EN_ARMOR3 | Ablative Armor | E/Defense | 2 | 140 | EN_ARMOR1 |  |  | Armor+Flame | ShipComponents, TechContent | LIVE |  |
| EN_ARMOR4 | Spaced Armor | E/Defense | 2 | 140 | EN_ARMOR1 |  |  | Armor+Strata | ShipComponents | LIVE |  |
| EN_CONBAY | Construction Bays | E/Hulls | 1 | 70 | EN_HULL1 |  | S | Gear+Hull | DesignBalance, ShipComponents | LIVE |  |
| EN_CARGOBAY | Cargo Bays | E/Hulls | 1 | 50 | EN_HULL1 | SO_CARGOBAY |  | Trade+Hull | DesignBalance, ShipComponents | LIVE |  |
| SO_CARGOBAY | Freight Haulage | S/Logistics | 1 | 50 | SO_STORAGE | EN_CARGOBAY |  | Network+Crate | - | TWIN | no effect of its own: twin of EN_CARGOBAY (gates read TechContent.Has) |
| EN_MINEBAY | Mining Bays | E/Hulls | 1 | 70 | EN_HULL1 |  |  | Pickaxe+Hull | ShipComponents | LIVE |  |
| EN_FACTBAY | Factory Bays | E/Hulls | 2 | 150 | EN_CONBAY |  |  | Gear | ShipComponents | LIVE |  |
| EN_DEEPCORE | Deep Core Mining | E/Hulls | 3 | 300 | EN_MINEBAY X8 |  |  | Strata+Pickaxe | SurfaceBuilding | BLOCKED | needs an ore-gated prereq (ores off) |
| PH_DEEPARRAY | Deep Space Array | P/Sensors | 3 | 360 | PH_SENS3 |  |  | Sensor | SurfaceBuilding | LIVE |  |
| PH_FTL_LANE | Hyperlane Navigation | P/Propulsion | 2 | 240 | PH_SENS2 |  |  | Lane+Sensor | rangeMult, ShipComponents, EmpireStart, FtlRules | LIVE |  |
| PH_FTL_JUMP | Jump Drive | P/Propulsion | 2 | 320 | PH_PWR_FUSION | E4 |  | Thruster+Reactor | rangeMult, ShipComponents, EmpireStart, FtlRules | LIVE |  |
| PH_FTL_WORM | Wormhole Generators | P/Propulsion | 3 | 420 | PH_FTLD2 | E7 |  | Wormhole+Thruster | rangeMult, EmpireStart, FtlRules, OrbitalStructures | LIVE |  |
| PH_FTL_FLING | Fling Beacons | P/Propulsion | 3 | 440 | PH_FTLD2 |  |  | Fling+Thruster | rangeMult, EmpireStart, FtlRules, OrbitalStructures | LIVE |  |
| PH_FTL_WARP | Warp Drive | P/Propulsion | 3 | 520 | PH_FTLD3 PH_PWR_AM |  |  | Thruster+Warp | rangeMult, ShipComponents, FtlRules | LIVE |  |
| PH_FTLD2 | FTL Field Efficiency (FTL II) | P/Propulsion | 2 | 220 | PH_PWR_FUSION |  |  | Thruster+Reactor | FtlRules | LIVE |  |
| PH_FTLD3 | Warp Miniaturisation (FTL III) | P/Propulsion | 2 | 300 | PH_FTLD2 PH_THR_ION |  |  | Warp+Thruster | FtlRules | LIVE |  |
| PH_FTLD4 | Integrated Warp Fields (FTL IV) | P/Propulsion | 3 | 420 | PH_FTLD3 PH_PWR_AM |  |  | Warp+Reactor | FtlRules | LIVE |  |
| PH_FTLD5 | Deep Jump Coils (FTL V) | P/Propulsion | 3 | 520 | PH_FTLD4 |  |  | Jump+Warp | FtlRules | LIVE |  |
| PH_LASER | Lasers | P/Weapons | 1 | 60 | - |  |  | Beam | ShipComponents, EmpireStart, FactionResearch | LIVE |  |
| PH_LASER2 | Focused Lasers | P/Weapons | 2 | 150 | PH_LASER |  |  | Beam+Reticle | ShipComponents, ShipDesign, TechContent | PARTLY | unlock text omits the Spinal Lance it also unlocks |
| PH_ION | Ion Cannons | P/Weapons | 2 | 180 | PH_LASER |  |  | Beam | DesignBalance, ShipComponents, FactionResearch, TechContent | PARTLY | ion.vsShields = 2 is never read (ionize works) |
| PH_SHIELD1 | Deflector Shields | P/Defense | 1 | 90 | PH_SENS1 | W3 |  | Shield+Sensor | ShipComponents, TechContent | LIVE |  |
| PH_SHIELD2 | Shield Harmonics | P/Defense | 2 | 170 | PH_SHIELD1 |  |  | Shield+Sensor | ShipComponents, TechContent | LIVE |  |
| PH_PD | Tracking Point Defense | P/Defense | 1 | 90 | PH_SENS1 | W4 |  | Reticle+Sensor | ShipComponents | LIVE |  |
| PH_THR_CHEM | Chemical Thrusters | P/Propulsion | 1 | 30 | - |  | S | Thruster | ShipComponents | LIVE |  |
| PH_THR_ROCKET | Improved Rocketry | P/Propulsion | 1 | 70 | PH_THR_CHEM |  |  | Thruster+Chevrons | ShipComponents | LIVE |  |
| PH_THR_NTR | Nuclear Thermal Rockets | P/Propulsion | 2 | 130 | PH_THR_ROCKET PH_PWR_FISSION |  |  | Thruster+Reactor | ShipComponents | LIVE |  |
| PH_THR_ELEC | Electrothermal Thrusters | P/Propulsion | 2 | 130 | PH_THR_ROCKET |  |  | Thruster+Reactor | ShipComponents | LIVE |  |
| PH_THR_ION | Ion Thrusters | P/Propulsion | 2 | 160 | PH_THR_ELEC | E1 |  | Thruster+Beam | ShipComponents | LIVE |  |
| PH_THR_PLASMA | Plasma Thrusters | P/Propulsion | 3 | 240 | PH_THR_ION PH_PWR_FUSION |  |  | Thruster+Reactor | ShipComponents | LIVE |  |
| PH_THR_AM | Antimatter Drive | P/Propulsion | 3 | 380 | PH_THR_PLASMA PH_PWR_AM |  |  | Thruster+Reactor | ShipComponents | LIVE |  |
| PH_THR_GRAV | Gravitic Drive | P/Propulsion | 3 | 480 | PH_THR_AM |  |  | Thruster+Moon | ShipComponents | LIVE |  |
| PH_PWR_FISSION | Fission Reactors | P/Power | 1 | 30 | - |  | S | Reactor | ShipComponents | LIVE |  |
| PH_PWR_FUSION | Fusion Reactors | P/Power | 2 | 150 | PH_PWR_FISSION | F2 |  | Reactor+Sun | ShipComponents, TechContent | LIVE |  |
| PH_PWR_AM | Antimatter Reactors | P/Power | 3 | 300 | PH_PWR_FUSION |  |  | Reactor+Atom | ShipComponents | LIVE |  |
| PH_PWR_ZPE | Zero Point Energy | P/Power | 3 | 520 | PH_PWR_AM |  |  | Reactor+Wormhole | ShipComponents, TechContent | LIVE |  |
| PH_SCIENCE | Science Modules | P/Sensors | 1 | 60 | PH_SENS1 |  | S | Flask+Sensor | ShipComponents | LIVE |  |
| PH_ACCEL | Particle Accelerators | P/Science | 2 | 160 | S2 |  |  | Collider+Flask | SurfaceBuilding | LIVE |  |
| EN_PROVING | Proving Grounds | E/Industry | 2 | 160 | F1 S2 |  |  | Burst+Ingot | SurfaceBuilding | LIVE |  |
| SO_INSTITUTE | Cultural Institutes | S/Logistics | 2 | 160 | SO_CIVIC1 S2 |  |  | Civic+Pylon | SurfaceBuilding | LIVE |  |
| PH_GRIDDIST | Switchyards | P/Power | 1 | 60 | PH_PWR_FISSION |  |  | Pylon+Reactor | SurfaceBuilding | LIVE |  |
| AG_IRRIGATION | Irrigation Networks | S/Expansion | 1 | 60 | - |  |  | Droplet | SurfaceBuilding | LIVE |  |
| EN_GEOTHERMAL | Geothermal Tapping | E/Industry | 1 | 50 | F1 |  |  | Flame+Ingot | SurfaceBuilding | LIVE |  |
| SO_CIVIC1 | Power Transmission I | S/Logistics | 1 | 85 | SO_ROADS |  |  | Pylon+Road | capitalRange | LIVE |  |
| SO_CIVIC2 | Power Transmission II | S/Logistics | 2 | 130 | SO_CIVIC1 |  |  | Pylon | capitalRange | LIVE |  |
| SO_CIVIC3 | Power Transmission III | S/Logistics | 2 | 175 | SO_CIVIC2 |  |  | Pylon | capitalRange | LIVE |  |
| SO_CIVIC4 | Power Transmission IV | S/Logistics | 3 | 220 | SO_CIVIC3 |  |  | Pylon | capitalRange | LIVE |  |
| SO_LOGI1 | Logistics Networks I | S/Logistics | 1 | 130 | SO_ROADS |  |  | Network+Road | shareBonus | LIVE |  |
| SO_LOGI2 | Logistics Networks II | S/Logistics | 2 | 190 | SO_LOGI1 |  |  | Network | shareBonus | LIVE |  |
| SO_LOGI3 | Logistics Networks III | S/Logistics | 3 | 250 | SO_LOGI2 |  |  | Network | shareBonus | LIVE |  |
| EN_FLEET1 | Fleet Logistics I | E/Hulls | 1 | 180 | EN_HULL2 |  |  | Fleet+Hull | fleetLogistics | LIVE |  |
| EN_FLEET2 | Fleet Logistics II | E/Hulls | 2 | 270 | EN_FLEET1 EN_HULL4 |  |  | Fleet+Hull | fleetLogistics, DesignBalance, ShipComponents | PARTLY | Fleet Coordination Net tracking +0.05 never summed for non-weapons (fleetLogistics works) |
| EN_FLEET3 | Fleet Logistics III | E/Hulls | 3 | 360 | EN_FLEET2 EN_HULL5 |  |  | Fleet+Hull | fleetLogistics, DesignBalance | LIVE |  |
| PH_SENS1 | Sensors I | P/Sensors | 1 | 40 | - |  | S | Sensor | sensorRange+sensorTier+surveySpeed, DesignBalance, ShipComponents | LIVE |  |
| PH_SENS2 | Sensors II | P/Sensors | 2 | 200 | PH_SENS1 | S1 |  | Sensor | sensorRange+sensorTier+surveySpeed | LIVE |  |
| PH_SENS3 | Sensors III | P/Sensors | 3 | 270 | PH_SENS2 |  |  | Sensor | sensorRange+sensorTier+surveySpeed, ShipComponents | LIVE |  |
| PH_SENS4 | Sensors IV | P/Sensors | 3 | 340 | PH_SENS3 |  |  | Sensor | sensorRange+sensorTier+surveySpeed, TechContent | LIVE |  |
| SUP_REACH1 | Support Reach I | E/Industry | 1 | 120 | F1 |  |  | Reach+Ingot | supportReach, SupportBuildings | LIVE |  |
| SUP_REACH2 | Support Reach II | E/Industry | 2 | 180 | SUP_REACH1 |  |  | Reach | supportReach, SupportBuildings | LIVE |  |
| SUP_REACH3 | Support Reach III | E/Industry | 2 | 240 | SUP_REACH2 |  |  | Reach | supportReach, SupportBuildings | LIVE |  |
| SUP_REACH4 | Support Reach IV | E/Industry | 3 | 300 | SUP_REACH3 |  |  | Reach | supportReach, SupportBuildings | LIVE |  |
| SUP_REACH5 | Support Reach V | E/Industry | 3 | 360 | SUP_REACH4 |  |  | Reach | supportReach, SupportBuildings | LIVE |  |
| SUP_YIELD1 | Support Efficiency I | E/Industry | 1 | 140 | F1 |  |  | Chevrons+Ingot | supportYield, SupportBuildings | LIVE |  |
| SUP_YIELD2 | Support Efficiency II | E/Industry | 2 | 210 | SUP_YIELD1 |  |  | Chevrons | supportYield, SupportBuildings | LIVE |  |
| SUP_YIELD3 | Support Efficiency III | E/Industry | 3 | 280 | SUP_YIELD2 |  |  | Chevrons | supportYield, SupportBuildings | LIVE |  |
| SUP_YIELD4 | Support Efficiency IV | E/Industry | 3 | 350 | SUP_YIELD3 |  |  | Chevrons | supportYield, SupportBuildings | LIVE |  |
| HID_CRYSTAL | Crystalline Armor | E/Hidden | 3 | 280 | - |  | H | Armor+Crystal | ShipComponents | PARTLY | reveal keyed on Xenocryst discovery: impossible while OreGenerator.Enabled = false |
| HID_LIVING | Living Armor | S/Hidden | 3 | 280 | - |  | H | Armor+Leaf | ShipComponents | LIVE |  |
| HID_LUMEN | Lumen Hulls | P/Hidden | 3 | 280 | - |  | H | Hull+Sun | ShipComponents, ShipDesign | LIVE |  |
| HID_MONOLITH | Monolith Armor Hull | E/Hidden | 3 | 280 | - |  | H | Armor+Strata | ShipComponents | LIVE |  |
| HID_STEALTH | Phase Cloaking | P/Hidden | 3 | 280 | - |  | H | Cloak | ShipComponents | PARTLY | Phase Cloak stealth stat summed, only shown as "Cloaked"; nothing hides the ship (evasion works) |
| HID_ZPELINK | ZPE-Linked Reactors | P/Hidden | 3 | 280 | - |  | H | Reactor+Wormhole | ShipComponents | LIVE |  |
| HID_ALIEN | Xeno-Derived Components | E/Hidden | 3 | 280 | - |  | H | Helix | ShipComponents, DebrisManager, SandboxWindow | LIVE |  |
