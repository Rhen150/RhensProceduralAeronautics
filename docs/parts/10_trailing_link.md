# Part 10: trailing-link arm and its shock

Generator `src/ProcAeroParts/Geometry/Parts/TrailingLink.cs`; file `blender/parts/trail.blend`
(`build_models.py -- --component trail`): 8 in arm on a 1/2 in pivot (light aircraft nose), 16 in on
1 in (regional turboprop), 30 in on a 2 in gear pin (military transport), each working from 30
degrees down to 6 degrees up. Plan: docs/PARTS_PLAN.md.

## What it is

The wheel rides on an arm hinged at the foot of the leg instead of on a sliding piston, and a
separate shock between the leg and the arm takes the load. The arm is a forged A-frame (part 5
shapes): a cross tube on the pivot pin in a fork at the foot of the leg, I-section legs, a shear web
carrying a pedestal clevis for the shock's lower eye, and a boss for a through axle with a castle
nut and cotter at each end and grease fittings on top. The shock is a compact oleo: an anodised
barrel hung by its eye from a collar clevis on the back of the leg, with a charging valve, and a
chrome rod down to the arm. The leg is a stand-in.

## Sizing (inches; L = pivot to axle)

| Item | Rule |
| --- | --- |
| Pivot, axle and shock lugs | part 7 rules from their pins; axle 1.25 x pivot pin, shock pin 0.625 x pivot pin (at least 1/4) unless given |
| Cross tube width | 0.45 L; axle boss 0.55 of that |
| Arm depth | 0.16 L at the pivot, 0.12 L at the axle, held between 1.1 and 1.8 lug radii |
| Shock lower pin | on a pedestal 0.72 L along the arm, 1.5 shock lug radii above the arm's top |
| Shock upper pin | on the leg, raised until the shortest pin-to-pin length is at least 2.2 x stroke plus four eye radii, so the rod always stays well inside the barrel |
| Barrel | radius max(1.15 R, 0.06 L); rod 0.55 x that; lengths set so the barrel clears the rod eye and the rod clears the top cap at full compression |
| Travel | 30 degrees down to 6 degrees up |

All inferred; the arrangement is the usual one (for example, the trailing-link nose gear of many
regional turboprops). Shock lengths for the three sizes: 9.5-12.9, 17.9-24.5 and 33.4-45.8 in.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done |
| 3 Detail | done: A-frame with web and pedestal, axle with nuts and cotters, grease fittings, charging valve, pins |
| 4 Function | done: full travel, shock follows; collision check clean first time |
| owner review | waiting |
| 5 Game-ready | not started |
