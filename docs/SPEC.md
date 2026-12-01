# ProcAeroParts: procedural wings, control surfaces and landing gear for KSA

Status: **draft v3, 2026-11-19, not approved for building.** Target build: KSA 2026.11.16.5901
(installed 2026-11-17). v1 and v2 are in git history.

Changes from v1: the owner answered the open questions (name, basic re-entry, folding legs); KSA's
new aerodynamics was read from the decompiled game and replaces most of v1's drag and supersonic
plan; the save budget is counted field by field; mirroring, runway contact and collider sizing each
have a concrete design.

Changes from v2: KSA's pressure law is confirmed callable from a mod (6.3); the mirroring rule
follows the symmetry group instead of the craft's up (5.1); the shielding loss is measured in P1
with a fallback (6.1); flap detents and a performance budget are set (6.4, 10).

## 1. Goal

A standalone StarMap mod that lets a player build aircraft, spaceplanes and landers in Kitten
Space Agency from parts whose shape they set in the editor:

- **Procedural wing panels**: span, root chord, tip chord, sweep, thickness, twist, dihedral.
- **Procedural control surfaces**, both ways (owner, 2026-11-19):
  - a separate part that snaps to the trailing edge of any wing, or stands alone as a fin or an
    all-moving tail;
  - a surface built into a wing panel, set by where it runs along the span and how deep it is.
- **Procedural wheeled landing gear**: retractable or fixed, nose-wheel steering, differential
  brakes, sprung legs.
- **Procedural pogo legs** that fold for stowage (owner: "pogo legs need to fold yes").

All geometry is generated from sliders. Art is plain and generated; the owner's art can replace a
piece later without changing the physics.

**Speed range** (owner): subsonic flight done properly, supersonic flight and a basic re-entry
handled. "Basic" means a spaceplane can glide back from orbit with sensible lift, drag and trim;
heating, ablation and real-gas effects are out.

### Out of scope for v1

- Air-breathing engines, propellers, rotors.
- Fuel in wings.
- Heating and thermal limits on re-entry.
- Wind, turbulence, ground effect, downwash from one surface onto another.
- Four-wheel bogies (v2; LTAK's rocking carriage is the base).
- Gear bay doors. Retracted gear folds into open space; drag goes to zero as if a bay closed.
- Showing the wings in KSA's own aero debug overlay (they are not in KSA's aero mesh, 6.1); the
  mod draws its own strip overlay instead.
- Switching LTAK to these parts.

## 2. What KSA already does (decompiled 2026.11.16.5901)

This section is the ground truth the design rests on. Every claim was read in the decompiled
`KSA.dll`; the class names are given so a later build can be re-checked.

### 2.1 Aerodynamics

The latest builds replaced the bounding-box drag with a real panel model (`KSA.Aero`, about 24,500
lines):

- **The aero shape is built from the craft's colliders**, not its render meshes.
  `AeroMeshSource.Gather` walks every `ColliderModule` of every part (box, sphere, capsule,
  cylinder, convex hull) and builds a surface mesh from them. Thin shapes become "sheets" with a
  front and a back face; closed ones become "solids".
- **Pressure on each panel comes from a local inclination law** (`LocalInclinationLaw`):
  tangent-wedge for sheets and tangent-cone for solids, with shock detachment and a Newtonian
  limit, interpolated from tables over Mach and the ratio of specific heats. This is a
  supersonic and hypersonic method. **Mach is clamped to at least 1.3**, so at subsonic speed KSA
  uses its Mach 1.3 pressures.
- **Skin friction** per panel from running length (`SkinFrictionLaw`), and **shielding** of panels
  behind other panels (`FreestreamShielding`).
- **Body rates** are included, so a rolling or pitching craft feels damping.
- **The aero mesh is rebuilt only when the craft's structure changes** (`PartTree`'s
  `DerivedData.AeroMesh`, a background job). The physics step waits for it. Rebuilding it for
  every control-surface movement would be far too slow.
