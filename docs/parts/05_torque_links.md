# Part 5: torque links (scissors)

Generator `src/ProcAeroParts/Geometry/Parts/TorqueLinks.cs`; file `blender/parts/torque.blend`
(`build_models.py -- --component torque`): 5 in links on 3/8 pins (light aircraft nose), 9 in on
3/4 and 5/8 (business jet main), 20 in on 1.75 and 1.5 gear pins (airliner main), each working
through its stroke. Plan: docs/PARTS_PLAN.md.

## What it is

The pair of links that stops an oleo's piston turning in its cylinder while letting it slide. Each
link is an A-frame: a cross tube at the base on two plain bushings, two flanged I-section legs
converging on the apex, a shear web near the apex and a box rib near the base. The upper link ends
in a clevis with grease fittings; the lower ends in a lug with a long straight neck that swings in
the clevis slot. The base cross tubes sit in collar clevises on the cylinder and on the piston's
axle fitting. The cylinder, gland nut, piston and axle fitting are stand-ins until part 4.

## Sizing (inches; L = link length, pin to pin)

| Item | Rule |
| --- | --- |
| Pins, lugs, bushings, clevises | from each pin diameter (part 7 rules) |
| Cross tube width | 0.5 L unless given |
| Pin spacing | 1.8 L extended; stroke 1.1 L unless given (apex angle 128 degrees extended, 41 compressed) |
| Leg depth | 0.13 L at the base and 0.10 L at the apex, held between 1.1 and 1.8 lug radii |
| Clevis slot depth | from the closest apex angle: (apex depth + 0.1 R) / sin(angle) + 0.1 R, at least 1.3 R |
| Collar pin offset | strut radius + max(1.6 R, collar wall + 1.25 R) |

All inferred. Currey, *Aircraft Landing Gear Design: Principles and Practices* (AIAA, 1988), is the
standard reference for torque link layout; its proportions were not available, so these are chosen
for clearance and checked by the collision check and tests/PartsTests.cs.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done |
| 3 Detail | done: I-section legs, webs, bushings, grease fittings, pins with nuts and cotters or gear-pin hardware |
| 4 Function | done: full stroke; collision check clean after the upper link's apex web was pulled out of the clevis slot and the apex grease fittings moved to the side the lower link never reaches |
| owner review | waiting |
| 5 Game-ready | not started |
