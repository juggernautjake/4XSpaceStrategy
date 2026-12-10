# Ship Building v2 — Physics, Synergies, Exotic Materials, and Design-Driven Ship Models

## Co-designer additions (Raptok, 2026-12-10)
The implementation must also honour these follow-up requests:
1. All ship designs except Fighter and Bomber squadrons need a Control Room/Bridge block (provides system control capacity).
2. Hangar Bays unlocks two separate designer hulls, Fighter and Bomber.
3. Bomber also requires a heavy-hitting weapon tech: torpedoes (`EN_TORPEDO`) or the Ion Cannon (`PH_ION`).
4. The Ion Cannon is an energy weapon that debuffs power-reliant systems while a ship is affected: slower fire rate, slower movement speed, and no FTL.

Notes from the code:
- **Ion Cannon already exists.** `ShipComponents.cs` defines id `"ion"` ("Ion Cannon", Energy, tech `PH_ION`, `vsShields = 2`). Request 4 should extend that block rather than add a second one:
  - add a `special = IonDisrupt` hook on the existing id;
  - apply the debuffs at runtime, like the crits in Phase 4;
  - gate FTL wherever fleets start a jump.
- **Bomber weapon gate.** The gate is `EN_TORPEDO` or `PH_ION`. That check belongs in the hull-gating code, because `HullBalance.unlockTech` takes only one tech today.
- **Control Room/Bridge.** The only bridge today is `command_bridge`, which is flagship-only and gives fleet command. Request 1 therefore needs:
  - a separate, always-available `control_room` block, a vital system that fits the Citadel synergy (S6);
  - a `Problems()` rule "needs a Control Room", skipped for Fighter and Bomber hulls;
  - the "system control capacity" stat defined in `DesignBalance`;
  - an update to `ShipDesignLibrary.Generate` so default designs include one.
- **Fighter and Bomber hulls** overlap with the hull-gating work. Both are hangar-squadron hulls, so the synergy rules need no change. The model pipeline needs an `Entry.size` for any new `UnitType`.

---

This is the implementation brief for the ship designer overhaul. It is based on the code as it stands on 2026-12-09. Work starts after the hull-gating change (Hangar Bays, Cargo Bays, basic Science and Construction hulls) has landed.

---

## 0. How things work today

These facts are confirmed in the code, and the plan relies on them.

- **Stats are one pure function.** `ShipDesignStats.Of(ShipDesign)` lives in `Data/ShipDesign.cs` (around lines 930–1039).
  - It sums every tile's `ComponentDef` fields. Hull HP and armour come from size.
  - Mass = size × `hullMassPerSize` (1.5) + `TileMass` per tile (component 0.06, armour 0.18, frame 0.03).
  - Thrust only counts from thruster systems that touch open space (`SystemExposed`).
  - `powerFactor` = gen/use, clamped to 1. It scales shields, regen, thrust and fire rate.
  - Speed = `baseSpeed × (1+√(thrust/mass))`.
  - Evasion = `baseEvasion + evasionAdd/√(mass/massPerSize)`, capped at 0.75.
  - Weapon systems get +10% damage and +3% accuracy per extra tile (caps +50% and +15%).
  - Role bonuses are applied after that.
  - The armour resistance mix is an armour-weighted average.
- **What the code does not model yet.** There is no centre of mass, turn rate, heat, power distance, armour facing, crew, or adjacency between different components. Position matters for only three things:
  - whether a tile is exterior (weapons, point defence and drives need open space);
  - whether a spinal mount is on the bow;
  - firing-arc facing.
- **Built ships hold two kinds of data:**
  - **Frozen integer snapshots:** `designHealth`, `designArmor`, `designAttack`, `designSpeed`, `designSensor`, `designShield` and `designWeapons`. `UnitManager.QueueDesign` writes them once, via `ToUnit`.
  - **A live `Unit.BuiltStats`:** recomputed from the saved `designLayout` string and cached per unit. `CombatManager.DesignDefence` reads it for evasion and resistances, through `ShipBays.StatsOf`.
  - **Consequence:** anything new we compute from the layout reaches combat through `BuiltStats` without new save fields.
- **Physics, magazines and shields ignore the design:**
  - `ShipPhysics.BaseTurnRate` and `Mass` use the class `Info.health`.
  - `Magazines.CapacitorMax` and `MagazineScale` use `Info.attack` and `Info.health`.
  - `Shields` uses a share of hull HP.
  - Each of these is a clean place to read `BuiltStats` instead.
- **Visuals:**
  - `ShipLights` reads `RaceVfx.For(u)` for plume colours, glow pulse and throttle boost.
  - `HullMaterials.Prepare` keeps one shared material per (source, tint, civ, livery).
  - `ShipHardpoints.For(meshPath, rot)` provides nozzles and guns.
  - `ProceduralShips.Build` is a crude grid of cube blocks behind a Sandbox switch. It skips tint and LOD and passes a null mesh path, so it gets no baked hardpoints.
  - `ShipThumbnails` is keyed by (UnitType, civ).
- **Exploration rewards are metal, energy and research only:**
  - Derelicts carry `rewardMetal`, `rewardEnergy` and `rewardResearch`, paid in `AnomalyWindow.StudyDerelict`.
  - Comets: `Payload.Materials` adds metal and energy in `CometManager.Study`.
  - Debris gives research and insight.
  - Ores exist as an enum with tiers: Neutronium, Quantite and Xenocryst are tier 5; Luminite and Adamantine are tier 4. Ores are discovered and researched but never stockpiled. Tiles carry `ore` and `oreRichness`.
  - `ResourceType` is only Metal, Energy and Water.
- **Hidden techs.** `TechContent.Hidden(...)` with `revealWhen` is the pattern to copy. For example, `HID_CRYSTAL` is revealed by discovering Xenocryst.
- **Rivals never use designs.** They build catalogue `UnitType`s. `FactionAI` and `RivalFleets` have no references to `ShipDesign`.
- **Pattern to follow.** `Systems/SurfaceSynergy.cs` is the single adjacency-bonus function for buildings: per-rule caps, a total cap, and preview text that matches what the economy pays. Ship synergies should follow the same approach and naming.
- **Outdated-ship trap.** `UnitManager.Outdated` compares the current design's `ToUnit` integers with the unit's snapshot. **Any change to the stat rules marks every built ship as outdated.** §5 covers how to avoid that.

---

## 1. Physics and mechanics of a design

The aim is **four readable gauges, each with a one-sentence explanation.** Everything is computed in a new pure class, `ShipLayoutAnalysis`, and cached per layout (§6).

### 1.1 Coordinates and mass
- A tile's centre is `(x+0.5, y+0.5)`, with x running stern to bow and +y to starboard.
- Tile mass = `TileMass(c) × c.massMult`. `massMult` is a new field, default 1; Neutronium plating is 3 and void silk 0.2.
- Structural mass (size × `hullMassPerSize`) is spread evenly over all painted tiles, so total mass stays exactly as it is today.

### 1.2 Centre of mass (COM) and handling
- **Definitions:**
  - `COM = Σ mᵢpᵢ / Σ mᵢ`, measured on the grid.
  - Moment of inertia `I = Σ mᵢ |pᵢ − COM|²`.
  - `I_ref = M · A · 0.2417`, where A is the tile count. This is the inertia of a solid 2.5:1 hull, which is the shape `ShipDesignLibrary.Generate` produces, so **default designs read exactly 1.00**.
  - `compactness = I_ref / I`. A square hull scores about 1.45; a 4:1 needle about 0.68.
- **Formula:** `Handling = clamp(√compactness × (1 + jets), 0.5, 1.5)`.
  - `jets` is +0.10 if any exposed thruster system faces somewhere other than astern (side- or bow-facing manoeuvring jets), otherwise 0.
  - Thruster facing uses the same auto-facing rule as weapons (`AutoFacing`).
- **Effects (Phase 2):**
  - For a designed ship, `ShipPhysics.BaseTurnRate(u)` is multiplied by `Handling`.
  - Evasion is multiplied by `(0.85 + 0.15 × Handling)`.
  - `CombatManager.UpdateHeading` already uses `BaseTurnRate`, so firing-arc turning improves automatically.