- The old box drag (`ComputeDrag`, `(CdA + 0.1 x area) * q`) is now only a fallback when no aero
  mesh exists.

What this means for wings: KSA would give a flat wing collider a lift slope near
4 / sqrt(M^2 - 1) at all subsonic speeds, which is about 4.8 per radian. That is not far from a
real wing's slope at low speed. However, KSA models no stall, no induced drag, no aspect-ratio
effect and no flap lift, and it cannot move a surface in flight.

### 2.2 Colliders

- A `ColliderModule` holds a shared `ColliderTemplate` and a **uniform** scale (`SetScale`). It
  cannot stretch a box along one axis.
- `ColliderModule` has a public constructor `(templateId, template, positionPartAsmb,
  collider2PartAsmb)`, and the template classes (`BoxColliderTemplate`, `CylinderColliderTemplate`,
  `ConvexHullColliderTemplate`, ...) are ordinary classes. So the mod can **create a collider of
  any size at runtime**, if adding and removing modules on a live part is safe. That last part is
  spike S2.

### 2.3 Physics world and ground

- Physics is BepuPhysics v2. Each physics bubble has a `ConstraintSim` with a public `Simulation`.
- **Terrain near a craft is Bepu statics** (`BubbleTerrainBlocks`), and so are launch pads and
  other static objects (`StaticObject`). So one Bepu `Simulation.RayCast` sees the ground, a
  runway and a pad alike. LTAK's gear reads only the height map and misses pads; this mod will
  not.

### 2.4 Saving

- KSA's save format is a closed set of typed lists. A mod cannot add fields (LTAK `PartStore`).
- Per part, a craft file keeps position, rotation and Scale. Shape data must therefore live in
  **Scale**, so it travels with a shared craft file. A sidecar file would lose the shape when a
  player shares a craft.

### 2.5 Symmetry

KSA's symmetry is **radial only** (`Part.SymmetryData`: a base part, an order, the copies). There
is no mirror mode. A left wing made by 2-fold symmetry is the right wing **rotated 180 degrees
about the attach axis**, so it is upside down. See 5.1.

### 2.6 Stock landing leg

`CoreLandingA_Prefab_MediumLandingLegA` is a mesh with a `KeyframeAnimationModule` (deploy/retract)
and colliders. It has no suspension. There are no stock wheels.

## 3. What is reused from LTAK

LTAK (`KSA_Modding/Airships`) proves several hard pieces. They are **copied**, so the mods do not
depend on each other. Every Id gets the prefix `ProcAeroParts_`, because KSA's mesh namespace is
global and a collision silently stops a mesh loading.

| LTAK piece | What it proves | Change here |
| --- | --- | --- |
| `Ksa/ProcWing.cs` | Per-instance meshes by rewriting spare "slot" meshes after load | Slot pools of several sizes, shared by all part types |
| `Sim/WingMesh.cs`, `WingShapeCodec` | NACA 00xx loft; numbers packed into Scale | Dihedral, surface cut, mirroring, the bit layout in 4 |
| `Sim/WingPlanform.cs`, wing terms in `AirshipAero` | Lift slope, stall, induced drag | Strips, flap lift, the speed blend in 6.3 |
| `Ksa/LandingGear.cs`, `Sim/GearMath.cs` | Spring/damper legs, tyre grip, rolling, brakes, kneeling | Bepu ground ray, steering, differential brakes, code-driven retract |
| `Ksa/EditorPanel.cs` | ImGui sliders that apply to symmetry copies | One panel per part type |

LTAK's **drag override is not carried over**: KSA's new aero model makes it unnecessary.

## 4. Where a part's settings are saved

LTAK packs integers into Scale in steps of 1e-12 above 1.0, keeping each axis within 1% of 1:
up to 1e10 steps, **33 bits per axis, 99 bits per part**. The part renders at true size; the mesh
and colliders divide the small excess back out. KSA's own scale gizmo would wipe the shape, and the
editor panel says so.

