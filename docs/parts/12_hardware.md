# Part 12: hardware (AN bolts, nuts, washers, cotter pins, grease fittings, bushings, gear pins)

Generator `src/ProcAeroParts/Geometry/Parts/Hardware.cs` (review model `HardwareShowcase.cs`); file
`blender/parts/hw.blend` (`build_models.py -- --component hw`): AN3, AN6, AN10 and AN16 joints that
assemble themselves, and 1.25 in and 3 in gear pins sliding into a clevis. Plan: docs/PARTS_PLAN.md.
Inches throughout.

## Sources and what they gave

| Item | Value | Source |
| --- | --- | --- |
| AN3-AN20 shank diameter and thread | AN3 0.190 10-32 ... AN20 1.250 1-1/4-12 | MIL-B-6812 sizes as tabled in TM 1-1500-204-23-6 (Army aviation hardware manual) |
| AN3 head | 0.375 across flats, 0.125 high | DLA fastener catalog (via a search summary) |
| AN310-3 castle nut | 0.38 x 0.38 x 0.25 | Boeing Distribution listing |
| AN310-6 | 9/16 wrench, 13/32 tall | seller listing |
| AN310-8 | 3/4 wrench, 0.546-0.578 tall | military-fasteners.com AN310-8 |

## Rules fitted to those points (inferred; tests/PartsTests.cs checks the fit)

| Item | Rule | Fit |
| --- | --- | --- |
| Head and nut across flats | max(1.5 D, D + 3/16) | exact at AN3, AN4 (7/16), AN5 (1/2), AN6, AN8 |
| Castle nut height | D + 1/16 | exact at AN3 and AN8; AN6 1/32 over the listing |
| Bolt head height | 0.6 D + 0.016 | AN3 0.13 against 0.125 |
| Castle crown | hex body 62% of the height, six slots for the cotter | usual AN310 look |
| AN960 washer | OD 1.75 D + 1/16, 1/16 thick up to 1/2 in, 1/8 above | inferred |
| MS24665 cotter pin | 1/16 (AN3-5), 3/32 (AN6-8), 1/8 (AN9-16), 5/32 (AN18-20) | from memory of the AN310 tables, not checked against a source |
| MS15001 grease fitting | 1/4-28 shank, 7/16 hex, ball head, 0.55 tall; on a boss narrower than the hex, scaled to 85% of the boss width (the small drive-type fittings) | inferred |
| Flanged bronze bushing | wall max(1/16, 0.1 D), flange max(0.05, 0.06 D) thick | inferred |

## Gear pins (above 3/4 in)

Large landing gear pins are not AN bolts. They are hollow chrome pins held by a smaller bolt down
the bore: an integral head flange (0.72 D radius, 0.16 D thick), the bore (0.28 D radius), an end
cap on the far face, the through-bolt (the AN size nearest 0.36 D) with washers, castle nut and
cotter, and a keeper tab from the head flange to an AN3 bolt in the lug face so the pin cannot turn.
The arrangement is the usual one; the proportions are inferred, no drawing was found.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done: bolt, nut, washer, cotter, fitting, bushing, gear pin, all from the size |
| 3 Detail | done: washer faces, thread chamfers, castellations, cotter eye and bent legs, keeper |
| 4 Function | done: joints assemble and come apart along the axis, rod ends swing and tilt on their balls; collision check clean |
| owner review | waiting |
| 5 Game-ready | not started |

## Rod ends (RodEnd.cs)

Spherical-bearing rod ends, female or male (with an AN316 jam nut), from the bore B alone. Two
published rod ends, RBC Spherco AR5 (B 5/16) and AR10 (B 5/8), female standard series, give every
proportion as a straight line in B that passes exactly through both:

| Item | AR5 | AR10 | Rule |
| --- | --- | --- | --- |
| Ball width W | 0.437 | 0.750 | B + 0.124 |
| Housing width T | 0.344 | 0.562 | 0.698 B + 0.126 |
| Head diameter D | 0.875 | 1.500 | 2 B + 0.25 |
| Ball diameter | 0.625 | 1.125 | 1.6 B + 0.125 |
| Length to ball centre | 1.375 | 2.500 | 3.6 B + 0.25 |
| Width across flats | | 0.875 | 1.2 B + 0.125 (one point) |
| Thread length | | 1.500 | 2.4 B (one point) |

Mounted with the ball's faces clamped between clevis ears, the housing can tilt by asin((W - T) / D)
before its face meets an ear: 7.2 degrees for AR10, against the catalogue's 8. The review rows tilt to
85% of that while swinging ±35 degrees. Sources: RBC Bearings product pages for AR5 and AR10.
