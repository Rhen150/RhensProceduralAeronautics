# Part 1: main wheel, tyre and brake (Cessna 182 class)

Generator `src/ProcAeroParts/Geometry/Parts/AircraftWheel.cs`; file `blender/parts/wheel_600_6.blend`
(`build_models.py -- --component wheel_600_6`). Plan: docs/PARTS_PLAN.md.

## The real parts

| Part | Number | Used on |
| --- | --- | --- |
| Tyre | Goodyear Flight Custom III 6.00-6, 6 ply, tube type, 650C06-3 | Cessna 180/182/185/206 mains |
| Wheel | Parker Cleveland 40-75B, 6.00-6 main, external brake, two-piece split | same |
| Brake | Parker Cleveland 30-52, 6" external, single cylinder, dual piston, organic lining | same |
| Disc | Cleveland 164-01501 | same |

## Dimensions (inches)

### Tyre: Goodyear Aviation Data Book 2022, Data Section, 6.00-6 table, part 650C06-3

| Item | Value |
| --- | --- |
| Rated speed / load / inflation | 120 mph / 1,750 lb / 42 psi |
| Inflated outside diameter | 17.5 max, 16.8 min |
| Inflated section width | 6.3 max, 5.9 min |
| Shoulder diameter / width | 15.45 / 5.35 |
| Static loaded radius | 6.9 |
| Flat tyre radius | 4.80 |
| Aspect ratio | 0.913 |

Built at the maximum (new, inflated) figures: 17.5 x 6.3.

### Rim: same Goodyear table, "Wheel" columns

| Item | Value |
| --- | --- |
| Rim (bead seat) diameter | 6.0 |
| Width between flanges | 5.00 |
| Flange height | 0.75 |
| Minimum ledge width | 0.85 |

Check: section height (17.5 - 6.0) / 2 = 5.75; 5.75 / 6.3 = 0.913, the table's aspect ratio.

### Brake disc: McFarlane Aviation, APS brake disc dimensions (aftermarket equivalent of 164-01501)

| Item | Value |
| --- | --- |
| Wear surface OD | 7.49 |
| Base OD | 5.49 |
| Overall height | 2.34 |
| Wear surface thickness | 0.368 |
| Bolt holes | 3 at 5/16 |

### Brake assembly: Cleveland catalogue AWBPC0001-20, p. 4-26/4-27

Single cylinder, dual piston (two 062-01500 pistons, MS28775-222 O-rings), pressure plate, back plate,
organic linings, used with torque plates 075-11700 (LH) / 075-11750 (RH). The catalogue gives parts,
not dimensions, so the caliper's size is inferred below.

## Inferred (not in the sources)

| Item | Used | How |
| --- | --- | --- |
| Tread | 4 ribs, 3 circumferential grooves 0.25 wide, 0.25 deep | Flight Custom III is a ribbed tread; new tread depth on this size is about a quarter inch |
| Tyre maximum width height | rim + 0.55 x section height | usual bias-ply section shape |
| Wheel construction | two cast halves split on the centre plane, 3 tie bolts on a 4.0 bolt circle, valve stem through the outboard half | the 40-75 is a two-piece split wheel; tie bolt count and circle inferred |
| Hub | bearing bosses 2.4 diameter, 4.6 wide overall; tapered roller bearings | inferred from the 6" wheel class |
| Axle | 1.00 diameter | inferred |
| Disc position | base bolted to the inner half's hub flange, wear face 0.4 inboard of the rim flange | fits the 2.34 overall height |
| Caliper | housing 3.0 long x 2.2 deep x 1.6 thick, centred on the disc's wear ring at the top; two pistons inboard; back plate outboard on two anchor bolts; bleeder and inlet fitting | sized to straddle a 0.368 disc with linings, two 1.25 pistons |
| Torque plate | 0.25 thick plate on the axle, reaching up to the caliper | drawing not public |

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done: tyre (Goodyear section), wheel halves (rim seat, flanges, web, hub), disc (cup per the APS table), caliper, torque plate, axle |
| 3 Detail | done: 3 tread grooves, 3 tie bolts with nuts, 3 disc bolts, valve stem, hub cap, bleeder, inlet fitting and line, anchor bolts with nuts, linings |
| 4 Function | done: tyre, wheel halves, disc and hardware spin; brake, torque plate and axle stay. Collision check clean at every frame after two fixes: the anchor bolts first ran through the disc's wear ring (moved past its outer edge), the back plate and outboard lining reached the disc's cup wall (raised onto the wear ring), then the bolts touched the tyre's inboard sidewall (shortened and lowered) |
| owner review | waiting |
| 5 Game-ready | not started |

## Sources

- Goodyear, *Aviation Data Book 2022*, Data Section (goodyearaviation.com/resources/pdf/Data-Section-2022.pdf).
- Parker Hannifin, *Cleveland Wheels & Brakes Product Catalog* AWBPC0001-20/USA, Dec 2016 (aircraftspruce.ca copy).
- McFarlane Aviation, *APS Brake Disc Dimensions* (mcfarlaneaviation.com/articles/aps-brake-disc-dimensions).