- **Display:** "Handling 1.12 — compact hull turns faster; side jets help."

### 1.3 Thrust line
- `thrustY` is the thrust-weighted mean y of exposed, astern-facing thruster tiles.
- `offset = |thrustY − COM.y|`, in tiles.
- `thrustAlign = 1 − min(0.30, 0.06 × offset)`, multiplied into thrust.
- Mirrored designs lose nothing. A lopsided engine bank costs up to 30%.
- **On the board:** an orange line along `thrustY` and a gold crosshair at the COM.

### 1.4 Power reach
This reuses the surface "transmission loss" idea that players already know.
- For each power-consumer system, run a BFS through painted tiles (any tile, including armour and frame) from the nearest reactor tile.
- New **Power Conduit** tiles (frame class: no interior space, mass 0.04) and **Ancient Alloy Frame** cost 0 per step.
- `loss = min(0.20, 0.025 × max(0, d − 4))`, where d is that BFS distance.
- The consumer's draw becomes `power × (1 + loss)`. `powerUse` therefore grows, and `powerFactor` and the existing "underpowered" Problem handle the rest.
- The Reactor Feed adjacency (§2) sets the loss to 0.
- **Display:** "Laser battery 9 tiles from a reactor: +12% draw."

### 1.5 Heat
All numbers below live in `DesignBalance`.

**Heat made per tile:**

| Source | Heat |
|---|---|
| Energy weapon | 0.6 |
| Kinetic weapon | 0.35 |
| Explosive weapon | 0.2 |
| Hangar | 0.3 |
| Spinal weapon | 3.0 (whole system) |
| Fission reactor | 0.8 |
| Fusion reactor | 1.0 |
| Antimatter reactor | 1.4 |
| ZPE reactor | 0.4 |
| Thruster | `0.2 × thrust/4` |
| Shield | 0.3 |
| Point defence | 0.2 |
| Everything else | 0 |

Add a `heat` field to `ComponentDef`. A value of −1 means "use the default for this kind/family", so the existing ~45 definitions need no edits.

**Heat shed:**

| Source | Shed |
|---|---|
| Base (hull fittings) | `0.25 × InteriorBudget` |
| Exterior non-armour tile | 0.5 |
| Exterior frame tile | 0.5 |
| Exterior armour tile | 0.25 (armour insulates) |
| **Radiator** block (new, must be exterior) | 3.0 (0.5 if enclosed) |
| **Sunforged Radiator** | 8.0 |

**Effect:** `heatRatio = made/shed`. Up to 1 there is no effect. Above 1, weapon fire rate and shield regen are multiplied by `max(0.6, 1/√ratio)`.

**Guardrail:** tune the defaults until every `Generate(h)` design reads 85% or less. The audit tool (Phase 2) enforces this.

**Display:** a bar that is green up to 85%, amber up to 100% and red above, e.g. "Overheating: guns and shield regen ×0.87".

### 1.6 Armour coverage by facing
- A ship has four faces: bow, starboard, stern and port.
- For each face, cast one ray per row (bow and stern faces) or per column (port and starboard faces) inward from outside the hull.
- A ray is **covered** if the first painted tile it meets is armour, not frame.
- `coverage[face]` = covered rays / total rays.
- **Combat (Phase 2), only for ships with at least one armour tile:**
  - In `CombatManager.ResolveHit`, work out the incoming face from the hit's `from` point and the target's heading (`ShipLights.TryHeading`, else `CombatManager.TrySimHeading`).
  - Multiply `armourMult` by `lerp(0.85, 1.15, coverage[face])`.
  - Total armour is unchanged; it is only redistributed by facing.
- **Display:** a compass rose with four percentages, plus an overlay that tints uncovered exterior tiles.

### 1.7 Exposed vs internal vital systems
- **Vital systems** are reactors, command, shields, magazines, and anything with `volatile = true`.
- A vital system is **exposed** if any of its tiles is exterior on a face whose ray is not covered.
- Exposure drives critical hits (Phase 4; runtime only, not saved):
  - **Trigger:** a single hit dealing at least 5% of max HP after shields.
  - **Chance:** `0.10 × (share of vital tiles exposed on the struck face)`.

| Crit on | Effect |
|---|---|
| Reactor | Capacitor −50%, fire rate −20% for 10 days |
| Magazine / volatile | Secondary blast for 8% of max HP |
| Bridge | Accuracy −10% for 10 days |
| Drive | Speed −20% for 10 days |

- **Display:** a "Vulnerabilities" list, e.g. "Fusion reactor exposed on port side."

### 1.8 Deliberately left out
- **Crew.** There is no crew system and the interior budget already does that job. Crew would add bookkeeping without a decision.
- **Per-tile hit locations.** Too heavy for a fleet-scale combat model.

---

## 2. Synergies

### 2.1 How rules are defined
- Rules live in a new file, `Data/ShipSynergies.cs`, with the defaults compiled into a table.
- An optional `Resources/ship-synergies.json` is merged over them by id, the same way `DesignBalance` and `RaceVfx` handle overrides.
- `RulesVersion` is a constant that is bumped whenever a default changes meaning.

```csharp
public enum SynTrigger { Adjacent, Cluster, SternRow, Enclosed, Within, SameFacing, Sides, RowBehind, Count, ShipCondition }
public enum SynStat { Damage, FireRate, Accuracy, Tracking, Shield, ShieldRegen, Thrust, Sensor, Survey, DeepSurvey, Anomaly,
                      Hangar, Magazine, Labor, Mining, Command, PointDefense, Armour, Hp, Evasion, Heat, PowerLoss, CritRisk, SupplySource }
public enum SynScope { SystemA, SystemB, BothSystems, Ship }

[Serializable] public class Selector {            // matched by FLAGS, never ids (survives hull-gating additions)
  public ComponentKind[] kinds; public WeaponFamily[] families; public string[] ids; public string[] flags; // "reactorHeated","volatile","vital","cargo","lab","radiator"
}
[Serializable] public class SynergyRule {
  public string id, name, blurb, fix;  public bool anti;
  public SynTrigger trigger; public Selector a, b; public int n; public int range;
  public SynStat stat; public SynScope scope; public float perUnit, cap;      // per contact/tile beyond n
  public SynStat stat2; public float perUnit2, cap2;                          // optional side effect (e.g. heat)
  public StatIcon icon;
}
```

**Triggers.** A "contact" is one edge between a tile of system A and a tile of system B.

| Trigger | Meaning |
|---|---|
| `Adjacent` | Counted per (system A, system B) pair, by contacts |
| `Cluster` | A 4-connected blob of selector-A tiles across systems, size ≥ n; units = size − n + 1 |
| `SternRow` | Exposed, astern-facing thruster tiles that are contiguous in the stern-most occupied column of their rows |
| `Enclosed` | A system with no exterior tile, where ≥ n% of its outer neighbours match B |
| `Within` | BFS distance ≤ range |
| `SameFacing` | Weapon systems sharing a `FacingOf` |
| `Sides` | Number of distinct facing quadrants covered |
| `RowBehind` | Tiles of B in the same row astern of A, contiguous |

**Stacking and diminishing returns:**
1. Each instance is capped by its rule.
2. A rule's ship-wide total is soft-capped: `cap × (1 − e^(−raw/cap))`.
3. Each stat has a ship-wide ceiling across all rules (in `DesignBalance`):

| Stat | Ceiling |
|---|---|
| Damage | +30% |
| Fire rate | +30% |
| Accuracy | +15% (additive points) |
| Shield | +40% |
| Thrust | +30% |
| Survey | +60% |
| Hangar | +40% |

4. Synergy plus role on the same stat can never exceed +50%.

**Order of application inside `Of`:**
1. Per-tile sums.
2. Physics: thrust alignment and power-distance draw.
3. Per-system synergy multipliers.
4. Ship-level synergies.
5. Caps.
6. Role.
7. `powerFactor`.
8. Heat penalty.

