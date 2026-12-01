# Part 9: nose steering and shimmy damper

Generator `src/ProcAeroParts/Geometry/Parts/NoseSteering.cs`; file `blender/parts/steer.blend`
(`build_models.py -- --component steer`): a 2.25 in strut with the part 2 5.00-5 nose wheel, and the
same layout at 3.5 in with the wheel scaled 1.5x, each steering ±25 degrees. Plan: docs/PARTS_PLAN.md.

## What it is

Cessna-style nose steering. A steering collar turns round the fixed strut cylinder and carries the
fork (yoke, two legs, the nose wheel on its through axle, with trail), a clevis arm for the shimmy
damper and two clevis horns for the steering bungees. The shimmy damper, a small anodised hydraulic
cylinder, runs from a bracket clamped to the strut (split clamp with two bolts, an arm, a drop post,
clevis ears) to the collar's arm. The bungees, spring cartridges from the rudder pedals, run forward
from the horns to part 7 clevis fittings on a stand-in firewall. All six pins stand vertical.

In the aircraft the collar drives the lower strut through the torque links and the fork is on the
piston; here collar and fork are one turning piece and the links are left out.

## Sizing (inches; D = strut diameter)

| Item | Rule |
| --- | --- |
| Eye pins | 0.12 D rounded to 1/16, at least 1/4 (AN4 on the 2.25 in strut) |
| Collar | 0.18 D wall, from the bungee horns' plane to just above the damper arm |
| Arm and horn pins | strut radius + collar wall + 1.4 eye radii out |
| Damper and bungee lengths | their fixed ends moved out until the shortest length holds the rod by the part 10 rule (2.2 x stroke + 4 eye radii) |
| Damper bore | 0.2 D radius (0.9 in barrel on the 2.25 in strut) |
| Trail | 0.12 x the tyre radius |
| Fork legs | 0.37 in plates at the wheel's spacers, scaled with the wheel |

Results: damper 5.4-7.2 in pin to pin on the small one, 8.5-11.1 in on the large; the bungees the same.
All inferred; the arrangement is the Cessna 150/172 nose gear's, from its general layout, not from
drawings.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done |
| 3 Detail | done: split clamp and bolts, damper bracket, clevis arm and horns, fork, part 2 wheel, firewall fittings |
| 4 Function | done: ±25 degrees with damper and bungees following; collision check clean once the firewall fittings lost their grease nipples, which pointed straight down the bungees |
| owner review | waiting |
| 5 Game-ready | not started |
