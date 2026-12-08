# The KSA mod: gear pods in the game (physics phase 4)

Rhen, 2026-11-19: "usable and polished landing gear with proper physics"; KSA only once the Houdini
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

Rhen: "see if you can get them into the game once you're done." Rhen's hand-made fairings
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

Rhen: "the translations are all incorrect ... everything looks like it's on its side." The automated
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

Rhen: "keep working until the gear have the same functionality as landing gear in KSP", and "for the
goal they don't need lights". Against a stock KSP gear's right-click menu:

| KSP gear | Here | State |
|---|---|---|
| Extend / retract, toggle key | G for every gear; "Down" per gear in the panel | built 2026-11-22, per-gear part not yet run in the game |
| Brakes key and action | B holds, parking brake in the panel | in the game since 2026-11-20 |
| Brakes on/off, brake strength 0 to 200% | `GearTuning.Brakes`, `BrakeGain` | built, offline tests |
| Steering on/off, invert | `GearTuning.Steering`, `SteerInvert` | built, offline tests |
| Steering angle limiter | `GearTuning.SteerLimit` (share of travel) | built, offline tests |
| Taxi motors (not in KSP's gear; Rhen, 2026-12-05) | `GearRuntime.TaxiPull`, the `drive` argument of `Step`; `GearKeys.Taxi`; the yellow TAXI button on the flight panel's WHEELS tab | in the game since 2026-12-05 |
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

Rhen's report: the craft stuttered up and down while driving, and bounced when the gear finished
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

Rhen: "the wheels are still getting easily destroyed and stopped by tiny bumps on the launch pad".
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

## The flight panel and the editor window redrawn (2026-12-04)

Rhen's brief, from the concept boards: the flight panel in SpatialHud's look (white text on a see-through black
backing, sharp corners, one font) but not depending on SpatialHud, which is a separate mod; as streamlined as
possible, with optional detail only under the pointer; one menu with tabs; and the editor's list of parts made an
outliner.

**Flight panel** (`FlightHud.cs`, rewritten). One panel with five tabs: FLY, AUTOPILOT, SURFACES, WHEELS, JETS. A
tab only shows if the craft has what it is about.

- FLY: the flying mode in one row, MANUAL / RATE / HEADING / AUTOLAND (MANUAL is the assist off; it was "YOU" in the
  first drafts, and Rhen found that unclear). HEADING adds a row with the heading and climb, typed or nudged; the
  arrows, TAKE CURRENT and LEVEL appear only under the pointer. AUTOLAND engages at once with one strip in reach and
  lists the strips (distance and bearing) when there are several.
- GEAR and BRAKE show near the ground (under 600 m, gear down, brake on) or under the pointer. FLAPS and AIRBRAKE show
  only if a wing answers them.
- The limiter bars: PITCH always; ROLL and YAW under the pointer or for 4 s after they carried a load. The stall
  warning is STALL in red past the main wing's stall angle or at the wings' load limit, amber within 3 degrees or
  above 85 %.
- JETS: thrust, the air share in amber below 95 %, NO FUEL in red; under the pointer, the fuel time (propellant mass
  over the summed fuel flow).
- Any number can be double-clicked and typed (Enter sets, Escape leaves).
- Every tab but FLY has a button that takes it out as its own panel; BACK on that panel, or a click on its dimmed
  tab, puts it back. Drag and drop was left for later. Where each panel stands, its size, backing and whether it is
  out are kept in `flight_panel.txt`.

**Editor window** (`Panel.cs`, `WingPanelUi.Outline`). The stock ImGui window is drawn in the same look: `Panel.Begin`
pushes the colours and square corners and `Panel.End` takes them off, so the game's own windows are untouched. Every
`ImGui.End` that closed the mod's window is now `Panel.End`. The section headings no longer fold.

- The outliner lists every wing, gear leg, jet engine, air intake and duct; a mirror pair is one row ("Wings 1+2").
  Tabs filter it: ALL, WINGS, GEAR, JETS (with "!" when the air is short or a duct is on no engine), CRAFT.
- Each row has a dot; the picked one an arrow, white text and a thin box of its own. The pointer on a row lights that
  part and its twin in the editor's view, through `Part.Highlighted` (the game's own unsaved-craft dialog does the
  same), and puts it out again when the pointer leaves.
- A click picks the part: its settings open under the list. While one of the editor's move, turn or scale tools is
  on, the editor's own selection follows too (`VehicleEditor.Selected`; in PLACE mode the editor keeps none). The
  other way, a part the editor selects, picks up or is clicked on becomes the outliner's pick (`FollowEditor`).
- Only the picked part's settings show (`WingPanelUi.Focus`, `IsFocus`, `ShowsParts`): the wing, duct and engine
  sections each check it. A gear row has its "Start retracted" boxes, one per gear unit on the part, and its
  mirror row.

**CRAFT tab** (`WingFlight.Check`, `WingLift.StallSpeed`). Mass, wing area, stall and lift-off speed (1.15 x stall,
where the heading hold lifts the nose) at sea level and at the Kilimanjaro airfield's density (0.82), and three
checks: balance, a surface for each axis, and air for the jets.

- The stall speed is the flight panel's own figure worked out ahead: the wings' summed area x greatest lift x how
  square they stand to the craft's top, against the weight. Unit test `TheStallSpeedIsWhereTheWingsCarryTheWeight`
  reproduces SimplePassenger's 98 m/s on NACA 0005. The same 55 m2 on 2412 comes out near 77 m/s, not the 65-67 m/s
  written above; that figure came from a craft with other changes and was not rechecked.
- The balance compares the centre of mass with a neutral point taken as the lift slopes' centre (each wing's
  quarter chord weighted by its area, lift slope and squareness). It leaves out the body's lift and the main wing's
  downwash on the tail, and the tab says so: a first look, not a stability analysis.
- Not done yet from the concept board: the wing drawings from above and in section, and the "with another section it
  would be" comparison.

Rhen judges the look; the in-game screenshots for that are the next step.

## Intakes of their own size (2026-12-04)

Rhen: "make it so the air intakes adapt to the size of the engine with the loft ... if it is a 1m engine with a 2m
intake it will expand the loft over that distance". The duct's shape has a new last field, `DuctShape.IntakeSize`:
0 is "matched" (one intake the engine's size, or n intakes 1/sqrt(n) of it, as before, and what every older craft
file reads as), 1 to 4 make each intake 0.5, 1, 2 or 3 m across whatever the engine. The loft already blended from
the engine's face to the intake's outline over the duct's length (`DuctBuilder.Build`, `Smooth(t)`), so only the
intake end's radius changed: `Casing x IntakeDiameter / engine diameter`, in the engine's units.

- The editor's duct section has an "Intake size, each" row and a line giving the intake's size and area against the
  engine's face.
- The duct's air for the jets (`JetParts.IntakeArea`) is now its intakes' outlets together (`DuctShape.IntakeArea`),
  the engine's face when matched. A 2 m intake on a 1 m engine counts four times its face.
- Tests: `A_bigger_intake_widens_the_duct_from_the_engine_to_it`; the codec round trip and the slot check include a
  2 m intake on a 1 m engine and a pair of 1 m intakes on a 3 m engine. `PROCAERO_DUCT_OBJ` writes both out as OBJ.

## The flight panel tidied: no hint line, no overlaps, settings that stay (2026-12-04, later)

Rhen: "there's overlapping text, a lot of them need black backgrounds fully covering the text, some of the UI resets
randomly and some of the text popups make the flight window larger with the details (i say we just get rid of the
detail text that pops up)". Most of the overlaps in his picture were SpatialHud's (its own README has those). In this
mod:

- **The hint line is gone** (`FlightHud`: `_hint`, `_hintPane` and fourteen `Hot(...)` calls). It was drawn under the
  pane and grew the pane's box while the pointer was on a control. `Hot` is left for the heading row only, where
  hovering shows the arrows.
- **A separated tab takes the main pane's black.** `PutOut(k)` places a tab pulled out for the first time beside the
  main pane and copies its scale and backing; a pane's own backing starts at 0.6, not 0.35.
- **Nothing runs past the pane's edge.** `Fit(text, size, width)` cuts a long name with "..", the wheel detail line
  wraps, the surfaces row drops its description when it would meet the numbers, and `Number(..., room: true)` keeps
  room for the hover arrows so a figure does not jump.
- **A check that finds overlaps.** `HudPen.Seen` records every text box drawn; `FlightHud.Check` reports any two that
  overlap and any that pass the pane's edge. The bridge command `panel` (args tab, out, hover, check, clear) draws
  any tab, with every control as if hovered, and answers the faults. Not yet run in a game.
- **Settings no longer reset on a wing edit.** `FlightStore.For` keys a craft by its wings' count and shapes, so any
  change to any wing made a new key at the defaults. A new key now takes the limits, the smooth assist and the
  surfaces' travel of the last stored design with the same number of wings. Not during a `GearScenario` test: a test
  craft flies on the defaults.
- **The autolander's glide angle is kept** in `flight_panel.txt` (`glide`); it was 3 degrees at every start.

