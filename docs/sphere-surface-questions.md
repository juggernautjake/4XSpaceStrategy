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
   ANSWER: (a) lat/long grid on the sphere, terrain from 3D noise. [Claude decided, 12-17: Jacob said to make the best calls for Raptok]

2. Polar caps. With (a), how much of each pole should be unbuildable?
   Rec: about the top and bottom 10% of rows. They are drawn as ice or
   rock caps and used only for terrain/resources.
   ANSWER: Rec: about 8% of rows at each pole (at least 1 row) are unbuildable cap.

3. Grid size. Keep the current cell counts per planet (up to ~400x200)?
   Or should a cell represent a set real area (e.g. 50 km) now that
   planets will have realistic sizes? A real-area cell makes a big world
   enormous.
   Rec: keep the current counts, scaled by mass as now.
   ANSWER: Rec: keep current cell counts.

4. Sloped/split cells. A tile split corner-to-corner has two terrain
   types. For GAMEPLAY (can I build here, what does it yield), which
   half counts?
   Rec: each half is stored, and both are shown and highlighted. The cell
   counts as the "higher" half for building, so a coast cell that is half
   water and half land is buildable as land, but not by water-only
   buildings. Yields are split 50/50.
   ANSWER: Rec: both halves stored and drawn; the cell's main type rules gameplay; the split is shown on the globe and in highlights.

5. Height. Should mountains and valleys actually rise and sink on the
   sphere, or should the sphere stay smooth with height shown only by
   shading/colour?
   Rec: gentle real height up close (High setting), flat with shading
   from orbit. Buildings sit on the ground either way.
   ANSWER: Rec: flat sphere with height shading for now; real displacement only on High/Ultra up close (later stage).

---------------------------------------------------------------------
B. REALISTIC SCALE AND BELTS
---------------------------------------------------------------------
6. How realistic? True scale makes planets invisible specks. The Sun is
   109 Earths wide, and Earth is ~11,700 Earth-widths from the Sun.
   Rec: true RELATIVE SIZES between planets and moons (a gas giant is
   about 11x an Earth). Distances are realistic in ORDER and spacing
   ratio but compressed so a system still fits the camera. The star is
   drawn smaller than true scale.
   ANSWER: Rec: true relative sizes between bodies, compressed distances; star drawn smaller than true.

7. Travel time. Bigger distances mean fleets take longer. Should travel
   times inside a system stay about what they are now (ships get faster
   to match), or should they get longer?
   Rec: keep them about the same.
   ANSWER: Rec: keep travel times about the same.

8. Habitable zones depend on orbit distance (R = clamp(L^0.30)*40). OK
   to rescale them with the new distances so that which planets count as
   habitable stays the same?
   Rec: yes.
   ANSWER: Rec: yes, rescale together.

9. Rings vs belts. Planets have no rings today. I'd add planetary rings
   (Saturn-like, of varying size, density and tilt) AND keep the
   star-orbit asteroid belts. Both would be big enough to fight inside.
   Is that right?
   ANSWER: Yes: add planetary rings and keep the star belts.

10. Fighting in debris. Should rocks matter in combat, or just look
    good?
    (a) Visual only.
    (b) Rocks block shots and ships must steer around them: cover and
        ambushes. (rec, but it costs more performance)
    (c) (b) plus collision damage.
    ANSWER: Rec (b), done in stages: rocks drawn first, blocking/cover next.

11. How often should planets have rings? Rec: most gas giants (about
    70%), a few ice giants, and rarely rocky planets (about 5%).
    ANSWER: Rec: gas giants ~70%, ice giants ~35%, rocky ~5%.

---------------------------------------------------------------------
C. LOD AND GRAPHICS SETTINGS
---------------------------------------------------------------------
12. Quality levels. Rec: Low / Medium / High / Ultra presets, plus an
    "Advanced" section with separate sliders (LOD distance, atmosphere,
    belt density, grid detail, particles, shaders). OK?
    ANSWER: Rec: Low / Medium / High / Ultra plus advanced sliders.

13. Target hardware. Which PC should HIGH run smoothly on: this tower,
    LandonPC, or Raptok's machine? Roughly what GPU? Low should run on
    what?
    ANSWER: Unknown: High tuned for this tower; Low must stay playable on a laptop iGPU.

14. Ships far away. Rec: model -> simple mesh -> coloured icon/billboard,
    using the same icons as the current ShipMarkers. OK?
    ANSWER: Rec: yes.

---------------------------------------------------------------------
D. CAMERA AND SURFACE VIEW
---------------------------------------------------------------------
15. Close-up camera angle. When fully zoomed onto the surface, what kind
    of view?
    (a) Straight down, like a map.
    (b) Tilted, so you see some horizon and curve. (rec: tilt grows as
        you get closer; middle mouse can change it)
    ANSWER: (b) tilted, more tilt closer in.

16. Planet spin. Should the planet keep rotating while you're on the
    surface?
    Rec: freeze the spin while zoomed in (the game still runs), and
    resume when you pull out.
    ANSWER: Rec: freeze spin while on the surface. [As built: the camera rides in the planet's own frame, so the ground holds still under you while the world keeps turning; nothing visible moves.]

17. Moons. The 2D window shows moon panes. In 3D the moons are visible
    in space, and you zoom onto a moon the same way as a planet. OK to
    drop the moon panes?
    ANSWER: Rec: drop moon panes; zoom onto moons in space.

---------------------------------------------------------------------
E. UI, OVERLAYS, BUILDINGS
---------------------------------------------------------------------
18. Left panel contents. Rec: the left panel holds Build, Survey,
    Terraform and Overview (planet stats) as tabs. The Orbit tab goes
    away (that happens in space now). The Terrain tab (sandbox/editor)
    becomes a dev-only tab. OK?
    ANSWER: Rec: Build, Survey, Terraform, Overview tabs; Orbit goes; Terrain editor dev-only.

19. Overlays, simplified. Rec: ONE "Lens" picker with:
    None / Terrain & Height / Resources / Power / City & Support range.
    Placement green/red appears automatically in build mode, and
    selection outlines are always on. Anything you'd add or drop?
    ANSWER: Rec: one Lens picker: None / Terrain & Height / Resources / Power / City & Support range.

20. Placeholder building colours. Rec: colour by category (industry
    orange, power yellow, housing blue, research purple, military red,
    resource green) and size by footprint. OK?
    ANSWER: Rec: colour by category, size by footprint.

21. New Minerals icon. Ideas: (a) a faceted crystal, (b) a rough ore
    chunk with metal flecks, (c) a stack of ingots/bars. Pick one or
    describe your own.
    ANSWER: (a) faceted crystal.

---------------------------------------------------------------------
F. SAVES AND PROCESS
---------------------------------------------------------------------
22. Old saves. Should saves from before this change still load (I
    convert them), or is it OK if old saves stop working?
    Rec: convert them. The grid stays the same shape, so it's mostly
    straightforward.
    ANSWER: Rec: convert old saves (the grid keeps its shape).

23. Switch-over. Rec: keep the old 2D window behind a dev toggle until
    stage 10 (removal), so the game stays playable while the 3D view is
    built. OK?
    ANSWER: Rec: keep the old 2D window behind a dev toggle until the 3D view is finished.

24. Checkpoints. Rec: push each finished, tested stage to main for
    Raptok, and stop for you to play-test after stages 2, 5 and 7, where
    the look and feel changes most. Or do you want to see every stage?
    ANSWER: Rec: push tested stages to main; Jacob/Raptok play-test after the big look-and-feel stages.

25. Anything else you remember from when we wrote the spec, or want to
    change, before I start?
    ANSWER: (none given)
    