# Phase 5: bake detail, game meshes, unwrap and bake

Owner, 2026-11-19: "can you start working on making baked details like cables and bolts? then work
on making the low poly to bake on to, the low poly doesn't need to be super low poly though ...
modern games can handle geometry so again don't make it too lowpoly. also we will need to unwrap and
add procedural materials baked into textures afterwards."

## Two levels from one generator

Every part generator builds at one of two detail levels (`src/ProcAeroParts/Geometry/Lod.cs`),
chosen with `using (Lod.Use(Detail.Game)) Build(...)`:

| Level | What it is | Used for |
| --- | --- | --- |
| `Bake` (default) | The phase 2-4 reference model plus bake-only detail (`Parts/BakeDetail.cs`) | `blender/parts/*.blend` review files; the bake source |
| `Game` | Turned shapes at about half the segments (`Lod.Seg`: 48 -> 24, 32 -> 16, never below 8); bake-only detail left out; washers, cotter pins, nut crowns, grease nipples and bolt shanks inside joints left out; bolt heads and nuts kept as plain hexes | The mesh the maps are baked onto, and what the game draws |

Bolt heads and nuts stay as geometry because they stand out of the silhouette; everything thin or
small is baked. The game meshes come to 30-55% of the bake source's triangles (oleo strut: 7,844
against 19,672).

The game level's segment counts never depend on size, so a piece has the same vertices in the same
order across a preset's slider range. A preset changes where the hardware class changes (a pin of
3/4 in and up is a hollow gear pin, not an AN bolt), so each preset gets its own bake.

## Bake-only detail (`Parts/BakeDetail.cs`)

| Item | Proportions | Source |
| --- | --- | --- |
| Rigid line (`Line`) | swept round tube, corners bent at 3 x OD | AC 43.13-1B 9-29: minimum bend radius about 2.5-3 x OD for 1/4-3/8 aluminium and steel tube |
| Line end (`LineEnd`) | AN818 coupling nut 2.25 x OD across flats, 2 x OD long; AN819 sleeve; union body with a larger hex | AN818 table (inferred ratio) |
| Cushioned clamp (`Clamp`) | MS21919: steel band 0.03-0.05 in, 0.3 in or 2.2 x line radius wide, rubber cushion, flat tab to an MS35206 pan-head screw | MS21919 general form; sizes inferred |
| Rivet (`Rivet`) | AN470 universal head: head diameter 2 D, height 0.425 D | AN470 |
| Placard (`Placard`) | 0.032 in plate curved to its cylinder, rivet in each corner | inferred |

Pilot, the oleo strut (part 4): brake line down the +Y side of the cylinder in clamps at most
max(4 in, 2 x cylinder diameter) apart, from a union under the trunnion to a union above the
torque-link collar; the weight-on-wheels harness beside it in smaller clamps, between two connector
backshells; a servicing placard on the -X side; on the piston, the line from a union on the axle
fitting down and out past the axle boss toward the brake. The flexible hose across the sliding
joint moves with the stroke, so it is not baked (it belongs to the game's posed pieces later).

## Unwrap (`Piece.Uv2`, `Atlas`)

Each primitive writes its own unwrap, in metres of surface, chart by chart:

| Primitive | Charts |
| --- | --- |
| `Lathe` (every turned shape) | One per profile band: a cylinder unrolls to a rectangle, a cone or flat ring to its exact annular sector; a curved run unrolls by arc length, and at the game level splits where it turns more than 45 degrees |
| `Prism` (hexes, tabs) | The sides as one strip round the outline; each cap flat |
| `HoledPlate` (lugs, ears, bosses) | Each face flat; the outside wall one strip; the bore one strip |
| `Box`, `Hexa` | One chart per face |

No chart is mirrored about its normal, so the baked normals keep their sense. `Atlas.Pack` shelf-packs
all of a part's charts into one square at one texel density (padding 1 px up to 256, 2 at 512, 4 at 1024, 8 at 2048), turning tall
charts a quarter (a rotation, never a flip). `Atlas.Apply` writes the packed UVs, fitting each chart
to its packed box: the game packs the preset at its reference size and applies that layout at the
player's size, so the baked pixels stretch with the part. Tests: `tests/ProcAeroParts.Tests/BakeTests.cs`.

Texture size per part (`Atlas.PackFor`): the power of two from 128 to 2048 closest to 350 px per
metre of surface (3.5 px per cm), doubled while the charts do not fit or come out under half that.
350 px/m is stock KSA's own density: a KSA developer measured every stock atlas (UV area against
surface area, 2048 atlases, 1 glTF unit = 1 m); the landing gear atlas CoreLandingA is 351 median,
most atlases about 350, large round parts (tanks, fairings, big SRB) 160 to 250, parts seen close up
(hatches 518, IVA 690-760, RCS 470) higher. Owner, 2026-11-19: 2048 at most. The first target, 1 px
per cm, was set before those numbers were known.

## Bake (`blender/bake_part.py`)

    blender -b --factory-startup --python blender/bake_part.py -- --part oleo_m [--res N] [--samples 128]

Builds the bake source and the game mesh of one catalogue id at its first pose, gives the game mesh
the generator's unwrap as the "Bake" UV map, and bakes with Cycles, piece by piece with every other
piece hidden (no piece darkens another's AO; contact shadows between moving pieces would be wrong
in other poses): a tangent-space normal map and an AO map, into `blender/bake/<id>_normal.png` and
`<id>_ao.png`, saved with `blender/bake/<id>.blend` (game pieces carry a review material: palette
colour on UV0, the maps on "Bake").

The cage reach is measured per piece: the farthest bake-source vertex from the game surface, plus
15% and 0.02 in, capped at 1 in. A fixed 0.6 in reach let rays jump across the torque links' thin
I-beam flanges and printed the far edges onto the near faces.

