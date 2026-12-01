# Part 4: oleo-pneumatic shock strut

Generator `src/ProcAeroParts/Geometry/Parts/OleoStrut.cs`; file `blender/parts/oleo.blend`
(`build_models.py -- --component oleo`): 900 lb static on a 5 in stroke at 300 psi (light aircraft
nose), 12,000 lb, 12 in, 1500 psi (business jet main), 100,000 lb, 24 in, 2000 psi (wide-body main),
each working through its stroke with its torque links. Plan: docs/PARTS_PLAN.md.

## What it is

The telescoping leg itself. A painted cylinder with a trunnion cross tube and chrome pin stubs at the
top and a charging valve on the top cap; at its foot, the gland nut with spanner slots and a rubber
scraper lip. Inside it, the chrome piston, with its bronze top bearing; at the piston's foot, the
axle fitting with a through axle and castle nuts. The part 5 torque links hang from collar clevises
on the cylinder and the axle fitting, replacing their stand-ins.

## Sizing (inches, pounds, psi)

| Item | Rule | Source |
| --- | --- | --- |
| Piston diameter | area = static load / static pressure | Currey's sizing method (static pressure sets the piston area) |
| Static pressure | 300 psi light aircraft, 1500 business jet, 2000 wide-body (given per size) | typical values; inferred |
| Cylinder | piston + 2 x (0.06 piston + 0.15) for bearing and wall | inferred |
| Bearing overlap at full extension | 2.75 piston diameters | Currey's rule of thumb for the minimum bearing spacing |
| Cylinder length | gland + overlap + stroke + gas space (0.5 piston) + top cap | |
| Torque links | length stroke / 1.1, base pin 0.2 x cylinder, apex pin 0.82 x base, each rounded to 1/16 | part 5 rules |
| Axle | 0.45 x piston (at least 1/2), rounded to 1/16; castle nuts by the AN rules carried to any size | part 12 |
| Trunnion pin | 0.4 x cylinder | inferred |

Results: pistons 1.95, 3.19 and 7.98 in; cylinders 2.49, 3.87 and 9.24 in; overlaps 5.4, 8.8 and
21.9 in. The 7.98 in piston for a 100,000 lb strut is in line with wide-body main gear.

Not modelled: the inside (orifice plate, metering pin, recoil valve, separator); the strut is solid
behind its skin. Brake torque and drag loads go to the airframe through the trunnion; the drag and
side braces (part 6) attach with their own collars when the gear is assembled.

## Phases

| Phase | Status |
| --- | --- |
| 1 Reference | done (this sheet) |
| 2 Primary form | done |
| 3 Detail | done: trunnion and pin stubs, charging valve, gland nut with slots, scraper, top bearing, axle fitting, axle nuts and cotters, torque links |
| 4 Function | done: full stroke with the links following; collision check clean first time |
| owner review | waiting |
| 5 Game-ready | not started |