Every field below has a fixed range and step, so a saved craft reloads to the identical shape. A
2-bit layout version comes first in every part, so a later layout can still read old crafts.

### 4.1 Wing panel (97 of 99 bits)

Layout version 1 (2026-11-23), as `WingCodec` packs it. The owner asked for a choice of NACA
airfoil: the four-digit family, one section per wing part. Camber and its position took 7 bits,
paid for with coarser steps elsewhere.

| Field | Range | Step | Bits |
| --- | --- | --- | --- |
| Version | 1 | | 2 |
| Span | 0.5 to 60 m | 0.02 m | 12 |
| Root chord | 0.2 to 30 m | 0.02 m | 11 |
| Tip chord, share of root | 0.02 to 1.0 | 0.01 | 7 |
| Leading-edge sweep | -30 to 70 deg | 0.5 deg | 8 |
| Thickness t/c (NACA digits 3 and 4) | 0.04 to 0.24 | 0.005 | 6 |
| Twist | -15 to 15 deg | 0.5 deg | 6 |
| Dihedral | -20 to 20 deg | 0.5 deg | 7 |
| Mirrored | flag | | 1 |
| Built-in surface inner station | 0 to 1 of span | 0.02 | 6 |
| Built-in surface outer station | 0 to 1 of span | 0.02 | 6 |
| Built-in surface chord share | 0.10 to 0.45 | 0.01 | 6 |
| Surface max deflection | 0 to 37.5 deg | 2.5 deg | 4 |
| Surface roles, 4 inputs | auto / + / - / off | | 8 |
| Camber (NACA digit 1) | 0 to 9% of chord | 1% | 4 |
| Camber position (NACA digit 2) | 0.1 to 0.8 of chord | 0.1 | 3 |
| **Total** | | | **97** |

Inner station equal to outer station means no built-in surface. Two bits are spare. A part at Scale
exactly 1 has never been shaped and reads as the default. The five-digit and six-series families
are left out: six-series sections need stored tables.

The section is built with its thickness straight above and below the mean line (`Airfoil.Camber`).
Thin-airfoil theory on the mean line gives the angle of zero lift and the pitching moment for the
flight model (`Camber.ThinAirfoil`, NACA 2412: -2.08 deg and -0.053).

### 4.2 Separate control surface (59 bits)

Version 2, span 13, root chord 12, tip share 8, thickness 6, deflection up 4, deflection down 4,
mirrored 1, roles 8, and 1 spare bit for "all-moving" (the whole part pivots, no fixed fairing).

### 4.3 Wheeled gear (72 bits)

Version 2, strut length 0.3 to 6 m in 0.01 (10), wheel diameter 0.2 to 2.0 m in 0.01 (8), wheel
width 0.05 to 0.8 m in 0.01 (7), wheels 1 or 2 (1), travel 5 to 40% of strut in 1% (6), spring
rate on a log scale, 64 steps (6), damping 0 to 1.5 of critical in 0.05 (5), retract mode fixed /
forward / back / inward / outward (3), fold angle 0 to 120 deg in 1 deg (7), steering none / steered
/ castering (2), max steer 0 to 70 deg in 1 deg (7), brakes (1), mirrored (1), spare (6).

### 4.4 Pogo leg (60 bits)

Version 2, strut length 0.3 to 8 m in 0.01 (10), strut diameter 0.03 to 0.6 m in 0.005 (7), foot
diameter 0.1 to 2.0 m in 0.01 (8), travel 5 to 50% in 1% (6), spring (6), damping (5), splay angle
0 to 45 deg in 1 deg (6), fold angle 0 to 135 deg in 1 deg (8), mirrored (1), spare (1).

Spring and damping are also adjustable in flight, as in LTAK. Those flight-time values are not
part of the shape and go in a per-craft settings file. Losing that file only resets them to the
saved defaults.

## 5. Parts and geometry