### 2.2 The 24 rules (19 synergies + 5 anti-synergies)

| # | Name | Trigger (exact) | Effect | Caps / DR | Notes |
|---|---|---|---|---|---|
| S1 | **Reactor Feed** | Adjacent: Power system ↔ Energy weapon system | +8% fire rate to the weapon system per contact; its power-distance loss → 0 | ≤ +24% per system | Muzzle flash brighter |
| S2 | **Hardline Coupling** | Adjacent: Power ↔ Kinetic weapon (railgun, autocannon, spinal rail) | +5% damage per contact | ≤ +15% per system | Railguns are coil-fed |
| S3 | **Capacitor Bank** | Adjacent: Shield Capacitor ↔ any weapon system | +10% damage (first-volley charge, flattened to per day) | 1 instance per weapon system | Charge glint longer |
| S4 | **Overlapping Screens** | Cluster: Shield-kind tiles, n = 4 | +5% shield capacity per tile beyond 3 | ≤ +30% | Bubble hex denser |
| S5 | **Shield Tap** | Adjacent: Shield ↔ Power | +20% shield regen for that shield system | ≤ +40% ship | Bubble regen shimmer faster |
| S6 | **Citadel** | Enclosed: vital system (reactor, command, magazine), ≥ 75% of outer neighbours Armour | System immune to crits; +4% ship HP per citadel | ≤ +12% HP | Model shows thicker plating |
| S7 | **Layered Plating** | Armour tile with armour behind it on the same face ray (thickness ≥ 2) | +8% armour value of layered tiles | ≤ +16% ship armour | Coverage overlay shows thickness |
| S8 | **Laminate** | Adjacent: two *different* armour components, ≥ 8 contacts | Each type's weakest resistance +0.15 | Once per ship | Ablative + reactive is the classic pair |
| S9 | **Fire Control** | Within 3: Targeting Computer (new) ↔ weapon system | +6% accuracy, +0.10 tracking | 1 computer per system | — |
| S10 | **Sensor Fusion** | Adjacent: Targeting Computer ↔ Sensor | That computer's Fire Control range 3 → 5 | — | Rewards a "sensor spine" |
| S11 | **Engine Bank** | SternRow: ≥ 3 contiguous tiles | +5% thrust per tile beyond 2; +10% heat of those tiles | ≤ +20% thrust | Plumes merge into one, hotter core |
| S12 | **Reactor-Heated Drive** | Adjacent: Power ↔ thruster with flag `reactorHeated` (NTR, plasma, AM, gravitic) | +10% thrust for that system; +0.2 heat per contact | ≤ +20% per system | Plume tail shifts blue-violet |
| S13 | **True Thrust Line** | ShipCondition: thrust offset ≤ 0.5 tile and ≥ 2 thruster tiles | +5% thrust, +3% evasion | Once | Shown as a named bonus so players learn the physics |
| S14 | **Flight Deck** | Adjacent: Hangar ↔ Magazine (new) | +15% hangar output per contact | ≤ +30% | Launch strobes faster |
| S15 | **Ordnance Hoist** | Adjacent: Missile/Torpedo system ↔ Magazine | +25% magazine capacity, +10% fire rate | ≤ +50% / +20% per system | Feeds `Magazines.MagazineScale` |
| S16 | **Supply Hold** | Cluster: cargo-flag tiles ≥ 4, Adjacent to Command | Ship becomes a resupply source at `CarrierSupplyRange` (14); +10% fleet supply range | Once | Integrates with hull-gating Cargo Bays |
| S17 | **Research Wing** | Adjacent: Survey Scopes (science_lab) ↔ Sensor | +10% survey per contact, +2% anomaly | ≤ +40% survey | — |
| S18 | **Deep Survey Array** | Adjacent: Deep Sensor Array ↔ Survey Scopes | +25% deep-survey speed | Once | Feeds `Survey.SweepSeconds` (deep branch) |
| S19 | **Fabrication Line** | Adjacent: Construction Bay ↔ Factory or Mining Bay | +25% labour (construction) or +20% mining (mining) | ≤ +50% | — |
| S20 | **Interlocking Fire** | Sides: PD systems covering ≥ 3 of 4 quadrants | +15% PD value | Once | — |
| S21 | **Broadside** | SameFacing: ≥ 2 systems of the same weapon component | +5% accuracy to each | ≤ +10% | — |
| S22 | **Spinal Charge** | RowBehind: spinal weapon, ≥ 2 Power tiles directly astern in its row | +10% spinal damage per reactor tile | ≤ +30% | Keel glows when it fires |
| S23 | **Command Net** | Adjacent: Command Bridge ↔ Fleet Coordination Net | +1 support capacity | Once | — |
| A1 | **Volatile Store** *(anti)* | Adjacent: Power ↔ volatile (Magazine, Missile, Torpedo) | +15% crit risk on those; when HP &lt; 30%, 15% chance per hit of a secondary blast (8% max HP); Antimatter ×2 | — | Fix: "put a frame or armour tile between them" |
| A2 | **Sensor Noise** *(anti)* | Adjacent: Sensor ↔ Thruster or Energy weapon | −15% sensor of that system | — | — |
| A3 | **Exhaust Wash** *(anti)* | Within 1: Shield ↔ exposed thruster *primary* | −10% shield regen | — | — |
| A4 | **Heat Pocket** *(anti)* | Weapon or Power system with no exterior tile and no Radiator within 2 | That system's heat ×1.5 | — | Teaches radiators |
| A5 | **Exposed Core** *(anti)* | Reactor or Command with an exterior tile on an uncovered face | Listed under Vulnerabilities; crit risk as in §1.7 | — | Not a stat cut, a risk |

**Target power curve:** at equal cost, a well-optimised design should come out about +15–25% in "combat value" (DPS × effective HP) over a naive one. Heat, handling or anti-synergy mistakes should cost −10–20%. The audit tool (Phase 2) prints both numbers.

### 2.3 New basic blocks the rules need
None of these use exotic materials; each is gated by an ordinary tech.

| Id | Name | Kind | Interior | Tech | Stats |
|---|---|---|---|---|---|
| `radiator` | Radiator Fin | Power (power 0) | 1 | PH_PWR_FISSION | shed 3, exterior required (`NeedsExterior`) |
| `conduit` | Power Conduit | Armour-class frame (`IsArmour` true, no armour value) | 0 | PH_PWR_FUSION | mass 0.04, power path costs 0 |
| `targeting` | Targeting Computer | Sensor | 1 | PH_SENS1 | power 1; enables Fire Control |
| `magazine` | Magazine | Bay | 1 | EN_MISSILE | flags volatile + vital; +15% ship magazine scale per tile (cap +60%) |

**Note for `conduit`:** it needs to count as no-interior without counting as armour when resistances are averaged. Add a `ComponentDef.frameClass` bool and have `IsArmour` return `kind == Armor || frameClass`. In the armour-weight loop, skip tiles with `armor == 0`; it effectively does this already.

---

## 3. Feedback and art

### 3.1 In the designer
These go in a new partial file, `UI/ShipDesignerWindow.Synergy.cs`.

- **Gauges row,** at the top of the right panel under the power bar: heat bar, handling dial (text plus a small bar), coverage compass (4 mini-bars), and the COM offset ("thrust line 0.5 tiles off").
- **Synergy links on the board:**
  - Each `SynergyHit` keeps the two contact cells.
  - Draw a pooled, non-raycast `Image` line between the cell centres, 3 px wide on the board (same pooling pattern as `wedges`).
  - Colour by stat family, matching the StatIcon families: offence red-orange, defence blue-teal, mobility green, science/economy cyan. Anti-synergies are red with a dashed texture and a "!" glyph at the midpoint.
  - The hovered system shows its links at full alpha and everything else at 25%. A new **"Links"** toggle (next to "Arcs") shows them all.
- **Tile glow:**
  - Each painted cell gets a glow `Image`, created lazily (like `EnsureWalls`).
  - It shows on tiles that are part of an active synergy, with a slow alpha "breathe".
  - One shared value drives it, updated in `Update`; there are no per-cell components.