`tools/bake_compare.py` renders the bake source, the baked game mesh and the bare game mesh from the
same camera, whole and close up.

## Known gaps

- Hidden faces (bores behind pins, faces inside joints) still get atlas space; they bake black.
- The slot pools in docs/SPEC.md (128 to 768 vertices) were sized for the first, much lighter gear.
  The game meshes here are 1,000 to 21,000 vertices per part, so the pools have to be resized before
  they go in game.
- The procedural materials baked to albedo and roughness/metal, are the
  next step.

## Game level made lighter, 2026-11-22

Owner: "most of our savings will come from baking our highpoly details into a lowpoly version", "the
grooves on the wheel i think can be baked, though the highpoly will need some taper so the groove walls
don't get hidden", then "go ahead and keep working on baking to reduce geometry". For scale, stock
KSA's whole landing leg is 2 782 triangles and its heaviest ordinary part about 7 500
(`docs/parts/21_shell_structure.md`, the stock survey).

- Tyre grooves (`AircraftWheel.cs`): the game tyre's crown is one plain band; the bake source's
  grooves have sloped walls, 1.4 of the width at the top and 0.6 at the bottom. A wall standing
  upright under a bake ray takes no pixels. Tyre 2 048 to 1 280 triangles.
- `Lod.Seg`: 64 and over still halves (tyres, rims); below that about n / 2.75 (56 to 20, 48 to 16,
  40 to 16, 32 to 12, 24 to 8). It was a plain halving.
- Lug plates (`Structure.Plate`): the boss circle now has `Lod.Seg(48)` points, the same as
  `HoledPlate` samples. It had 48 at both levels, so every game lug carried 48 points round its
  boss whatever the samples said. The same in `RodEnd.Body` (28).
- Rod-end balls (`RodEnd.Ball`): 2 bands in the game, 12 in the bake.

Trap: `HoledPlate` keeps "even angles plus every corner". With a 48-point circle under 16 samples the
circle points the hull drops behind the neck are no longer all on a sample, which ones are dropped
depends on the plate's proportions, and `GameMeshKeepsItsVertexOrderAcrossSizes` failed (2 701 against
2 653 vertices for two sizes of one oleo). It had passed at 24 samples only because 48 is twice 24.

- Wheel halves (`AircraftWheel.cs`): the game half is its outer face alone. The bore, the mating
  face, the inside of the shell and the rim seat under the tyre (the profile's first seven points) are
  left out. 1 120 to 672 triangles a half. Seen from behind in an exploded view the half is open.

Game triangles per gear after (`blender/out/budget.txt`), with the count before today in brackets
where it was measured: nose 17 024 (27 076), twist 11 336, trailing link 19 764, four-wheel bogie
36 276, six-wheel bogie 45 424, C-5 main 45 380, C-5 nose 27 520, large nose 21 664. All eight are
re-baked (`blender/bake/asm_<gear>.blend` and its four maps), 548 tests pass.

## Game unwrap repacked, 2026-11-22

Owner: "are you sure the texture space is used efficiently when the UVs are unwrapped?", then "a lot of
improvement can be made with UV packmaster as well as straightening curved UVs and cutting strips that
are too long". The gear sheets were 33 to 41% used. The gear's unwrap and packing are the generator's
own (`Prims.Lathe`, `Atlas.Pack`), because the game builds the meshes itself at any slider size, so
they were fixed there, not with UVPackmaster (which packs the hand-made fairings).

- Straight: at the game level every lathe band is a rectangle, as wide as the circumference at the
  chart's mean radius. Rings and sidewalls were annular sectors and trapezoids in boxes mostly empty.
  A run is cut where its radii would pass 1.5 to 1, so no texel stretches by more than a fifth. Only
  a disc running in to under a third of its outer radius stays a true sector.
- Cut: every band is cut into arcs of about eight segments, each its own chart. A tyre's tread was
  one strip 1.7 m long, and the longest chart set the whole sheet's scale. The cut depends on the
  segment count alone, so a preset's sizes keep one vertex order.
- Packed: a skyline packer with quarter turns, the scale found by halving, in place of shelves.
  (Maximal rectangles packed tighter but took over ten minutes on an assembly's few thousand
  charts; MeshDump takes 2.5 minutes now.)

Sheets after: 53 to 70% used by true area, the rest padding between thousands of small charts. Small
nose gear 3.15 to 4.47 px/cm on the same 1024 sheet. The large nose gear fits 1024 now (was 2048).

## Steering on the small nose gear, 2026-11-22

Owner: "the small gear size is the only one without steering, that would be important for smaller
aircraft to add." `asm_nose` now has `SteerDeg: 35` (`GearCatalog.cs`): the wide-body nose gear's
rack-and-pinion collar, a new piece "SteerCollar".

Why 35 and not 60: the wheels must stand outside the ends of the rack's housing, and the housing
grows with the travel. Up to 35 degrees the wheels stay where they stood (0.211 m out). At 60 each
moved 23 mm further out and both tyres came 17 mm through the sides of the owner's fairing; no move
of the fairing cured it (it would need about 6 cm more width).

Changing a gear's spec needs `dotnet run --project tools/GearEnvelope -- --write` (the compact mounts
are stored per spec; only `asm_nose` changed, its actuator anchor moved forward) and the new mounting
faces copied into `tools/gear_mount_faces.json` from the plain run's "face" lines. In the review
scene the gear's pieces were rebuilt from the catalogue and put back on the shared timeline with
`retime()` from `tools/retime_gears.py` (steered timeline). After: nothing through the fairing, no
contact with the shell or doors at any of 102 frames across the motion; the tyres stand 4 to 5 mm
inside the outer surface, in the skin's thickness, as before.
