# Compact mounting points

Owner, 2026-11-20: "some of the strut angles make the fairings for the landing gear much larger than
they need to be. can you work on compacting the structural mounting points to make the overall folded
size more compact? don't worry about the old fairings, i'll be making my own to replace the ones you
made (however the structure and doors you made are quite nice, albeit with some issues)".

Code: `src/ProcAeroParts/Geometry/Parts/GearMounts.cs` (the search), `GearMountsPresets.cs` (the stored
choices), `GearAssembly.PlanCore` (builds a layout from a choice). Measuring tool:
`tools/GearEnvelope` (`dotnet run --project tools/GearEnvelope [gear id]`; `OLD_MOUNTS=1` measures the
first layout; `-- --write` searches every catalogue gear afresh and rewrites the stored choices).
Tests: `tests/ProcAeroParts.Tests/MountTests.cs`.

## What made the folded gears big

Measured on the first layout (stowed box of every piece, and the pod the shell solver fits round it):
on every gear the strut and wheels were not what set the size. Two mounting points were:

- the retraction actuator's anchor, below and behind the trunnion (it set the box's back and bottom
  on six of the eight gears);
- the drag brace's airframe fitting, out along the brace's line at 45 to 55 degrees with its flange
  tilted to match, and the brace's upper arm folding up above the stowed wheels (it set the top on
  five gears).

## The rule

The strut and wheels, folded, set the smallest box the gear can stow in. Everything else goes inside
that box:

- The box's top is the deck: the flat face the pod's top and the aircraft share. Every airframe
  fitting (trunnion blocks, brace fitting, actuator anchor) bolts up under it, flange facing straight
  up (`DragBraceSpec.FittingUp`; the anchor's neck runs straight up, `Layout.AnchorUp`). No tilted
  fittings, so the structure round them is plain and square.
- Nothing rises above the deck at any point of the fold.
- Nothing hits the strut or wheels at any point of the fold (a clear gap of 0.35 in plus three
  quarters of the sampling step).

Where nothing fits under the stowed gear's own top (the trailing-link gear stows low: its top is 5 in
above the trunnion), the deck is raised to the brace's fitting, and that counts against the choice.

## The search

`GearMounts.Search`: the strut, wheels and trunnion blocks (`GearAssembly.BuildFrom(g, linkage: false)`)
posed at 49 points of the retraction, their surfaces sampled as point clouds: fixed pieces in one cloud,
pieces rigid with the strut in another in the strut's frame, pieces that move against the strut (a
turning bogie's wheels, a twisting leg) as one cloud each with its pose per sample. A query maps its
point into the strut's frame with the candidate's own strut turn, so a brace that swings the strut a
little differently is still checked exactly.

Drag brace candidates (2,880): the collar 0.1 to 0.9 up its band on the strut, the upper arm's share
of the length 0.4, 0.52 or 0.64, the fitting just under the deck or lower in the box (or the deck
raised), the brace 20 to 70 degrees from the strut toward its fold or 20 to 40 degrees leaning back
(never nearer the strut than 20 degrees, where it would brace it poorly), the knee breaking either way.
Each one's length is what puts its fitting at that height. Rejected: a fold past 155 degrees; an upper
arm that swings up past level with its pin (it would hit the flange); anything above the deck. Scored
by how far it stands out of the box stowed (depth counted twice: a deeper pod is also longer) and,
less, over the whole fold; then a quick look (members' centre lines) and the full check (every surface
point of the brace's pieces, every sample), cheapest first.

Actuator candidates, for each of the two best braces (and the first layout's): the lever above the
trunnion leaning -75 to +60 degrees, a lug on the strut's side below the trunnion on either side, or
a lug on the brace's upper arm near the knee (the actuator breaks the brace and the brace folds the
strut, as on many real main gears); the anchor on a grid over the box (finer round the brace's pin for
a brace lever). Rejected: an actuator that would have to both extend and close over the fold; a rod
not at least 1.35 x its stroke plus its eye inside the barrel; a line passing nearer the pivot than a
quarter of the lever (no leverage); a rod folding within 45 degrees of its lever's neck; anything above
the deck. Scored and checked like the brace (barrel, rod, anchor, lever ears against the gear; the
actuator against the brace). The pair that stands out least wins; if no actuator clears any brace, the
first layout stands.

The search takes 5 to 30 s a gear, so its choices are stored (`GearMountsPresets.cs`) and the game and
the tests read them; a spec not stored is searched the first time it is planned. `MountTests` checks
that every catalogue gear has a stored choice, that it still clears (the same full check), that it
folds no bigger than the first layout, and that the brace's fitting faces the deck.

## Result (stowed pod the shell solver fits, length x depth, m)

| Gear | First layout | Compact | What changed |
| --- | --- | --- | --- |
| Nose | 4.32 x 1.03 | 3.06 x 0.81 | brace fitting on the deck; actuator on the brace, anchor on the deck |
| Wide-body nose | 8.49 x 2.10 | 5.24 x 1.14 | the same |
| C-5 nose | 9.45 x 2.40 | 6.33 x 1.44 | the same |
| C-5 main | 13.56 x 3.44 | 12.70 x 2.14 | brace on the deck; actuator anchor still 0.9 m behind the trunnion |
| Trailing link | 5.10 x 1.20 | 4.75 x 1.08 | deck raised 4.7 in to the brace; anchor still behind and below |
| Four-wheel bogie | 7.97 x 1.79 | 7.15 x 1.59 | brace on the deck; anchor still 0.4 m ahead of the trunnion |
| Six-wheel bogie | 9.58 x 2.15 | 8.95 x 2.06 | anchor still ahead of the trunnion |
| Twist knuckle | 3.78 x 0.89 | 3.78 x 0.89 | first layout kept: no actuator clears any brace |

The three nose gears fold with nothing outside their own strut and wheels. The aft-folding mains and
the trailing link keep their actuator outside: a lever on the strut points out behind the trunnion when
stowed, a lug below the trunnion leaves the actuator's line through the pivot at one end of the fold,
and their braces' upper arms swing back and forth as they fold, so a brace lever cannot drive them.
What would: a walking-beam or bell-crank actuator linkage, or an actuator acting on the brace's
lower arm; not tried.
