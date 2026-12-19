# Camera controls (2026-12-18)

How the camera is driven in each view, and the rules every camera follows. Code:
`Managers/CameraController.cs` (galaxy and system views), `Managers/SurfaceCamera.cs` (landed on a world),
`Managers/FreeFlyCamera.cs` (G, fly mode), `Visual/CameraFollowShip.cs` (following a ship),
`Managers/RenderOrigin.cs` (precision), `Managers/CameraPrefs.cs` (settings, right-drag and double-click helpers).

## Galaxy and system view

| Input | What it does |
|---|---|
| W A S D / arrows | Pan. Eases in over ~0.15 s and coasts out over ~0.2 s. Speed scales with height. Shift doubles it. |
| Right-drag | Grab-pan: the point you grabbed stays under the cursor. Releasing keeps the last drag speed as a short coast. A right **click** (released without moving 6 px) still gives orders and opens the object menu. |
| Screen edge | Pans, if **Edge pan** is on in Settings (off by default). Not over a window or while a button is held. |
| Wheel | Zoom toward the cursor, eased in log space (no overshoot). Floor: just off the surface of what you follow, or 0.35 in free look. Ceiling: 2.4 x the height that frames the galaxy. Level boundaries (system/galaxy, a world's gravity) need a second notch (soft zoom resistance). |
| Q / E | Turn the view (eased). Shift doubles it. Not with Ctrl or Alt held (Ctrl+Shift+E is the dev battle spawn). |
| Middle-drag | Turn the view, 1:1 with the mouse. |
| F | Follow the selection: a ship first, else the selected world (local gravity), else the Inspector's subject. |
| Double-click | Fly there: a world = Focus it (local gravity), a ship = follow it, a star = centre it, empty map = glide the centre there (inside a world's well, the look point glides within the well). In the galaxy view, the nearest system star within 30 px is centred. This is **added** to what a double-click already did (a world's Planetary Viewer, a ship's select-all-of-class, a star's overview). Settings can turn it off. |
| Home (or the HUD's Home button) | The whole galaxy, facing north. The turn back to north now happens on the same glide instead of snapping first. |
| Alt+Shift+1..5 | Save a camera bookmark. A view riding a world or following a ship is saved as that subject, so it comes back to the world wherever its orbit has taken it; anything else is a map point, a height and a bearing. |
| Alt+1..5 | Fly to a bookmark (glide when near, cut across the galaxy, as Focus does). Bookmarks last for the session; they are not in the save file. |
| G | Fly mode (unchanged: W A S D fly, E / Q rise / sink, middle-drag looks, wheel sets speed). |
| F9 | Zoom diagnostics (unchanged). |

**Why these keys.** Every digit chord except Alt alone was already a control group's (plain = recall, Shift =
add to selection, Ctrl = bind, Ctrl+Shift = add to group, Ctrl+Alt = detach), so `ControlGroupInput` now
stands down for Alt alone and bookmarks use it. **H** is Hold position (battle keys), so "home" stays on the
Home key. **Q** used to be a second Focus key; it now turns the view, as Q / E already did on the surface and
in every viewer. The pitch in the galaxy and system view stays fixed at 55 degrees: the zoom thresholds and
framing maths in `GalaxyLOD` are solved against it (see the YAW note in CameraController). Tilt is a
surface-view control.

## Surface view (landed on a world)

| Input | What it does |
|---|---|
| W A S D / arrows (and the screen edge, if set) | Pan across the surface with momentum (ramps in ~0.1 s, coasts out ~0.15 s). Speed scales with altitude. Shift doubles it. Toward a pole it eases off from 78 degrees and stops gently at the ~87 degree limit, instead of hitting a wall. |
| Right-drag | Grab the ground and drag it (the grabbed point stays under the cursor). A right click still drops a held building or clears the selection. |
| Wheel | Altitude, eased in log space, toward the point under the cursor. Out past 2.6 radii climbs back to orbit. |
| Q / E | Turn (eased). Middle-drag turns (x) and tilts (y), 1:1. |
| Double-click a cell | Glide the view there. Not while a building is in hand (its clicks place it). |
| N | Swing back to face north and the default tilt (eased, no longer a cut). |
| Esc / Back to orbit | Climb out. The orbit camera takes the bearing you were facing. |
| `` ` `` / Ctrl+`` ` `` | Grid-type preview / render origin on-off (unchanged). |

## Settings (Settings > Gameplay > Camera)

- **Camera speed** (0.25-3): multiplies keyboard / edge pan and Q / E turning in every view.
- **Zoom speed** (0.25-3): multiplies how far one wheel notch zooms in every view.
- **Invert drag-pan**: right-drag moves the camera with the mouse instead of grabbing the map.
- **Edge pan**: off by default.
- **Double-click flies the camera there**: on by default.

Saved in PlayerPrefs (`Camera.*`), read through `CameraPrefs`.

## Rules every camera follows

- **Frame-rate independent.** Every ease is exponential on `Time.unscaledDeltaTime` (`1 - exp(-rate * dt)`),
  so it feels the same at any frame rate and any game speed, and works while paused. No `Lerp(a, b, const)`
  per frame. Rates: pan 16 in / 11 out (orbit), 14 / 10 (surface); turn 18 / 14 (orbit), 16 / 12 (surface);
  zoom 10 (capped at 9 e-folds a second for long glides); yaw glides (Home, bookmarks) 6; double-click
  glides 6.
- **Direct manipulation is 1:1.** Drags (grab-pan, middle-drag turn) follow the mouse exactly; only keys and
  glides are eased.
- **No snaps.** Following starts with a glide (`lockBlend`), leaving local gravity keeps the pose and fades
  the ride out, the dive and the climb out blend along an arc relative to the world, Home and bookmarks turn
  on the glide. Only trips across the galaxy at close zoom cut (a fly-over would be a smear).
- **A right click is a release without a drag.** `RightDrag` decides once per frame; fleet orders, the
  object menu, the patrol and orbital placement tools and the surface tools all act on `RightDrag.Clicked`,
  so a grab-pan never also gives an order.

## Precision: close follow (RenderOrigin)

The surface view already renders with the focused world at the origin (docs/surface-view.md, "Precision").
The same shift now serves the orbit camera when it follows something so closely that float rounding would
show. A ship followed at full zoom sits a few hundredths of a unit from a camera ~2,500 units from the scene
origin, where a float resolves ~0.00024: several pixels of swim on the hull.

- `CameraController.UpdatePrecise` estimates the rounding in pixels at the current range: the float spacing at
  the subject's distance from the origin, over the view's height at that range. It turns the precise frame on
  above 0.4 px and off below 0.25 px. A planet at its closest framing stays under it; a small moon or a ship
  up close goes over it.
- While on, `RenderOrigin` (follow mode) moves every scene root so the followed subject is at (0, 0, 0), places
  the camera from `CameraController.PreciseFollow`'s offset (worked out in small numbers: the ship spring's
  own offset, now kept relative to the hull in `CameraFollowShip`, or the pan within a world's well, minus the
  slant), and puts everything back exactly after the render.