## The numbers checked against a flying craft (2026-12-04)

Rhen: "look at the wing and engine aerodynamics and thrust numbers, we need to verify that the numbers are accurate.
right now things feel a bit slow". Read from his own running craft over the bridge (`telemetry`, `wings`), nothing
launched: 17.1 t, two 1 m turbofans at full throttle, seven wings (85 m2), level at 5,500 m, 131.7 m/s, Mach 0.41,
angle of attack 4.9 degrees, gear stowed, speed steady to 0.0005 m/s2.

| | in the game | a real one | verdict |
|---|---|---|---|
| wings' drag, all seven | 5.3 kN (drag area 0.87 m2) | the same model as the textbooks: profile 0.007 to 0.0084, induced at span efficiency 0.8 | right |
| wings' lift | 114 kN of the 168 kN weight | | right; the body carries the rest, see below |
| lift slope, the 16 m wing (aspect ratio 20.6) | 6.14 a radian | Helmbold: 6.19 | right |
| greatest lift coefficient | 1.20 at 12 % thick, 0.85 at 5 % | 1.2 to 1.35 for a 12 % wing, 0.9 for a thin one | right |
| turbofan, standing, sea level | 46 kN at 1 m | 58 kN a m2 of fan: 46 kN | right |
| turbofan's fuel for thrust | 10 mg/N/s standing, 13.5 here, 16.8 at Mach 0.8 | CFM56-7B: 10 and 17 | right |
| turbofan's thrust at this height and speed | 26.4 kN, 57 % of standing | 38 % (Mattingly's high-bypass lapse: pressure ratio x (1 - 0.49 sqrt M)); 19 % at Mach 0.8 and 11 km against the model's 32 % | half as much again as a real one |
| **the body's drag (KSA's own)** | **about 44 kN, drag area 7.3 m2** | **0.5 to 0.6 m2 for a 2 m fuselage and two nacelles: 3 to 4 kN** | **twelve times too much** |
| the body's lift (KSA's own) | about 50 kN at 4.9 degrees | 3 kN (slender body, 2 x angle x base area) | fifteen times too much |

So "slow" is real and it is the fuselage. The cause is the one `GearDrag` already names for the gear pods: KSA's
pressure law is a supersonic one and treats every speed under Mach 1.3 as Mach 1.3 (`LocalInclinationLaw`: `mach =
MathF.Max(mach, 1.3f)`). A nose is charged its Mach 1.3 cone pressure, every rear-facing face a base pressure of
-0.59, and a cylinder at an angle lifts like a plate. With a real body's drag this craft would have about 2 m2 of drag
area in all, not 8.6, and would fly near Mach 0.8 on the same thrust.

Nothing was changed. The fix is a decision for Rhen: the body's forces under Mach 1 are the game's, for every
craft, rockets included. The ways open are (a) to leave the game's law and take the body's parts of a winged craft
out of it, as the wings, pods and ducts already are, with a drag of the mod's own (skin friction on the wetted area
and a base term); or (b) to scale the game's body force under Mach 1 for a craft that has this mod's wings. The
turbofan's thrust at height should be looked at in the same pass: with the body's drag put right, the generous lapse
would make every craft a good deal faster than a real one.

**More strips.** A wing is flown as 6 strips (`WingFlight.Slices`). Timed offline (`WingLift.At` for every strip of
this craft's seven wings): 1 microsecond at 6 strips, 2 at 12, 5 at 24, 10 at 48, each time the game asks for the
forces. So 12 or 24 cost nothing that could be seen. They also change nothing in steady flight: this craft's lift
is 113.8 kN at 6 strips and 114.0 at 24. What more strips would sharpen is how a stall spreads along a twisted wing
and the roll damping, both already within a percent or so at 6. What 6 strips do not give, and 24 would not either, is
the fall of lift toward the tip: every strip uses the whole wing's lift slope. That needs a lifting-line solve, not
more strips.

## Lift that falls toward the tip, and 24 strips (2026-12-04)

Rhen: "is there a way to make lift fall off towards the wing tip? I assume that also depends on the taper of the wing",
then "go ahead and make the schrenk's rule with 24 strips".

- **The rule** is `WingLoad.Schrenk` (`src/ProcAeroParts/Physics/WingLift.cs`, game-free): a strip's share of the wing's
  lift slope is `1/2 (1 + ellipse chord / wing chord)` at its place along the span, scaled so the whole wing lifts
  what it did. It is carried on the strip's section as `WingSection.Load` and multiplies `WingLift.Slope` under Mach
  0.85, going out by Mach 1.25 (a supersonic wing's lift goes with its chord). A strip with a share over 1 reaches
  its greatest lift coefficient sooner, so the stall starts where the planform says: at the root of a rectangular
  wing (1.14 there, toward 0.5 at the tip), well outboard on a wing tapered to a fifth, and nearly everywhere at once
  on one tapered to 0.45.
- **Which panels make one wing** is `WingFlight.Loads`. A panel carries on from another when its root's quarter-chord
  point is at that one's tip (within 0.2 m and 0.35 of its own root chord) and the two run the same way (dot over
  0.8). The chain is one wing: the fall is at the last panel's tip only, and every strip in a chain of two or more
  takes the chain's aspect ratio, `2 L2 / S`. Before this, two 5 m panels end to end flew as two stubby wings. A lone
  panel keeps its own aspect ratio, so craft built of single panels lift as they did. The chain's root is taken as the
  middle of the craft, as a panel's aspect ratio always has; the fuselage between a pair of roots is not counted.
- **Worked out once** for a craft's set of wings (`State.Flown`, under `State.LoadKey`, a mark of the wings' count and
  shapes), and again when a wing is reshaped, added or lost. Nothing is added to a physics step but the copy of 24
  section references a wing.
- **24 strips** (`WingFlight.Slices`, was 6).
- `Flight.StallAlphaDeg` is now the angle at which the biggest wing's first strip stalls, not its root's.
- The bridge's `wings` readout has each strip's `load` and the wing's `aspect_ratio`.
- A tip wider than the root is not a shape a panel can have (`WingPanelShape.MaxTipShare` is 1), so "inverse taper"
  is not there to be flown yet.
- Tests (`WingLiftTests`): the shares move lift and make none; a rectangular wing falls from 1.14 to under 0.66; a
  0.45 taper is even to 5/6 of the span; a 0.2 taper works hardest outboard; less taper puts more lift outboard; two
  panels end to end are loaded as the one wing they make, with no fall at the joint; a loaded strip stalls sooner and
  the spread is gone supersonic.
- Not yet flown in the game. What to look for: `wings` on a craft with a two-panel wing shows the pair's shared
  aspect ratio and loads that run on across the joint; a rectangular wing drops its nose at the stall and does not
  roll off; the limiter's figures (`GAvailable`, from area x greatest lift coefficient) now read a few percent high,
  since the strips no longer all reach their greatest lift at one angle.

## The FLY tab keeps its height (2026-12-04)

