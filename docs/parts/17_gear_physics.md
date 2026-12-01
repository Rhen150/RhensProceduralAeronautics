# Gear physics (game-free)

Owner, 2026-11-19: "usable and polished landing gear with proper physics"; also "don't use KSA until
the jimmy tank houdini render has freed up the GPU". So the physics is built and tested offline, in
`src/ProcAeroParts/Physics/GearPhysics.cs` (no game types), for the mod to call per gear per physics
step. Tests: `tests/ProcAeroParts.Tests/PhysicsTests.cs`. SI units throughout.

Every gear's model (`GearModel.For(spec)`) comes from the same plan its mesh does: the oleo from its
static load, stroke and static pressure (the piston the mesh draws is the area that pressure needs),
the tyres from the wheel the mesh draws, the wheel count, the steering travel. The trailing-link and
twist-knuckle gears have no oleo in their plan; they get the strut an oleo gear of the same size
would have, which their shock or knuckle spring stands in for.

## Oleo strut (`OleoModel`)

- Gas spring, polytropic: `P = P_ext (V0 / (V0 - A s))^n`, n = 1 at rest, 1.1 in a landing.
- Sized by the usual ratios: the spec's static pressure is 4 x the extended pressure, fully
  compressed 3 x static. So `V0 = 12 A S / 11`, and the strut sits at 9/11 (82%) of its stroke under
  its static load.
- Orifice damper, force with the square of the closing speed: sized so a landing at the design sink
  speed (3.05 m/s, FAR 25.473) is taken by the stroke at 80% efficiency. The load factor that needs is
  `N = v^2 / (2 g eta S)`, and the damper gives `N W` at `v`, so `K = W / (2 g eta S)`. Rebound 3 x
  stiffer; a small linear term (15% of critical at the static point) settles it at rest.
- Hard end stops past full extension and full compression.

## Tyres (`TyreModel`)

- Radial: load = rated load x (deflection / rated deflection)^1.25, rising steeply past 3 x (the rim).
  The rated point: the wheel's share of the gear's static load at the drawn tyre's deflection (outer
  radius less static loaded radius, from the tyre data the wheel is built on).
- Grip: simplified Magic Formula (B 10 longitudinal, 8 lateral; C 1.9; E 0.97) on slip ratio and slip
  angle, combined on a friction circle, peak mu 0.8 (dry runway). Rolling resistance 1.5%.
- Spin inertia from the tyre's size (0.25% of its rated load in mass, as a thick ring; 6% until the in-game tow test).

## Brakes, steering, sequencing

- Brakes (`BrakeModel`): torque up to what stops the wheel's share of the static load at 0.5 g, with a
  1.2 margin, proportional to the command. Only on braked wheels.
- Steering (`SteeringModel`): the angle chases the command at 30 deg/s, inside the gear's travel.
- `RetractSequencer`: as the animation runs it. Retracting, the doors (open with the gear down) stay
  open while the gear swings up, then shut; extending, the doors open first, then the gear swings down.
  A reversed command turns the motion round from where it is; the gear only moves with the doors fully
  open. Gear 6 to 12 s (with the strut's size), doors 2 s.

## Drop test

`GearModel.Drop()`: the gear's share of the aircraft (static load / g) and the unsprung parts (10%)
dropped at the design sink speed with lift equal to weight, integrated at 20 microseconds. Tests: the
stroke is never used up, the peak ground load is 1.2 to 3.5 x static, the tyre stays under 3 x its
rated deflection, the strut settles near full extension (lift holds the weight). The catalogue report
(`blender/out/budget.txt`, "physics" rows) lists each gear's numbers.

## Phase 2: the per-step runtime (`GearRuntime`)

What the game calls each physics step, per gear. In: the squeeze (how far the ground is inside the
fully extended, unloaded wheel, along the strut), the wheel's forward direction, the ground normal,
the contact's velocity over the ground, gear up/down, brake and steering commands. Out: the force on
the vehicle at the contact, the stroke (as `GearAssembly.Pose`'s compression), wheel spin, steering
angle, and the sequencer's gear and door positions (to pose the mesh and the pod's leaves).

Strut and tyres are massless in series: the squeeze splits into stroke and tyre deflection where the
strut's force (gas, damping from the stroke's rate since the last step) equals the tyres' (bisection,
40 steps). Grip from slip ratio (wheel spin against the contact's speed along the wheel) and slip
angle; the spin integrates the grip's torque, brake and rolling resistance; the brake stops a wheel
but never turns it backwards. Below 0.5 m/s the grip blends into a damper that holds the contact still
(no creep on a slope, no jitter at a standstill). A gear not down and locked carries nothing.

Tests: rests at its static stroke and stops moving; full brakes from 30 m/s stop it in the time
0.4 to 0.8 g allows; a retracted gear carries nothing with its doors shut; sideslip pushes back across
the wheel.
