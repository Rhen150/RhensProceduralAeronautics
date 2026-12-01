# Part 2: nose wheel and tyre (Cessna class)

Generator `src/ProcAeroParts/Geometry/Parts/AircraftWheel.cs` (`WheelSpec.Nose500x5`, the part 1
generator with `Brake: false`); file `blender/parts/wheel_500_5.blend`
(`build_models.py -- --component wheel_500_5`). Plan: docs/PARTS_PLAN.md.

## The real parts

| Part | Number | Used on |
| --- | --- | --- |
| Tyre | Goodyear 5.00-5, 6 ply, tube type (505C61-8 and its siblings) | Cessna 150/172 nose and many light aircraft |
| Wheel | Parker Cleveland 40-77 two-piece nose wheel, 5.00-5 | same |

## Dimensions (inches): Goodyear Aviation Data Book 2022, Data Section 4C, 5.00-5 block

| Item | Value |
| --- | --- |
| Inflated outside diameter | 13.25 max, 12.7 min |
| Section width | 5.05 max, 4.75 min |
| Shoulder diameter / width | 11.6 / 4.3 |
| Static loaded radius | 5.7 |
| Aspect ratio | 0.930 |
| Rim diameter | 5.0 |
| Width between flanges | 3.50 |
| Flange height | 0.75 |
| Minimum ledge width | 0.80 |

The data book's 5.00-5 block spreads one set of dimensions over several part-number rows, and the
PDF's text columns drift by a row; the values above are the block's, read with the column headers.
Check: (13.25 - 5.0) / 2 = 4.125 section height; 4.125 / 4.75 (min width) = 0.87, 4.125 / 4.3
(shoulder width) = 0.96, either side of the 0.930 aspect ratio.

## Inferred

| Item | Used |
| --- | --- |
| Tread | 3 grooves 0.2 wide and deep |
| Hub | 2.0 diameter, 3.9 wide; both halves capped (no brake side) |
| Tie bolts | 3 x 1/4 on a 2.9 circle |
| Axle | 3/4 hollow axle, a spacer each side out to the fork, an AN bolt through it with castle nut and cotter (the usual Cessna nose arrangement) |
| Part 1 dimensions along the axle and across the web | scaled by flange spacing / 5.0 and rim / 6.0, so part 1 is unchanged |

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done: tyre and wheel halves from the part 1 generator |
| 3 Detail | done: tread, tie bolts and nuts, valve stem, hub caps, axle with spacers, bolt, nut and cotter |
| 4 Function | done: wheel spins; collision check clean |
| owner review | waiting |
| 5 Game-ready | not started |
