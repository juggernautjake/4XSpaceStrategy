4X SPACE STRATEGY: SPHERE SURFACE / LOD / REALISTIC SCALE
Questions before building (2026-12-17)
=========================================================

How to answer: type your answer under each question after "ANSWER:".
"rec" is fine wherever you agree with my recommendation. Save the file,
then tell me in chat that you've answered.

The full spec is in docs\sphere-surface-spec.md. The build follows its
section 10 order, starting with stage 1 (spherical grid) and stage 2
(terrain generated on the grid).

WHAT THE CODE LOOKS LIKE NOW (so the questions make sense)
- The surface is already a W x H grid with H = W/2 (MapMetrics.SurfW/SurfH),
  up to about 400 x 200 cells on big worlds. That is the same shape as a
  latitude/longitude map, so it wraps onto a sphere cleanly.
- PlanetTerrainGenerator (2,460 lines) builds the terrain from 2D noise
  plus TectonicsMap and GeothermalMap. These are flat maps, so the left
  and right edges and the poles don't line up on a globe.
- PlanetViewWindow is 12,100 lines of 2D UI. It has tabs (Overview, Build,
  Survey, Orbit, Terrain, Terraform), moon panes, and overlays for power,
  city limits, support areas, hydro and contours.
- Rendering: URP 17.2, Unity 6000.2. Some LOD pieces already exist
  (GalaxyLOD, ShipLOD, BodyFog, ZoomField). There are asteroid-belt lanes
  around stars, but planets have NO rings yet.

---------------------------------------------------------------------
A. THE GRID
---------------------------------------------------------------------
1. Grid shape. Options:
   (a) Keep the lat/long grid and wrap it on the sphere. (rec)
       Every system that already works keeps working: footprints, roads,
       city limits, power, water, saves. Cells get narrower toward the
       poles, so the polar caps are unbuildable ice/rock.
   (b) Cube-sphere: 6 square faces, with even cells everywhere. Means
       rewriting all the grid code (footprints, roads, neighbours).
   (c) Hex / geodesic grid: the most "even" option, but the biggest
       rewrite, and rectangular building footprints no longer fit.
   ANSWER: (b) cube-sphere: 6 square faces, even cells everywhere. [Jacob 12-17; replaces the lat/long build]

2. Polar caps. With (a), how much of each pole should be unbuildable?
   Rec: about the top and bottom 10% of rows. They are drawn as ice or
   rock caps and used only for terrain/resources.
   ANSWER: n/a with a cube-sphere (no poles to cap). [follows from 1]

3. Grid size. Keep the current cell counts per planet (up to ~400x200)?
   Or should a cell represent a set real area (e.g. 50 km) now that
   planets will have realistic sizes? A real-area cell makes a big world
   enormous.
   Rec: keep the current counts, scaled by mass as now.
   ANSWER: Rec: keep current cell counts. [Jacob]

4. Sloped/split cells. A tile split corner-to-corner has two terrain
   types. For GAMEPLAY (can I build here, what does it yield), which
   half counts?
   Rec: each half is stored, and both are shown and highlighted. The cell
   counts as the "higher" half for building, so a coast cell that is half
   water and half land is buildable as land, but not by water-only
   buildings. Yields are split 50/50.
   ANSWER: Rec: both halves stored and shown; the higher half counts for building; yields split 50/50. [Jacob]

5. Height. Should mountains and valleys actually rise and sink on the
   sphere, or should the sphere stay smooth with height shown only by
   shading/colour?
   Rec: gentle real height up close (High setting), flat with shading
   from orbit. Buildings sit on the ground either way.
   ANSWER: Rec: gentle real height up close on High, flat with shading from orbit. [Jacob]

---------------------------------------------------------------------
B. REALISTIC SCALE AND BELTS
---------------------------------------------------------------------
6. How realistic? True scale makes planets invisible specks. The Sun is
   109 Earths wide, and Earth is ~11,700 Earth-widths from the Sun.
   Rec: true RELATIVE SIZES between planets and moons (a gas giant is
   about 11x an Earth). Distances are realistic in ORDER and spacing
   ratio but compressed so a system still fits the camera. The star is
   drawn smaller than true scale.
   ANSWER: Rec: true relative sizes, compressed distances, star drawn smaller. [Jacob]

7. Travel time. Bigger distances mean fleets take longer. Should travel
   times inside a system stay about what they are now (ships get faster
   to match), or should they get longer?
   Rec: keep them about the same.
   ANSWER: Travel should take time but never minutes to cross a system; game speed controls exist. Early game feels slow; propulsion tech (upgrades and new drive types) is the key to faster in-system and between-system travel. [Jacob]

8. Habitable zones depend on orbit distance (R = clamp(L^0.30)*40). OK
   to rescale them with the new distances so that which planets count as
   habitable stays the same?
   Rec: yes.
   ANSWER: Rec: rescale together. [Jacob]