| Part Id | Sub-parts | Notes |
| --- | --- | --- |
| `ProcAeroParts_Wing` | panel, built-in surface | One half-wing |
| `ProcAeroParts_Surface` | fairing, moving surface | Trailing-edge snap, fin, or all-moving |
| `ProcAeroParts_GearWheel` | mount, strut, oleo rod, fork/axle, wheel x2 | Fixed or retracting |
| `ProcAeroParts_GearLeg` | mount, upper strut, lower strut, foot pad | Always folding |

### 5.1 Mirroring

Because KSA's symmetry rotates the copy 180 degrees about the attach axis, the copy is upside
down. Each part therefore builds its mesh, colliders and aero **in a mirrored local frame when its
Mirrored bit is set** (Z flipped and triangle winding reversed). A dihedral wing then stays
dihedral on both sides, a twisted wing washes out on both, and a built-in surface's "up" is up
on both.

- **The rule follows the symmetry group, not the craft's up.** KSA builds craft standing up
  (along +X, per LTAK), so "up" is not a usable reference. In a group of order 2, the copy is the
  base turned 180 degrees about the symmetry axis, and that copy gets the Mirrored bit. The mirror
  plane contains the symmetry axis and the base panel's own normal, so the pair is a true
  left/right mirror. In groups of order 3 or more (cruciform or tri-fin tails), no copy is mirrored:
  a radial pattern is what the player asked for.
- The base part never gets the bit. The editor panel has a "Flip" button to override the rule.
- Control inputs read the bit, so a mirrored aileron deflects the opposite way and the craft rolls.

### 5.2 Meshes

KSA sizes one vertex buffer for all part meshes at load, so meshes cannot be added later. As in
LTAK, the mod ships spare slot meshes and rewrites them:

| Pool | Vertices | Count | Used by |
| --- | --- | --- | --- |
| Large | 512 | 64 | Wing panels |
| Medium | 256 | 96 | Moving surfaces, wheels, foot pads |
| Small | 128 | 96 | Mounts, struts, rods, forks, hinges |

(Measured on the generated meshes, 2026-11-19: see docs/MODELS.md.)

That adds about 70,000 vertices, a few MB. A slot returns to the pool after 240 undrawn frames.
Moving pieces are sub-parts posed in code each frame, as LTAK poses its carriage.

**Built-in surface mesh.** The wing panel mesh is cut at the hinge line between the inner and
outer stations. The fixed part gets a rounded trailing-edge cove; the moving surface gets a matching
rounded nose, so there is no visible gap at any deflection up to the limit. The cut runs at a
constant share of the local chord, so the hinge line is straight on a tapered wing.

### 5.3 Colliders

Each procedural part gets colliders generated for its shape (spike S2 decides how):

- Wing panel: a **convex hull** of the panel, per panel (it is convex as long as twist is small; a
  strongly twisted panel is split into 2 to 4 spanwise hulls).
- Surface: a thin hull per moving piece.
- Gear and legs: cylinders for the strut and wheels, a short cylinder for the foot pad.

**Fallback if colliders cannot be created at runtime:** ship collider templates in 12 sizes per
shape (a geometric series) and pick the nearest, scaled uniformly. Shapes then collide a little
loosely but correctly enough for ground strikes and aero exclusion.

## 6. Aerodynamics

### 6.1 Ownership

**ProcAeroParts owns the aerodynamics of its wings and surfaces at every speed. KSA owns the rest of
the craft.** The mod patches `AeroMeshSource.Gather` to skip colliders belonging to ProcAeroParts
parts, so KSA builds the fuselage alone. The parts keep their colliders for physical contact.

Why not leave the wings to KSA and add a subsonic correction on top: KSA cannot move a surface
without a full aero rebuild (2.1), and adding our lift on top of KSA's would count the wing twice.
Owning the wing outright keeps every force in one place.

What is lost: KSA's shielding of a wing by the fuselage, and of the fuselage by a wing. On a
spaceplane re-entering at 40 deg nose-up, the wing shields the fuselage's belly, so without it the
fuselage drag comes out too high.

