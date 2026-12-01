# Aircraft retraction actuator, designed to the published rules

Built by `src/ProcAeroParts/Geometry/AircraftActuator.cs`, shown beside the Parker 2H in
`blender/Hydraulic_2H.blend` (`build_models.py -- --hydraulic`). Owner's request, 2026-11-19, after
asking whether the industrial Parker would suit an aircraft (it would not: see HYDRAULIC_2H.md).

**What it is, and is not.** Aircraft actuator drawings are not published: Cessna, Piper and the
actuator makers keep them in component maintenance manuals. So this is not a copy of a part number.
It is designed to MIL-PRF-5503 (aeronautical linear utility hydraulic actuators) and to common
practice, at the same bore, rod, stroke and pressure as the Parker so the two compare directly.

## Same duty as the Parker

| | Value |
| --- | --- |
| Bore / rod / stroke | 2.00" / 1.000" / 8.00" |
| Operating pressure | 3000 psi (the usual aircraft system pressure) |
| Extend force | 3000 psi x pi x 1.00^2 = 9,425 lb |
| Pin to pin | 15.54" retracted, 23.54" extended |

## Dimensions and where they come from

| Feature | Value | Basis |
| --- | --- | --- |
| Barrel | 7075-T73 aluminium, chromate anodised, OD 2.25" (wall 0.125") | Hoop stress at burst (2.5 x 3000 = 7500 psi) on a 1.00" radius: t = P r / Ftu = 7500 x 1.0 / 72,000 = 0.104"; 0.125" chosen |
| Gland nut | OD 2.45", 1.40" long, 0.90" proud of the barrel, 4 spanner slots, rod wiper | MIL-PRF-5503 3.7.1: rod bearing length at least the rod diameter (1.25" of bearing in 1.40") |
| Lock housing | OD 2.70", 2.00" long, at the cap end | Internal finger or ball lock, the common aircraft arrangement (Navy aviation training manuals); size chosen to hold lock fingers round a 2" piston |
| Lock switch | 0.75" proximity sensor in a boss on the housing, jam nut, connector | Down-lock/up-lock indication, common practice |
| Cap end | Lug 0.875" wide, eye OD 1.75", spherical bearing (1.00" ball, 0.625" bore) | Eye with a self-aligning bearing at both ends, so the actuator tolerates the gear's misalignment; bore sized for 9,425 lb |
| Rod end | 5/8-18 thread, 1.25" engaged, jam nut 15/16" AF, lock wire to the eye shank; eye OD 1.50", lug 0.75" wide, bearing 0.80" ball, 0.50" bore | Adjustable rod end; MIL-PRF-5503: adjustment nuts must not rotate or loosen in service (jam nut plus lock wire) |
| Ports | AS5202 -6 bosses (9/16-18 straight thread), 0.95" OD, 0.15" proud; 0.80" from the gland, 0.70" from the lock housing | AS5202 replaced MS33649 for aircraft ports; -6 suits a 2" bore's flow |
| Fittings | Elbow in each boss, B-nut, 3/8" tube running aft along the barrel | Representative of AN/MS elbow fittings |
| Chamber | stroke + 1.00" piston + 0.25" end clearance = 9.25" | |

## Differences from the Parker 2H, at a glance

- Round, one-piece aluminium barrel, against square steel end caps clamped by four tie rods.
- A self-aligning eye at both ends, against a fixed clevis and a threaded stud.
- A lock housing and lock switch; the Parker has neither.
- Ports are raised bosses with aircraft fittings, against SAE ports in the end caps.
- Gold chromate finish and cadmium-plated steel, against painted industrial steel.

## Not modelled

The lock fingers, piston seals and snubber are internal. A manual lock release, where an
installation has one, is left off.

## Sources

- MIL-PRF-5503G, *Actuators, Aeronautical Linear Utility, Hydraulic, General Specification For*
  (everyspec.com listing; requirement 3.7.1 and the adjustment-nut rule, as quoted in excerpts).
- SAE AS5202, port design standard that superseded MS33649 (everyspec.com cancellation notice).
- Navy aviation training manuals on finger-lock and ball-lock actuators (navyaviation.tpub.com),
  and US 4703683 *Fluid actuator with internal locking*.
- Currey, *Aircraft Landing Gear Design: Principles and Practices*, ch. 8 (actuator dead length).
