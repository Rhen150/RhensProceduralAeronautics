# The KSA mod: gear pods in the game (physics phase 4)

Owner, 2026-11-19: "usable and polished landing gear with proper physics"; KSA only once the Houdini
render has freed the GPU (it had by 2026-11-20). Project `src/ProcAeroParts.Ksa` (StarMap code mod
plus KSA content, Rhen's Airships mod as the template; KSA 2026.11.16.5901).

## Pipeline

1. `tools/MeshDump` writes the catalogue and `blender/out/pods.json` (each pod's door leaves: hinge
   axis, opening angle, sense). The gear list is `GearCatalog.Gears`, shared with the mod.
2. `blender/bake_part.py --cpu` bakes every `asm_<gear>` and `pod_asm_<gear>` (normal, AO, albedo, ORM).
3. `tools/export_ksa.py` (Blender) writes one glb per gear, every game piece its own mesh named
   `ProcAeroParts_<gear>_[Pod_]<Piece>` with no node transform (KSA never walks the node graph), the
   bake atlas as UV0; copies the textures; writes `parts.json` (pieces, rest poses).
4. `tools/gen_ksa_xml.py` writes `ProcAeroPartsAssets.xml` (atlases, materials, one sub-part per piece,
   tyre cylinder colliders 4 cm under the tyre, a box collider round the pod, one part per gear with
   its connector on the pod's mounting face) and `ProcAeroPartsGameData.xml` (name, Landing tag, mass
   3.5% of the gear's static load, surface attach). Sub-parts are append-only once shipped.
5. `tools/deploy_ksa.sh` builds and installs into `My Games/Kitten Space Agency/mods/ProcAeroParts`
   (refuses while KSA runs) and enables it in the manifest.

Meshes and textures are generated (`src/ProcAeroParts.Ksa/Meshes`, `Textures`; not in git).

## Hand-made fairings in the mod (2026-11-22)

Owner: "see if you can get them into the game once you're done." Rhen's hand-made fairings
(docs/parts/21_shell_structure.md) take the generated pods' place in the mod, gear by gear, with no
change to how the mod poses things:

- `blender/out/fairing_doors.json`, written from the open Blender file over the MCP at frame 1: per
  gear the gear root's world matrix in the review scene, and per door its hinge line (a point and
  an axis) and the opening angle its pivot is keyed to (70 degrees, signed).
- `tools/export_ksa.py`, `fairing()`: reads `blender/bake/shell_asm_<gear>.blend` (the baked targets
  of `tools/shell_bake.py --frames`), moves the geometry into the gear's frame and joins it into the
  pod's piece names: "PodShell" for everything fixed, "PodDoor<i>" per door (skin, hinges, slot
  covers). A fairing baked into two sheets has a second mesh a piece, "<piece>_in". It writes the
  three maps the material takes from the bake's five (albedo is the colour map; ORM is occlusion,
  roughness and metal in R, G, B) and each piece's bounds into `parts.json`, and writes the door
  leaves to `src/ProcAeroParts.Ksa/pods.json` (hinge a, b = a + axis, open_deg, sign). A gear with no
  baked fairing keeps its generated pod.
- `GearParts.Pose`: a piece named "PodDoor0_in" turns with the leaf "PodDoor0".
- `tools/gen_ksa_xml.py`: the box collider, the mass box and the connector (top face, middle of the
  length) come from the fairing's own bounds.
- `tools/deploy_ksa.sh` no longer copies `blender/out/pods.json` over the mod's.