**This is measured in P1, not assumed.** A test spaceplane at Mach 6 and 40 deg is run twice in
the same diagnostic launch. Once its wings are left in KSA's mesh as plain colliders. Once they
are excluded and the mod's strips take over. If the total forces differ by more than 10%, the
fallback is a **hypersonic handover**. Above Mach 3, the fixed wing panels go back into KSA's mesh
(one background rebuild per crossing, with a 0.3 Mach dead band so it never toggles). The mod then
models only the control surfaces' deflection increment there.

### 6.2 Strips

Each panel is cut into spanwise strips: 4 by default, one per 2 m of span, at most 12. Each strip
gets its local airflow from the craft's velocity plus its rotation, so roll damping and yaw-roll
coupling come out naturally. It also gets its own angle of attack, including twist, dihedral and
any control surface on it.

### 6.3 Speed regimes

| Mach | Model |
| --- | --- |
| Below 0.6 | Subsonic: the panel's 3D lift slope (Helmbold/DATCOM, as LTAK), stall with a soft drop, induced drag from aspect ratio and span efficiency 0.8, profile drag from t/c. Flap lift by thin-airfoil effectiveness tau(cf/c). |
| 0.6 to 0.95 | Same, with Prandtl-Glauert compressibility capped at 1.7x, and drag rise from Mach 0.8 by a Korn-type rule (critical Mach from sweep and thickness). |
| 0.95 to 1.3 | Blend, smoothstep from the subsonic answer at 0.95 to the supersonic one at 1.3. |
| Above 1.3 | Supersonic and hypersonic: **KSA's own `LocalInclinationLaw`** (tangent-wedge) applied to each strip's upper and lower face, with KSA's `SkinFrictionLaw` for friction. The craft's wings then behave exactly as KSA would treat the same shape, including Newtonian behaviour at re-entry. |

This works from a mod. `new LocalInclinationLaw(mach, gamma)` is public, and so is its scalar
`ComputePressureCoefficient(sinInclination, TangentBody.Wedge)`. That one call covers the windward
face and the leeward face (by the sign of the inclination). `SkinFrictionLaw` has a public
constructor and `ComputeCoefficients(runningLength)`. Gamma comes from the atmosphere's mixture at
the local temperature, as KSA does. The law is built once per craft per physics step, as KSA
builds it, not once per strip.

Using KSA's own law above Mach 1.3 is the key choice. A spaceplane's wings and fuselage then
follow one consistent model on re-entry, and the mod adds no supersonic theory of its own to get
wrong.

Leading-edge suction, vortex lift on high-sweep deltas, and stall at supersonic speed are not
modelled.

### 6.4 Control surfaces

- **Deflection** changes the strip's lift by tau(cf/c) at subsonic speed, falling off above 20 deg
  of deflection. Above Mach 1.3 the deflected part of the strip is its own wedge face at its own
  inclination, under KSA's law.
- **Hinge drag** grows with deflection squared.
- **Roles.** Each surface has four inputs: pitch, roll, yaw, flap. "Auto" guesses from position and
  orientation against the centre of mass. Horizontal and behind it means pitch. Horizontal and
  outboard of 40% semispan means roll. Vertical means yaw. Horizontal and inboard on the main wing
  means flap. "+", "-" and "off" override the guess per input, so elevons and flaperons are
  combinations.
- **Rate limit** 60 deg/s.
- **Flaps**: four detents (up, 1, 2, full) at 0, 1/3, 2/3 and all of the surface's max
  deflection, stepped by a key pair chosen in S1. A surface with a flap role and another role adds
  the two, clamped to its limit.
- **Stability assist**: with KSA's stability assist (T) on, surfaces damp pitch, roll and yaw rates
  and hold wings level. A full autopilot is out of scope.
- **Speed scaling**: input authority fades with dynamic pressure above 40 kPa, so a full stick at
  high speed does not overstress the craft.

### 6.5 Gear drag

