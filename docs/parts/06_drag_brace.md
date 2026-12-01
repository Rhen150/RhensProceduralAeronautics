# Part 6: folding drag brace with over-centre lock

Generator `src/ProcAeroParts/Geometry/Parts/DragBrace.cs`; file `blender/parts/brace.blend`
(`build_models.py -- --component brace`): 14 + 13 in welded steel tube (light aircraft), 24 + 22 in
forged I-section (business jet), 50 + 46 in I-section on 2 in gear pins (airliner), each folding
100 degrees and locking 3 degrees over centre. Plan: docs/PARTS_PLAN.md.

## What it is

A two-piece brace between the airframe and the gear leg. The upper arm is an A-frame whose cross
tube sits in an airframe trunnion fitting (a part 7 clevis); its far end is the knee clevis. The
lower arm runs from the knee lug to a collar clevis on the strut. Locked, the knee sits a few
degrees past straight, and a stop tongue bridging the upper arm's knee ears bears on a steel stop
pad on the lower arm's neck, so a load along the brace only drives it harder into its stops.
Retracting, the knee is broken back through straight and folds the other way while the strut swings
about its trunnion. The strut is a stand-in.

There are no separate lock links: the owner had them removed from the folding gear on 2026-11-19,
and this brace locks on its own stops.

## Sizing (inches)

| Item | Rule |
| --- | --- |
| Pins, lugs, clevises | from the three pin diameters (part 7 rules) |
| Cross tube width | 0.4 x upper arm unless given |
| Depth | 0.085 x upper length at the base, 0.075 x length elsewhere, held between 1.1 and 1.8 lug radii |
| Tube section | radius 0.85 x the smaller half-depth; each end swaged to a tang 0.45 x the lug thickness so it fits its clevis |
| Knee clevis slot | from the most folded angle, as for the torque links |
| Stop gap at straight | 1.6 R sin(over-centre) + 0.004, so the stops meet 0.004 in short of the locked pose |
| Layout | strut pivot at the origin; brace end on the strut 0.6 x total length below it; brace at 55 degrees from vertical |

All inferred. Currey ch. 8 covers over-centre braces; no drawing of a specific brace was used.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done |
| 3 Detail | done: I-section or tube arms, A-frame webs, stop tongue and pad, grease fittings, trunnion fitting with gussets and base bolts, pin hardware |
| 4 Function | done: lock, unlock, fold, return; collision check clean after the tube ends were swaged to fit their clevises, the knee web left the slot, the collar was spaced from the lug and the knee fittings were sized to the ears |
| owner review | waiting |
| 5 Game-ready | not started |