- **Synergy panel,** a "SYNERGIES (n)" section between the stats and "Weapon systems":
  - One row per rule: icon, name, total effect, and "2/3 to cap".
  - Anti-synergies are listed first, in red, with the rule's `fix` text.
  - Hovering a row highlights its tiles and lines.
- **Stat deltas before placing:**
  - In Paint mode, when the hovered cell changes (already coalesced per frame), clone the working design and `Paint` the selected component there.
  - Run `ShipLayoutAnalysis` and `ShipDesignStats.Of` (both cached) and diff against `lastStats`.
  - Show the top 6 changes in `HoverReadout`, e.g. "+8% fire rate (Reactor Feed)" in green or "−0.06 Handling" in red.
  - Show synergies the tile would create as dashed preview lines.
- **Overlay button,** which cycles through:
  - **None.**
  - **Power:** per-tile distance from a reactor as a blue-to-amber tint; consumers with loss are outlined.
  - **Heat:** per-tile heat as a blue-to-red tint; tiles that shed heat get a pale rim.
  - **Armour:** uncovered exterior tiles in red; layered armour shows its thickness as 1, 2 or 3 pips.
  - **Mass:** COM crosshair, thrust line, and an inertia hint ring.
- **Vulnerabilities** go into the Problems area in amber. They don't block saving.

### 3.2 Block art (`UI/ShipComponentArt.cs`)
Keep the existing 24 px procedural pixel art, with these style rules made explicit: a 1 px ink outline, light from the top left, a 3-tone ramp per colour, and the bow pointing right (barrels point right, nozzles left).

**Silhouettes by family** (mostly in place already; extend them to the new blocks):

| Family | Silhouette |
|---|---|
| Weapons | Barrels; count and length by family |
| Point defence | Ball turret |
| Drives | Bell nozzle |
| Reactors | Ring core |
| Shields | Dome arc |
| Sensors | Dish |
| Bays | Crate grid |
| Command | Console strip |
| Radiator | Vertical fins |
| Conduit | A thin yellow trace on frame grey |
| Targeting computer | Green crosshair screen |
| Magazine | Hatches with a hazard stripe |

**Exotic material tint.** Exotic blocks use `MaterialDef.colour` as their main colour, plus a **sheen pattern**: 3–5 highlight pixels along a diagonal and a 1 px gold corner pip frame. A special block should always read as special.

**"Active" variant.** Cache key `id:p:on` / `id:f:on` adds 2 lit pixels (status lamps). The grid uses this for tiles that are part of a synergy, as a cheap "this is linked" cue.

**New icons** (append only, never reorder):
- In `ResourceIcons.cs`: `StatIcon.Heat`, `Handling`, `Coverage`, `Synergy`, `AntiSynergy`.
- One 16×16 glyph per exotic material, in a new `MaterialIcon` set. Make it a separate enum or `string` key so `ResourceKind` stays untouched.

### 3.3 On the built ship in game
A new file, **`Visual/ShipSignature.cs`**, holds a per-unit "look" derived from `u.BuiltStats.analysis`. It is cached on the unit like `BuiltStats`. Catalogue ships use `ShipSignature.Neutral`.

| Signature field | Source | Read by |
|---|---|---|
| `plumeScale` 0.8–1.6, `plumeCoreBoost` | Thrust synergies (S11–S13), acceleration | `ShipLights` plume sizing and core colour (lerp core toward white) |
| `plumeTailTint` | S12 (blue-violet), Phase Drive (cyan, strobe flicker) | `ShipLights`: lerp `vfx.thrusterTail` |
| `mergedNozzles` | S11 | Generated model: one shared housing; stock FBX: unchanged |
| `reactorPulseDepth/Beats` | Power surplus (gen/use): large surplus gives a slow deep breathe; overheating gives a fast flicker; Vael core gives a gold tint | `ShipLights.GlowFactor`, multiplied on top of the race values |
| `shieldDensity`, `shieldShimmerSpeed`, `shieldTint` | S4, S5; Singularity Shield (dark violet) | `ShieldBubble` material property block |
| `muzzleBoost`, `muzzleTint`, `chargeGlint` | S1, S3; Luminite lens (white-gold) | `RaceVfx.WeaponColour` wrapper `ShipSignature.WeaponColour(u, c)`; `ShipLights.FlashMuzzle` size; `ProjectileRenderer` charge glint |
| `heatVent` | Heat ratio > 1 in combat | Small white `ExplosionRenderer.Smoke` puffs from radiator or exterior points every few seconds |
| `sheen` (material id) | Dominant exotic armour (≥ 25% of armour tiles) | `HullMaterials` key; thumbnails |

**Exotic sheen in `HullMaterials`:**
- Add `sheen` to the cache `Key`.
- `Shared(...)` raises `_Smoothness` and `_Metallic` where those properties exist, and lerps the base colour 30% toward `MaterialDef.colour`.
- Per-tick pulses (living-crystal veins, void silk shimmer) go through the property block that `ShipLights` already uses for glow.

**Thumbnails:**
- `ShipThumbnails.GetDesign(ShipDesign d, int civ)` is keyed by (layout hash, civ, sheen).
- It captures the generated model (M5), or the class mesh with sheen.
- A small corner glyph shows the design's strongest synergy.

---

## 4. Exotic materials and special blocks

### 4.1 Storage
New files: `Data/StrategicMaterials.cs` (definitions) and `Systems/StrategicStock.cs` (the stock).

- Each material is held as whole units. The API is `Get`, `Add(id, n, source)`, `CanAfford(costs)`, `Spend`, and `EverHad(id)` (used by tech reveals).
- Each material caps at 99 (tunable).
- The stock is saved in `CoreSystemsDTO` as `materialIds`, `materialAmounts` and `materialsEver`. Older saves lack these lists and load as empty.
- An `OnChanged` event fires on every change.
- The stock appears in three places:
  - a HUD tooltip on a new "Exotics" chip, shown only once you hold something;
  - the designer palette (have/need);
  - shipyard design cards.

### 4.2 Materials

| Id | Name | Colour / sheen | Where found | Expected per typical game |
|---|---|---|---|---|
| `neutronium` | Neutronium | Near-black, violet specular | Mines on Neutronium ore tiles (once the ore is researched); deep survey of dense-core worlds; BlackHole derelicts | 15–30 |
| `adamantine` | Adamantine | Bright silver | Mines on Adamantine tiles; volcanic and metal-rich worlds | 25–45 |
| `luminite` | Luminite | Pale gold glow | Mines on Luminite tiles (icy worlds) | 20–40 |
| `quantite` | Quantite ("quantum foam") | Iridescent teal | Mines on Quantite tiles; comets (Technology payload, 25%) | 10–20 |
| `xenocryst` | Living Crystal (Xenocryst) | Teal veins | Xenocryst tiles; the existing Xenocryst POI; deep survey find | 10–20 |
| `void_silk` | Void Silk | Matte dark, shimmer | Comets (Materials payload, 40%: 2–4 units); DeadSpace derelicts | 8–16 |
| `ancient_alloy` | Vael Alloy | Bronze-gold | Salvage derelicts (FarOut, DeadSpace); Vael-clue worlds after a deep survey | 6–12 |
| `grav_ichor` | Gravitic Ichor | Dark violet lensing | BlackHole derelicts; surveying bodies in black-hole systems | 4–10 |
| `sunforged` | Sunforged Glass | Orange-white | StarHugging derelicts; deep survey of lava worlds or innermost bodies of O/B/A stars | 8–16 |
| `symbiont` | Symbiont Culture | Organic green | Deep survey of worlds with a high Biosphere index | 10–20 |
| `xeno_core` | Salvaged Xeno Core | Alien magenta | `DebrisManager`: studying debris from a destroyed rival warship gives a 30% chance of 1 (capitals: 1–2) | 3–10 (war-driven) |

**Where each source hooks in:**