Deployed 2026-11-22: 8 gear parts, 368 sub-parts, 136 MB (the fairings' sheets are 2048 PNGs).
NOT yet run in the game. To check on the first launch: the fairings sit round the stowed gear, the
doors swing the right way about the right edges, the textures are the right way up, the small nose
gear steers (it gained a steering collar, +-35 degrees), and the test craft still pass
(`tools/scenario_ksa.sh`; the pods are a different height now, so the "down on its pods" figure
will differ). The sub-part lists changed: any save holding the old gear parts would not load, and
only the mod's own two test craft held them (regenerated).

## First look in the game: every piece on its side (2026-11-22)

Owner: "the translations are all incorrect ... everything looks like it's on its side." The automated
test had passed three times; it measures forces and heights and cannot see a mesh. Screenshots showed
each piece in the right place but rolled a quarter turn about its own X: the leg lying flat, the
fairing's opening facing sideways, the doors flat on the grass.

Cause: KSA takes a glb's vertex axes as the piece's own axes and does no up-axis conversion. The
export wrote glTF's Y-up (`export_yup=True`), on the untested belief that KSA turned it back. Fixed
in `tools/export_ksa.py` with `export_yup=False` (vertices written as they stand: X forward, Y left,
Z up). No visual check had ever been made before this date, so the old generated pods had the same
fault.

`tools/scenario_ksa.sh --keep` leaves KSA running after the test, for Rhen to look.

## KSP gear parity (Rhen's goal, 2026-11-22)

Owner: "keep working until the gear have the same functionality as landing gear in KSP", and "for the
goal they don't need lights". Against a stock KSP gear's right-click menu:

| KSP gear | Here | State |
|---|---|---|
| Extend / retract, toggle key | G for every gear; "Down" per gear in the panel | built 2026-11-22, per-gear part not yet run in the game |
| Brakes key and action | B holds, parking brake in the panel | in the game since 2026-11-20 |
| Brakes on/off, brake strength 0 to 200% | `GearTuning.Brakes`, `BrakeGain` | built, offline tests |
| Steering on/off, invert | `GearTuning.Steering`, `SteerInvert` | built, offline tests |
| Steering angle limiter | `GearTuning.SteerLimit` (share of travel) | built, offline tests |
| Spring and damper strength | `GearTuning.Spring`, `Damper` (multiples of design) | built, offline tests |
| Friction control | `GearTuning.Friction` (multiple of mu 0.8) | built, offline tests |
| State kept in the save | `GearStore`: `My Games/Kitten Space Agency/ProcAeroParts/gear.json`, by vehicle Id and gear ordinal; a gear saved up loads up (`RetractSequencer.Snap`) | built, not yet run |
| Lands on pads and buildings | over a launch pad the springs take its deck (`GearParts.PadDeck`); KSA 2026.11 gives collision to nothing else on the ground but clutter (rocks, trees), which the tyre colliders meet rigidly | built, not yet run |
| Start retracted from the editor | a window in the editor (`GearPanel.DrawEditor`, shown while `Program.Editor` is set) with one box per gear; the first craft whose gear is first seen afterwards takes it (`GearParts.EditorStartUp`), over the store | built, not yet run |
| Wheel stress and breaking | `GearRuntime.Broken`, `PeakStress`: over 1.5 times the design drop's peak load for 0.05 s the gear fails and carries nothing; "Can break" and "Repair" in the panel; kept in the store | built, offline tests |
| Lights | excluded by Rhen | |

`GearTuning` lives on `GearRuntime` (`src/ProcAeroParts/Physics/GearRuntime.cs`); all at 1 the gear
behaves exactly as before (the strut's force is only split into rest and speed parts when a multiple
is set). Tests: `tests/ProcAeroParts.Tests/GearTuningTests.cs`. The panel
(`src/ProcAeroParts.Ksa/Ksa/GearPanel.cs`) has one fold-out per gear. The in-game test neither reads
nor writes the store (`GearScenario.Running`).

The collision world, for whoever goes further (read from the decompiled game, 2026-11-22): each
vehicle is one Bepu body in its bubble's `ConstraintSim` (`vehicle.TryGetClutterStatics(out _, out
sim)`, null when the craft is alone on rails or away from the ground); the terrain there is a small
patch triangulated from the same height map the springs read; the nearest launch pad within 300 m is
a static; the game never ray casts the simulation. A ray cast from the `PrepareWorker` prefix would
be safe (the sims are stepped only inside `VehicleUpdateTask.Run`) and would add clutter and other
vehicles under a wheel; not done, the pad deck covers the case that matters.

## Runtime

- `GearParts`: per gear part a `GearRuntime` (docs/parts/17_gear_physics.md). Each physics step: the
  tyre bottom's height over KSA's terrain height map (pads and buildings are not seen by the springs;
  the tyre colliders meet them rigidly, as in Airships), the squeeze along the strut, the contact's
  velocity, forward turned by the steering; the runtime's force is kept for the forces hook. Every
  piece is posed: the gear from `GearAssembly.Pose` (retraction, stroke, spin, steering), door leaves
  about their hinges, shell, frame and hinges fixed. Steps over 0.05 s (physics warp) hold the strut.
- `GearHooks`: prefix on `Vehicle.PrepareWorker` (Priority.Last) steps the gear and registers the
  forces under the bit pattern of the craft's `TotalVolume` (nudged by one in the last place only when
  another geared craft holds it); postfix on `PhysicsStates.ComputeDerivatives` adds them with
  `Disturbances.AddForceBody` about the centre of mass.
- `GearKeys`: G toggles all gear, B holds the brakes, KSA's yaw keys steer (full travel to 5 m/s,
  15% at 40 m/s, SPEC 7.2). `GearPanel`: gear down, parking brake, each gear's state, doors, stroke,
  load, steering.

## The in-game test (physics phase 5)

`tools/scenario_ksa.sh` (Rhen's Airships scenario.sh, for this mod; KSA takes over the screen, so
ask Rhen first) deploys, writes `logs/procaeroparts_scenario.txt`, launches StarMap, waits for
`SCENARIO END` in the log and prints the verdict; it refuses to run while KSA is open and restores
`settings.toml`. `GearScenario.cs` spawns `GearPodTest1` (`tools/make_testcraft.py`: a stock large probe
core with the nose gear pod ahead and two trailing-link pods behind) 2 m above the ground by LC-39A and
checks: it settles on every gear after the drop; the gear retracts with the doors shut after; it
extends and stands on every gear again. Each step logs every gear's stroke, load and doors.

## In-game results (2026-11-20, KSA 2026.11.16.5901)

Four launches of `tools/scenario_ksa.sh` (GearPodTest1, 549 kg, three pods sized for 4 t each):
1. The mod loads, both hooks install, all 8 gear types load, the craft spawns with its 3 gear units,
   every leg points straight down (leg.up 1.00). FAIL: it bounced from gear to gear (6 to 16 kN spikes
   on a 5.4 kN craft). Cause: a gear sized for 4 t barely moves its strut under 183 kg, so the stiff,
   undamped tyre took the load, and KSA applies the force once per 1/60 s step.
2. Fix (`GearRuntime`): tyre radial damping at 40% of critical for the mass the gear carries, and no
   more push per step than stops the closing speed in one step and holds twice that weight; the mod
   passes each gear its share of the craft's mass. Offline test `ALightCraftSettlesAtSixtyHertz`.
   Drop, retract and extend then passed, but the extend check was too loose: the craft lay on its pods
   with the struts bottomed, because KSA had put it on rails while it sat still.
3. Fix (`GearHooks`): while any gear or door moves, or the gear pushes, the craft is kept awake
   (`SetOnRails(false)`, motionless clock at zero, as Airships does); the test now also requires the
   craft back at its drop height with no strut bottomed.
4. PASS: settles at 1.46 m (centre of mass over the height map); retracts in 8.0 s, doors shut, the
   craft down on its pods at 0.75 m; extends in 8.0 s and lifts it back to 1.46 m, still, no strut
   bottomed, not on rails.

5. Braking added to the test (a test-only tow at the centre of mass to 4 m/s, a 3 s coast, full
   brakes), moved to the Shuttle Landing Facility runway (by LC-39A the craft rolled into the pad).
   The tow reached only a third of its push: the tyre model's wheels weighed 6% of their rated load,
   and spinning them up ate the push. Corrected to 0.25% (a 737 main tyre is about 41 kg for 20 t);
   that light wheel then diverged under the explicit spin update at 1/60 s, so the free wheel is now
   implicit (the grip is what brings it to rolling this step, within friction) and braking
   quasi-static (locked and skidding at the sliding friction if the brake out-holds the grip, rolling
   with the brake's torque on the ground if not). Offline tests at 60 Hz for both.
6. PASS, all of it: settles at 1.46 m; retracts in 8.0 s onto its pods (0.75 m) and extends in 8.0 s
   back to 1.46 m; the tow gives 1.25 m/s/s of its 1.5; coasting loses 0.24 m/s/s; full brakes stop it
   from 3.3 m/s in 1.0 s (0.33 g, the mains' brakes only), on every gear throughout.

7. Steering: GearPodTest2 (the wide-body nose gear, rack-and-pinion +-70 deg, with two trailing-link
   mains, levelled so every tyre stands at the same height) in a "roll" mode (`scenario_ksa.sh
   GearPodTest2 roll`: drop, tow, coast, brake, steer; no retract on the ground, as its pods hang at
   different heights and it rolled over sitting on them). Found and fixed on the way: the heavy nose pod
   broke off a 2 m drop (spawn now 0.3 m up); a craft resting on rails ignored the tow (woken while
   towed; in play KSA wakes it for thrust); KSA re-railed a craft as soon as it was woken (the motionless
   clock now resets too, and a parked craft may still rest); and the yaw keys steered the wrong way
   (the gear's angle is positive to the left; yaw right now steers right).
8. PASS, both craft. GearPodTest1: settles, retracts and extends (8.0 s each), tows, coasts at
   0.24 m/s/s, brakes at 0.34 g. GearPodTest2: settles, brakes at 0.20 g (its mains carry less of the
   weight), and 30 deg of left steering at 3 to 4.4 m/s turns it 74 deg in 5 s (wheelbase 6.5 m: about
   what the geometry gives), upright throughout.

Not covered: a landing at speed (the drop is 0.3 m, the offline drop test covers 3.05 m/s).

## Earlier notes (before the first run)

Everything above compiles against the game and deploys; none of it has run in KSA. To check in one
launch: the parts appear in the editor (Landing), attach to a hull, the pieces sit where they should
(axes: the generator's X forward, Z up as the part's assembly axes; glTF exported Y-up), G retracts
and extends with the doors sequencing, the craft rests on the springs at about 82% stroke, brakes stop
it, yaw steers. The log is `My Games/Kitten Space Agency/logs/ProcAeroParts.log`.

## KSP gear parity run in the game, and a smoother ride (2026-11-23)

The in-game test (`tools/scenario_ksa.sh GearPodTest1`) now also checks, after the steering turn:
one gear sent up and down on its own while the others stay down; a gear's saved state (up, and all
nine settings) written to `gear.json` and read back from the file; the launch pad decks (83 found on
Earth); and that no gear broke over the whole run with breaking on (stress peaked at 21 to 46% of
breaking). All pass. Not covered by the automated run, and still to be looked at by eye: the panel's
sliders and the editor's "start retracted" window.

A craft spawned on a launch pad cannot test the deck: KSA holds it on rails, standing for launch.
The deck code is for a craft that rolls or lands onto a pad.

Owner's report: the craft stuttered up and down while driving, and bounced when the gear finished
extending under it. Two changes in `GearRuntime.Step`:

- The tyre's normal force is taken implicitly (the force that holds at the end of the step). A tyre
  sized for its design load under a light craft has a natural frequency past what an explicit 1/60 s
  step follows. Measured in the game on the 549 kg test craft, old against new: up and down speed
  while coasting 19.6 cm/s RMS against 1.8.
- A gear that locks down already pressed into the ground gives the squeeze it locked with back
  gradually (1.5 of what is left per second, between 0.05 and 0.5 m/s). Overshoot over the resting
  height after extending: 6.7 cm before, none after.

The test logs both as `SCENARIO RIDE` lines.

## Gear on a launch pad (2026-11-23)

`GEAR_LOCATION=pad1 bash tools/scenario_ksa.sh GearPodTest1` spawns the test craft on launch pad 1
(`pad` or `padN` picks from the list the test logs as `SCENARIO PAD`). Earth has 83 landmarks flagged
as launch pads on Rhen's install: 1 to 5 are the stock sites (the Cape at 28.6083, -80.6041,
Vandenberg, Boca Chica, Kourou, Mahia), each with a 108 m footprint and a deck 1.75 m over the
terrain; the other 78 are at -3.08, 37.28, Rhen's catapult airfield.

On pad 1 the whole routine PASSES on the deck: the craft drops onto it and every gear carries
(centre of mass 1.45 m over the deck, the same as on open ground), retract, extend, taxi, 0.29 g of
braking, the steering turn, one gear on its own; ride 0.5 cm/s RMS; stress peaked at 23% of breaking.
The deck is taken as flat at `GroundOffset + SurfaceHeight` anywhere inside the footprint, as the
game's own spawn code does. Not tested: the edge of a deck, or a pad whose real surface is not flat.

On pad 0 (the catapult site, deck 95.83 m over its terrain) the craft is on rails from the first frame
and is turned onto its tail within a quarter of a second; no gear carries. Something at that site
takes hold of a craft spawned there (Rhen's LaunchCatapult mod is the likely one); not looked
into.

### The pad's real surface (later on 2026-11-23)

Rhen was right that the gear floated beside a pad: `PadDeck` took the pad as one flat deck across
its whole footprint circle (108 m on the stock pad). `PadSurface.cs` replaces it in
`GearParts.ContactOf`: a ray is dropped from 1.5 m above each tyre's bottom onto the pad's own
collision shape (`StaticObject.CollisionShape`, a Bepu `BigCompound`, through
`ConstraintSim.ReadOnlyShapes` and `BigCompound.RayTest`), in the pad's frame (X up, Y east, Z north,
origin at the pad's place `GroundOffset` up, as `ConstraintSim.UpdateStaticObjectCollider` sets it).
Where nothing is hit the terrain decides. If the ray test ever throws, the mod falls back to its own
copy of the pad's boxes for the session. `PadDeck` remains only for the test's reports.

The test logs the stock pad's profile (`SCENARIO PAD 1 surface ...`): a raised deck about 1.6 m over
the pad's origin and some 40 m across north to south (narrower east to west), on a slab about 0.2 m
under the origin out to roughly 80 m. In the game:

- at the centre the craft still stands 1.45 m over the deck and passes drop, retract, extend, brake;
- 60 m north of the centre, where it floated at 3.20 m over the height map before, it now rests at
  1.51 m, on the slab;
- towed on from either spot it meets the deck's real edge: off the centre it drops off (the test's
  "ride" figure there is that fall), from the slab it is stopped by the deck's side.

Only launch pads have collision in KSA 2026.11.16; scenery added with collision later would need the
same treatment.

### Bumps (offline, `GearBumpTests`)

One gear with its share of mass, stepped at 1/60 s, over a step in the ground under its tyre:

| Bump | Speed | Mass on the gear | Peak load | Craft rises | Off the ground |
| --- | --- | --- | --- | --- | --- |
| 2 cm x 0.5 m | 5 m/s | design | 1.32 x weight | 0.9 cm | never |
| 5 cm x 0.5 m | 5 m/s | design | 1.88 x | 2.6 cm | never |
| 5 cm x 0.5 m | 30 m/s | design | 1.88 x | 0.4 cm | never |
| 10 cm x 1 m | 10 m/s | design | 2.00 x | 6.0 cm | never |
| 5 cm x 0.5 m | 5 m/s | 15% of design | 2.02 x | 1.5 cm | never |
| 10 cm x 1 m | 10 m/s | 15% of design | 2.02 x | 2.6 cm | never |

The gear meets the ground at one point under each tyre, so a bump only pushes up: a step's face gives
no push back along the ground. A tall step is met by the craft's own colliders (the tyre colliders
are 4 cm smaller than the tyres, the pod has a box), as at the pad deck's side above.

### Wheels stopped and broken by small bumps on the pad (2026-11-23)

Owner: "the wheels are still getting easily destroyed and stopped by tiny bumps on the launch pad".
Two causes, both in how the gear met the pad's real pieces once `PadSurface` made them count:

- **The tyre colliders.** Each tyre sub-part carried a cylinder collider only 4 cm smaller than the
  tyre. The gear's own model holds the tyre's bottom at the ground, so that collider rode 4 cm (less
  the tyre's squash) over it, and it does not turn: any lip or kerb taller than that hit it like a
  block, stopped the craft, and the game's crash check broke the part on the tiny contact. They are
  now 0.6 of the tyre's radius (`tools/gen_ksa_xml.py`): a last resort for a collapsed gear.
- **One point under the tyre.** The ground was read under the tyre's bottom alone, so a step arrived
  whole in one physics step. `GearParts.ContactOf` now reads it at five places along the rolling
  direction, out to 0.8 of the radius, each against the tyre's round surface there, and takes the
  closest: a wheel starts to climb a bump when its curve reaches it. `PadSurface` starts its ray
  0.6 m up (it was 1.5 m, high enough to land on things over the wheel) and ignores a ray that
  starts inside a piece (a wall beside the tyre, left to the craft's colliders).

In the game, 60 m north of the Cape pad's centre, where the craft "ran into something" and could not
be towed before: it now rolls across the slab's pieces (its centre of mass climbs from 1.51 to 1.69 m,
ride 16.6 cm/s RMS over the bumps), brakes at 0.29 g, makes the steering turn, and ends with every
gear pod aboard, stress peaking at 33% of breaking.

## The flight assist and the heading hold (2026-12-01)

Rhen: "can you do some work refining the hold flight assist feature? it wasn't working well for me. keep
working until it is robust and easy to use."

### What was wrong

- **The plain assist (RATE) could not hold a craft after take-off.** It held attitude with a push in proportion to
  the drift, eased by the square of the speed, and had no trim. Just after lift-off, gathering speed, the Concordia
  and Rhen's SimplePassenger sank their noses a degree a second and flew into the ground six seconds later.
  `WingFlight.Assist` now learns a trim per axis (`TrimRate`, `TrimMost`; only in the air), and the pitch gains
  have a floor set from what the craft's elevators can do here and now (`PitchFloor`, `Flight.Control`).
- **The heading hold's pitch law was brittle.** It asked for a load from `Flight.GPerStick` and learned its trim
  only within 3 degrees of the climb wanted. It is now a climb-angle loop on a pitch-rate loop (`HeadingHold`:
  `PathRate`, `PitchW`, `PitchZeta`, sized from `Flight.Control`, the integral being the trim), with the climb
  target eased in at `RefRate` and the path's rate of change damped (`GammaDamp`).
- **It came on too late.** It waited for 150 m over the ground and 15 s off it. Now: 2 s off the ground,
  `MinOnM` up and 20 % over the stall (`OnOverStall`), so it can fly the climb-out. Near the ground (`GroundM`) it
  keeps the climb from going much below level, and switched on there it climbs at least 5 degrees.
- **It started with a jolt.** It took the assist's instantaneous stick as its trim; just after rotation that was a
  hard push and the cabin flyer dived. It now starts from the assist's learned trim (`WingFlight.PitchTrimOf`).
- **Turns were slow.** Bank is allowed to `BankMostDeg` (40) where the speed allows.
- **Easier on the panel (FlightHud).** HOLD HEADING also switches the assist on; heading and climb have `<` `>`
  arrows (5 and 1 degree steps) besides dragging; LEVEL holds the heading flown and level flight; the status line
  says when the climb flown is less than asked and why ("kept from the stall", "near the ground"). W and S move
  the climb at a third of the key rate.

### The test

    cd %USERPROFILE%\Documents\1d_personal_projects\KSA_Modding\ProcAeroParts
    GEAR_TIMEOUT=2800 GEAR_LOCATION="site:Kilimanjaro_Runway" bash tools/scenario_ksa.sh batch Showcase_Viper:hdghold Showcase_Skylifter:hdghold CabinFlyer_2m_Heron:hdghold Showcase_Concordia_005:hdghold --no-deploy

`GearScenario.HoldTest`: HEADING is set at take-off and the craft flown hands off, the assist holding the
climb-out until the hold takes it; the hold climbs it to 1500 m at 8 degrees, then level, a 90 degree turn, a
5 degree climb, a 3 degree descent, a half turn and level again, each scored (settled within 3 degrees of heading
and 1 of climb, the climb's spread under 0.7 degree, overshoot under 10). On 2026-12-01 all four craft passed all
six stages: heading within 0.1 to 0.6 degree, climb within 0.1 to 0.4, spread 0.00 to 0.20 after the first stage.
A picture of the panel is taken as the last stage starts.

### Rhen's own craft, and the automatic lander

- **Air start ("airhold").** The test pilot's take-off is too hard for Rhen's SimplePassenger (its pitch surfaces
  sit near its balance point: a pull lifts like a flap and drops the nose). `GearScenario` mode `airhold` puts the craft
  `AirStartM` over the ground at `AirStartSpeed` along the root part's nose, gear up, engines lit, and runs the same
  stages (`SpawnCraft`'s `speedAlongNose`). On 2026-12-01 SimplePassenger_fuelled and SimplePassenger_002 passed all six:
  heading within 0.1 degree, climb within 0.2, spread 0.00 to 0.21.

      GEAR_TIMEOUT=1500 GEAR_LOCATION="site:Kilimanjaro_Runway" bash tools/scenario_ksa.sh batch SimplePassenger_002:airhold --no-deploy

- **The automatic lander** (`AutoLand`) now flies the same pitch law (the path's error to a pitch rate, the rate held
  by a loop sized from `Flight.Control`, its integral the trim, the path's rate of change damped), starting from the
  assist's learned trim. With the old load law it let the Concordia sink at 42 m/s with +0.22 of stick and lost it.
  On 2026-12-01 the "autoland" test passed for the first time since 2026-11-28: on the centre line, sinking 0.5 m/s,
  stopped 1120 m along the 4200 m strip. (The test's climb to the hand-off also starts at once now, not after six
  seconds on its own fixed +0.25 of stick, which let the Concordia sink back onto the ground.)

### Steep bank and inverted (2026-12-01)

Past 60 degrees of bank, or upside down, a pull does not raise the flight path (upside down it lowers it). The hold's
climb loop then waits: it asks for no pitch rate and learns no trim until the roll law has the wings back within 60
degrees (`HeadingHold`, `steep`). The test's last stage, "roll upset", holds the roll hard over by hand for 2.5 s
(`HeadingHold.TestRoll`, as Q or E would) and lets go; it is scored like the others, on the heading and climb it is
back on.

### Time warp, idle engines, wobble (2026-12-01, later)

- **The law runs every physics step** (`HeadingHold.Fly`, called from `WingFlight.Assist` with the step's length), no
  longer once a drawn frame; its loops are made no quicker than the step can follow (`StepFloor` 0.5 over the step;
  0.3 was tried and made the roll too slow to finish turns).
- **Long warp steps soften the wings' own damping** (`WingFlight.Sum.TurnEase`, `WarpDampStep`) so the game's
  integrator does not overshoot; at an ordinary step nothing changes.
- **Turns** go at a standard 3 degrees a second (`TurnRateMost`) with up to 55 degrees of bank; the heading gain gives
  at most 6 degrees of bank a degree off, so fast craft do not rock on the heading.
- **Stall protection looks four seconds ahead** at a falling speed and eases the climb to a 6 degree glide, 14 degrees
  within a tenth of the stall. With the engines at idle every craft tested kept over its stall.
- **The test** (`airhold`, over the sea at `-4.5,40.5`, 5000 m, 120 m/s; heights from the sea surface, not the seabed):
  engines idle, then 30x level, turn, climb, a 10x descent, a 30x half turn, and 10x level and turn, each scored for
  accuracy and wobble (nose and wing spread, stick movement). `GEAR_WARP_MAX=30` runs the 30x stages (another session
  set the default to 10); `GEAR_THROTTLE="Craft=0.6,..."` sets a craft's throttle. SimplePassenger_004 passed every
  stage at 30x. Craft that run dry at 30x (the Viper, 1.4 t of fuel) are a test limit, not the hold's.
- **Rhen's verdict, 2026-12-01:** "it's already working better than i expected."

## Wings flown in spanwise slices (2026-12-01)

`WingFlight.Apply` used to evaluate each wing panel at one point (its mean quarter chord). A half-wing therefore
stalled all at once, and the side that passed its stall first lost its whole lift in one step. Rhen's
SimplePassenger_005 (16 m half-wings, NACA 0005, CLmax 0.85) snapped over at 120 deg/s at 60 % stick, 2,000 m,
125 m/s ("a very strong roll force spontaneously when i pull up").

Each panel is now cut into `WingFlight.Slices` (6) strips (`WingFlight.Cut`): own area, chord, quarter-chord point,
twist (nose down by TwistDeg x span share, as `WingPanelShape.Place` draws it) and its part of the built-in surface.
The lift slope stays the whole wing's (aspect ratio, sweep). The panel's single Point/Normal/Chord are kept for the
assist's and G limiter's sums. Twist was ignored by the flight model before this; it now counts.

Measured, same pull test (air start 2,000 m, 130 m/s, stick 0.3 / 0.6 / 1.0 for 3 s, assist off):

| Craft | Worst roll rate | Result |
|---|---|---|
| SimplePassenger_005, one point per panel | 123 deg/s | inverted, spin entry |
| SimplePassenger_005 (twist -4, tips nose UP), slices | 83 deg/s | inverted |
| Same with twist +4 (washout), slices | 21 deg/s | wing drop of ~35 deg, recovers; full stick drops it ~12 deg/s |

The heading hold turned 60 degrees and climbed 8 on both versions with no overshoot after the change.

## The hold flies the take-off; the autolander's height paces (2026-12-01)

Rhen's goal: "get the passenger aircraft to fly off the runway ... and land successfully".

**Why SimplePassenger could not take off.** 18.9 t, about 55 m2 of lifting wing, the Kilimanjaro runway 3,700 m
up (air density about 0.82). With the NACA 0005 main wing (CLmax 0.85, stall near 8.5 degrees) the stall speed is
about 98 m/s, and a rotation by hand stalled one wing first and rolled it off. SimplePassenger_006 set the main wing's
twist from -4 (tips nose UP: wash-in) to +4 (washout); SimplePassenger_007 also gave it NACA 2412 (CLmax 1.36, stall
near 11.5 degrees): its stall speed there is 65-67 m/s.

**HeadingHold take-off** (`HeadingHold.Takeoff`, `TakeoffLaw`). HEADING armed (click HOLD HEADING), the assist on (T)
and the throttle at least half open on the ground: the hold flies from the brakes' release. Wings level; nose wheel
and rudder on the heading taken at T (the autolander's roll-out steering); stick neutral to RotateOverStall (1.15) x
the stall speed; then a pitch rate of at most 3 deg/s to the main wing's stall angle less 3 degrees
(`Flight.StallAlphaDeg`, from the biggest lifting wing's section), no steeper a climb than the one set; handed to the
climb law under the usual rules (2 s off the ground, 10 m up, 20 % over the stall) with the trim it found. Measured on
SimplePassenger_007: rotate at 75 m/s, off at about 90 m/s, climbing 5-6 degrees, wings within 1 degree of level.

**Autolander height paces** (`AutoLand.HoldPace` 0.05, `PathPace` 0.1 m/s of climb per metre off; were 0.1 and 0.25).
SimplePassenger_007's climb follows the one asked about 6 s late; at the old paces the climb asked swung between its
limits (+6 and -11.5 degrees) every 30 s down the whole approach and the craft met the runway sinking 13 m/s. At the
new paces: on the glide path within a few metres, 3-4 m/s sink, touch-down and roll-out of 944 m on the centre line.

Note for anyone flying at Kilimanjaro: the runway's 130 heading points almost at the summit (15 km, 2.2 km higher);
at a 5-6 degree climb a straight climb-out meets the mountain. Turn right (south-west) after take-off.
