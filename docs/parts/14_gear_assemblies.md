# Complete gears assembled from the parts

Owner, 2026-11-19: "can you assemble it into all of the landing gear pieces?" (the full retracting
gears), then "i also like the large 6 wheel one, and we could also use a large 2x wheel one for
steering". Generator `src/ProcAeroParts/Geometry/Parts/GearAssembly.cs`; review file
`blender/parts/asm.blend` (`build_models.py -- --component asm`), each gear animated: steer (where
it steers), retract, extend.

## One linkage for every style

The strut hangs on a trunnion pin (axis Y) in two pillow blocks. The part 6 drag brace runs from an
airframe fitting to a collar clamped round the strut; the brace's own solver (`DragBrace.Pose`)
gives the strut's swing for each knee angle, so the brace drives the motion and stays pinned at
both ends. A telescoping retraction actuator (the part 10 telescope) runs from an airframe anchor to
a lever on the strut.

| Choice | Rule |
| --- | --- |
| Brace collar | In the free band of the strut (between the trunnion boss and whatever is below), 30% of the way up (90% on the twist knuckle, whose wheel lies flat along the folded leg) |
| Brace arms | The shortest pair (1.2 to 2.6 x the collar's drop below the trunnion, upper 52%) at the flattest angle (55 to 30 degrees from vertical) that reaches the swing with the knee folded at most 155 degrees. A swing past 90 degrees needs the airframe end above the trunnion, hence the steep braces |
| Knee side | Whichever side keeps the knee further from the strut over the fold (`DragBraceSpec.FoldBack`) |
| Actuator | On the side away from the brace. Lever above the trunnion (oleo, leg) or on the back of the knuckle housing's bearing ring (twist). Stroke 0.8 x the lever's chord over the swing; shortest length by the part 10 rule (2.2 x stroke + 4 eye radii); anchor where both end lengths fit and the length stays inside the stroke all the way, the highest such point (lowest on the twist knuckle, under its bevel gears) |
| Torque links, shock, trailing arm | Turned half round from the part's own frame, so they sit aft of the brace |
| Wheels | Built at their real size and the mesh scaled (the brake and disc are drawn with fixed offsets). Hub inner face clear of the axle boss, the torque links' pin and nut, the brake, and on the steered gear the steering horns and actuators |
| Aft-folding styles | The whole gear turned half round about Z |

The actuator is a generic telescope, not the part 3 actuator: the owner's edits to part 3 live in
blender/Hydraulic_2H.blend, not in its generator.

## The gears

| Id | Style | Parts | Swing |
| --- | --- | --- | --- |
| asm_nose | Nose, forward | oleo 9,000 lb, torque links, twin 5.00-5 x 1.6 wheels on the oleo's axle | 100 deg |
| asm_nose_l | Wide-body nose, forward | oleo 40,000 lb (the bogie gears' class), A320-type rack-and-pinion steering: a toothed ring on the torque links' upper collar, a rack in a housing hung from a clamp above it, +-70 deg; twin wheels | 100 deg |
| asm_twist | P-40 main, aft | part 11 knuckle (4 in leg, 24-tooth gears, 30 in wheel); brace on a collar that swings with the housing but does not twist | 90 deg |
| asm_trail | Turboprop main, forward | part 10 trailing link (18 in arm) on a leg with a trunnion; twin braked 6.00-6 wheels on the arm | 95 deg |
| asm_bogie | Airliner main, aft | oleo 40,000 lb carrying the part 8 bogie on its piston, four braked wheels (6.00-6 x 1.8) | 90 deg |
| asm_bogie6 | Wide-body main, aft | the same, x 1.15, three axles, six wheels | 90 deg |

Bogies tilt as they retract: the pitch trimmer doubles as the positioning actuator (as on the 767
and 777) and tilts the bogie 35 degrees over the first 60% of the retraction; its stroke is sized to
reach that. Most four-wheel bogies tilt this way by a few tens of degrees; the Tu-154's, which turns
right over, is the exception.

## Status

Collision check (`tools/collision_check.py`, every pair of pieces, every other frame of steering,
retraction and extension): no contact on any of the six (2026-11-19). Fixes on the way there: the
knee breaking toward the strut (now chosen by clearance), the actuator crossing the brace (now on the
far side), the wheels' brakes (now scaled with the wheel as a mesh), the steering rods crossing the
cylinder at full lock (brackets moved out and 20 degrees forward; lock 45 degrees), and the actuator's
rod lying over its lever's ears (the lever's clevis now as wide as the rod).

Tests: `tests/ProcAeroParts.Tests/BakeTests.cs` (AssemblyTests): every piece posed and named once;
the full swing reached with the actuator inside its stroke; the brace's strut pin stays on the strut.