- **Ore mines.**
  - In the mine output tick in `SurfaceBuildManager`: if the mine's footprint covers a tile with `ore` of tier ≥ 4 and `ResearchManager.IsResearched(ore)`, it accrues `oreRichness / 40` units per day per tile.
  - A Deep Core Mine on the same world counts ×2.
  - Pay out whole units, with a notification the first time.
- **Derelicts.**
  - Add `rewardMaterial` (string) and `rewardMaterialAmount` (int) to `Derelict`, rolled in `DerelictGen` by orbit type.
  - In older saves, where these are empty, roll them deterministically from `id` at load, for unstudied salvage derelicts only.
  - Pay out in `AnomalyWindow.StudyDerelict` alongside metal and energy.
- **Comets.** Add `material` and `materialAmount` to `Comet`, rolled in its payload setup, and pay out in `CometManager.Study`.
- **Deep survey.**
  - Hook the moment a deep survey completes (`Survey.cs`) and grant the material once per body, by the rules in the table.
  - A per-body flag stops re-surveys from farming it. Save it alongside `resurveyed` in `CoreSystemsDTO`.
- **Rival salvage.** `DebrisManager` already knows the destroyed unit's owner and type.
- **Trade.**
  - Trade routes are intra-empire only today, and there is no rival market.
  - Instead, add an **Orbital Foundry "Transmute"** action (the building is `empireUnique`): 3 units of any exotic become 1 of another exotic at the same or lower tier.
  - It is a lossy sink that rescues bad luck. Rival trading is deferred until diplomacy exists.

### 4.3 Techs
- A new file, `Systems/TechContentExotic.cs`, provides `AddTo(all)` using the `Hidden(...)` pattern. `TechContent.AddTo` calls it in one line (see the hull-gating integration in §6.4).
- Each hidden tech is revealed by `() => StrategicStock.EverHad("<material>")`, or by a pair of materials.
- Each costs about 280 or more (tier 3, like the existing hidden techs) in the pool listed.
- Three normal (non-hidden) techs gate the basic blocks: radiators (Physics), magazines (Engineering) and the targeting computer (Physics). These may reuse existing tech ids.

### 4.4 Special blocks (14)
New `ComponentDef` fields:
- `materials`: e.g. `"neutronium:1"` per tile, parsed once.
- `uniquePerDesign`: bool.
- `massMult`, `heat`, `shed`.
- `flags` (string[]): `volatile`, `vital`, `reactorHeated`, `cargo`, `lab`, `radiator`, `superconductor`.
- `special`: an enum hook for unique runtime mechanics.

| Block | Kind | Tech (reveal) | Materials per tile | Stats and unique mechanic | Limits |
|---|---|---|---|---|---|
| Neutronium Plating | Armour | EX_NEUTRONIUM (Neutronium) | 1 Neutronium | Armour 40, HP 50, ×1.4 against all damage types; massMult 3 (heavy, hurts handling); faces it covers are immune to crits | — |
| Adamantine Lattice | Armour | EX_ADAMANT (Adamantine) | 1 Adamantine | Armour 26, HP 32, ×1.6 against kinetic; massMult 0.7 | — |
| Regenerative Hull | Armour | EX_REGEN (Xenocryst + Symbiont) | 1 Xenocryst | Armour 14, HP 30; **regenerates in combat**: 0.15% of max HP per day per tile | ≤ 3% max HP per day total |
| Phase Drive | Thruster | EX_PHASE (Quantite) | 2 Quantite | Thrust 5, evasion 0.06; **Phase Shift**: per system tile, an 8% chance that an incoming kinetic or explosive round passes through (`DesignDefence`) | ≤ 25%; 1 system per design |
| Gravity Lance | Spinal weapon (Energy) | EX_GRAVLANCE (Ichor + Neutronium) | 4 Ichor, 2 Neutronium | Damage 80, rate 0.6, accuracy 0.95, **penetration ×2** (ignores half of armour); a hit target loses 30% speed for 5 days | Spinal (one per design) |
| Void Silk Shroud | Special | EX_VOIDSILK (Void Silk) | 1 Void Silk | +0.04 evasion per tile, stealth 0.5, massMult 0.2, no interior (frame class) | ≤ +0.20 evasion |
| Luminite Focusing Lens | Weapon support (Sensor kind) | EX_LUMINITE (Luminite) | 1 Luminite | Adjacent energy weapon systems get +20% damage and +5% accuracy (as rule S24); their beams turn white-gold | 1 per weapon system |
| Quantum Fire-Control | Sensor | EX_QUANTUM (Quantite) | 2 Quantite | Fire Control at range 6 for **all** weapon systems: +8% accuracy, +0.15 tracking | Unique per design |
| Sunforged Radiator | Power (radiator flag) | EX_SUNFORGED (Sunforged) | 1 Sunforged | Sheds 8 heat; adjacent shield systems get +10% regen | Exterior |
| Vael Reactor Core | Power | EX_VAEL (Vael Alloy + Quantite) | 3 Vael Alloy, 1 Quantite | Power −40, supply 0, heat 0.3; **never volatile**; gold reactor pulse | Unique per design |
| Singularity Shield | Shield | EX_SINGULARITY (Ichor) | 2 Ichor | Shield 120, regen 4; **regenerates in combat** at 2% of capacity per day (`Shields.Tick`) | Unique per design |
| Symbiont Bay | Bay | EX_SYMBIONT (Symbiont) | 1 Symbiont | Field repair 2% per day out of supply (`ShipRepair`); +25% XP gain | — |
| Salvaged Drone Bay | Weapon (Hangar family) | EX_XENODRONE (Xeno Core) | 1 Xeno Core | Hangar 0.35, **allowed on any hull** (ignores `hangarOnly`) | ≤ 2 tiles |
| Vael Alloy Frame | Frame class | EX_VAEL | 1 Vael Alloy per 2 tiles (rounded up per design) | +10 HP per tile, mass 0.01, superconducting (power path costs 0) | — |

**Scarcity guardrail.** A Neutronium-armoured cruiser needs about 20–30 Neutronium, which is the whole expected supply. Exotic ships should be flagships, not fleets.

**Material costs when building:**
- `UnitManager.CanBuildDesign` checks them, e.g. "needs 6 Neutronium (you have 2)".
- `QueueDesign` spends them and records them in `BuildOrder.materialsPaid`. Cancelling refunds them the same way as `metalPaid`.
- A refit only pays for new exotic tiles.
- Once researched, exotic blocks can always be **painted** in the designer, which shows have/need. Missing materials block *building*, not designing.

---

## 5. Save compatibility, balance guardrails, rivals

### Save compatibility
- **Layout format is unchanged.** New component ids are plain ids in the existing `id@x,y#group*/f` snapshot. Older builds simply skip unknown ids (`ShipComponents.Get` returns null).
- **Frozen snapshots stay.** Old built ships keep their integer stats.
- **Live `BuiltStats` will change** after the patch (handling, coverage, heat), the same way evasion already does. This is accepted and documented.
- **New saved fields** (JsonUtility leaves them at defaults when missing):
  - `UnitDTO.designRules` (int, default 0)
  - `BuildOrderDTO.materialsPaid` (string, default "")
  - `CoreSystemsDTO.materialIds`, `materialAmounts`, `materialsEver`, `deepSurveyMaterialPaid`
  - Derelict `rewardMaterial` and `rewardMaterialAmount`, rolled deterministically when missing
- **Stopping the "outdated" flood:**
  - At queue and refit time, set `Unit.designRules = ShipSynergies.RulesVersion`.
  - In `UnitManager.Outdated`, if `u.designRules != RulesVersion` but the layout matches, return false.
  - A rules change then never marks the whole fleet as outdated; a real layout edit still does.
- **`DesignBalance`:** new fields fall back to their defaults when missing from older sandbox files, so no `Version` bump is needed. Bump it only if a shipped default later changes meaning.
- **Generated models and thumbnails** are never saved; they are cache only.

