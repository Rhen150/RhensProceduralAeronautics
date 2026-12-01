# Aircraft landing gear parts: plan

Owner, 2026-11-19: "use this same workflow for all of the other parts, split each object into
multiple phases as well. make sure the parts are aircraft parts." The workflow is the one the
hydraulic cylinders went through (docs/HYDRAULIC_2H.md, docs/HYDRAULIC_AIRCRAFT.md): find a real
aircraft part with published dimensions (or, where drawings are not public, the published design
rules), write a spec sheet that marks every inferred value, build it in isolation in its own Blender
file over MCP, and let the owner review and edit before it goes into the procedural gear.

Scope: the landing gear components. Wings, control surfaces and the pogo legs can follow the same
way afterwards.

## Phases (every part)

| Phase | Name | Done when |
| --- | --- | --- |
| 1 | Reference | `docs/parts/<part>.md`: the real part, sources, every dimension with its table, inferred values marked |
| 2 | Primary form | Main bodies built to those dimensions in `blender/parts/<part>.blend`, checked against the spec |
| 3 | Detail | Bolts, bearings, seals, fittings, finishes |
| 4 | Function | Moving pieces posed and animated; collision check clean |
| 5 | Game-ready | A low-poly game mesh per piece inside the mesh pools, with the detailed reference model baked onto it (normal map, AO), scaled from the reference proportions, used by FoldingGear; tests (owner, 2026-11-19: "set up low poly versions to bake them") |

Owner review after phases 2-4: the owner edits the .blend by hand if needed. A rebuild must not
overwrite those edits: diff first, port them into the generator, keep a backup
(see the hydraulic file, 2026-11-19). `tools/update_unedited.py` refreshes only the meshes the owner
has not touched (each mesh records the vertex count it was built with) and can clear leftover custom
normals on edited ones.

Size flexibility: parts 5, 6, 7 and 12 are built from one or two lengths and their pin diameters;
every other dimension follows from rules on each sheet, so one generator covers light aircraft to
airliners. Review files hold three sizes of a part side by side (`--component <family>`).

Shading rule: hex parts (nuts, bolt heads, fittings) are flat-faced; generated meshes carry custom
normals, which a hand edit (merging vertices) leaves stale, so clear them on edited meshes.

## Phase 5 status

Started 2026-11-19 after the owner's review ("these look great"); the pipeline and its rules are in
docs/parts/13_bake_detail.md. Done for every part: the game level of its generator, its own unwrap,
one packed atlas per part, and a baked normal and AO map for one size per family (`blender/bake/`).
Bake-only detail (lines, clamps, rivets, placards) so far on the oleo strut, the pilot.

2026-11-20: every complete gear (`asm_*`) and every gear pod (`pod_asm_*`, docs/parts/15-18) is baked
high to low on the CPU (`bake_part.py --cpu`; the GPU belongs to another render): normal, AO, and the
weathered surface, an albedo map and an ORM map (R occlusion, G roughness, B metal) from the palette
with procedural grime in the crevices (from the AO) and paint worn to bare metal on exposed spots
(object-space noise, only where the AO is open). Next: resized slot pools, and the KSA-side wiring of
the physics (docs/parts/17_gear_physics.md) once KSA can be launched.

## Parts and references

| # | Part | Real reference | Data | Status |
| --- | --- | --- | --- | --- |
| 1 | Main wheel, tyre, brake | Cessna 182 main: Goodyear 650C06-3 6.00-6 tyre, Cleveland 40-75B wheel, 30-52 brake, 164-01501 disc | Goodyear data book 2022 (tyre and rim), Cleveland catalogue AWBPC0001-20 (parts), APS disc table | phases 1-4 done; owner review |
| 2 | Nose wheel and tyre | Cessna nose: Goodyear 5.00-5 6-ply tyre, Cleveland 40-77 wheel, through axle | Goodyear data book 2022 (tyre and rim) | phases 1-4 done; owner review |
| 3 | Retraction actuator | MIL-PRF-5503 design, 2.00 in bore | spec rules | phases 1-4 done; owner edited |
| 4 | Oleo-pneumatic shock strut | strut with trunnion, gland, axle fitting and torque links, sized from load, stroke and pressure, three sizes | Currey (piston area from static pressure, 2.75 D overlap) | phases 1-4 done; owner review |
| 5 | Torque links (scissors) | A-frame links with I-section legs, three sizes (light aircraft nose to airliner main) | Currey (layout), part 7 rules; proportions inferred | phases 1-4 done; owner review |
| 6 | Drag / side brace with over-centre lock | two-piece brace on its own stop tongue and pad, tube or I-section, three sizes | Currey ch. 8 (principle); proportions inferred | phases 1-4 done; owner review |
| 7 | Hinge, trunnion and airframe fittings | clevis and lug fittings with bushings, gussets and base bolts, three sizes | Melcon-Hoblit lug rules | phases 1-4 done; owner review |
| 8 | Bogie beam and pitch trimmer | tubular beam, 2 or 3 axles, pitch trimmer, three sizes | part 7 and 10 rules; proportions inferred | phases 1-4 done; owner review |
| 9 | Nose steering and shimmy damper | Cessna-style collar, fork, shimmy damper and bungees, two sizes | part 2, 7 and 10 rules; proportions inferred | phases 1-4 done; owner review |
| 10 | Trailing link arm and its shock | A-frame arm on a fork, through axle, compact oleo shock, three sizes | part 5 and 7 rules; proportions inferred | phases 1-4 done; owner review |
| 11 | Twist-aft knuckle (P-40 / F4U) | P-40 bevel-gear knuckle, equal 45 degree gears, two sizes | general descriptions; proportions inferred | phases 1-4 done; owner review |
| 12 | Hardware: AN bolts and nuts, washers, cotter pins, grease fittings, bushings, gear pins | AN/MS standards | TM 1-1500-204-23-6, DLA catalog, seller listings; rules fitted | phases 1-4 done, rod ends included (RBC AR5/AR10 fits); owner review |
