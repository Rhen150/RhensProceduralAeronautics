# Pod frame: the structure inside the pod

Owner, 2026-11-19: "a proper aluminium framed structure with joins and everything with a lowpoly bake
in mind ... a lot of the frame is going in at weird angles that would be difficult to fabricate", then
"the shell first and then the doors then finally add a frame after that, then details". Generator
`src/ProcAeroParts/Geometry/Parts/PodFrame.cs` ("PodFrame" piece in every pod); tests `PodFrameTests`
in `tests/ProcAeroParts.Tests/PodTests.cs`; review `blender/parts/pod.blend`. The earlier box bay
frame (`BayFrame.cs`, behind `BAY_FRAME=1`) ignored the pod and is superseded.

## Phase 1: layout

Every member is inside the skin and kept only where it is clear of everything the gear sweeps
(`PodDoors.SweepCells`, cells and clearance scaled to the pod: 1.5 to 3 cm, 1.5 to 2 cm).

| Member | Rule |
| --- | --- |
| Ring frames | Round the inside of the skin every 0.5 m or so, where the pod is at least 30% of its full section (the thin nose and tail are stiff by their curvature); stop at the door cut and wherever the gear passes |
| Longerons | Along both edges of the mounting face (where the skin meets it), 8% to 85% of the length |
| Deck beams | Across under the mounting face at every ring station (clear stretches only) |
| Door surround | Round the door cut, just outside it, lying on the skin: half a frame's depth, 1.4 x its width |
| Fitting supports | A pad on each of the gear's mounting faces (`GearAssembly.MountFaces`), then the shortest straight member along a bay axis (not back into the fitting) that reaches the deck (a deck beam over it) or the skin outside the door cut (a ring frame there), clear of the gear |

Depth h = 3% of the pod's larger half size (25 to 90 mm); width 0.6 h. The pod's mounting face sits
that depth higher than the stowed gear's top plus clearance, so the deck clears the gear.

## Phase 2: members as swept sections

Each clear stretch of a ring, the surround and a fitting's frame is swept as one member of
rectangular section (`PodFrame.Sweep`): depth along the skin's normal, width along the skin, shared
vertices along the run, capped ends, one chart per face strip (game mesh friendly, bakes cleanly).

Fitting supports (2026-11-20): swept space behind a fitting's face (its own arm or the actuator
swinging in its clevis) does not block a member leaving the face (`Cells.HitAhead`, cells counted only
when clearly in front, by 0.9 of a cell); the brace's base pin counts as fixed. Every fitting on seven
of the eight pods is carried. Open: the twist knuckle's drag-brace fitting, whose face the stowed
wheel covers 4.3 cm out: no member fits between them (a packaging limit of that gear, for the owner).
Tried 2026-11-20: taking the brace candidates in turn (longer arms, flatter angles) moves the fitting,
but the brace's own upper arm folding over the face and the stowed wheel leave at most 4.8 cm along any
of the bay's axes (the original has 4.3 cm), short of a member with clearance. Changing the brace for
half a centimetre was not worth it; reverted. Resolving it needs a different twist-knuckle layout (the
brace's airframe end moved off the leg's swing plane), which is a gear design decision.

Resolved the same day, without changing the gear: the padded clearance grid was too coarse for the
gap (and, by a sizing slip, the small pods had never had their finer grid: "small" now means a half
width or depth under 1.3 m, the nose, trailing-link and twist pods, 1 cm cells, 0.8 cm clear). Where
the grid rejects a fitting's support, the exact distance from the member's line to every moving-gear
vertex in front of the fitting's face, over every sampled pose, decides: half the member's width at its
corner (0.71 x width) and a centimetre clear. The twist knuckle's brace fitting is carried that way.
Every fitting on all eight pods is now carried, and the small pods keep more of their frames.

Tests: frame inside the skin (at most 1% of vertices out, the swept ends at tips); every fitting carried
on the airliner bogie and the steered wide-body nose gear; at least five rings.

## Phases 3 and 4: joints, rivets, game mesh

- Bake detail on every swept member: a rivet row down its inner face (riveted through its skin-side
  flange), and an angle clip at each end where it meets the skin, a longeron or the next member, with
  two rivets.
- Game mesh: rings sampled every 0.15 m (0.06 m for the bake source), the surround every 0.12 m; the
  shell's game mesh at three quarters of its stations (the nose read faceted at half).
- Bake (CPU, `bake_part.py --part pod_<gear> --cpu`): pod_asm_bogie's frame is 47k vertices as bake
  source and 17.8k in the game; the pod's atlas 1.6 px/cm at 2048. The baked shell shows the seams,
  rivet lines and the riveted frame round the door cut.

## Phase 5: bake check (2026-11-20)

Normal maps checked for failed bake areas (tangent-space normals with no Z, olive in the map):
- support rings added beside an existing ring overlapped it; a frame or deck beam within 0.3 m now
  takes the support instead;
- the game frame was sampled more coarsely than the bake source (0.15 m against 0.06 m); both now 0.09 m,
  so the game frame is the bake source without its rivets and clips.
What remains (about 2.6% of pod_asm_bogie's atlas) is on hidden faces: the rings' end caps where they
run into the longeron, whose rays hit the longeron's inside. Not visible in the game.
