# Part 11: twist-aft knuckle (P-40 type)

Generator `src/ProcAeroParts/Geometry/Parts/TwistKnuckle.cs`; file `blender/parts/twist.blend`
(`build_models.py -- --component twist`): a 3 in leg on 20-tooth gears and a 4.5 in leg on 24-tooth
gears (P-40 class, 30 in wheel), each swinging 90 degrees aft. Plan: docs/PARTS_PLAN.md.

## What it is

The mechanism that lets a main gear retract aft and lie flat in a thin wing (Curtiss P-40, and in
the same spirit the F4U). The leg hangs in a housing that swings aft about the trunnion axis on stubs
in two pillow-block fittings. A bevel gear on the top of the leg meshes with a fixed bevel gear
bolted (six bolts, through a spacer) to one of the fittings, coaxial with the trunnion. The gears are
the same size with 45 degree pitch cones whose apexes sit where the two axes cross, so as the
housing swings 90 degrees the leg's gear rolls a quarter turn round the fixed one and the leg turns
90 degrees about its own axis. Down, the wheel's axle runs sideways and the wheel rolls straight;
stowed, the axle stands vertical and the wheel lies flat.

Rolling without slip at the contact point (0, rp, rp) gives the leg's spin equal to the swing, in
the housing's frame: the leg's pose is AboutY(swing) x AboutZ(swing).

## Sizing (inches; D = leg diameter)

| Item | Rule |
| --- | --- |
| Pitch radius | 1.0 D, which keeps the gear's root clear of the leg |
| Face width | 0.35 x pitch radius |
| Teeth | given (20 or 24); circular pitch p = 2 pi rp / N |
| Tooth | 0.42 p wide at the pitch line, tapering with the cone toward the apex; flanks at a 20 degree pressure angle; 0.5 x 0.6 p root depth, 0.4 x 0.6 p addendum (a tenth of the depth as tip clearance) |
| Housing | bearing ring 0.18 D thick, stubs 0.3 D radius |
| Leg | 7 D long; the part 2 nose wheel scaled to 2.3 x D / 4 (30 in tyre on the 4.5 in leg) |

All inferred; the arrangement is the P-40's as published in general descriptions, not from drawings.
The first teeth were straight boxes and overlapped near the inner end of the face, where the pitch
shrinks; then their tips sat on the mate's root; then neighbouring flanks touched off the line of
centres. Tapered teeth with 20 degree flanks and 0.08 p of backlash mesh with no overlap at any
frame, so the collision check no longer exempts the gear pair.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done |
| 3 Detail | done: bevel gears with tapered teeth, gear bolts and spacer, pillow blocks, housing and stubs, axle stub, wheel |
| 4 Function | done: swing and twist together; collision check clean, gears included |
| owner review | waiting |
| 5 Game-ready | not started |
