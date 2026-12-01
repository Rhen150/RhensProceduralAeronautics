# Part 8: bogie beam and pitch trimmer

Generator `src/ProcAeroParts/Geometry/Parts/BogieBeam.cs`; file `blender/parts/bogie.blend`
(`build_models.py -- --component bogie`): two axles 22 in apart on a 1.25 in pivot (small four-wheel
bogie), two axles 45 in apart on 2.5 in (narrow-body), three axles 57 in apart on 4 in (wide-body
six-wheel), each pitching ±12 degrees. Plan: docs/PARTS_PLAN.md.

## What it is

The beam that carries four or six wheels under one strut. A tubular beam pivots on a pin through a
fork at the foot of the piston (a stand-in). Cross-tube sleeves at each axle carry chrome through
axles with big castle nuts and cotters, grease fittings on top and jacking cones underneath; a
towing lug sticks out of the front end. With three axles the middle one sits under the pivot and a
saddle joins the pivot tube to the beam. The pitch trimmer, a small telescoping strut from a collar
clevis on the back of the piston to a pedestal clevis on the beam, sets the beam's angle for
retraction and damps it on touchdown.

## Sizing (inches; S = spacing between neighbouring axles)

| Item | Rule |
| --- | --- |
| Pivot, axle and trimmer lugs | part 7 rules; axle 1.6 x pivot pin, trimmer pin 0.45 x pivot pin (at least 1/4) unless given |
| Beam | round tube, radius 0.85 x the axle boss radius |
| Sleeves | 2.6 beam radii wide; pivot tube 2.4 |
| Axles | out to 0.6 x track each side, track 0.8 S unless given |
| Axle nuts | the AN rules carried to any diameter (`Hardware.SizeFor`): 5 in axle, 5.06 in nut |
| Three axles | middle axle under the pivot; beam 1.2 axle-boss radii plus the pivot radius below the pin |
| Trimmer | pedestal 0.45 S/2 (or 0.5 S with three axles) aft of the pivot; top pin raised by the same rod-overlap rule as part 10; barrel radius max(1.15 R, 0.04 S) |

All inferred. The layout is the familiar one of four- and six-wheel airliner bogies; no drawing was
used. Trimmer pin-to-pin lengths: 8.1-10.4, 16.7-21.3 and 36.9-46.8 in.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done |
| 3 Detail | done: sleeves, axles, castle nuts and cotters, grease fittings, jacking cones, towing lug, pedestal clevis, trimmer |
| 4 Function | done: pitch ±12 degrees with the trimmer following; collision check clean first time |
| owner review | waiting |
| 5 Game-ready | not started |

Not modelled yet: brake torque rods (one per brake, from the brake housing to the strut). They come
with the brakes when the bogie is assembled with wheels.
