# Hydraulic cylinder: Parker Series 2H, rebuilt from its catalogue

Built by `src/ProcAeroParts/Geometry/HydraulicCylinder.cs`; review file `blender/Hydraulic_2H.blend`
(`build_models.py -- --hydraulic`). Owner's request, 2026-11-19: "find a detailed one with specs and
recreate it", in isolation.

**What it is.** Parker Series 2H heavy-duty industrial tie-rod cylinder, 3000 psi, NFPA. Model: 2.00"
bore, standard 1.000" rod (rod no. 1), cap fixed clevis mount (Style BB, NFPA MP1), rod end Style 4
(small male thread), 8.00" stroke (stroke is free in the generator).

**Source.** Parker Hannifin Cylinder Division, *Heavy Duty Hydraulic Cylinders, Series 2H/3H*,
catalogue HY08-1314-2/NA (2022): rod end table p. 12-13, Style TD table p. 23 (tie rods), Style BB
table p. 22. Downloaded from a distributor mirror (rg-group.com) to the session scratchpad; not kept
in the repository.

## Dimensions used (inches)

| Code | Value | Meaning | Source |
| --- | --- | --- | --- |
| MM | 1.000 | rod diameter (rod no. 1, standard) | p. 12 |
| E | 3.00 | head and cap, square | BB table |
| G / J | 1.75 / 1.50 | head length / cap length | BB table |
| LB | 5.25 + stroke | cap back face to head front face | BB table |
| P | 2.88 + stroke | port centre to port centre | BB table |
| Y | 2.38 | head port centre from the rod-end shoulder | BB table |
| EE | SAE #10 (7/8-14), or 1/2 NPTF | ports | BB table |
| W / F / WF | 0.75 / 0.63 / 1.38 | rod end: gland boss face to shoulder / boss proud of head / head to shoulder (WF = W + F) | p. 12 |
| B | 1.499 | gland pilot boss diameter | p. 12 |
| KK, A | 3/4-16, 1.13 | Style 4 stud thread, length | p. 12 |
| D | 0.88 | wrench flats across | p. 12 |
| NA, V | 0.94, 0.25 | shoulder diameter, flats to shoulder | p. 12 |
| DD | 1/2-20 | tie rod thread | TD table |
| R / AA | 2.05 / 2.90 | tie rod square spacing / diagonal | TD table |
| K | 0.57 | tie rod and nut proud of the head and cap faces | TD table |
| CB / CW | 1.25 / 0.63 | clevis slot / each cheek | BB table |
| CD | 0.751 | pin diameter (+.000/-.002) | BB table |
| L | 1.25 | pin centre to cap back face | BB table |
| MR / LR | 0.94 / 1.00 | clevis ear radius / clearance | BB table |
| XC / ZC | 7.25 / 8.00 + stroke | pin centre to rod shoulder / overall to clevis end | BB table |

Cross-check: XC = L + LB + W = 1.25 + 5.25 + 0.75 = 7.25, as the catalogue gives.

## Inferred (not in the catalogue)

| Value | Used | How |
| --- | --- | --- |
| Tube outside diameter | 2.375" | must clear the tie rods: rods at 1.025" from the axis on both axes, 0.25" radius, leave 2.4" across |
| SAE #10 port spot face | 1.38" | SAE J1926 O-ring boss spot face for a 7/8-14 port |
| Tie rod nuts | 3/4" across flats, 0.44" high | standard 1/2-20 hex nut; with K = 0.57 the stud stands 0.13" proud |
| Clevis ear | rounded ZC - XC = 0.75" past the pin, MR = 0.94" tall | the table gives both; an elliptical end satisfies both |
| Piston | 0.9" long, hidden in the tube | only so the rod reaches back to it at full stroke |
| Fittings | straight adapter, 1" hex, 7/8 tube nut, 1/2" tube | representative, not from Parker |

## Pieces

Cap (with clevis ears, port, cushion plug), Tube, Head (port, plug, gland pilot, wiper), TieRods (4 rods,
8 nuts), Rod (piston, rod, wrench flats, shoulder, stud), Pin, FittingCap, FittingHead. Only the Rod
moves: `HydraulicCylinder.Pose(spec, pieces, extension)`.