Gear parts are also excluded from KSA's aero mesh: KSA would rebuild the mesh every time a leg
moves. Each gear unit adds its own drag, Cd 1.0 on its frontal area when down and nothing when
retracted (the bay is assumed closed). Folded pogo legs keep their frontal area, as they stay in
the flow.

## 7. Landing gear and legs

### 7.1 Ground contact

Each wheel and foot casts one Bepu ray along its leg axis per physics step, against the bubble's
statics (terrain blocks, pads, runways, buildings), ignoring the craft's own bodies. The hit point
and normal feed the spring; this replaces LTAK's height-map lookup. When the ray finds nothing (the
bubble has no statics yet), the height map is the fallback.

The colliders stay inset, as in LTAK, so the spring carries the craft and the rigid collider only
meets the ground once a leg bottoms out.

### 7.2 Wheeled gear

From LTAK's `GearMath`: spring and damper along the leg, tyres that grip sideways and roll along,
brakes, kneeling. New:

- **Steering.** Steered wheels follow the yaw input. Full angle up to 5 m/s, falling linearly to 15%
  at 40 m/s, so a fast landing is not twitchy. Castering wheels follow the ground track with a
  damped swivel.
- **Differential brakes.** The brake key (KSA's brake binding) brakes every wheel. Yaw input while
  braking adds up to 50% extra brake on that side and takes it off the other, by each unit's side of
  the centre of mass. Units within 0.5 m of the centre line take no differential.
- **Retract**, driven in code, since a generated mesh has no glTF animation. The strut swings about
  the mount over 3 s (scaled with strut length) in the set direction to the fold angle. Springs and
  tyres act only when fully down. G toggles all gear and legs, as in LTAK.
- **Fixed** gear skips the retract and has no mount hinge.

### 7.3 Pogo legs

- Same spring and damper. The foot pad has **static friction**: it holds until the side force
  exceeds 0.9 x load, then slides at 0.6 x load. A lander rests on a slope up to about 25 deg.
- The foot pad tilts up to 30 deg to sit flat on the ground, like LTAK's carriage.
- **Folding**: the leg swings up about its mount to the fold angle, over 2 s, on G.
- **Splay**: the leg leans outward by the splay angle when down, widening the footprint.

## 8. Editor

- An ImGui panel per part type, opened when a procedural part is selected. Every slider applies to
  symmetry copies, keeping each copy's Mirrored bit.
- Live readouts: wing area, aspect ratio, mass, and a centre-of-lift marker beside KSA's centre of
  mass, so a player can balance a plane.
- The surface panel shows its guessed roles and a "test deflection" slider.
- A separate surface snapped to a wing's trailing edge takes the wing's thickness and hinge line at
  that station.
- Mass: wing 9 kg/m^2 of planform (LTAK's figure) scaled by thickness; surfaces 12 kg/m^2; gear and
  legs from strut and wheel volume at aluminium-equivalent density, with a floor.

## 9. Spikes before building

| Spike | Question | How to answer | Fallback |
| --- | --- | --- | --- |
| S1 | Free keys for flaps; is there a KSA brake binding | Read KSA's input bindings in the decompile | Pick unbound keys, configurable |
| S2 | Can a mod add and remove `ColliderModule`s on a live part, or replace a module's template, safely in the editor and in flight | Read `ColliderModule.CreateComponents` and part module lists; one in-game probe | Collider size presets (5.3) |
| S3 | Does skipping our colliders in `AeroMeshSource.Gather` leave KSA's aero consistent (hash, shielding, editor aero overlay) | Read `AerodynamicsBuilder`, `VehicleEditor` aero preview | Patch at `AeroShapeSetBuilder.TryAdd` instead |
| S4 | Is a Bepu ray cast safe from the physics prepare hook (threading, bubble frame, own-body filter) | Read `ConstraintSim`, `VehicleUpdateTask`; in-game probe | Height map plus pad landmarks list |
| S5 | Do sub-parts carry their own Scale in a craft file | Read the craft writer; probe | Not needed while every layout fits 99 bits |
| S6 | Cost of 256 slot meshes on load and frame time | In-game probe | Smaller pools |
| S8 | **Symmetry and child parts.** KSA's 2-fold symmetry rotates a copy 180 degrees about the craft axis. A gear unit on a belly at 4 o'clock is copied to 10 o'clock (the top), and a gear on a mirrored wing is copied upside down onto the other wing's top. The Mirrored bit fixes a part's own mesh, not where KSA places it. | Read KSA's editor symmetry placement (`Part.SymmetryData`, `ComputeMirrorParentFlatIndex`) | Add a mirror symmetry mode to the editor (a Harmony patch), or place gear one at a time with a "copy mirrored" button |
| S7 | Shielding loss on re-entry (6.1) | Two runs of one test shape in the diagnostic launch | Hypersonic handover |

Following the batch-testing rule, all in-game probes go into **one diagnostic build and one
launch**, logging everything any spike needs.

## 10. Performance budget

All ProcAeroParts work for one craft stays **under 0.2 ms per physics step** on this PC. A typical
plane has 4 panels, 6 surfaces, 3 gear, and up to 60 strips: 60 lift evaluations, one inclination
law, 6 rays. A `Perf` counter (LTAK's pattern) logs the worst step per minute, and a test fails
the build over budget. Slot uploads stay at 4 per frame, as in LTAK.

## 11. Phases

| Phase | Contents | Done when |
| --- | --- | --- |
| P0 | Spikes S1 to S6 (offline reading first, then one diagnostic launch), written up in docs/SPIKES.md | Each answered or its fallback chosen |
| P1 | Skeleton, slot pools, wing panel with dihedral and mirroring, colliders, strip aero all regimes, aero exclusion, S7 measurement | Unattended test: a glider descends straight; a flat test wing at Mach 3 gives the same force as KSA's own model of it within 5%; S7 decided |
| P2 | Separate control surface, roles, rate limit, stability assist | Test glider pitches, rolls and yaws on keys; mirrored aileron rolls the right way |
| P3 | Built-in surfaces | Same test with a one-part wing and aileron |
| P4 | Fixed wheeled gear, Bepu ground ray, steering, differential brakes | Test plane taxis a circle and stops on the runway at the catapult airfield and on the KSC pad |
| P5 | Retracting gear | Retracts and deploys in flight; lands |
| P6 | Folding pogo legs | A lander settles on a 20 deg slope without sliding; legs fold and unfold |
| P7 | Re-entry check: a spaceplane from 100 km orbit to a runway glide; test craft set; docs | Owner flies it. Nothing published without asking |

Unit tests (headless): codec round trip for every layout and every boundary value; strip lift
against a hand calculation; flap effectiveness; Mach blend continuity (no step at 0.95 or 1.3);
gear math; role guessing on a set of reference layouts; mirroring of mesh and forces.

## 12. Self-rating of draft v3: 8/10

What is still open. None of it changes the shape of the design; each is settled by a spike or
during building:

1. **S2 decides how much of 5.3 survives.** If colliders cannot be created at runtime, wings get
   preset hull sizes and collide loosely. That is acceptable, but a strongly swept delta may not be
   well covered by 12 presets.
2. **The hypersonic handover (6.1) is designed but not costed.** If S7 trips it, control surfaces
   above Mach 3 need their increment computed against KSA's panels, and that interaction is
   untested.
3. **Subsonic constants** (span efficiency 0.8, stall softness, tau falloff above 20 deg) come from
   textbook values and are not tuned against anything. P1 and P2 should compare one case against a
   published wing (a NACA report planform).
4. **Differential brake and steering numbers** (50%, 5 to 40 m/s fade) are reasonable guesses, to be
   tuned by the owner flying.
5. **The 99-bit layouts leave only 1 to 6 spare bits.** A future field on the wing (for example
   camber) would need a version bump and a coarser step somewhere.
