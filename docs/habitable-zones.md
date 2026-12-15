# Habitable zones, by race and by star (2026-12-15)

> "I really want you to think about what the habitable zones should be for each race depending on each kind of
> star(s) at the center of the systems... We need to have rules and stuff for what kinds of planets spawn in
> what kinds of conditions. We probably shouldn't have ice planets or big water planets next to the sun(s) of
> the system unless there is some really weird special condition that is met."

This page covers four things:

- the temperature model;
- where each race's zone falls around each kind of star;
- the rules for which kinds of planet may form where;
- the rare exceptions, and how the game names them.

The code lives in:

- `Data/ClimateScale.cs`: what each race wants.
- `Generation/InsolationRules.cs`: what each orbit gives, and the three bands.
- `Data/Habitability.cs`: race zones.
- `Generation/WorldClassifier.cs`: spawn rules.
- `Data/WorldOddity.cs`: the exceptions.

`AgentScripts/HabZoneProbe.cs` reports every number below from the live game.

## 1. Starlight → temperature

**One distance scale.** Every star has an *Earth-warmth distance*:

> R = clamp(L^0.30, 0.45, 3.0) × 40 orbit units.

Everything below is quoted in multiples of R, written `rel`. A Sun-like star has R = 40.

**Multiple stars.** A binary or trinary uses its **hottest** member's luminosity, not the sum (`StarDatabase.Recombine`). Jacob chose this earlier: a companion lights the sky but does not move the zone. It is kept on purpose. See *Risks* in the hand-off if summing is wanted instead.

**The starlight law** (`InsolationRules.KelvinAt`) has three regimes:

| Regime | rel | Law | What it means |
|---|---|---|---|
| Runaway (HOT band) | < 0.80 | plain law 288 K/√rel, with the excess over the edge ×2.5, floored at 120 °C | Inside the inner edge, oceans boil into the sky and the greenhouse runs away. |
| **Thermostat (TEMPERATE band)** | 0.80–1.55 | **288 K × rel^-0.2** | The carbonate-silicate cycle: a cool world's CO₂ builds up, a warm world's weathers out. The climate follows starlight only gently. |
| Snowball (COLD band) | > 1.55 | plain law, with the shortfall ×1.5, capped at −66 °C | Beyond the outer edge, CO₂ freezes out, ice reflects light, and the world snowballs. |

The thermostat is new. Under the plain law, the zone ran from 49 °C at its inner edge to −42 °C at its outer edge, so the outer third of the green band was full of frozen worlds. Now it runs from **28 °C to −10 °C**, plus up to 45 °C from greenhouse gases. That means liquid water is possible across the whole green band. Earth-normal (15 °C at R) is unchanged, and temperature still falls steadily outward.

**Surface temperature** = starlight + type offset (volcanic +90, ice −50, gas giant −40) + greenhouse (up to 45 °C at 7 atm) + internal heat (volcanic worlds only) + deep greenhouse above 10 atm (`PlanetTemperature.BaseCelsius`). Each world's starlight is rolled within ±5% of the law.

Starlight on the nine placement rings (the inner three are pulled in for dim or large stars):

| Ring | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 |
|---|---|---|---|---|---|---|---|---|---|
| rel | 0.36 | 0.52 | 0.70 | 0.95 | 1.30 | 1.80 | 2.55 | 3.60 | 5.10 |
| °C | 444 | 243 | 120 | 18 | 0 | −67 | −118 | −161 | −197 |
| band | Hot | Hot | Hot | Temp. | Temp. | Cold | Cold | Cold | Cold |

The frost line is at 2.2 R, between rings 6 and 7.

## 2. What each race wants: ClimateScale

`Species.idealTemp` (0..1) is turned into °C by **one** piecewise-linear curve, used for every race. Before this change there were two curves: 0.5 meant 23 °C to one race and 150 °C to another.

| unit | 0 | 0.16 | 0.35 | 0.50 | 0.65 | 0.85 | 1.0 |
|---|---|---|---|---|---|---|---|
| °C | −250 | −160 | +2 | +22 | +42 | +450 | +1000 |