9. Rings vs belts. Planets have no rings today. I'd add planetary rings
   (Saturn-like, of varying size, density and tilt) AND keep the
   star-orbit asteroid belts. Both would be big enough to fight inside.
   Is that right?
   ANSWER: Yes: rings for planets. Asteroid belts need a visual showing asteroids throughout the whole belt; only the largest ones (today's asteroids) have buildable surfaces. [Jacob]

10. Fighting in debris. Should rocks matter in combat, or just look
    good?
    (a) Visual only.
    (b) Rocks block shots and ships must steer around them: cover and
        ambushes. (rec, but it costs more performance)
    (c) (b) plus collision damage.
    ANSWER: (b). Player-controlled space AND ground combat run as their own game instance while the 4X game pauses: save the 4X state, load a combat scene built from the area, reload the 4X state when it ends. Coop (later): all players agree to join, or the game stays paused while anyone is in a battle. No collision damage except ramming by a much faster ship (ramming tactics possible). [Jacob]

11. How often should planets have rings? Rec: most gas giants (about
    70%), a few ice giants, and rarely rocky planets (about 5%).
    ANSWER: Rec, but gas giants ~60%, and ring size varies per planet (a Jupiter can have a large or a small ring). [Jacob]

---------------------------------------------------------------------
C. LOD AND GRAPHICS SETTINGS
---------------------------------------------------------------------
12. Quality levels. Rec: Low / Medium / High / Ultra presets, plus an
    "Advanced" section with separate sliders (LOD distance, atmosphere,
    belt density, grid detail, particles, shaders). OK?
    ANSWER: Rec: Low / Medium / High / Ultra plus advanced sliders. [Jacob]

13. Target hardware. Which PC should HIGH run smoothly on: this tower,
    LandonPC, or Raptok's machine? Roughly what GPU? Low should run on
    what?
    ANSWER: High runs smoothly on Raptok's machine (the best GPU of the group). Low end is about an RTX 2060; 16 GB RAM minimum, without using all of it. [Jacob]

14. Ships far away. Rec: model -> simple mesh -> coloured icon/billboard,
    using the same icons as the current ShipMarkers. OK?
    ANSWER: Rec, but ship markers may become the ship's outline from the designer, plus a separate size-class symbol (corvette ... battleship and beyond). [Jacob]

---------------------------------------------------------------------
D. CAMERA AND SURFACE VIEW
---------------------------------------------------------------------
15. Close-up camera angle. When fully zoomed onto the surface, what kind
    of view?
    (a) Straight down, like a map.
    (b) Tilted, so you see some horizon and curve. (rec: tilt grows as
        you get closer; middle mouse can change it)
    ANSWER: (b) tilted. [Jacob]

16. Planet spin. Should the planet keep rotating while you're on the
    surface?
    Rec: freeze the spin while zoomed in (the game still runs), and
    resume when you pull out.
    ANSWER: Coop is planned: freezing spin for one player while another watches from orbit could look wrong. Keep it looking good and cheap. [As built: the world keeps turning for everyone; the landed camera rides with it, so it holds still only for that player. Works for coop.]

17. Moons. The 2D window shows moon panes. In 3D the moons are visible
    in space, and you zoom onto a moon the same way as a planet. OK to
    drop the moon panes?
    ANSWER: Keep a button that jumps the surface view straight to the planet's moon (and from a moon back to its planet). Generic icons: a white moon; a planet icon by type (ocean, continental, barren...). [Jacob]

---------------------------------------------------------------------
E. UI, OVERLAYS, BUILDINGS
---------------------------------------------------------------------
18. Left panel contents. Rec: the left panel holds Build, Survey,
    Terraform and Overview (planet stats) as tabs. The Orbit tab goes
    away (that happens in space now). The Terrain tab (sandbox/editor)
    becomes a dev-only tab. OK?
    ANSWER: Yes (Build, Survey, Terraform, Overview). Sandbox/terrain-editor tools stay out of regular gameplay; they belong to Sandbox Mode. [Jacob]

19. Overlays, simplified. Rec: ONE "Lens" picker with:
    None / Terrain & Height / Resources / Power / City & Support range.
    Placement green/red appears automatically in build mode, and
    selection outlines are always on. Anything you'd add or drop?
    ANSWER: Rec, but City Support range and Power become ONE system, Power Infrastructure: a city supports only buildings inside its power range. Lens: None / Terrain & Height / Resources / Power Infrastructure. [Jacob]

20. Placeholder building colours. Rec: colour by category (industry
    orange, power yellow, housing blue, research purple, military red,
    resource green) and size by footprint. OK?
    ANSWER: Rec. [Jacob]

21. New Minerals icon. Ideas: (a) a faceted crystal, (b) a rough ore
    chunk with metal flecks, (c) a stack of ingots/bars. Pick one or
    describe your own.
    ANSWER: (a) faceted crystal. [Jacob]

---------------------------------------------------------------------
F. SAVES AND PROCESS
---------------------------------------------------------------------
22. Old saves. Should saves from before this change still load (I
    convert them), or is it OK if old saves stop working?
    Rec: convert them. The grid stays the same shape, so it's mostly
    straightforward.
    ANSWER: Convert them. Saves matter little while prototyping, but every future major change must convert existing saves. [Jacob]

23. Switch-over. Rec: keep the old 2D window behind a dev toggle until
    stage 10 (removal), so the game stays playable while the 3D view is
    built. OK?
    ANSWER: Rec: old 2D window behind a dev toggle until the 3D view is finished. [Jacob]

24. Checkpoints. Rec: push each finished, tested stage to main for
    Raptok, and stop for you to play-test after stages 2, 5 and 7, where
    the look and feel changes most. Or do you want to see every stage?
    ANSWER: Every stage: push each one; Jacob and Raptok tune and fix as they go. [Jacob]

25. Anything else you remember from when we wrote the spec, or want to
    change, before I start?
    ANSWER: Begin. [Jacob]
    