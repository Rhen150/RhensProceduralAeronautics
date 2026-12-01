# Part 7: hinge fitting (clevis, lug, pin)

Generator `src/ProcAeroParts/Geometry/Parts/HingeFitting.cs`, shared shapes in `Structure.cs`; file
`blender/parts/hinge.blend` (`build_models.py -- --component hinge`): 3/8 in (AN6), 3/4 in (AN12) and
2 in (gear pin) hinges swinging ±70 degrees. Plan: docs/PARTS_PLAN.md.

## What it is

The joint every gear trunnion, brace end and door uses. On the fixed side, a clevis fitting: two
ears with flanged bronze bushings whose flanges face the lug and take its side load, triangular
gussets on the ears' outer faces, a base flange on four AN bolts, and a grease fitting on each ear.
On the moving side, a single-lug fitting with a plain bushing and its own four-bolt base and
gussets. The pin (part 12) is an AN bolt up to 3/4 in and a hollow gear pin above.

## Sizing: everything from the pin diameter D (inches)

| Item | Rule | Why |
| --- | --- | --- |
| Hole | bushing OD = D + 2 max(1/16, 0.1 D) | part 12 |
| Boss radius R | 1.0 x hole (edge distance e/D = 1.0) | below e/D 1.5 shear-out and hoop tension govern in the Melcon-Hoblit method; 1.0 is a common aircraft value. Inferred |
| Lug thickness T | max(1/4, 0.8 D) | D/T = 1.25, inside the D/t <= 5 range of the Melcon-Hoblit bearing charts |
| Clevis ear | max(0.19, 0.55 T) each | two ears share the load |
| Slot | T + two bushing flanges + 1% D clearance each side | |
| Clevis pin height | 1.7 R above its base | |
| Lug standoff | 1.7 R, or more so its base bolts pass over the clevis grease fittings | found by the collision check |
| Base bolts | the AN size nearest 0.3 D (at least AN3), at the corners, 2.4 bolt diameters of edge margin | inferred |

Sources: Melcon and Hoblit, "Developments in the Analysis of Lugs and Shear Pins", Product
Engineering, 1953, as summarised by mechanicalc.com (lug analysis), and the Air Force lug design
charts (DTIC AD0880289). No published drawing of a specific aircraft hinge fitting was used.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done: ears, lug, bases, bushings |
| 3 Detail | done: gussets, base bolts with washers, flanged bushings, grease fittings, pin hardware |
| 4 Function | done: swings ±70 degrees; collision check clean after the lug's base was raised over the clevis grease fittings and the fittings were sized to the ear |
| owner review | waiting |
| 5 Game-ready | not started |