**Comfort width** is a fraction of absolute temperature, not a fixed number of degrees. ±16 °C at 295 K is the same stress as ±6 °C at 113 K:

    half-width (K) = tolerance × (0.055 + 0.38 × (idealTemp − 0.5)²) × ideal (K)

A race whose chemistry sits far from temperate gets a wider band. Liquid-water races have their ideal held inside the range a biosphere can start in (5–42 °C).

The rating's temperature term is exp(−0.7·(off/width)²). It is ½ at the band edge, which is also where the zone ends.

## 3. The zones

A race's zone is the orbit range where **its own kind of home world**, with home-world air and venting, sits within ideal ± half-width (`Habitability.ZoneRel`). It is the same multiple of R around every star:

| Race | Ideal | ± | Zone (× R) | Width ratio | Rings | Ideal at |
|---|---|---|---|---|---|---|
| Pyrothians | 450 °C | 110 | **0.44 – 0.80** | 1.80 | 2–3 | 0.55 R |
| Terrans | 22 °C | 16 | **0.80 – 1.32** | 1.65 | 4–5 | 0.99 R (Earth's orbit) |
| Sylvans | 29 °C | 27 | **0.80 – 1.55** | **1.94 (widest)** | 4–5 | 0.96 R |
| Aquarii | 11 °C | 19 | **0.88 – 1.55** | 1.76 | 4–5 | 1.22 R |
| Cryithn | −160 °C | 15 | **2.25 – 2.81** | 1.25 | 7 | 2.51 R (past the frost line) |

Before this change the zones were 0.53–0.99 (Pyrothians), 0.89–1.10 (Terrans), 0.85–1.21 (Sylvans), 0.90–1.15 (Aquarii) and 0.91–1.55 (Cryithn). That put an ice race on Mars's orbit beside the Terrans.

### Per star class (orbit units; typical luminosity)

| Class | L | R | Liquid-water band | Terrans | Aquarii | Pyrothians | Cryithn | Sylvans |
|---|---|---|---|---|---|---|---|---|
| O | 50000 | 120 (capped) | none | 96–158 | 106–186 | 53–96 | 270–337 | 96–186 |
| B | 2000 | 120 (capped) | none | 96–158 | 106–186 | 53–96 | 270–337 | 96–186 |
| A | 20 | 98.3 | 78.6–152.3 | 78.6–129.7 | 86.5–152.3 | 43.2–78.6 | 221–276 | 78.6–152.3 |
| F | 4 | 60.6 | 48.5–94.0 | 48.5–80.0 | 53.4–94.0 | 26.7–48.5 | 136–170 | 48.5–94.0 |
| G | 1 | 40 | 32–62 | 32–52.8 | 35.2–62 | 17.6–32 | 90–112 | 32–62 |
| K | 0.3 | 27.9 | 22.3–43.2 | 22.3–36.8 | 24.5–43.2 | 12.3–22.3 | 62.7–78.3 | 22.3–43.2 |
| M | 0.05 | 18 | 14.4–27.9 | 14.4–23.8 | 15.8–27.9 | 7.9–14.4 | 40.5–50.6 | 14.4–27.9 |
| Black hole | — | — | none | none | none | none | none | none |

Each rolled star varies ×0.45–1.9 in luminosity, which moves these figures by L^0.3.

How the zones change with the star:

- A red dwarf's zones are close in and narrow; an A star's are far out and wide.
- O/B giants have no liquid-water zone (they burn too hot and too briefly for life to start), but each race still has a band there, and the map draws it.
- Around an M dwarf, much of the Pyrothian band lies inside the star's clearance, so few M systems offer Pyrothian worlds. That is intended: furnace life wants a bright sun.

### Home stars (`Species.homeStarTypes`)

| Race | Home suns | Why |
|---|---|---|
| Terrans | G primary (pinned), companions G/K | Sol |
| Aquarii | G, K | a steady sun, cool seas |
| Pyrothians | F, G | bright light, furnace worlds close in |
| Cryithn | K, M | a dim, long-lived sun for the longest-lived minds |
| Sylvans | G, F | photosynthesis wants light |

The zone is the same multiple of R around any of these, so the cradle always fits. Expected cradle rings:

- Terrans and Sylvans: ring 4.
- Aquarii: ring 4 or 5.
- Pyrothians: ring 2 (243 °C of starlight, plus tamed venting, gives the 450 °C ideal).
- Cryithn: ring 7 (about −160 °C).

A cradle's orbit is always an ordinary one: its eccentricity is reset.

## 4. Spawn rules

`InsolationRules.BandOf(rel, starlight)` sorts every world into a band. It reads the starlight the world actually gets, so a black hole's worlds, lit by nothing, are all COLD.

| Band | Where | May form | Never forms (unless §5 explains it) |
|---|---|---|---|
| **HOT** | inside 0.80 R | Volcanic (with plates); Barren: scorched, or a runaway greenhouse "greenhouse world" | Ice, Ocean, temperate Rocky |
| **TEMPERATE** | 0.80–1.55 R | Rocky (35% water or more, liquid); Ocean (85% water or more, liquid); Barren (airless, or below freezing: frozen rock like Mars) | Ice, Volcanic |
| **COLD** | beyond 1.55 R | Ice (35% water or more); Barren or Moon (dry) | Ocean, Rocky, Volcanic |

Further rules:

- **Gas giants** form beyond the frost line (2.2 R) on 70% of lanes the mass allowance can pay for. Inside the frost line the chance is 5% per lane, and each one is a *migrated giant*.
- **Size comes first.** Bodies of 0.5 Earth masses or less are asteroids (or small moons); giant mass makes a gas giant.
- **Moons** share their planet's distance and starlight, so they follow the same band rules.

`WorldConsistency.Enforce` checks every naturally generated world at the end of generation and re-derives any whose kind breaks its band without a named reason. Home worlds and starting options are exempt, because they were built for their race inside its own band.

## 5. The rare exceptions (`WorldOddity`)

These are derived from state that is already saved (type, eccentricity, tidal lock, tectonics, the parent's type, the orbit and the starlight), so the save format is unchanged. Each one is named in the world's description, and as a gold tag after its type on the Overview:

| Exception | Allowed where | Mechanism | How it arises |
|---|---|---|---|
| **Hot Jupiter / migrated giant** | gas giant inside 2.2 R | formed past the frost line, migrated inward through the disc | 5% per lane inside the frost line |
| **Captured ice body** | Ice in the TEMPERATE band | captured from the outer system onto an orbit with eccentricity of 0.32–0.5; spends most of its year far out, and is slowly sublimating | 3% of temperate terrestrial lanes (never the guaranteed habitable ring) |
| **Tidally heated moon** | Volcanic moon of a gas giant, outside the HOT band | forced eccentric orbit (0.26–0.4); the giant's tides knead it (Io) | 15% of a giant's moons above 0.5 Earth masses |
| **Greenhouse ocean** | Rocky or Ocean in the COLD band | a thick greenhouse or strong internal heat keeps water liquid | never rolled; only a chosen or edited world gets here |

These curiosities are legal where they are, but named because they are worth knowing:

- **Eyeball world**: a tidally locked water world in the temperate band, with an open sea under its sun and ice on its night side.
- **Subsurface ocean**: an ice world in the cold band with plates, or a moon of a giant, with liquid water under the ice (Europa, Enceladus).

**The orbit is the marker.** Ordinary planets form with eccentricity 0–0.14 and ordinary moons with 0–0.2. Only the two rolls above produce higher values (at or past 0.3 for a planet, 0.25 for a giant's moon). The classifier therefore recognises the special case again if the world is ever re-derived.

## 6. The map

**Show Habitable Zone** draws two bands:

- The star's liquid-water band, filled in green.
- The **viewing race's own band**, as two edges in the race's colour, for the actual star or stars of the system.

Worlds in either band are ringed, and the "Habitable" label counts either band too. While a starting world is being chosen, only the race's band is drawn, filled. Around an O/B giant, only the race's band is drawn. A black hole has no band.

## 7. Checking it

- EditMode: `HabitableZoneTests` covers the scale, the zone order, star scaling, clean bands, and the classifier never breaking a band. `WorldConsistencyTests` covers the cradle rings and the galaxy sweeps.
- Play Mode: `unity command script run --file AgentScripts/HabZoneProbe.cs --entry HabZoneProbe.Run`. It reports the zone table, type × band counts, illegal worlds (should be 0), special cases, and home and virtual cradles.