- World-space LineRenderers within 3,000 units (orbit lines, move orders, the gravity grid) are **shifted**
  with the frame (their points moved for the render, put back exactly after), not hidden. Trails and
  world-space particles still sit those frames out, as in the surface view. `SpaceFx` escape pods and beacons
  draw through `RenderOrigin.ToRender`.
- Game code, physics and saves still only see true coordinates. Ctrl+`` ` `` (in the surface view) switches
  the whole render origin off for A/B checks; it applies to the close follow too.

## What to check in the Editor

- Right-click with ships selected still sends them / opens the menu; right-drag pans without doing either.
  Same for the object menu with nothing selected, the patrol tool, orbital placement and the surface tools.
- Q / E turn in the system view and on the surface; Ctrl+Shift+E (dev battle) does not turn the view; the
  ship designer's Q / E do not turn the galaxy behind it.
- Alt+Shift+1 then Alt+1 on a world, on a followed ship, and in free look; plain 1 / Ctrl+1 still recall /
  bind squadron 1.
- Double-click a world, a ship, a star (system and galaxy view) and empty space; the old double-click actions
  still happen.
- Home from a turned view: one smooth glide, ending facing north.
- Follow a small ship at full zoom at high game speed: the hull holds still (RenderOrigin follow mode), orbit
  lines and move-order lines stay in place, the gravity grid stays drawn.
- Surface: WASD momentum, pan toward a pole (slows, no wall, no spin), right-drag the ground, double-click a
  cell, N.
- Settings > Gameplay > Camera rows change the feel immediately and persist.