### Balance guardrails
- Per-rule caps, soft caps and per-stat ceilings (§2.1).
- Defaults must take no heat penalty and must have handling ≥ 0.95.
- **Audit tool,** a Sandbox button "Ship balance audit":
  - For every hull it runs three layouts: `Generate(h)` (the default), a stored "naive" layout, and an "optimised" layout. The reference layouts are hand-made JSON in `Resources/ship-audit-layouts.json`.
  - It prints DPS, effective HP, speed, handling, heat %, synergy totals and value per metal.
  - It flags any optimised/naive ratio above 1.35, and any default with heat above 85%.
- **Synergy-aware defaults.** Update `ShipDesignLibrary.Generate`:
  - put reactors next to the weapon column (S1, S2);
  - keep engines as a stern bank of 3 or more where interior allows (S11);
  - add one radiator per 12 interior tiles.

  New players then see synergies in their very first designs.

### Rival AI
- Rivals build catalogue ships and ignore designs.
- **Phase 8:** rival catalogue warships get a "design maturity" multiplier on attack and HP. It equals half the average synergy gain of the player's own `Generate` defaults at that tech level (roughly +5–10%), scaled by `FactionResearch` era. This keeps parity without any AI design logic.
- **Optional later phase:** rivals adopt `Generate`-built designs per hull (they already have a weapon personality). They would then use the same stats and the same model pipeline (M6).

---

## 6. Implementation plan

### 6.1 New files

| File | Responsibility |
|---|---|
| `Data/ShipLayoutAnalysis.cs` | Pure analysis: COM, inertia, handling, thrust line, power BFS and loss, heat, coverage, vital exposure, system adjacency graph. `Analyse(ShipDesign)` with an LRU cache (256), keyed on `LayoutSnapshot()+"|"+RulesVersion+"|"+TechStamp` (a hash of the few techs that change stats) |
| `Data/ShipSynergies.cs` | `SynergyRule`/`Selector` tables, JSON overlay, `Evaluate(design, analysis) → List<SynergyHit>, Dictionary<group, SystemMods>, ShipMods`, `RulesVersion` |
| `Data/StrategicMaterials.cs` | `MaterialDef` table (id, name, colour, sheen, tier, cap, icon) |
| `Systems/StrategicStock.cs` | Stock, save capture and apply, notifications, Transmute |
| `Data/ShipComponentsExotic.cs` | `static partial class ShipComponents`: `BuildExotic()`, holding the 4 basic and 14 exotic blocks |
| `Systems/TechContentExotic.cs` | Exotic and basic-block techs, reveal predicates |
| `Systems/ShipCrits.cs` | Runtime crits, volatile rolls and timed debuffs (not saved, like `Magazines`) |
| `UI/ShipDesignerWindow.Synergy.cs` | `partial class ShipDesignerWindow`: gauges, overlays, link lines, glow, synergy panel, hover deltas, materials have/need |
| `Visual/ShipSignature.cs` | Per-unit look derived from `BuiltStats` |
| `Visual/ShipModelGen/*.cs` | Model pipeline (M1–M6, §7) |
| `UI/ShipBalanceAudit.cs` | Sandbox audit |

### 6.2 Data added to `ShipDesignStats`
```csharp
public LayoutAnalysis analysis;          // physics + synergy result (shared, read-only)
public float handling = 1f, heatRatio, thrustAlign = 1f;
public float[] coverage = new float[4];  // bow, starboard, stern, port
public float magazineMult = 1f, capacitorMult = 1f, deepSurvey, critRisk, phaseShift, combatRegen;
public bool supplySource;
public List<SynergyHit> synergies;       // for UI
public List<string> vulnerabilities;
```
`WeaponClusterStats` gains `penetration` (default 1) and `synergyNote`.

### 6.3 Phases
Each phase compiles and ships on its own.

**Phase 0 — Prep** (after hull gating lands). No behaviour change.
- Rebase.
- Add the `partial` keyword to `ShipDesignerWindow` and `ShipComponents`.
- Add a matcher for `ComponentDef.flags`.
- Add the `cargo` and `lab` flags to the new hull-gating components (Cargo Bay ids from the other agent).

**Phase 1 — Layout analysis, read-only.** No stat effects, so zero balance risk; players start learning the model.
- `ShipLayoutAnalysis`.
- Designer gauges: heat, handling, coverage, COM and thrust line.
- Mass and Armour overlays.
- Vulnerabilities list.
- Touches: `ShipDesign.cs` (stats fields only), the new partial UI file, and `DesignBalance.cs` (tunables).

**Phase 2 — Physics effects.**
- Thrust alignment, power-distance draw and heat penalty in `Of`.
- For designed units, `ShipPhysics.BaseTurnRate` reads `BuiltStats.handling`, and evasion is multiplied by handling.
- Coverage by facing in `CombatManager.ResolveHit` / `DesignDefence`: the signature gains a `face` parameter, keeping the old overload.
- The four basic blocks (radiator, conduit, targeting computer, magazine), with their techs and art.
- Synergy-aware `Generate`.
- `designRules` and the `Outdated` fix.
- The audit tool. Tune the constants until the audit passes.

**Phase 3 — Synergy engine and designer feedback.**
- `ShipSynergies` with the 24 rules and the JSON overlay, applied in `Of`.
- Synergy panel, link lines, tile glow, Links toggle and hover deltas.
- "Active" block-art variant.
- New StatIcons.

**Phase 4 — Runtime consumers.**
- `Magazines`: designed ships use `capacitorMult` and `magazineMult`, and their capacitor size comes from `BuiltStats.damagePerDay` instead of `Info.attack`.
- Supply-source ships (S16) feed into the carrier supply logic.
- `Survey` uses `deepSurvey`.
- Labour and mining multipliers go through the existing `ShipBays` paths.
- `ShipCrits` and Volatile Store.
- Interlocking Fire for point defence, through `pdSystems`.

**Phase 5 — In-game visuals.**
- `ShipSignature`, plus hooks in `ShipLights` (plume, glow), `ShieldBubble` (density, tint, shimmer), `RaceVfx.WeaponColour` and `ProjectileRenderer` (muzzle and charge), and heat vents.
- Works on stock FBX hulls; it does not depend on the model pipeline.

**Phase 6 — Exotic materials.**
- `StrategicStock`, including saving, the HUD chip and its tooltip.
- Sources: derelicts, comets, deep survey, ore mines and debris.
- Foundry Transmute.
- A Sandbox "grant materials" row.

**Phase 7 — Exotic techs and special blocks.**
- The 14 blocks and their mechanics:
  - phase shift and penetration in `DesignDefence`;
  - in-combat regen in `Shields.Tick` and `ShipRepair`;
  - the lance snare as a runtime debuff;
  - the drone bay ignoring `hangarOnly`.
- Material costs in build, refit and cancel.
- `uniquePerDesign` Problems.
- Sheen art and `HullMaterials` sheen.
- A materials line on shipyard design cards.

**Phase 8 — Rival parity.** The design maturity multiplier (§5).

### 6.4 Integration with hull gating
The other agent is currently editing `ShipDesignerWindow.cs`, `ShipyardWindow.cs`, `TechContent.cs`, `ShipDesign` and `UnitDatabase`.

- **`ShipDesignerWindow.cs`:**
  - Limit my edits to the `partial` keyword; about 6 call sites (in `RefreshEdit`, `RefreshGrid`, `BuildStats`, `HoverReadout`, and `Build` for the new tool row); and the "Links" and "Overlay" buttons in `row2`.
  - Their work touches the hull stepper, header and palette locking. My palette change is only a have/need suffix in `PaletteRow`.
