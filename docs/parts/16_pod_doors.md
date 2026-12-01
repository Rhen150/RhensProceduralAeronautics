# Pod doors: opening, cut, leaves and hinges

Owner, 2026-11-19: "modular pods (like kerbal space program) with folding door hatches and hinges";
order shell, doors, frame, details. Generator `src/ProcAeroParts/Geometry/Parts/PodDoors.cs`; the
pod itself is docs/parts/15_gear_pod.md. Review file `blender/parts/asm.blend`: each gear's
"PodOpening" (orange, the skin the gear crosses), "PodDoorCut" (blue, the cut) and "PodDoorN" leaves,
animated.

## Working on the unrolled skin

Everything is drawn in the skin's own unrolled coordinates (`PodDoors.Unroll`): x along the pod and s,
the arc length round the section from the bottom line, scaled to the station (the same coordinates as
the shell's unwrap). A shape drawn there is the shape on the skin, so "90 and 45 degree edges" means
along the pod, round it, and halfway between, as the owner's door-cut rules ask.

## Phase 1: the opening

At every sampled pose (81 over the retraction, and the steering sweep on steered gears) every moving
piece's triangle edges that cross the skin give crossing points; the hull of a piece's points at one
pose and the next (the piece moves between samples) is stamped into a grid on the unrolled skin
(cell = pod length / 300, 1 to 4 cm). The union, grown by 4 cm and with holes filled, is the opening.
Crossings through the mounting face (above the skin) do not count.

## Phase 2: the cut

The opening's columns along the pod give, per column, the span [lo, hi] round the skin (gaps bridged
by a two-cell neck). The cut's lower and upper sides are each a chain of segments with slope 0 or
plus/minus 1 (45 degrees), never inside the opening, with vertical steps allowed; its ends are
vertical. A dynamic programme over square cells (about 1/60 of the opening's length) gives each side's
least area for every edge count; the sides are combined, and the cut is the one with the edge count
nearest 12 among those within 1.2 x the area of the tightest cut at 24 edges (the owner's rule:
"12 is a good target, 24 is max").

Results (2026-11-19): every gear's cut has 12 edges, 1.15 to 1.30 x the opening's area.

## Phase 3: leaves and hinges

The cut is x-monotone, so it splits at its corners into strips across the pod. Neighbouring strips
join into one door section when their sides step by less than a quarter of the width (a gooseneck
hinge arm reaches an edge that steps in a little). Each section opens as two leaves, split along the
middle of its span, each hinged along the pod at its outer edge: the hinge axis is the chord between
the edge's two ends on the skin. Each leaf swings outward (the sense that takes its middle out of the
pod) to the least angle from 90 to 160 degrees, in 5 degree steps, at which no sample of it, off a
band along the hinge two clearances wide, comes within 3 cm of anything the gear sweeps (3 cm cells).
The band is left out because a leaf's root stays by the cut's edge, which is the opening's clearance
from the gear by construction.

Sequencing in the animation: the gear retracts with the doors open, the doors shut (20 frames), stay
shut, open again, and the gear extends; steered gears steer with the gear down and doors open.

Open after phase 3: on a few leaves (the nose gear's strut-slot pair, one each on the six-wheel bogie,
C-5 main and nose, trailing link, twist knuckle) 1 to 4 of their samples still come within the
clearance at their best angle.

Hinge choice (phase 3, second pass): a leaf tries, in order, a hinge along the pod at its outer edge,
then across the pod at its front edge, then at its back edge (a hatch swinging forward or aft), and
keeps the first that is clear at some angle; failing that, the one with the fewest samples within the
clearance.

## Phase 4: hole, thickness, hinges

- The shell's skin is rebuilt with the cut taken out (`SkinWithCut`): extra stations at the cut's
  corners, so inside each strip the cut's sides are straight in (x, s), and each skin cell is clipped
  to the half-planes outside them. The leaves come from the same unrolled coordinates, so the hole's
  edge and the leaves' edges are the same curve.
- Leaves have thickness (1.2% of the pod's larger half size, 8 to 35 mm): outer face flush with the
  skin, inner face that far in along the skin's normal, side walls along the outline (not between a
  leaf's own parts).
- Hinges: 2 to 5 per leaf along its axis (one per 0.6 m or so). The leaf carries a centre knuckle and
  an arm to the nearest point of its inner face (a gooseneck where the leaf's edge steps in); the pod
  carries two knuckles either side and brackets in through the skin ("PodHinges", fixed). Bake detail:
  rivets at the arms' feet, the hinge pins.

## Phase 5: checks and stubborn leaves

- An opening angle is also rejected when any sample of the leaf comes back inside the pod's own skin
  (a hatch swinging forward or aft folding into the pod).
- A leaf still near the gear at its best hinge and angle is tried as two, split across the pod at its
  middle, each half with its own hinge and angle; the split is kept when it does better (it cleared the
  twist knuckle's aft leaf).
- Left within the 3 cm margin (the margin is measured on 3 cm cells, so these are 3 to 6 cm from the
  gear, not touching): asm_c5_main PodDoor7 (1 sample at 160 degrees) and asm_nose_l's front pair
  (3 samples each at 145 degrees, back-hinged).
- In the game the pod is its own part (`<id>_pod`): shell with the hole, the leaves and the hinges, at
  half the stations and coarser leaf cells (`Lod.Game`), one atlas.
- Tests (`PodDoorTests`): the cut holds the whole opening with only 0, 45 and 90 degree edges and at
  most 24 of them; the leaves exactly tile the cut; a leaf's shut pose is the identity and its open
  pose turns about its hinge axis.
