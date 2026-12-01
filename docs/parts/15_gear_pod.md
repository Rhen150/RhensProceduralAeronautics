# Gear pods: the streamlined shell

Owner, 2026-11-19: the gear "still requires modular pods (like kerbal space program) with folding door
hatches and hinges", then "can you work on making the pods much more conformal? they will need to be
aerodynamic. you can work on the shell first and then the doors then finally add a frame after that,
then details." Generator `src/ProcAeroParts/Geometry/Parts/PodShell.cs`; tests
`tests/ProcAeroParts.Tests/PodTests.cs`; review file `blender/parts/asm.blend` (each gear's
"PodShell" piece, fixed in the gear's frame).

Order of work, at least five phases each: shell (this file), doors and hinges, the bay frame inside
(`BayFrame.cs`, parked behind `BAY_FRAME=1` in MeshDump until the doors are done), details and bakes.

## Shape

A half-body hanging under a flat mounting face (the face that attaches to the vehicle, KSP-style
surface attachment), running along the flight direction, +X in the gear's frame (the nose gear swings
forward to +X, the aft-retracting mains to -X).

| Element | Rule |
| --- | --- |
| Nose | Elliptical, `g = sqrt(1 - (1 - s/nose)^2)`; at least 1.0 x the pod's larger half size (W or D) long |
| Middle | Straight, `g = 1`; any length, zero allowed |
| Tail | Cubic `g = 1 - 3u^2 + 2u^3` (no slope where it leaves the middle, none where it closes on the axis); at least 2.5 x the larger half size long, so its steepest slope (1.5 D over its length) is about 31 degrees |
| Plan and side outlines | The same `g`, scaled by the half width W and the depth D |
| Cross-section | Lower half of the superellipse `|y/W g|^p + |z/D g|^p = 1`, p = 2.4 (fuller than an ellipse, holds boxy gear better, still round-bottomed) |

The tail ratio is the trade between aerodynamic and conformal: 4 x (about 20 degrees) made the nose
gear's pod 5.3 m long round a 1.3 m gear; 2.5 x gives 4.2 m. It is `PodSpec.TailRatio`, settled at
2.5 (2026-11-20): the steepest tail slope stays near 30 degrees (attached flow on a closing body of
this fineness) while the pod stays tight to its gear; one setting to change if the owner prefers.

## Fit

Every vertex of the stowed gear (`GearAssembly.Pose(s, 1)`) and its airframe fittings, grown by the
clearance (3 cm), must lie inside. The cloud is thinned first: 120 slices along X, each kept as its
outline in (|y - y0|, depth below the face), the non-dominated points only, each placed at both edges
of its slice (grown by the clearance), so a pod checked at the slice edges holds the whole slice
(`g` has one hump, so its least over a slice is at an edge).

For a candidate (where the nose ends, where the tail starts, nose and tail lengths, depth-to-width
ratio k) the least W that holds every point is

    W = max over points of ( |y|^p + (depth/k)^p )^(1/p) / g(x),   D = k W

and the candidate is kept if the ratios hold. The search is a grid refined three times round the best,
minimising volume `W D A(p) (2/3 nose + middle + 13/35 tail)`, with `A(p)` the unit half-superellipse
area. The mounting face is the highest point plus the clearance; the centreline the middle of the
cloud's Y extent.

Results (2026-11-19):

| Gear | Length | Width | Depth | Volume |
| --- | --- | --- | --- | --- |
| asm_twist | 3.59 m | 0.95 m | 0.84 m | 1.3 m3 |
| asm_nose | 4.22 m | 0.91 m | 0.96 m | 1.7 m3 |
| asm_trail | 4.90 m | 1.13 m | 1.19 m | 2.9 m3 |
| asm_bogie | 7.87 m | 2.25 m | 1.72 m | 12.9 m3 |
| asm_nose_l | 8.25 m | 1.88 m | 1.99 m | 13.0 m3 |
| asm_c5_nose | 9.16 m | 2.45 m | 2.33 m | 22.5 m3 |
| asm_bogie6 | 9.20 m | 3.85 m | 2.03 m | 30.5 m3 |
| asm_c5_main | 13.17 m | 7.51 m | 3.34 m | 125.8 m3 |

The airliner bogie's depth is set by its retraction actuator, which hangs down and forward when the
gear is stowed; a higher anchor would make that pod shallower (a gear change, not a pod one).

## Mesh and unwrap

Skin: stations closer on the nose (a quarter of them, cosine-spaced), even along the middle and tail;
32 steps round the section (16 at `Lod.Game`, stations halved too). Normals from the surface's
derivatives; at the two top edges one-sided round the section (the section is mirror-symmetric about
them, so a central difference there is zero). The skin is one chart: v the distance back from the nose
tip, u the arc length round the fullest section times `g` at the station (a cone-like unroll,
stretched only at the tips). The mounting face is a second, flat chart.

In the game the pod is a part of its own (`<id>_pod` in the catalogue's game list), with its own
atlas: 2.0 to 4.7 px/cm at 2048 or less, except the 13 m C-5 main pod at 1.0 px/cm (2048 cap).

## Tests

`PodTests`: every stowed vertex inside with 90% of the clearance, on four gears including the C-5
main; nose and tail ratios held; every skin triangle facing out of its cross-section and the top face
up; the game mesh lighter than the bake mesh.