- **`TechContent.cs`:** one line, `TechContentExotic.AddTo(all);`. New techs live in their own file.
- **`ShipDesign.cs`:**
  - My changes stay inside `ShipDesignStats.Of`, its fields, and `Problems()` (unique-per-design and material warnings, which don't block).
  - If they change `HullBalance` fields (new hull ids "Science" and "Construction", `hangarAllowed` changes), note that the analysis is hull-agnostic except for the `InteriorBudget` used in heat shed. Confirm their new hulls have an `interior` value.
- **Selectors use flags and kinds, not ids.** The Cargo Bay and Hangar ids they add must carry the `cargo` / `hangar>0` flags. S14 and S16 depend on this.
- **`UnitDatabase` / `UnitModelLibrary`:** if they add `UnitType`s for the Science and Construction hulls, the model pipeline needs an `Entry.size` for each. M1 falls back to `0.05 + 0.012 × hull.size`.
- **`ShipyardWindow.cs`:** only the materials cost line and the `CanBuildDesign` reasons.

### 6.5 Performance
- Analysis is O(tiles + edges).
  - Worst case is a Titan with about 180 interior tiles plus about 250 armour/frame tiles, so about 450 tiles.
  - That means 4 BFS passes, 4 ray sweeps per face, and a rule scan over the system adjacency graph: about 0.3–1 ms.
- Results are cached per layout string, so `Of` stays cheap for `BuiltStats`, `Outdated` and shipyard cards.
- The designer recomputes on edits and on hover-cell changes only. The hover preview clones the design once per cell change, not per frame.
- Nothing runs per frame in combat apart from table lookups.
- `ShipSignature` is computed once per unit and cached.

### 6.6 Risks
- **Merge conflicts with hull gating.** Mitigated by partial files and one-line hooks.
- **Tuning.** Heat and handling must be neutral on default designs; the audit enforces it.
- **Players not finding synergies.** Mitigated by synergy-aware defaults and the hover preview, which shows a synergy before the block is placed.
- **Live `BuiltStats` drift on old ships.** Accepted; the `Outdated` fix prevents a flood of "outdated" flags.
- **Combat headings for coverage.** `TryHeading` and `TrySimHeading` exist. If both fail, fall back to the mean coverage.

---

## 7. Generated 3D models from the designer grid

This section answers the owner's additional request.

### 7.1 Decision: what goes through the pipeline
- **Every designed ship, player or rival, of every hull class gets a generated model in all 5 civ styles.** That covers Fighter to Titan, plus the Science and Construction hulls from hull gating.
  - It replaces `ProceduralShips` and its Sandbox switch.
  - The switch becomes a Settings option, "Designed ship looks: Generated / Class art", defaulting to Generated.
- **Catalogue (non-design) ships, stations, colony ships, probes and civilian hulls keep their authored per-civ GLB/FBX.** The reasons:
  1. They are about 140 authored meshes with baked hardpoints, 3 LODs and livery surfaces, and they look better than any generated hull will.
  2. Many of them (stations, colony ships, probes) have no meaningful block layout.
  3. Hull gating is replacing catalogue warships with designs anyway, so the pipeline covers every ship the player designs.
  4. Turning catalogue types into generated layouts would throw away authored art for a worse result.
- If the owner wants rival warships to match, the optional M6 phase (§7.6) gives rivals `Generate`-built designs, so they go through the same pipeline.
- **Class art remains the fallback** whenever a generated model isn't ready yet.

### 7.2 Pipeline
New folder `Visual/ShipModelGen/`:

| File | Role |
|---|---|
| `ShipBlueprint.cs` | Pure data extracted from a layout: occupancy, systems, facings, per-cell roles, analysis, synergy links, symmetry axis, seed |
| `ShipSilhouette.cs` | Outline polygons from the cells |
| `ShipHullMesher.cs` | Height field, extrusion and bevel → vertex/index arrays (no Unity objects) |
| `ShipModuleKit.cs` | Procedural primitives as code-built array data (bevelled box, cylinder, cone/bell, dome, torus, dish, fin, prism), plus per-family module recipes |
| `CivShipStyle.cs` | 5 styles as data, with an optional `Resources/ship-styles.json` override |
| `ShipModelGenerator.cs` | Orchestrates the stages, LOD decimation and hardpoint output |
| `ShipModelCache.cs` | Async jobs, a (layout hash, civ) cache with refcounts and LRU, prewarm |

**Axes:** as in `ProceduralShips`, canvas x maps to +Z (bow) and canvas y to +X (starboard). 1 tile = 1 unit before `FitTo`.

**Stage 1 — Silhouette.**
- Run marching squares on a 2× supersampled occupancy grid of painted cells, frame and armour included.
- Deduplicate corners by key so diagonal pinches stay closed.
- Enclosed empty pockets become inner rings and are recessed as wells.
- Chamfer convex corners by `style.chamfer`, then apply `style.smoothIterations` passes of Chaikin smoothing:
  - Cryithn: 0
  - Terran: 0, with chamfer
  - Pyrothian: 0, plus jag noise
  - Aquarii: 2
  - Sylvan: 2, plus an organic wobble

**Stage 2 — Height field.**
- A distance transform from the outline gives a depth d per cell.
- `top = base(role) + style.bulk × (1 − e^(−d/style.falloff))`.
- Base heights by role: frame 0.35, armour 0.55 (Neutronium 0.65), interior components 0.7, command 1.1, reactor 0.9.
- The keel is a mirror of the top at `style.keelRatio` (0.5–0.8).
- Heights are smoothed bilinearly between cells, and side walls rise from the outline with a bevel ring (inset `style.bevel`).
- UVs are box-projected (top on XZ, sides on ZY and XY) at a texel density of 1 tile = 0.25 UV, onto the civ's panel texture.

**Stage 3 — Modules,** placed per system, primary tile first. Facing comes from `FacingOf`, with the same angle convention as `ProceduralShips`.

| Family | Module | Hardpoint output |
|---|---|---|
| Thrusters | A bell nozzle per exposed tile on the facing side (radius `0.3×√(thrust/4)`), with a housing behind. Engine Bank (S11) merges them into one shared shroud | Nozzle (pos, radius, glow = thrust share) |
| Weapons | Turret base plus barrels. Kinetic: twin; railgun: one long barrel on a heavy block; laser: lens emitter; ion: ringed barrel; missile: cell-grid box; torpedo: flush tube; spinal: a barrel running down its row to the bow; hangar: recessed side opening with a lit interior strip. Non-primary tiles get low feed housings | Gun (muzzle pos, direction, **system group**) |
| Point defence | Ball turret | Gun (group) |
| Shields | An emitter dome per system. Overlapping Screens (S4) merges a cluster into one large dome | Emitter |
| Armour | Raised panels with groove seams (vertex colour). Reactive: studs; ablative: smooth tiles; spaced: gapped plates; crystal: faceted prisms; living: rounded bumps; monolith: slabs; Neutronium: dark slabs. Citadel (S6) adds +0.1 thickness over the vital system | — |
| Reactors | Vented cap over an emissive core. Fusion: torus; antimatter: twin containment spheres; Vael: gold core | Core (for the glow pulse) |
| Sensors | Mast or dish (the deep array gets a big dish). Targeting computer: a sensor blister | — |
| Command | Bridge tower with an emissive window strip | Beacon |
| Bays | Cargo pods (cylinders), mining arms, construction gantry, science domes with antennae, magazine hatches | — |
| Radiators | Fins out of the exterior face, on their own emissive slot so they can glow when hot | Vent |
| Synergy conduits | For each active link (S1, S2, S5, S12, S22), an emissive strip along the tile path between the two systems | — |

**Stage 4 — Symmetry.**
- Find the best mirror axis as `RecomputeAxis` does: the row sum through the middle of the bounds.
- If at least 90% of tiles mirror onto the same component, seed decorative random choices (greeble variant, antenna height) by the mirrored cell, so both sides match.
- Geometry is still built per tile, so the model always matches the design exactly.

**Stage 5 — Civ decoration,** seeded by layout hash + civ:
- Terran: box greebles, antenna, hull numbers.
- Aquarii: dorsal and ventral fins, droplet domes, smooth surfaces.
- Pyrothian: spikes and lava-crack emissive seams.
- Cryithn: crystal shards on the rim, faceted.
- Sylvan: rib arches and leaf fins.

Density comes from `style.greebleDensity`.

**Stage 6 — Materials,** 3 slots per mesh:
- **Hull:** URP Lit with the civ's panel texture (256², generated in code once per civ).
- **Accent:** the player livery `CivLivery.Primary`, or the civ's accent colour.
- **Emissive:** core, nozzle and windows, in `RaceVfx` colours.
- Exotic armour panels go in a 4th submesh with the sheen material (`MaterialDef`).
- `HullMaterials.PrepareGenerated(go, tint, liveryCiv, sheen)` reuses the shared-material cache, with the slot role added to the key, so owner tint and livery behave like stock hulls.

**Stage 7 — Levels of detail.**
- **hi:** everything.
- **mid:** modules collapse to bevelled boxes plus a barrel; no decoration; smoothing is kept.
- **lo:** the silhouette extrusion plus emissive nozzle quads.
- A new `ShipLOD.AttachMeshes(root, hi, mid, lo, materials)` assembles them, using the existing transition constants.

**Triangle budgets (hi / mid / lo):**

| Class | hi | mid | lo |
|---|---|---|---|
| Fighter | 1.5k | 600 | 150 |
| Corvette | 3k | 1.2k | 250 |
| Missile Boat / Gunship / Science / Construction | 5k | 2k | 400 |
| Destroyer | 8k | 3k | 600 |
| Cruiser | 12k | 4.5k | 900 |
| Battleship | 16k | 6k | 1.2k |
| Dreadnought | 20k | 8k | 1.6k |
| Titan | 24k | 9k | 2.2k |

- The Titan budget matches the existing authored LOD budget.
- When a model is over budget, cut in this order:
  1. decoration;
  2. modules on filler tiles;
  3. merge armour panels;
  4. reduce cylinder segments.
- Keep every module at least 0.25 tile wide so it survives `ShipPixelation`'s half-resolution pass.

### 7.3 Hooking into `UnitModelRenderer` and lights
In `UnitModelRenderer.Build(u)`, this replaces the `ProceduralShips` branch:
```csharp
if (u.FromDesign && ShipModelGen.Mode == Generated && ShipModelCache.TryGet(u.designLayout, civIndex, out var gen))
{ go = gen.Instantiate(transform);  entry = ShipModelGen.EntryFrom(entry, gen); civPath = gen.Key;  generated = true; }
else if (u.FromDesign) ShipModelCache.Request(u.designLayout, civIndex, onReady: () => RebuildOne(u));  // class art meanwhile
```
- **`EntryFrom`:**
  - `modelRotation` is identity (bow along +Z).
  - `size` = the class `entry.size` × `clamp(√(tiles/refTiles(hull)), 0.85, 1.2)`. A stubby Cruiser design comes out a bit smaller than a sprawling one, while the class still sets the overall scale.
- **Pivot:** the mesh is built centred on its bounds, so the existing visual-centre pivot rule (`pivotLocal`) still holds. The pick box and `FitTo` are unchanged.
- **Hardpoints:**
  - `ShipHardpoints.Register(gen.Key, entry)` registers the generated nozzles and guns. Keys starting with `gen:` bypass the stale-rotation check.
  - `ShipLights.Init(u, identity, tint, gen.Key)` then finds plumes and muzzles with no changes.
  - Add a `group` field to `ShipHardpoints.Gun`. `TryMuzzle` takes the mount's system via `FiringArcs`, so each shot leaves from the right turret.
- `HullMaterials.PrepareGenerated` replaces `Prepare`, and `ShipLOD.AttachMeshes` replaces `Attach`.
- `ShipLights.HullRenderers` capture and the `ShipPixelation` layer moves work unchanged, since they only look at renderers.
- **Dynamic emissive** (reactor pulse, hot radiators, conduit flash on firing) goes through `ShipLights`' existing material-property-block glow on the emissive slot, driven by `ShipSignature`.

### 7.4 Async build and caching
- **Cache key:** `"gen:" + hash(LayoutSnapshot) + ":" + civ + ":" + RulesVersion`.
  - One entry holds the mesh (3 LODs), materials, hardpoints and bounds.
  - Entries are refcounted by live instances, with LRU eviction above 48 unreferenced entries.
- **Generation:**
  - Stages 1–5 are pure C# on a worker thread (`Task.Run`) and produce arrays only; no Unity API is touched off the main thread.
  - The main thread uploads with `Mesh.AllocateWritableMeshData` / `ApplyAndDisposeWritableMeshData`, at most 1 mesh per frame with a 2 ms budget.
  - Target: under 15 ms of worker time for a Titan, and under 0.5 ms on the main thread.
- **Prewarm** on designer Save, on `QueueDesign` or refit queue, and on game load for every unit with a layout. The model is then ready long before the build completes.
- **Fallback:** if a model still isn't ready, draw the class art and swap it in with `RebuildOne(u)` when it is. That is a single rebuild with no hitch.
- **Determinism:** the seed comes from layout hash + civ, so a design looks the same on every load.

### 7.5 Thumbnails and designer preview
- `ShipThumbnails.GetDesign(ShipDesign or layout, civ)` uses the same capture runner but instantiates the generated model, with the generated key as its cache key. It is used on shipyard design cards, the designer header, `UnitInfoPanel` and the Inspector for designed units (via `u.designLayout`).
- **Designer 3D preview pane (M5):** a small render-texture view in the right panel. It regenerates 0.75 s after the last edit (debounced, async) and rotates slowly, so players watch their design turn into a ship as they paint.

### 7.6 Model phases
Each phase ships on its own. M1 can start right after synergy Phase 1.

| Phase | Content | Ships alone because |
|---|---|---|
| **M1** | Blueprint, silhouette, height-field hull, one civ-neutral material, nozzle and gun hardpoints, `EntryFrom`, `ShipHardpoints.Register`; synchronous with cache; replaces `ProceduralShips` behind the same switch, now in Settings | Hull shape plus engines and guns in the right places; fully replaces the cube look |
| **M2** | Module kit for all families, 3 material slots, livery and tint via `PrepareGenerated`, per-system muzzles (`Gun.group`) | Every block type is visible on the model |
| **M3** | 5 `CivShipStyle`s plus decoration; LOD (hi/mid/lo) with budgets and decimation; size scaling by tile count | The same layout reads as 5 different civs; safe for big fleets |
| **M4** | Async worker with `MeshDataArray` upload, LRU and refcounts, prewarm hooks, class-art fallback and swap; Generated becomes the default | No hitch on launch or load |
| **M5** | Thumbnails per design; designer 3D preview; synergy conduits, merged nozzles and domes, citadel plating, exotic sheen submesh, radiator glow (each needs synergy Phase 3, 5 or 7, and is skipped until then) | The model shows synergies and materials |
| **M6** (optional) | Rivals fly `Generate` designs through the same pipeline | Full consistency for rival warships |

**Model-pipeline risks:**
- **Marching-squares edge cases** (pinches, pockets): unit-test on the legacy-converted defaults and on adversarial shapes such as checkerboards and one-tile bridges.
- **Greebles lost at half resolution:** enforce the minimum module size.
- **Hardpoint staleness guard:** bypass it for `gen:` keys.
- **Memory:** about 30–60 KB per cached mesh set, so 48 entries come to about 3 MB.
- **Livery on generated meshes:** the accent slot is set directly. `CivLivery.OnChanged` must clear the generated-material cache entries (`ShipThumbnails.Invalidate` already hooks livery changes).

---

### Critical files for implementation
- `Assets/Scripts/Data/ShipDesign.cs`: `ShipDesignStats.Of`, `Problems`, `Generate`, stats fields.
- `Assets/Scripts/Data/ShipComponents.cs`: `ComponentDef` fields, flags, the partial for the exotic and basic blocks.
- `Assets/Scripts/UI/ShipDesignerWindow.cs`: partial hooks for gauges, overlays, links and hover deltas.
- `Assets/Scripts/Visual/UnitModelRenderer.cs`: the generated-model path that replaces `ProceduralShips`. Related files: `Visual/ShipLights.cs`, `Visual/ShipHardpoints.cs`, `Visual/ShipLOD.cs`, and `HullMaterials` in `Visual/RaceVfx.cs`.
- `Assets/Scripts/Systems/CombatManager.cs`: coverage by facing in `DesignDefence` / `ResolveHit`, and crits. Related files: `Systems/UnitManager.cs` (material costs, `designRules`, `Outdated`) and `Systems/CoreSystems.cs` (saving the material stock).
