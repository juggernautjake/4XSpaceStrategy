# Power grid, loading, menu and planet window — Jacob Maddux — 2026-12-13

**Source:** `2026-12-13-power-grid-loading-ui-requests.txt` (next to this file)
**Branch:** `grid-loading-ui-2026-12-13` (not compiled: there is no Unity Editor on the tower. Build before merging.)
**Status:** Done (not compiled — please build before playing)

## What was asked for, and how I read it

1. **Power grid = build range.** The 12-09 work already merged the capitol range and power grid into one
   "city limits" union (`CapitalRange.cs` + `PowerGrid.cs`). What changes:
   - Power Nodes join the limits with their own circle (radius 4), so placing one redraws the dark
     outline around the union.
   - Nodes no longer have to start inside the grid: they must be within 6 tiles of a power producer
     (capitol included) or of another node.
   - Logistics Hubs stop projecting a circle. Each hub on a grid adds +1 to the radius of the seat and of
     every node on that grid. They're already Society-gated (`SO_HUB`).
   - Build-mode range view also shows node circles. The power overlay draws electric-blue lines
     node↔node and producer↔node.
2. **Production boosters:** every support building covers a 3×3 square at base; each SUP_REACH research
   adds +1 square radius.
3. **Roads / green lines:** roads leave the power grid entirely (not members, don't conduct, never
   "unpowered"). The green feed lines drawn to every grid member are removed. Surface animations stay
   (they are already pooled, viewed-world only, and have an Off setting); the new perf overlay will show
   whether they matter.
4. **Planet window (the Inspector, single-click):** Claim removed from the player's hands, Overview
   trimmed, tabs Overview → Orbit → Terraform → (owned/ore tabs) → Info. "Why is it like this?" moves to
   Info (the renamed Climate tab).
   - *Assumption:* "the list of 4 tabs" is the unowned-world case. On owned worlds the Society /
     Production / Ores tabs sit between Terraform and Info, so Info is still last.
   - *Claim:* removed as a player action (Inspector section, Planet View ownership block, right-click
     menu, "claim it first" build gate). Ownership comes from settling with a colony ship. Save fields
     stay so old saves load. Harvest / orbit / attack / colony-ship are the existing ship orders.
5. **Solar-system labels:** type and claim lines removed. The habitability text is replaced by a planet
   icon on the right of the name banner, shown only at ≥55%: red 55–62, orange 62–70, yellow 70–77,
   yellow-green 77–85, green 85–100.
6. **Main menu:** a full-height panel docked to the left, with a slowly spinning planet of a random main
   type centred in the free space on the right.
7. **Loading:** fix the 63% freeze and the camera bob, then a new staged reveal of the whole home
   system (star grows and brightens; planets by mass; moons and asteroids together; orbit lines; 100%),
   paused throughout, with the rest of the galaxy generating behind it.
8. **Performance:** a settings toggle for a corner overlay (FPS, frame ms, game speed, top costs) plus
   periodic debug logs of the biggest per-frame costs.
9. **Monthly earnings:** only if it helps. See the answer in the closing note: it doesn't, so the
   alternative is staggered ticking.
10. **Hundreds of systems in galaxy shapes:** a feasibility answer and plan (`docs/galaxy-scale-plan.md`),
    plus selectable galaxy shapes.

## Slices

### 1. Loading: stop the stalls and the bob
- [x] Run In Background on, so an unfocused window doesn't stall loading (the 41 s / 95 s "frames")
- [x] Loading pump clamps per-frame delta, so one long frame can't jump the bar
- [x] Genesis camera framing uses the mesh radius (rotation-invariant), not the spinning AABB

### 2a. Power grid: nodes are part of the city limits
- [x] Power Node default range 4; a node's circle joins the limits union (and redraws the outline)
- [x] Node placement: within 6 tiles of a power producer or another node (no longer inside the grid)
- [x] Logistics Hub: no circle of its own; +1 radius to the seat and nodes per hub (counted per world, cap +5)

### 2b. Power grid: overlays
- [x] Build-mode range view shows each connected node's circle
- [x] Power overlay: electric-blue lines node↔node and producer↔node
- [x] Roads out of the grid; green feed lines removed

### 3. Production boosters: 3×3 base, +1 per research
- [x] Support area tier 0 = Chebyshev radius 1 (9 tiles incl. itself); each SUP_REACH adds +1

### 4. Planet window (Inspector) + labels + Claim
- [x] Tabs Overview, Orbit, Terraform, …, Info (Climate renamed; "Why is it like this?" moved there)
- [x] Overview: type Title Case; Status line gone; Surface mini-grid with hover; Moons only if any;
      Orbital (Constructs / Ships); Points of Interest only when surveyed and >0; Average temperature
- [x] "Planet type" block and ACTIONS section removed; Surface View button under the globe
- [x] Claim removed as a player action (Inspector, Planet View, right-click, build gate)
- [x] Selection label: type and claim lines gone; habitability icon on the nameplate (≥55%, 5 colours)

### 5. Main menu
- [x] Menu docked left, full height
- [x] Random-type planet spinning slowly in the free space

### 6. Performance overlay + logs
- [x] Settings toggle; corner overlay with FPS, frame ms, game speed, top costs
- [x] Timed sections around the main per-frame systems; periodic log of the top costs

### 7. Staged loading reveal of the home system
- [x] Home system generated first, then shown as it forms: star, planets by mass, moons + asteroids,
      orbit lines, 100%
- [x] The rest of the galaxy generates behind the reveal; time stays paused until the cradle is chosen

### 8. Galaxy shapes + scale plan
- [x] Galaxy shape choice (Spiral, Disc, Elliptical, Ring) in the new-game menu
- [x] `docs/galaxy-scale-plan.md`: is hundreds of systems viable, what it costs, what to build first

## Closing note (2026-12-13)

All eight slices are done on `grid-loading-ui-2026-12-13`, with branches `planet-inspector-claim-2026-12-13` and `menu-perf-2026-12-13` merged in. Nothing has been compiled, because there is no Unity Editor on the tower. **Build before playing.**

**Decisions made without asking:**
- **Power Nodes:**
  - A node is linked if it stands inside the city limits, within 6 tiles of a building that makes power, or within 6 tiles of a linked node.
  - A node goes live by link only, never by contact.
  - Each node upgrade tier adds +1 tile.
  - Logistics Hub bonuses are counted per world, not per grid, and capped at +5.
- **Old saves:** buildings that stood only inside an old Logistics Hub's circle, and pylon chains with gaps of 6–7 tiles, now sit outside the limits until a node is planted.
- **Monthly earnings:** no. A monthly tick moves the cost into one hitch per month; staggered ticking is the tool (see `docs/galaxy-scale-plan.md`).
- **Animations:** kept. Use the Performance overlay to check whether they cost anything.
- **New-game seeds:** the same seed now makes a different galaxy than before, because the cradle is forced earlier in the random stream.
- **Galaxy size:** still capped at 12 systems. The scale plan says what raising the cap needs.

**Not done:**
- "Harvest" and "attack (planet cracking)" planet orders don't exist yet. Only the existing ship orders remain on planets.
- Dev Mode detection rings still show for every system during the load. This was true before these changes.