Rhen: "for the proc aero menu there is still some menus that change the window height on hover". The gear and brake
row was drawn near the ground, with the gear down, or under the pointer; the roll and yaw bars while they carried a
load, for four seconds after, or under the pointer. So the panel grew as the pointer came onto it. All three are now
always drawn when the craft has gear and wings. Nothing in a panel depends on the pointer but the arrows and chips
inside a row that is already there (`Number(..., room: true)`, the heading row's LEVEL and CURRENT).

## The heading hold shows what it is doing (2026-12-04)

Rhen: "for heading the pitch adjustment isn't intuitive as to what it's doing". In HEADING mode the pitch keys turn a
number, the climb wanted (an angle of the craft's path), and the craft follows. Nothing showed whether it was there
yet, or what the angle was worth. Asked how the control should work (a height to go to, a climb rate, both, or the
angle shown better), he chose to keep the angle and show it:

- The FLY tab's heading row has a line under it, always there in HEADING mode: `now 265, climbing +1.2 deg, +2.8 m/s`,
  the heading and path angle the craft has now (`HeadingHold.NowHeadingDeg`, `NowClimbDeg`) and its climb in metres a
  second. The climb wanted has no unit of its own: with `deg` its arrow met the CURRENT chip by 3 px (found by the
  `panel` check); the line under it carries the unit.
- SpatialHud's navball draws a diamond (amber at first, large and pink since later on 2026-12-04) at the heading and climb wanted (its `HoldWanted`, which reads
  `HeadingHold.Heading`, `HeadingDeg`, `ClimbDeg` and `CommandFor(vehicle)` by name). The keys move the diamond; the
  flight path mark follows it. **Those four names are now read by another mod: renaming them breaks the diamond,
  silently.**
- A number with arrows keeps its place as wide as the longest it gets (`Number(..., widest:)`), the number at the
  right of it, so the arrow that raises it does not move when the number gains a digit (Rhen: "when going from
  single digit to multi digit the arrow that you click to increase climb changes position"). Given to the climb
  (`-30`), the keys' rate (`45`) and the glide angle (`12.0`); the others never change length.

## The flight panel after the mock-up review (2026-12-04)

Rhen asked for mock-ups of every panel "to look like how you think they should look", went through them
(https://claude.ai/artifact/RnSRgf7rf6xcfi7Trg1Cpk) and then said to build the flight panel from them. Three rules
came out of the review. They hold for every tab of `FlightHud.cs` and for any panel added later.

1. **Few words.** A label is one or two words. Rhen: "in general the menus are a bit too wordy".
2. **An explanation shows only under the pointer and never changes a panel's size.** Rhen: "it shouldn't make the
   menu taller (you can put it between pitch and 1.2g for example)". In the code: `Hint` draws a line of small text
   in room a row already has, and leaves it out (and notes a fault while the `panel` check runs) when it does not
   fit. `LimitRow` and `Setting` show it in place of the row's bar and numbers while the pointer is on the row's
   **name**. A row has no other room for it.
3. **The standard flight term, never a homemade description.** Rhen is at home with aviation and engineering terms and
   found the plain-word versions odd ("'the wings can carry 6.1g now' is a very odd way to phrase it"). So: MAX
   BANK, TURN RATE, G LOAD, GLIDE SLOPE, RECIPROCAL, MAX DEFLECTION, SPRING RATE, DAMPING, FUEL FLOW, ENDURANCE, Q for
   dynamic pressure, "stall protection", "centerline", "final", "go-around".

What changed, tab by tab:

- **FLY, every mode.** FLYING is MODE.
- **FLY, HEADING.** Two lines, as before. The first names the targets (HEADING, CLIMB). The second has each target
  in white with its arrows under the pointer and, beside it in grey, the value flown now as a bare number. The
  `now 265, climbing +1.2 deg, +2.8 m/s` line is gone (Rhen: "the heading 'now 130' only should say '130' same with
  climb"); the climb rate in m/s went with it, and SpatialHud's strip shows that. LEVEL is gone: it set the climb to
  0, which the climb's arrows do (Rhen: "does level off set it to 0? if so it's not really necessary"). CURRENT is
  SYNC, boxed and always there.
- **FLY, HEADING, the limits.** The three axis limiters are not drawn in this mode. In their place: TURN LIMITS with
  GENTLE (30 deg, 1.5 deg/s), NORMAL (55, 3.0: the hold's defaults) and SHARP (60, 6.0), and CUSTOM lit when the two
  numbers match none (`FlightHud.TurnPresets`); then three rows, BANK, TURN RATE and G LOAD, each "now / limit". A
  drag on the bar or the limit's number moves `HeadingHold.MaxBankDeg` or `TurnRateDeg`; a double-click types it. The
  turn rate now is the track's change between frames, smoothed over half a second (`TrackTurn`). **The hold has no
  g limit of its own**: G LOAD's limit is 1 / cos(max bank), the load of a level turn at that bank. It follows the
  bank and cannot be set. The tick above the bar is the most available (`Flight.GAvailable`).
- **FLY, the other modes.** PITCH, ROLL and YAW as `LimitRow`s: name, bar, now / limit, unit, and a LIMIT word that
  switches the limit (it was a click on the name, with nothing to say so). The limit's number is amber like its tick.
  YAW still shares the pitch limit's g (`FlightStore.Craft.MaxG`); its explanation says so.
- **AUTOPILOT.** One setting a row (`Setting`): MAX BANK, MAX TURN RATE, SLEW RATE (the rate the yaw and pitch keys
  move the targets, `HeadingHold.KeyRate`), GLIDE SLOPE. FROM THE OTHER END is RECIPROCAL. STOP THE LANDING is CANCEL
  AUTOLAND.
- **SURFACES.** MAX DEFLECTION; RESET and RESET ALL for the travel cut back; the last line gives Q.
- **WHEELS.** SPRING RATE, DAMPING, FRICTION, BRAKE FORCE, STEER LIMIT; GEAR DOWN; RESET for the design values. The
  picked leg's state is two fixed lines. It was one sentence wrapped onto as many lines as its numbers needed, which
  changed the panel's height with them.
- **JETS.** FUEL FLOW and INTAKE columns, a TOTAL row, and ENDURANCE (propellant mass over the summed flow) always
  drawn, reading "no fuel flow" at idle.
- **The hold's and the autolander's words** (`HeadingHold.Why`, `Easing`, `Takeoff`; `AutoLand.Status`) follow rule 3.
  Nothing reads them but the panel, the bridge's `hold` answer and the tests' report lines.

The `panel` bridge command has a new argument, `hints`: every row's explanation drawn in place of its values, so
one picture shows them all and the check notes any that does not fit.

Checked in the game the same day (SimplePassenger_006 in the air, 1920 x 1080 test window, Rhen's own panel
scale): FLY in HEADING and in RATE, AUTOPILOT, SURFACES, WHEELS and JETS, each with and without `hints`; the check
noted no fault. **Not checked:** the wheels' two fixed lines (changed after the launch), a craft with flaps and an
airbrake on the switch row, AUTOLAND flying, dragging and typing the limits by hand, and any panel scale but that one.

Left out of what the mock-ups showed, for room in a 330 px panel: the `<` `>` steppers beside each limit on FLY (a
drag or a double-click sets it), a thrust bar per engine on JETS, and the climb rate beside the climb.

## Taxi motors (2026-12-05)

Rhen: "can we make the gears driven with a taxi button on the wheel tab? make it yellow and slightly larger
and prominant". Until then the wheels only rolled, steered and braked, and a craft needed thrust to move.

- **Physics** (`GearRuntime.TaxiPull`): a motor in every wheel. Each pulls with up to 0.15 of the load on its
  wheel (`TaxiTraction`), at full pull to half of `TaxiSpeed` (20 m/s), then at constant power, faded out over
  the last fifth. So any craft gains about 1.5 m/s every second on level ground and settles at 18 m/s. The pull
  is added to the free wheel's grip and kept within the tyre's friction circle. With the brake on there is none.
  Asked astern while rolling ahead, the motors slow the craft.
- **Which way** (`GearParts.Step`): toward the craft's nose (`NoseAndTop`), whatever a part's own forward is, so
  a gear fitted back to front does not pull against the others. Every gear down drives. No pull on a step too
  long for the springs (a time warp of 4x and up, `Hold`).
- **Command** (`GearKeys`): with TAXI on, the game's pitch keys drive, as W and S drive a KSP rover: pitch down
  ahead, pitch up astern. Only under 25 m/s over the ground (`TaxiCutOut`), so a flare held after touchdown asks
  the motors for nothing. The switch is not kept across sessions. A command wakes a parked craft
  (`GearPrepareHook`), as thrust does.
- **Button** (`FlightHud.TaxiButton`): first row of the WHEELS tab, the panel's one filled button: a yellow
  outline with larger letters while off, solid yellow with dark letters while on. Beside it the speed over the
  ground while on, and "pitch keys drive the wheels" while the pointer is on it.
- **Bridge** (`taxi`): `on`, `drive` (-1 to 1, held in place of the keys), `release`, `brake`.

Checked: `GearTaxiTests` (six, offline, at 1/60 s). In the game, JetTest_006 (26.8 t) on the Kilimanjaro runway,
engine off: from rest to 4.7 m/s in three seconds along its heading, 17.2 then 18.0 m/s later, slowing to 15.4
with the command astern. The panel's own check found no words over one another. Picture
`ksa_20261205_091159_5120x1392.png`.

Not checked: the pitch keys themselves (the bridge's held command stood in for them), a craft with gear fitted
back to front, and a slope.

## The flight recorder, and the roll at the stall (2026-12-05)

Rhen: "the wings seem to cause a spontaneous roll, likely due to stall characteristics", then "investigate
the roll issue, whether it be control surfaces or assists getting confused or an aerodynamic bug". What was
found, the measurements and the fixes to choose from are in `docs/OPEN_ISSUES.md`, issue 1. In short: the roll
is autorotation at the stall, on every wing that is not a delta, and neither RATE nor the plain stick keeps a
craft below its stall angle. The investigation changed no flight behavior; the fix that followed is the next
section, "The stall limiters".

What the investigation added to the mod, all of it measuring only:

- **`FlightRecorder`** (`Ksa/FlightRecorder.cs`), stepped from the end of `WingFlight.Prepare` for the
  controlled craft: a ring of 9,000 physics steps, written as a CSV by the bridge's `record` command or by its
  own watch for an uncommanded roll (`procaeroparts_roll_*.csv` in the game's logs folder, newest thirty
  kept). The stall margins are read from the wings as they were flown at the step before: `Prepare` has just
  made this step's wings afresh, and no air has met them yet (read from the fresh ones, every margin came out
  the same constant).
- **`WingFlight.Sum.Roll`, `RollMoment`, `SurfaceRollMoment`**: the wings' moment about the craft's nose at
  the last derivative, summed in `Apply`, all of it and the surfaces' part.
- **`WingFlight.AssistMode`, `HoldCaptured`, `HoldError`, `HoldTrim`**: the assist's private state, copied out
  each step for the recorder.
- **Bridge**: `record` (`name`) and `jetair` (`supply` 0 to 1, -1 to give the intakes' own back; it sets
  `JetParts.TestSupply`, as the scenarios do).

Bank in the recorder is right wing down positive, the same sign as the roll rate. `WingFlight.Bank`'s lean is
the other way (it is the stick that would level the wings).

## The stall limiters (2026-12-05)

Rhen, after the investigation above: "make fixes and test until the problem is gone, unless the problem is
purely physics and everything is actually accurate." The flights, the table of results and what is left are in
`docs/OPEN_ISSUES.md`, issue 1. This section is how the fix works and where it lives.

The idea: every uncommanded roll began with the wing past its stall angle, so the craft is kept from getting
there. Four pieces, all in `WingFlight.Prepare` after the G limiters, all acting on the command whether the
stability assist is on or off.

### The measure: a strip's "share"

A strip's angle of attack from its zero-lift angle, over the angle at which it stalls (`WingLift.At`'s
`effective` over `stallAt`). 1 is the stall. `Flight.Alpha.Up` and `Flight.Alpha.Down` are the highest and lowest among
the main wing's strips, signed toward the craft's top. They are the strips' own figures wherever they stand, not
clamped at zero: clamped, a push was not seen coming until the wing was already loaded the other way, and the
Viper stalled inverted at -1.2.

**The share on another mod's display.** `WingFlight.StallShare(Vehicle)` gives the larger of the two shares
for a display, and not a number when there is nothing to say (no wings, a wheel on the ground, under 10 m/s,
Mach 2 or more, or wings that could not carry a twentieth of the weight here). SpatialHud's top strip finds it
by name and colours its speed from it: amber with BUFFET from 0.8, red with STALL from 1 (Rhen, 2026-12-05:
"yellow for close, red for stall"; `SpatialHud/src/HudGlance.cs`). Keep the method's name, its one argument
and its double. Its gate is wider than the limiters' own on purpose: a craft hanging at 20 m/s is past what
the limiter can do and is exactly what the pilot should be told has stalled.

### `AlphaGuard` (`src/ProcAeroParts/Physics/AlphaGuard.cs`): the limiter itself

One class, used twice: `Flight.Alpha` on the pitch stick with the shares above, and `Flight.Slip` on the yaw
stick with the sideslip angle over `WingFlight.SlipLimitDeg` (10 degrees) as its share and `Hold = SlipHold`
(0.8, so about 8 degrees). Its own summary holds the full working and the three designs that came before it;
in short:

- The caller gives `PerStick` (the shares a full stick adds, from the wings' restoring moment against the
  surfaces') and `Swing` (how fast the craft rocks about that axis when let go, radians a second, from the same
  restoring moment and the craft's inertia).
- From those the limiter keeps a model of what the stick has done so far: the stick as let through, slowed as
  the surfaces are and then as a craft of that swing answers. The share less the model's is what the stick did
  not do (the trim, the speed going, a roll turning sideslip into angle of attack).
- The stick is let go as far as the room from that balance to the limit, less what is on its way (the share's
  rate over a lead of at least 0.4 s and at least 1.2 over the swing).
- It may push past center (`Push`), and lets go when the share is on its way back.
- `Trim` (1 to 2) learns a craft that is livelier than its wings say, from small overshoots only.

`tests/ProcAeroParts.Tests/AlphaGuardTests.cs` (34 cases) flies it against a damped spring: a full pull, a craft
slowing with the stick centered, a stick thrown from stop to stop, slow-swinging craft, a swing misjudged by a
quarter, a balance moved from outside, and the Blackbird's case (a balance thrown back as the stick lets go).

### Where each piece is switched

- **Angle of attack**: `FlightStore.Craft.LimitAlpha` (default on), the FLY tab's "Limit angle of attack".
- **Sideslip**: `FlightStore.Craft.LimitSlip` (default on), the FLY tab's "Limit sideslip", with a line under it
  showing the sideslip, the limit, whether it is cutting and the roll cut.
- Both run only when `WingBorne` (the wings can carry over 0.3 g and Mach is under 2), over 20 m/s, with no
  wheel touching, and not while `HeadingHold` or `AutoLand` is flying (both keep their own stall margin and were
  tuned without this). Otherwise `Rest` is called, which forgets everything but `Trim`.
- A craft flown by a test's `TestLimit` has both off, so the older G-limiter scenarios measure what they did.

### The engine gimbal (`GimbalCalmHook.SetHold`)

The game's flight computer swings a vectoring nozzle from the yaw key by itself. With the rudder cut and the
nozzle not, the Viper at 65 m/s still reached 33 degrees of sideslip. `Flight.GimbalFree` goes to 0 in 0.15 s
while the sideslip limiter is cutting and back to 1 in 0.6 s, and the hook multiplies the gimbal by it. This
hold applies in Manual too; the hook's older per-craft factor still applies only with the assist on.

### The roll cut for sideslip (`Flight.RollForSlip`)

A roll at an angle of attack builds sideslip (sideslip rate is about roll rate times the sine of the angle of
attack). When the sideslip, looked 0.3 s ahead, is past `SlipHold` and the roll being asked for is the one
feeding it, the roll command is scaled down, to nothing at 0.4 of a share over.

### Tuning and reading it

- Bridge `alphalimit`: `on` (true, false, or "craft" for the craft's own setting), `most`, `lead`, `push`,
  `slip` (the same three values), `slip_deg`, `slip_hold`. It answers both limiters' state, with `swing_rad_s`.
- `FlightRecorder` columns: `share_up`, `share_down`, `ceiling`, `floor`, `per_stick`, `guard_trim`, `limiting`,
  `slip_ceiling`, `slip_floor`, `slip_per`, `slip_limiting`.
- `python tools/flight_csv_show.py <csv>` prints them with the pilot's yaw.
- The recorder's roll watch also fires on a roll the rudder causes and on the assist unwinding a held bank
  error. Neither is a stall; check `stalled_l` and `stalled_r` before reading one as a fault.

### Traps paid for

- **A limiter that remembers where the craft balanced goes stale.** Two designs did (see the class summary).
  One kept pushing rudder against a sideslip that had gone and threw the nose 28 degrees the other way.
- **Fixed timing does not carry between axes.** The Viper's pitch at 150 m/s swings at about 4 radians a
  second and its yaw at 65 m/s at 1.2. Everything timed is scaled by `Swing`.
- **`Trim` must not learn from a departure.** The first version learned 3.9 from a spin the rudder caused.
- **A memoryless law on sideslip and its rate hunts** (a limit cycle in simulation). Dropped.

## RATE flown on the heading hold's loops, and two faults in the angle-of-attack limiter (2026-12-06)

Rhen, after flying SimplePassenger_016 by hand: "using rate mode it feels like the aircraft doesn't listen to any
of my inputs and almost has a mind of its own. i think it might need the same roll fix (and pitch fix which is
new) as the heading."

### What the recording showed

The flight recorder caught that flight by itself (`procaeroparts_roll_20261206_151056.csv` in the game's logs, the
craft named NewRocket_3 because it was launched from the editor). At lift-off, 104 m/s:

- the pitch-up key was held for 0.2 s as the wheels left and then let go;
- the angle-of-attack limiter held the command at +0.82 nose-up and let it fall to +0.39 over 1.5 s;
- 0.9 s in, Rhen pressed the pitch-down key. The assist asked for -1.00. The limiter sent +0.50;
- the nose rose at 40 degrees a second to 28.7 degrees angle of attack (the wing stalls at 5 to 6), and the craft
  then rolled at 70 degrees a second with full opposite aileron asked.

So the craft did not listen, and the limiter was why.

### The limiter's two faults (`src/ProcAeroParts/Physics/AlphaGuard.cs`)

1. **`Rest` took a craft on its wheels for one settled on its stick.** The limiter keeps a model of what the stick
   has done to the wing's share of its stall. While it is off (on the ground) the model was set to the stick as it
   stood. A pull held on the take-off roll was therefore taken as a craft already flying on that pull. This
   craft's full elevator is worth eight stall angles (`PerStick` at its cap), so the limiter reckoned the craft
   balanced 7.6 stall angles nose-down with the stick centred, and at lift-off would not let the stick below
   +0.86. `Rest(stick, held: true)` now starts the model from nothing done: the surfaces have followed the stick,
   the craft has not. WingFlight passes `held` with a wheel touching or under 20 m/s, for the rudder's limiter too.
2. **The model was trusted over the wing.** It held +0.39 of nose-up stick with every strip at 1.8 to 2.8 times
   its stall angle the right way up. And in the test that followed (SimplePassenger_012 put in the air, which
   pitches up by itself) it let through a third of the nose-down stick the assist asked for, to guard a stall the
   other way up that the wing was nowhere near. Now a push is only ever against a share on that side, and a stick
   is only cut against a share on its side, each as it stands or will stand within the lead.

Tests: `A_pull_held_at_lift_off_is_not_held_on_after_the_stick_is_let_go` and
`A_wrong_model_never_pulls_a_wing_that_is_loaded_from_below` in `tests/ProcAeroParts.Tests/AlphaGuardTests.cs`.
All 658 offline tests pass.

### RATE's new law (`src/ProcAeroParts.Ksa/Ksa/RateLaw.cs`)

For a craft flying on its wings RATE is now the heading hold's own loops with the keys in place of its targets.
The file's header has the reasoning. In short:

| | Before | Now |
| --- | --- | --- |
| Pitch key | the whole elevator, then cut by the limiters | a pitch rate, 3 to 12 deg/s, no more than loads the wings to 0.8 of what they carry; the heading hold's rate loop finds the stick |
| Roll key | the stick (the roll limiter makes a rate of it) | the same |
| Yaw key | the stick | the same |
| Keys let go, roll | attitude in space held about the roll axis | the bank against the ground, held where the roll stops |
| Keys let go, pitch | attitude in space held about the pitch axis | the nose's height over the horizon, with the turn's own pitch rate added in a bank |
| Keys let go, yaw | attitude in space held about the yaw axis | the rudder holds the sideslip at nothing and follows the turn |

It flies off the ground for 1 s, above 25 m/s, wings able to carry 0.3 g, nose within 70 degrees of level. Anywhere
else `WingFlight.Assist`'s own law flies as before (the take-off roll, rockets, thin air). It never flies while the
autolander does. The bridge's `ratelaw` (`on`, `pitch_deg`) switches it for a comparison.

### Flown, 2026-12-06, through the bridge at 2500 m

A throwaway script drove the keys through `python KsaBridge/mcp/server.py cli` (spawn, `hold` on then off to switch the assist on, `stick`, `telemetry`, `record`); the recordings are `procaeroparts_flight_rate_*.csv` in the logs.

| Craft, law | 1 s pull | 0.7 s roll, then hands off | After |
| --- | --- | --- | --- |
| SimplePassenger_016, old | +5.3 deg, held | 4.4 deg of bank, drifting to 3.6 in 10 s | bank wandered 1 to 2 deg after each key |
| SimplePassenger_016, new | +2.9 deg, held within 0.2 | 5.6 deg, held to 0.01 | bank back to 0.0 after the opposite key |
| SimplePassenger_016, new, 4 s roll | | 29.6 deg held for 14 s, nose held, heading round at 2.2 deg/s | a pull in the turn raised the nose 6.5 deg and it held; rolled out to 1.5 |
| Showcase_Viper, new, 170 to 310 m/s | +8 deg | 59.3 deg held | nose wandered about 1.5 deg while it gained 80 m/s |
| Showcase_Concordia_005, new | +3.2 deg | 12.6 deg held | all held |

Not flown: a take-off from the runway (the bridge cannot drive one; the limiter's lift-off fault is covered by the
offline test only), a landing, the cabin flyers, time warp, anything supersonic.

### What the same flights showed about Rhen's craft, not mended

- **SimplePassenger_016's roll.** A full roll key gives 8 degrees a second at 124 m/s. The ailerons move 8 degrees
  and the limiter is not cutting them (`roll_authority` 1.0). That is the craft: 34 m of span and small ailerons.
- **Its pitch.** A full pull gives about 4 degrees a second, which is already 1.9 g at that speed; the wings carry
  2.9. The elevator is far stronger than the craft is stable (a full stick is worth more than eight stall
  angles), so nearly all of a pull is cut.
- **With the assist off it does not fly hands off** when put in the air at 110 m/s and 80 % throttle: it pitches
  down, faster and faster, through -37 degrees angle of attack in 4 s. With the assist on it trims with +2 degrees
  of elevator and is steady. SimplePassenger_012 does the opposite (up, 65 degrees a second each second).
- **Three fins in one place.** `wings` lists four fin panels on both craft: one on one side and three at the same
  spot on the other (012: three at y = +3.8, 016: three at y = -3.7). The editor's own check on 012 said the same
  another way ("5 pairs, the furthest copy moved 739.7 cm": 7.4 m is the distance between the two sides). Not
  looked into. See `docs/OPEN_ISSUES.md`.

## The take-off nosedive in RATE: the limiter on the runway, at lift-off and far under the stall (2026-12-06, later)

Rhen, SimplePassenger_016 from Cape Runway 09R in RATE: "i just pulled up off the runway and everything was good,
then i tried to pull up a bit more and the elevators clearly didn't listen and i nosedived." And while it was
being worked on: "to me it reads as if the limiter was stopping me from doing something that needed to be done
which was to nose up."

His flight left no recording: the recorder wrote by itself only for an uncommanded roll. It now also writes for
a pull that is not answered (`FlightRecorder.WatchPull`: the pitch stick held up and the nose going down at more
than 2 degrees a second for 0.7 s, in the air; same file name, `procaeroparts_roll_<time>.csv`, the note says
which).

### Flown through the bridge to find it

A take-off can be flown through the bridge after all: `spawn` on `site:Cape_Runway_09R` with `throttle=1` and
`stage=true`, `hold` on then off for RATE, then `stick pitch=1` at the speed wanted. The recordings are
`procaeroparts_flight_takeoff_1` to `_9.csv` in the game's logs.

- A rotation at 95 to 100 m/s with pulls of 2 to 4 s afterwards flew cleanly, at full and at half throttle, gear
  down and up (takeoff_1 to _4). Slowed to 50 m/s in a steep climb, the limiter held the wing at its stall and the
  nose came down by itself at 3.5 degrees a second, 40 degrees in all, and was held again at -6. That is the
  craft out of speed, not a fault.
- **A pull held from 63 m/s crashed (takeoff_5).** Three things, in order:
  1. On the runway the limiter is off, so the pull key was the whole elevator. The craft rotated at 21 degrees a
     second and left the ground at 7.9 degrees of angle of attack (it stalls at 5.9), going on to 15.6. A wing
     dropped to 32 degrees of bank.
  2. The limiter pushed the nose down at 13 degrees a second, and then, with the wing at 0.2 to 0.45 of its stall,
     14 m up and the pull key held, let 0.06 to 0.15 of the stick through for two and a half seconds.
  3. RATE's new law took the 32 degrees of bank it found a second after lift-off as the bank to hold, and held
     it. A wing tip met the runway.

### What was changed

| Where | Before | Now |
| --- | --- | --- |
| `AlphaGuard.Ground`, called from `WingFlight` with a wheel on the ground above 20 m/s (not while the heading hold or the autolander flies) | the pull key was the whole elevator | a pull is cut by the measured share and its rise 0.8 s ahead: all of it 0.15 under the limit, none at the limit, a push past it |
| `AlphaGuard.Limit`, with `Power` (the pitch acceleration of a full stick over the stall angle, set by `WingFlight`) | the stick let through was the one whose settled share is under the limit: `PerStick` is 6 to 8 on this craft, so a tenth of the stick | besides that, one line each side: what is left under the limit 0.8 s ahead, times `min(1.5, 2.5² / Power)`. Over the line the stick is let through for what is left; under it the stick is pushed for what the share is over |
| `PerStick` and `Swing` in `WingFlight` | from the wings' restoring moment alone | from that plus the pitch damping of a craft whose path is bending (the manoeuvre margin). On this craft it took `PerStick` from the cap of 8 to 6.4: its elevator really is that strong |
| `RateLaw`, taking over a second after lift-off | held the bank it found | holds wings level until a roll key is pressed |

Rhen's reading was the right one for the second fault, and the line over the limit is the answer to it: far under
the stall the limiter now lets the stick through. The push under the line is for the first fault only (a wing
already past the limit, or about to be).

### The same take-off afterwards (takeoff_9)

A pull held for 5 s from 64 m/s: the rotation slowed to 4 degrees a second on the runway, the craft left the
ground at 0.81 of its stall and peaked at 0.96, the nose rose without a break from 1.4 to 15 degrees (the least
pitch rate was +0.8 degrees a second), the load stayed at 1.08 g or more, the bank at 0.1 degrees. Two more pulls
took the nose to 22 and 36 degrees and it was held there. No "pull not answered" was recorded. Before the last
of the changes (takeoff_8) the nose still dipped 6 degrees for two seconds after lift-off with the pull held.

The key presses of the earlier section flown again on Showcase_Viper, Showcase_Concordia_005 and
SimplePassenger_016 in the air: all steady, banks and noses held as before. On SimplePassenger_016 a push now
overshoots to -7.6 degrees a second, where it was -12.

Tests: `A_pull_far_under_the_stall_is_let_through_on_a_craft_that_barely_restores_itself` and
`The_whole_elevator_on_the_runway_does_not_rotate_the_craft_through_its_stall` in
`tests/ProcAeroParts.Tests/AlphaGuardTests.cs`. All 666 offline tests pass.

Not known: whether this is what happened in Rhen's own flight. It is the only way found to make this craft dive
after a take-off, and each of the three faults was real. If it happens again the recorder will have it.
Not flown: a landing, a take-off on another craft, the heading hold's take-off (it does not use `Ground`).

## The limiter gave the trim and no more: Rhen's crash on approach (2026-12-06, evening)

Rhen, after flying SimplePassenger_016 with the changes above: "it's better but the stall limiter wouldn't let me
pull up when my nose was pointed down, causing a crash. the stall limiter is much too strong and blocking user
input when action needs to be taken is what causes it."

His game was still open, so the recorder's ring was written from it over the bridge
(`command cmd=record args={"name":"owner_crash_1"}`; logs, `procaeroparts_flight_owner_crash_1.csv`, 226 s).

- **The crash, from 229 s.** 66 m/s, 103 m up, a push for 1.5 s took the nose from -2 to -7 degrees. Then the
  pull key was held for seven seconds. The assist asked for 0.23 to 0.33 of the stick. The limiter let 0.11 to
  0.15 through. The assist's own trim there was 0.15: that much holds this craft's nose at that speed. So nothing
  was let through for the pull. The wing crept from 0.65 to 0.87 of its stall in six seconds, the wings carried
  0.63 g rising to 0.95 (they carry 0.80 in steady flight at that speed; the body and the thrust carry the rest),
  and the craft met the ground at 8 m/s with the nose at -1 degree.
- **The whole flight.** A pull key was down for 2233 recorded steps in the air. The limiter was cutting in 1855 of
  them (83 %): the middle cut was 0.27 asked, 0.13 let through. In 770 of those the wing was under 0.7 of its
  stall.
- **What a pull at once would have done.** At the limit the wings carry about 0.15 g more than steady flight
  there, which bends the path up at 1.3 degrees a second: level in about five seconds and 20 to 25 m, from 84 m.
  The craft was close to its stall speed, so there was not much to give, and all of it was needed at once.

The cause is in the line added earlier that day (`AlphaGuard.Power`): it was counted from a centred stick. On a
craft that flies with the stick held back, the line gave the trim. It is now counted from `AlphaGuard.Base`, the
stick that has been holding the share still (the let-through stick, followed over a second while the share moves
less than 0.05 a second). The line is also quicker: it looks 0.4 s ahead and closes at 3.5 rad/s (0.8 and 2.5).

Test: `A_pull_from_a_trimmed_dive_goes_to_the_limit_at_once`. All 669 offline tests pass. The offline craft is
livelier than the real one, so that test only shows the line does no harm; the flight is the test.

Also seen in that recording, not changed:

- `g_avail` read 1.41 while the wings carried 0.95 g at 0.87 of the stall. Either it is a quarter too high, or the
  share is that of one strip that stalls before the rest. RATE's pitch key takes its rate from it.
- The limit is 0.88 of the stall angle (`AlphaGuard.Most`). The last 0.12 is lift the pilot never gets. It was
  left alone: with a limiter that now stops at its limit it could go up, and that is Rhen's call.

Installed and flown the same evening, through the bridge in Rhen's own window (logs,
`procaeroparts_flight_dive_fix_1.csv`): SimplePassenger_016 at 84 m/s, a push to a share of 0.44, then the pull
held. The wing was at 0.87 of its stall 2.5 s after the pull began (2.0 s from 0.63, where the crash took 6 s from
0.65), the wings carried over 1 g after 0.8 s and 1.26 to 1.47 g from 2 s on, and the share was held at 0.89 to
0.91. The limiter still cut the stick on the way up (0.10 to 0.14 let through of 0.20 to 0.23 asked): a rising
share keeps `OpenBand` (0.2) in hand, which holds the rise to about a third of a stall angle a second. Taking
that band down is the next step if the pull is still too slow for Rhen. There were key presses of the
Rhen's in that recording, so it is not a clean one. A steep slow climb left alone afterwards (`slow_fix_1`): the
nose was lowered from 31 to -6 degrees as the speed fell to 49 m/s, wings level throughout, and held there.

### One strength for the RATE assist: the ASSIST row (2026-12-06) (replaced 2026-12-08 by PITCH and STALL, below)

After the flights above Rhen had the limiter switched off through the bridge and found the pull no quicker: "it
doesnt feel any better with it off, something is limiting my pitch rate". The recording
(`procaeroparts_flight_owner_limit_off.csv`) showed the limiter cutting nothing and the pulls at 2.9 to 3.3 deg/s.
That was RATE's own pitch key (`RateLaw`), which asked for the rate that loads the wing to four fifths of what it
can carry, 3 deg/s at the least, and at 60 to 80 m/s on SimplePassenger_016 that is the least. His words for it:
"what i dont understand is what is making me not allowed to control my aircraft", "i don't want it to be sharp at
just 100m/s because i'm not landing at 100m/s". And of the limiter: "i think im going to want stall protection off
by default, possibly even removed. it takes way too much control away from the aircraft."

His design: "a slider that adjusts the strength of rate in reference to degrees per second and stall protection.
where 0% would basically be manual and 100% would be your super strict 3 deg/s."

Built as `ProcAeroParts.Physics.AssistLevel` (pure, tested in `AssistLevelTests`), one figure from 0 to 1 held in
`RateLaw.Assist`, set on the FLY tab's ASSIST row (shown in RATE only, under MODE), kept in the flight panel's
settings file as `assist` in percent, and settable through the bridge (`ratelaw`, args `assist` 0 to 1 and
`brisk_deg`). It is one setting for every craft, not per craft.

| ASSIST | a held pitch key | the angle-of-attack limiter |
| --- | --- | --- |
| 100 % | the rate sized to the wing, 3 to 12 deg/s (as before) | holds the wing to 0.88 of its stall (`AlphaGuard.Most`) |
| 50 %, the default | 10 deg/s at any speed (`AssistLevel.BriskDeg`) | holds the wing to its stall angle itself |
| 0 % | the elevator itself; nothing is held on release | none |

Between 100 and 50 the rate and the limit go from one to the other in a line. Under 50 the limiter's cut is
applied by a falling share (`AssistLevel.Limiter`, in `WingFlight` where the limiter is called), a rising share of
a held key goes straight to the elevator on top of the trim (`AssistLevel.Direct`, in `RateLaw.Fly`) and the rate
the rest asks for rises to four times the brisk one. The pitch trim is not learned while part of a key is direct.

**MANUAL now has no angle-of-attack limiter at all**, on the runway or in the air: it is the mode with nothing
between the keys and the surfaces, which is what 0 % is said to be. The craft's own "Limit angle of attack"
switch (the classic window) still turns the limiter off for one craft at any strength. A test that forces the
limiter on (`alphalimit on=true`) gets all of it at `AlphaGuard.Most`, as before. HEADING and AUTOLAND are as they
were: they never used this limiter.

Flown through the bridge on SimplePassenger_016, in Rhen's window (logs):

- 50 %, 88 m/s, pull held 3 s (`procaeroparts_flight_assist50_2.csv`): 5 deg/s in the first quarter second, then a
  steady 3.8 to 4.3 deg/s, the wing going from 0.67 to 0.95 of its stall, 1.38 g of the 1.87 g it has. The limiter
  cut the whole pull (0.11 to 0.16 let through of 0.4 to 0.5 asked). That is the wing: at 88 m/s all of its 1.87 g
  is 5.6 deg/s. Nose and bank were held on release.
- 50 %, 125 to 140 m/s in a dive (`assist50_1`, a spoiled run): 10 to 11.6 deg/s, 3.2 g, the limiter cutting only
  at the start.
- 25 %, 90 m/s, pull held 2 s (`procaeroparts_flight_assist25_1.csv`): 10 to 15 deg/s for half a second, the wing
  at 10 degrees against a stall of 5.6, then a wing drop at 67 deg/s to 76 degrees of bank. So under 50 % the
  craft stalls from a held key at landing speed, as it does in MANUAL: full elevator on this craft is worth six to
  eight stall angles, and that is the craft's, not the assist's.
- MANUAL, hands off, from an air start at 85 m/s (`assist50_1`, its first 12 s): with no limiter and no trim the
  nose went down at up to 34 deg/s, the wing to 37 degrees negative, and the craft was on its back in 5 s. Before
  this change the limiter's floor caught that. Rhen's six wing drops in MANUAL the same evening
  (`procaeroparts_flight_owner_manual.csv`) were each a recovery from 20 to 49 degrees angle of attack, one wing
  flying again before the other.

Not done, and Rhen's to decide: whether MANUAL should keep some stall protection after all, and the travel
of 016's elevator (SURFACES tab), which is what makes a direct key so violent.

### One icon for each tab on SpatialHud's panel bar (2026-12-06)

Rhen: "lets also add the bar that shows all tabs for all UI to collapse and expand them. it's in the
artifact". The canvas's row ("Panel icons and menu") begins FLY, AUTOPILOT, SURFACES, WHEELS, JETS; the game had
one FLIGHT icon for the whole flight panel. `PanelMenuLink` now registers five entries (`procaero:fly` and so
on), and SpatialHud shows the row all the time (its README, "The panel bar").

What a tab's icon means is in `FlightHud.MenuState(tab)` and `SetMenuState(tab, state)`:

| The tab is | Its icon shows | A click |
| --- | --- | --- |
| the one the main panel shows | a line (a dot if the main panel is minimized) | closes the main panel |
| separated, in its own panel | a line (a dot if minimized) | puts it back in the strip, not picked, so it is off the screen |
| in the strip, not picked, or the main panel is closed | dim, no line | picks it in the main panel and opens that |
| not on this craft (WHEELS with no gear, AUTOPILOT with no wing) | no icon | |

A separated tab now stays on the screen when the main panel is closed; it has its own icon to close it by.
Until this change a closed main panel took the separated tabs with it, as one icon stood for all of them.

Seen in the game on SimplePassenger_016: five icons, FLY underlined, the other four dim. The clicks themselves
were not tried, as the bridge has no pointer.
### The heading wanted leads the craft by 90 degrees at most (2026-12-06)

Rhen: "can you make heading limted only to 90 degrees?" In HEADING the yaw keys turn the heading wanted at
the SLEW RATE, which is faster than the craft turns. A held key ran the heading wanted away from the craft, and
past 180 degrees ahead the craft reversed its turn. `HeadingHold.Limited` now holds what the keys, the panel's
arrows and a pull on the number do to within 90 degrees of the heading flown (`LeadMostDeg`), while the hold
flies. A heading typed into the panel is taken as typed, and so is one set through the bridge. Built; not flown.

## An intake's mirror twin wears the mirror image of its shape (2026-12-06)

Rhen: "air intakes don't respect symetry when using the left to right offset, at least the ones generated
from engines". A duct's shape (`DuctShape`: length, side, up, roll, and the rest) is in its own frame, and its
symmetry twin was given the same numbers. That is right for the pair as the game makes it, turned half a turn
about the parent's long axis. It is wrong for a mirror pair. `WingPanelUi.MirrorOne` stands the twin of any part
but a wing at the mirrored place with its side axis (Y) flipped back, so the twin faces the same way as the
leader, and the same Side sent both intakes off to the same side of the craft.

In that twin's frame the mirror image of a point (x, y, z) is (x, -y, z). So the twin's shape is the leader's
with Side and Roll negated (`DuctShape.MirrorImage`, `DuctParts.Mirrored`). A left and right pair is its own
image and is left alone: its first duct always leaves the engine's face from the +Y half, and with Side negated
the two ducts would cross. Up, a top and bottom pair and a ring need nothing else.

Where it is applied:

- `WingPanelUi.MirrorOne`, when both parts are ducts, after the twin is posed. This is the one that holds: it
  runs every frame for the engine or intake last clicked in the editor.
- `DuctPanelUi` (a slider moved) and `WingPanelUi.AttachDuct` (the engine section's button), through
  `DuctParts.TwinShape`. That reads from where the two ducts stand whether they are a mirror pair, and gives the
  same shape back for a ring or for a pair still turned half a turn.

A craft saved before this keeps its intakes where they were until one of its engines or intakes is clicked in
the editor. Test: `DuctTests.A_mirror_twins_shape_is_the_leaders_duct_left_for_right` (the twin's duct is the
leader's, left for right, point for point, in every arrangement). Installed 2026-12-07. Not seen in the game:
it needs a click in the editor, which the bridge cannot make.

## The `fuel` bridge command (2026-12-06)

`fuel` answers, for every jet engine of the controlled craft, the tanks the game's fuel lines reach from it,
the part each tank is in and what it holds. Read twice, it shows which tanks are draining. Written to settle
whether the fuel halves feed an engine: SimplePassenger_016 carries three lower fuel halves and a 6.5 t tank,
and its one propellant figure (8813 kg, then 8503 kg 515 s later, 0.60 kg/s for two engines at 0.30 each)
cannot say which tank the fuel came from.

Run 2026-12-07 on a copy of 016 put in the air with its engines lit: both engines reach all four tanks (the
three `ProcAeroParts_Module_S_kestrel` halves and the tail cone), and all four drain together. Each half went
from 1776.4 kg to 1762.8 kg while the cone went from 6516.8 to 6503.3. **The fuel halves feed the engines.**

What is known without it: the frames (K, L) carry `BulkFluid` on both stack connectors and both bays, the fuel
halves (O, P, S, T) on their bay connector and they have a tank (`blender/module_specs.py`, since 2026-12-01;
the installed `ProcAeroPartsModuleGameData.xml` has all of it). 016's halves are joined to their frames
connector to connector (its craft file lists the joint on both sides), and the game passes fuel across a joint
whose two connectors both carry `BulkFluid` (`Part.Connection.HasCapabilities`). The note in
`25_showcase_aircraft.md` that a frame's stack connectors carry no fluid was from before that change.

## The ASSIST row split in two: PITCH and STALL (2026-12-08)

Rhen: "for stability assist what do you think about one slider to control rate (3deg/s - 10deg/s) and one to
control stall protection (0% = nothing 100% = strict protection)", then "lets do 25 deg/s and also have a readout
for what deg/s on the actual rate slider. ideally if there are units that we can use for the assist that would make
it somewhat intuitive that would help too."

`ProcAeroParts.Physics.AssistLevel` now holds two settings, both for every craft:

- `RateDeg` (the PITCH row, RATE only; settings key `rate_deg`; bridge `ratelaw` arg `rate_deg`): the pitch rate a
  full pitch key asks for, 3 to 25 deg/s, default 10, the same at any speed. The old sizing to the wing (four fifths
  of the load it can carry) and the "keys direct" end under 50 % are gone: MANUAL is the mode for the keys straight
  to the surfaces. `RateLaw.PitchKeyDeg` and `AssistLevel.BriskDeg`, `KeyRate`, `Direct` were removed.
- `Protection` (the STALL row, RATE and HEADING alike; settings key `stall_protection` in percent; bridge `ratelaw`
  arg `stall`, or the old `assist`): 0 to 1, default 0.5. In RATE (and wherever the angle-of-attack limiter works) it
  is `Limiter` and `Most` as before: 100 % holds the wing to AlphaGuard.Most (0.88) of its stall angle, 50 % at the
  stall angle, under 50 % the cut is let through by degrees. In HEADING it is `HoldMargins` as before. Until now the
  limiter took RATE's ASSIST and HEADING's margins took HEADING's own ASSIST; one setting serves both now.

The readouts, standard terms only. PITCH: the number in deg/s. STALL: the number in percent, then in RATE "HARD, AOA
10.6 deg" (from 50 %; the angle the limiter holds the wing to, Most times this craft's StallAlphaDeg) or "SOFT, AOA
12.0 deg" (under 50 %: a held pull goes through, as Boeing's soft limits), in HEADING "1.18 Vs" (the speed over the
stall from which the climb asked is flown in full), and "OFF" at 0. A settings file from before keeps its `assist` as
the stall protection; `hold_assist` is dropped. The row is `FlightHud.SliderRow`, which replaced `AssistRow`.

Not flown yet.

## Shift and Ctrl as throttle: added, then taken out (2026-12-08)

Rhen: "the throttle is stuck at 5%", then "shift and control are supposed to be throttle not up and down arrow".
KSA 2026.11.16's own throttle keys are the Up and Down arrows; Shift is Sprint and Left Ctrl is CameraDown
(`Input.cs` defaults). Only the LTAK airships have Shift and Ctrl (`Airships/src/Airships/Ksa/AirshipKeys.cs`). A
craft the bridge spawned with `throttle: 0` sat at the jets' 5% minimum (`MinimumThrottle 0.05`) and Shift did
nothing; a craft launched from the editor starts at 100%, which is why it had not shown. A diagnostic logger
(`ThrottleWatch.cs`, removed) showed no arrow press reaching the game in the failing session.

A `ThrottleKeys.cs` gave mod craft Shift and Ctrl (and let the steering keys match under them); Rhen confirmed Shift
worked. Then, the same day: "can we make the mod just not change any defaults with keybinds unless they are specific
to our mod?" It was taken out: the throttle is the arrows, as in stock KSA.

**The rule from here: the mod changes no stock key.** It may give its own features keys the stock game does not use
in a craft. Audit, 2026-12-08, against the stock defaults:

- G (gear up/down) and B (brakes): stock binds them to Supplies and Board, which act only on a kitten on EVA
  (`Program.cs`, `KittenEva.cs`). The mod reads them only for a craft (`GearKeys.cs`). No clash.
- The yaw keys steer the nose wheel and, with TAXI on, the pitch keys drive the taxi motors: the mod reads the game's
  own key state for its own parts; the keys keep their stock meaning.
- T (ToggleStabilization): stock. The panel's buttons send the game's own T event; the mod does not rebind it.
- Escape: closes the mod's own pop-up only.

Rhen's own Shift/Ctrl throttle and arrow-key pitch and roll live in a separate local-only mod,
`KSA_Modding/PersonalKeys` (never released), so the released mods keep stock keys.

## The stall made rounder (2026-12-08)

Rhen: "do you think our smoothing between stable flow and stall is too strict?", then "please fix the stall, i think
it's what has been causing my control issues". `WingLift.At` (core library) had lift straight up to the greatest
lift, a sharp corner there, a fall to a flat plate's lift over a fixed 8 degrees whatever the planform, and no
control-surface effect on a stalled strip. Now (details in `WingLift`'s summary):

- the curve bends over from 75% of the greatest lift and peaks at 1.25 times the angle where the straight line
  reaches it (NACA 0012: line reaches CL 1.4 near 12.7 deg, real peak near 16 deg);
- the fall past the peak has no corner and takes 8 deg for a straight wing of aspect ratio 6 or more, wider with
  sweep and low aspect ratio (K15's wing: 14 deg);
- a stalled strip's surface keeps 0.4 of its effect, on the flat plate's angle.

`WingLift.StallAngle` is the one stall angle now (the peak). The limiters, the panel's STALL row, the flight
recorder's stall margin and the bridge's `wings` all read it, so every limiter setting holds the same share of the
real peak: at the strictest (0.88) K15's wing now holds CL 0.95 at 15.0 deg, where it held 0.86 at 12.0 deg.
Curves: `docs/parts/stall_curves_2026-12-08.png`. 683 tests pass. Not flown yet.

## Mirror buttons on the part (2026-12-08)

Owner, after the canvas mock-up "Mirror toggles on the part": "make it part of the parts as a spatial UI like
the current wing widgets rather than something in the UI panel ... a mirror symbol for each axis to activate or
deactivate that axis (like 2 boxes with a vertical line split to indicate a mirror)". Then "i like it, lets build
that".

`Ksa/MirrorWidget.cs`. Three buttons, X red, Y green, Z blue, under the wing, gear leg, jet engine or intake last
picked up or clicked (or picked in the outliner). Each is two boxes split by a line; the boxes lie along that
building axis as it runs on screen, so the split line lies along the mirror plane. Colour means on. The pointer on
a button shows the planes (through the part the group hangs on) and what a click will do; a click turns that
mirror on or off. Each mirror on doubles the parts: one axis a pair, two axes four, three axes eight.

How (`MirrorSets`):

- The copies are KSA's own symmetry copies. A click rebuilds the group from the part clicked: the other copies
  leave the symmetry group (KSA deletes all of a part's copies with it, `Part.Disconnect`), are deleted with the
  editor's `DeletePart`, and `VehicleEditor.CreateRadialCopies` makes 2, 4 or 8 again. One undo step.
- Each part keeps the set of mirrors (bits 1 X, 2 Y, 4 Z) that takes the group's first part to it. Mirrors across
  the building's axes commute, so the copy of A standing as B is A in the mirrors of both sets combined (XOR). An
  odd count is the other hand (a wing's Mirrored bit, a gear's side axis flipped, an intake's mirrored shape); an
  even count is a half turn, the same hand. `MirrorOne` and `MirrorError` take the set of axes now, not a normal.
- A group with no set yet (a craft loaded, a pair just placed) is read from where its parts stand. A pair matching
  no plane is mirrored across the guessed axis, as before. A ring of 3, 4, 6 or 8 matching none is KSA's radial
  symmetry and is left alone until a button is clicked, which turns it into a mirror set.
- Only for a part hung on one that is not itself a copy, in one symmetry layer. A part on a copy (a fin on one of
  two tailplanes) keeps the nested path in `WingPanelUi.MirrorPair` and its "Next axis" row in the panel. For the
  rest that row is replaced by a note pointing at the buttons.
- `WingPanelUi.Apply` gives a copy the other hand only when it is an odd number of mirrors away.

Built and unit tests pass (683). Tried by Rhen in the editor on K15_004, 2026-12-08: "looks good to me".

## The gear halves froze the editor (2026-12-08)

Rhen: "i just had a crash with one of the dual fuselage structural frame pieces", then, with it happening: "i just
used the part just now for the fuselage frame. it's freezing now". Three stack samples of the hung game
(`dotnet-stack report`) all stood in `GearMounts.Search`, called from `ModuleGear.Load` through `GearModel.For`.
The first module part placed in a session (any `ProcAeroParts_Module_*`) loads the gear halves, which size the twist
gear at 0.65 times the half's diameter. No mount layout is stored for that size (`GearMountsPresets`), so the full
brace and actuator search ran on the game's main thread: about 8 minutes, after which the game went on. Once a
session, as the plan is cached.

`GearModel.For` now plans with `CompactMounts = false`: the strut, wheels and tyres it reads are the same either way
(the mounts move only the brace and the actuator). `GearModelPlanTests` checks that for every catalogue gear with a
stored layout, and that a half's model takes under 2 s.

## Autoland knows the Cape runways (2026-12-08)

`AutoLand.Strips` adds LaunchCatapult's `Runway.Strips` (the Cape airfield's three runways, from
`LaunchCatapultCapeRunways.txt`) to the Kilimanjaro runway. The bridge's `autoland go` and `deck` took the longest strip
known, which with the Cape's equal runways could be the other airfield; they take the nearest one at least 2 km long now.
The panel's AUTOLAND list was nearest first already. Not yet flown.

## G limit up to 50 g, 18 g to start (2026-12-08)

Rhen: "there is one more thing limiting our ability to pull high pitch and i think it's the pitch g-limiter. can we
set that so it can be set to 50g? with a default of 18g. same with yaw". The one limit both rows hold to
(`FlightStore.Craft.MaxG`) now goes 1 to 50 g (`MinG`, `TopG`) and starts at 18 (`DefaultG`); it was 1 to 20 and 6.
Craft already in `flight.json` keep the value saved for them; several sat at the old top, 20.

## RATE's pitch rate 3 to 100 deg/s, 30 to start (2026-12-08)

Rhen: "can we change rate to max out at 100deg/s? and default to 30deg/s" (`AssistLevel.RateMaxDeg`,
`RateDefaultDeg`; were 25 and 10). A value already saved in `flight_panel.txt` is kept.

## The plume preview taken out (2026-12-08)

Rhen: "lets remove plume preview from the mods, that was just a test". `PlumePreview.cs` is gone; the recipe lookup
the afterburner plume needs is `ExhaustRecipes.Ours()`.

## The stall limiter hunted on a brisk craft (2026-12-08)

Rhen, flying the K20 Harpia after the G limit went to 18 g: "there is a new oscilation that is showing up in the harpia
when pulling up, it doesnt seem to allow me to pull the gs i want to even though i have plenty of speed and authority".
The recording (`logs/procaeroparts_flight_harpia_pull_osc.csv`, the bridge's `record`) has the angle-of-attack
limiter, not the G limiter: at 230 m/s with the pull key held, its ceiling flipped between +0.3 and -0.03 of the stick
about twice a second, the angle of attack between 4.4 and 10.7 degrees (stall about 12.5) and the load between 2 and
8 g with 11 available. Before that day the G limiter, at 6 g, cut the pull first.

Two faults in `AlphaGuard.Limit`, found offline (`AlphaGuardTests.A_brisk_craft_read_a_step_late_is_held_without_hunting`):

- **The share is read a step late** (the wing's state is read before the physics step the stick acts in), and it was
  compared with the model as it is now. A craft told the truth about itself hunted from a swing of about 7 radians a
  second at 72 steps a second; the Harpia's pitch swings at about 10 (alpha peaks 0.32 s after a step at 150 m/s).
  `Seen` (1 in the game, `WingFlight.Flight.Alpha` and `.Slip`) compares the share with the model as it was when the
  share was read: a Smith predictor.
- **The line under the limit counted from a stale Base.** Base, the stick that holds the share where it is, is only
  followed while the share stands still. A brisk craft brought to the limit straight from a pull found it still at the
  centred stick: the line pushed to nothing at the limit, the share fell, the settled limit let the stick back, and
  round again. On a craft that restores itself (swing known, PerStick under the cap) the line now counts from the
  model's stick when that is further toward the pull. Craft that barely restore themselves keep Base (their tests).

Offline the Harpia's case (and swings of 7 to 20 rad/s) now holds within 0.04 of the limit. Separately, the figures
the limiter is told for the Harpia are about three times off: a full stick worth 2.9 stall angles and a swing of 3.4,
where it flies about 1 and 10. Something resists its pitch that the mod's wing sums leave out, most likely the game's
own aero on the fuselage. The limiter holds through that error offline; the figures themselves are not mended. Not
yet flown.

## SAVE REPORT: a bug report in one zip (2026-12-08)

Rhen: "we also need some debug tools, mainly we need an easy way for people to export a craft file and the flight
recorder for that craft, so when other people say they have problems we can analyze them". The FLY tab's SAVE REPORT
chip (and the bridge's `report`) writes `exports/ProcAeroParts/reports/report_<time>_<craft>.zip` and selects it in
Explorer (`DebugReport.cs`): the craft as it flies (`VehicleSaveData.Create(id, v.Parts).WriteTo`, with a meta.toml, so
it opens in the editor from Vehicles\), the flight recorder's 2.5 minutes, this session's roll recordings, info.txt
(versions, mods, the craft's state, the limiters' figures, its saved flight settings and the panel's), and the last
3000 lines of the mod's and the game's logs. The profile folder is written %USERPROFILE% in every text file. Rhen's
first report (the Harpia, 107 s) read back whole; its pulls showed the limiter fix holding.
