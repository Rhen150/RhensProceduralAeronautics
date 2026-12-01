# Hand-made fairings: doors, structure, hinges, bake

The owner models each gear's fairing by hand in Blender (the shells "asm_nose (animated) NewFairing"
to ".007" in `blender/parts/asm2*.blend`, one per catalogue gear). Everything else on a fairing is made
from the shell by four scripts. Three run inside the owner's open Blender over the Blender MCP, one
in a background Blender. None of them changes a shell.

| Step | Script | Makes |
| --- | --- | --- |
| 1 | `tools/shell_doors.py` | the opening, the door pair(s), the owner's concealed hinge placed twice per door, the door animation |
| 2 | `tools/retime_gears.py` | one shared timeline for every gear and its doors (frames 1 to 510) |
| 3 | `tools/shell_structure.py` | internal structure, hinge hardware, gap seals, bake detail |
| 3b | `tools/hinge_covers.py` (where needed, then step 3 again) | slots in the fixed skin where a hinge strap passes through it, and the cover plates that ride on the doors |
| 4 | `tools/shell_bake.py` (background) | bake targets, one atlas per gear, five maps |

Review pictures: `tools/structure_view.py` (in the open Blender, a throwaway scene, never the owner's
view) and `tools/shell_bake_view.py` (background, the baked targets).

## Structure (`tools/shell_structure.py`), owner 2026-11-21

"can you work on making the internal framing and structure? also work on improving the hinges so they
physically work and attach to both the panel and the internal frame correctly."

Run with the doors shut (frame 1). Output: collection "Shell structure", rebuilt per gear.

Sizes come from the shell: frame depth h = 5% of the larger half section, 25 to 90 mm; flange 0.6 h;
gauge 8% of h, at least 2.5 mm. Every member lies on the skin's inner face and is kept only where its
section's middle is clear of everything the gear passes through on the whole timeline (points of every
gear piece, every 4th frame, thinned to a 12 mm grid) and of the hinge straps' swing.

| Piece | Rule |
| --- | --- |
| rings | channel frames across the shell (planes square to X) every 8 h (0.3 to 0.6 m); stop at the door surround and where the gear passes; moved aside where a hinge rib stands |
| stringers | channels half as deep, along the shell on the two diagonal planes through its middle |
| surround | an angle on the fixed skin round the opening, upstand at the cut |
| hinge ribs | a pair of short frames either side of each hinge, square to the hinge line, from the opening up the wall (at least 0.22 m) |
| hinge lugs | a plate on the inner side of each hinge rib's web, from the skin out round the pin; two bolts ("hinge bolts") through lug and web |
| hinge pins | through both lugs and the barrel, a head one end, a nut the other |
| door stiffeners | a channel round each door inside its edge, and ribs across it in its hinge ribs' planes |
| hinge feet | a plate on the door's inner face under the hinge strap's pad and on into the door: two bolts through pad and plate, four beyond |
| door seal | rubber lands behind every panel gap (below) |
| mounts | the gear's own attachment points (below) |

Load path: door skin, foot, strap, barrel, pin, lugs, hinge ribs, skin and rings.

The owner's hinge model ("Concealed Sedan Rear Hatch Hinge"): barrel on its Z axis at the origin
(radius 0.1, model units), a spoke along -Y, a strap on an arc of radius about 0.95 round to +X, ending
in a pad (x 0.674 to 0.954) whose door face is y = 0. The first foot was put at the spoke's end by
mistake (the pad is the door end); a section view through the hinge (`structure_view.py ... ortho=
slab=`) showed it.

Checks printed per gear: fixed structure against the gear (points within 4 mm), everything that moves
with a door against the fixed structure through the swing (within 2 mm; the pin and the seal left out,
they touch by design), the doors' structure against the gear with the doors open. 2026-11-21: all zero
(see "Swing clearance" below for how the last contacts were removed); the trailing link keeps one
sampled gear point within 4 mm of its fixed structure.

### Gear mounts

Owner, 2026-11-21: "dont forget there are attachment points for the hydraulics and hinges", then
"asm_bogie (animated) / AirframeFitting and pieces like that are floating with no structure. one of
them is sticking out". The first version looked for fitting faces looking straight up; the brace
fittings' faces are tilted (four gears), so they got nothing, and its flat foot plates and square beam
ends came through curved skin.

The faces by which a gear bolts on are the generator's own list: `tools/gear_mount_faces.json`
(GearAssembly.MountFaces, four a gear: two trunnion blocks, the actuator's anchor, the brace's fitting),
written from `dotnet run -c Release --project tools/GearEnvelope` (the "face ..." lines) and placed by
the gear root's transform. Each face gets a pad plate and a box beam (1.2 h by 0.8 h) to the skin: for
a level face, across the shell from skin to skin where that is clear of the gear both ways; else along
the face's own normal, else straight up, else the one clear way sideways. The beam stops where the
first of its four edges meets the skin; its foot plate is laid on the skin corner by corner, four flush
fasteners through from outside. A face right under the skin bolts to the skin.

A face at the skin (right under it, or where a fitting comes through the owner's shell by under 3 cm)
bolts to the skin through a doubler plate on the skin's inner face. 2026-11-22: all 32 faces carried
(the twist knuckle's "Airframe" face, 2 mm outside its shell, on a doubler). Fittings that come through the owner's shells (the shell's shape, for the owner):
nose "Airframe" 8 mm, twist knuckle 26 mm, C-5 main 24 mm, C-5 nose 29 mm
(`fittings_through_shell_mm` in the script's report).

### Flanges on a tapering shell

A member's section used to be laid out flat from its web's line. Where the shell tapers, a 47 mm flange
then came 23 mm out through the skin (six-wheel bogie), and the bake printed primer-green bands on the
outside. Each corner of the section now stands on the skin under it (the skin found again along the
member's normal from where the corner lies across the member), so flanges follow the skin and the web
stays in its plane. Checked per gear: no structure vertex outside the surface.

### Swing clearance

Fixed members are also kept clear of where the door skins pass as they open (a curved hinge edge does
not leave its line cleanly), and door members of the fixed structure all the way open. 2026-11-21: no
contact on any of the eight gears.

### Gaps

Owner, 2026-11-21: "there are some gaps between the doors i think ... we will need to fill the gap in
somehow". Checked: the skins have no holes; the only openings are the 4 mm panel gaps the doors are cut
with (at most 6 mm across on a slant), and they showed daylight. Now a 3 mm rubber land lies behind
every gap: on the fixed skin's inner face reaching 2 cm under the doors' edges (notched where a hinge
strap swings through), and on each door reaching 3 cm under the doors after it (its pair's other door,
the next pair). Covered: all of the gap line on six gears, 96 to 99% on the trailing link and the
four-wheel bogie, 83% on the C-5 main (its hinge notches are wide).

## Owner's review, 2026-11-22

"everything looks pretty good, a couple spots poke out a little bit", then three spots.

### C-5 main: hinge straps through the fixed skin (`tools/hinge_covers.py`)

'the hinges on the "asm_c5_main door: shell with opening" stick out a bit so they clip into the main
fairing when opening'. The strap of the owner's hinge wraps round the lip of the fixed skin; on the
C-5 main the lip reaches 100 to 360 mm further than the strap's inside radius, so each strap went
through it and stayed in it with the door open. `tools/shell_doors.py` scores this (`hinge_shell_hits`)
but cannot always bring it to zero: the door edges are curved and the hinge line is straight.

The fix is the aircraft's own: a slot in the skin and a cover plate that rides with the door, flush
when shut. Per hinge, the points at which the strap or its foot is in the fixed skin over the swing
(frames 20 to 40) give a box in the hinge's frame (along the axis, into the lip, through the skin),
open at the door's edge. The slot's inner end is not the box's flat end but the cylinder about the
hinge line at the strap's inside radius (less 6 mm): the strap is in the skin from that radius
outwards, and a joint that is a surface of revolution about the hinge lets the cover turn out of the
slot along it. With a flat end the cover first slid 5 to 34 mm into the slot's end (its pivot lies
under the skin), which needed that much gap. The fixed skin loses the slot plus a 4 mm panel gap; the
piece inside becomes "<gear> door <k> slot cover <j>", carried by the door's pivot. The bake takes it
with its door's group by its name. The fixed skin as it was is kept as the mesh
"<name> (before hinge covers)" and each run starts from it (delete it after a door rebuild).

Traps: the exact boolean solver took the skin inside out on one slot of eight (23 vertices left of
13 000, the piece that should have gone); each cut is now checked by its size and the other solvers
tried in turn. A cover must not have "hinge " right after its door's letter in its name:
`tools/shell_structure.py` takes those objects for hinges.

After it `tools/shell_structure.py` is run again: the surround and seal follow the new rim. The fixed
members now also keep clear of the feet under the hinge pads (the foot's footprint is swung with the
strap; a foot stood in the surround at door C), and the seal's notch for the strap tests the land's
whole width. C-5 main after: no contact between hinge, foot or cover and the fixed skin or structure
at any frame from 1 to 43, other than two feet resting on the rubber seal with the doors shut.

The other gears' straps or feet touch the fixed skin for one to three frames in passing (nose,
twist, trailing link, both bogies); the C-5 nose and large nose not at all. Not treated: the owner
named only the C-5 main.

### Four-wheel bogie: the fairing was off centre

"asm_bogie (animated) / Wheel1L.Tyre is sticking out ever so slightly, i think the fairing isn't
centered though so a slight move might fix it". Right: the shell's middle was 22 mm to +Y of the
gear's. The owner's shell "asm_nose (animated) NewFairing.003", the fixed skin, the doors' hinge lines
and everything built on them were moved 22 mm to -Y, and the structure rebuilt (the mounts must stay
on the gear). The tyre went from 8.4 mm outside the surface to 5.4 mm inside it, the best a level move
gives (tried 4 mm either way and up to 40 mm fore and aft). The shell is still about 20 mm too
shallow for this gear: the tyres on both sides now stand 2 to 3 mm into the doors' 8 mm skins from
inside (not seen from outside), and the upper arm and the airframe fitting come 14 and 11 mm through
the top face. Only a deeper shell cures that.

### C-5 nose: the actuator through the doors

"asm_c5_nose (animated) / ActuatorBarrel is sticking through the door a bit": 28.5 mm through the
underside at the doors' meeting line, with its frame pin (17.6) and the airframe fitting (28.9), the
same spot reported before as the fitting. A move does not cure it: lowering the shell brings the top
skin onto the gear after 20 mm (9.7 mm still through). Open: a blister on the doors, a deeper shell,
or the actuator's anchor moved in the generator.

### Small nose: the airframe fitting through the aft underside

"all the scrapes are fine. there is this piece sticking out a tiny bit though asm_nose (animated) /
Airframe": 8.1 mm through the aft underside corner (with the actuator's barrel, 7.8). The owner's
shell "asm_nose (animated) NewFairing", the fixed skin, the doors and everything built on them were
moved 30 mm to -X and 2 mm to +Y and the structure rebuilt: every gear point is now at least 4 mm
inside the surface. The tyres stood in the fixed skin's 8 mm thickness from inside before and still
do (not seen from outside).

The hinge scrapes on the five other gears stay as they are (owner: "all the scrapes are fine").
`tools/scrape_markers.py` marks them with see-through red spheres (collection "Scrape markers").

## Bake detail

Floaters (open geometry a hair off the surface, on the bake source only), objects "<gear> detail: ...":

| Detail | Where | Shape |
| --- | --- | --- |
| skin fasteners | outside, one sparse row over each member's flange | flush: a disc dished 0.6 mm, so the maps get a thin ring and no bump |
| frame rivets | inside, on each member's skin flange | a low dome |
| seams | outside, at every ring station right round the fixed skin | a shallow vee strip |

Owner, 2026-11-21, on the first version (domed heads outside, two rows a ring): "do they look too
retro? this is for KSA and these might be things that go into space". Outside is now flush and sparse;
raised heads stay inside on the frames. Head size 0.55 of a flange, 9 to 22 mm: larger than life on
the small fairings, so it survives the atlas's few pixels per centimetre.

## Bake (`tools/shell_bake.py`)

    blender -b --factory-startup <copy of the file> --python tools/shell_bake.py -- --gear asm_nose [--res 2048] [--out blender/bake] [--cpu] [--split]

Works on a saved copy, never the owner's window. Per gear, doors shut:

- groups: "fixed" (fixed skin, fixed structure) and one per door (panel, its structure, its hinges);
- bake source per group: its objects joined, in procedural materials (`MATS`: paint outside, primer on
  the inner skin and frames, plated steel hinges and fasteners, rubber seals), plus its floaters. A skin
  face is "outside" when it lies on the owner's shell surface;
- target per group ("<gear> bake: fixed", "<gear> bake: door A"...): the same geometry without the
  floaters, smooth by angle (35 degrees). The swept members bring their own unwrap (UV map "Strip"
  from `sweep`: the section's outline unrolled across, the run along, in metres, cut into lanes 2.5 m
  long), so a curved frame is a straight strip; the rest (skins, plates, pins) is unwrapped by angle
  (Smart UV Project, 66 degrees). All of a gear's targets go into one atlas at one texel density,
  islands 8 px apart, bake margin 3 px. Unwrapped by angle alone the frames were thin hoops and the
  atlas a quarter full (C-5 main 68 px/m); with the strips about 45% (89 px/m);
- maps, 2048: tangent normal, AO, colour, roughness, metal (the last three baked as emission: a metal's
  diffuse colour pass is black). Baked group by group with the other groups hidden. Ray reach 1.6 mm
  out (the floaters stand at most 1.4 mm off; the thinnest gauge is 2.5 mm);
- output `blender/bake/shell_<gear>.blend` (targets only, a material showing the maps) and
  `shell_<gear>_{normal,ao,color,rough,metal}.png`.

### Low-poly targets (`--low`), owner 2026-11-22

"i think we're good to bake the textures and work on the lowpoly". With `--low` each target is reduced
before it is unwrapped (`lowpoly()` in `tools/shell_bake.py`), and the maps are baked onto the reduced
mesh:

- a member's faces that lie on the skin's inner face go (a flange's underside, a foot's): they are
  just under the skin and look out at it, no one can see them, and they took atlas space;
- the members are merged piece by piece (a piece: faces joined by edges): neighbouring faces closer
  in angle than sqrt(2 x 0.8 mm / R), R the shell's half size, capped at 4 degrees. Each reduced
  piece is then measured against the dense mesh (the middle and the edge middles of every triangle):
  if any is more than 1.1 mm off, the piece is merged again at half the angle, a quarter, an eighth,
  else left dense. The bake's rays reach 1.6 mm, so the reduced mesh must stay nearer than that.
  Merging by angle alone has no bound (it runs on round a curve): a door stiffener of the trailing
  link came out as a flat blade through the door's skin, black slivers by the seam;
- the skin keeps the owner's own faces, cut into triangles the way Blender cuts them to draw the
  dense skin (fixed diagonal, ear clipping), so both skins are one surface. Merged at the members'
  angle the skin's faces, 10 cm and more across, left the surface by more than the rays reach and
  the bake came out in black patches;
- everything is triangulated before the bake, so the tangent frame of the normal map is the one the
  game builds.

Triangles, dense and reduced, 2026-11-22: small nose 53 394 / 39 686, twist 39 884 / 28 403, trailing
link 58 334 / 46 362, four-wheel bogie 75 388 / 51 429, six-wheel bogie 116 240 / 76 785, C-5 main
209 866 / 141 558, C-5 nose 86 872 / 56 912, large nose 73 344 / 45 339. About a third off. Half of
what is left is the skin (the owner's shell, outer and inner face). Open: a larger cut needs the
members built with fewer stations in `tools/shell_structure.py` (STEP 25 mm) and a wider reach for
the bake's rays, or a coarser shell from the owner.

### Frames baked into the skin (`--frames`), owner 2026-11-22

"most of our savings will come from baking our highpoly details into a lowpoly version", then "go ahead
and work on the fairings". With `--frames` the game mesh is the skin and a little hardware; the frames
exist only in the maps.

- Stays geometry (`kept()`): the skin (fixed shell, doors, slot covers), the mounts (beams that cross
  the bay), the owner's hinges with their lugs and pins. Baked: rings, stringers, surround, hinge
  ribs, door stiffeners, hinge feet, seals, bolts, and the floaters as before.
- Each group is three targets: the painted outside, the inside, and "<gear> bake: <group> hardware".
  Only the inside takes deep rays, a frame's depth plus 6 mm (31 to 96 mm). The outside and the
  hardware keep 1.6 mm: a beam would otherwise take the print of a ring passing near it.
- The deep bake goes through a cage (the target's own mesh, each vertex moved its reach along its
  normal). Without one Blender starts a ray along the smoothed normal and sends it along the face's.
- The frames' sections lean (`channel`, `angle` in `tools/shell_structure.py`): the web over its foot
  flange, the top flange half the foot's width. Upright, a channel bakes as one flat strip (the tyre
  grooves' lesson: owner, "the highpoly will need some taper so the groove walls don't get hidden").

Trap: a new UV map starts with every face laid over the whole square. A target with no "Strip" map
(the skin alone) must be zeroed before "unwrap what is not unwrapped yet", or nothing is unwrapped
and the bake lands on overlapping squares. It looked like smeared fasteners and was first taken for
the deep rays.

Triangles, dense and with the frames baked: small nose 53 394 / 27 006, twist 39 848 / 16 578,
trailing link 58 318 / 30 966, four-wheel bogie 75 368 / 22 592, six-wheel bogie 116 124 / 28 416,
C-5 main 209 866 / 39 688, C-5 nose 86 784 / 25 572, large nose 73 240 / 25 264. Nearly all of what
is left is the skin: the owner's shell, its inner and outer face and the door cuts' edges. Texel
density rose with the frames' islands gone (small nose 461 px/m, C-5 main 196 outside and 172 inside).
Open: the frames have no depth from the side (a normal map has no parallax); a lighter skin needs
coarser shells or an inner face made from fewer faces than the outer.

### Seams and texture space, owner 2026-11-22

"i made a new camera, the seems don't look great. are you sure the texture space is used efficiently
when the UVs are unwrapped?" Through the camera ("Camera.001", on the small nose fairing) the baked
panel seams were dashes. The sheet was 54% full, and the inside took as much of it as the outside.

- Supersampling (`--ss`, default 2): the maps are baked at twice the size and scaled down. A seam
  is one to two pixels wide; baked at final size a line on a slant to the pixel grid lit every other
  pixel.
- Seams 1.1 of a fastener's radius wide (were 0.7): 5 mm on the small fairings.
- `--inside-density` (default 0.6): the inside and the hardware get 0.6 of the outside's pixels per
  metre. Small nose: outside 461 to 586 px/m.
- Packing asks for concave shapes and any rotation. Fill is still 50 to 65%: the skin's islands are
  long pointed boats (Smart UV Project at 66 degrees), which do not nest. Open: unwrap the skin along
  its own length with seams at the keel and the door edges, and lay the left half over the right
  where the detail is the same.

Outside density after (px/m): twist 619, small nose 586, trailing link 534, large nose 349,
six-wheel bogie 295, four-wheel bogie 294, C-5 nose 259, C-5 main 196.

### UVPackmaster and straight strips, owner 2026-11-22

"work on improving the UVs, a lot of improvement can be made with UV packmaster as well as straightening
curved UVs and cutting strips that are too long."

- Packing is UVPackmaster 3 (3.4.2 PRO, the owner's; its engine is installed under Program Files):
  `bpy.ops.uvpackmaster3.pack(mode_id='pack.single_tile')`, settings on
  `scene.uvpm3_props.default_main_props` (8 px margin at 2048, rotation in 5 degree steps, heuristic
  search 30 s, advanced heuristic, scale not normalised so the inside keeps its lower density). In a
  background Blender the operator blocks until done. It needs the add-on, so `tools/shell_bake.py` is
  now run WITHOUT `--factory-startup` (other add-ons print errors on the way in; harmless).
  `--no-uvpm` falls back to Blender's packer.
- `wall_strips()`: the skin's 8 mm edge walls are unwrapped as straight strips (length along the
  rim, thickness across) cut every 0.5 m, into the "Strip" map. By angle they were curved bands as
  long as a door's outline.
- Fill, before and after: small nose 59 to 77%, twist 50 to 66, trailing link 53 to 71, four-wheel
  bogie 52 to 65, six-wheel bogie 65/53 to 74/81 (outside/inside), C-5 main 65/55 to 77/79, large
  nose 54 to 74. Outside density (px/m): twist 706, small nose 669, trailing link 618, large nose
  410, four-wheel bogie 328, six-wheel bogie 314, C-5 main 214.

Traps met: `mesh.materials.clear()` puts every face in slot 0 (swap materials slot by slot); a mesh
made from a bmesh before it has material slots loses its face slots; open floaters must not go through
"recalculate normals" (no inside to judge by: each is faced along the surface normal when made); the
object filter must not take "asm_nose (animated) ..." for the nose gear's fairing (the gear and all
eight shells are named that way); a relative output folder given to `shell_bake_view.py` does not land
in the project (give the full path): three rounds of renders were stale before that was noticed.

## Stock KSA textures (survey, 2026-11-22)

Owner: "what do you think about stealing some of KSA's existing textures for the gear?", then "is it
uncooth/inappropriate to use those textures for my own assets?". Rule taken: the mod may point at a
stock texture or material by its Id; it never ships a copy (the install's `licenses.txt` covers only
the planet textures).

What the install has (`Content/Core`, v2026.11):

- Materials are XML: `<PbrMaterial Id="CoreLandingA_Material">` with `<Diffuse>`, `<Normal>` and
  `<AoRoughMetal>` each a `Ref` to a `<Texture Id>`. This mod's own
  `src/ProcAeroParts.Ksa/ProcAeroPartsAssets.xml` uses the same scheme, so a part of ours could say
  `<Material Ref="CoreLandingA_Material" />`. Whether a `Ref` resolves across mods is not known: no
  mod in `KSA_Modding/reference` does it. One in-game load would tell.
- The stock atlases are bakes for particular meshes, 2048 square, not tiling materials. Most of each
  is still the UV checker placeholder: the landing atlas uses about a sixth of its area.
- Stock gear is one lander leg (base, struts, foot, piston, bore). No wheel, no tyre, no rubber
  anywhere in the part atlases.

So a stock texture cannot dress the gear: there is no tyre to borrow, and a strut mapped onto a
patch of the leg's bake would show that leg's seams and bolts in the wrong places. A plain patch
could be used as flat colour, but it has no shading of our parts, and the atlases are plainly being
re-laid from build to build.

What does carry over is the look. Stock parts are bare neutral grey metal (sRGB 108 to 152, fully
metallic, roughness 0.5 to 0.7), white paint 208 at roughness 0.52, red 125/63/54.
`tools/ksa_stock_palette.json` holds the measured values for our own bake materials.

Owner, same day: "the green inside is a nice pick. lets make some of them green some of them grey
metal. go ahead and work on seeing if you can use the textures anywhere."

- Insides: `tools/shell_bake.py --inside metal` bakes the inner skin and frames as the stock leg's
  bare metal. Grey: twist, four-wheel bogie, C-5 main, large nose. Green primer: small nose,
  trailing link, six-wheel bogie, C-5 nose. In the review renders the grey insides read near black:
  a full metal in a closed bay has little to reflect.
- A use for a stock texture was found: the gear's own metal. The gear's parts carry one material
  ("ProcAeroParts_Palette") and their UVs only pick flat swatches, so they can as well pick patches
  of `CoreLandingA_TextureAtlas`. Two plain patches suit, both whole rectangles at stock density
  (350 px/m), in glTF UV (v down): the piston's rod, u 0.1252 to 0.1708, v 0.0223 to 0.1747 (0.27 by
  0.89 m of bright metal), and the bore's housing, u 0.1509 to 0.2176, v 0.1992 to 0.4356 (0.39 by
  1.38 m of grey metal with wear bands). A preview (pins, rods and the oleo piston on the rod patch;
  everything else metal on the housing patch; each UV island scaled to 350 px/m, turned long side up
  and dropped inside its patch; tyres plain rubber, stock has none) reads as weathered stock metal.
  Not built into the generator: it needs (1) the answer on a cross-mod `Ref`, (2) per-island UVs out
  of `src/ProcAeroParts/Geometry` in place of the swatch UVs, (3) a second material for the tyres.
  The patches' places will move when the studio re-lays the atlas, so the rectangles must be read
  from `CoreLandingA_MeshAtlas.glb` at build time (the piston's and bore's largest UV islands), not
  written down.
- For scale: the stock leg is about 2 800 triangles in all; our gear and fairings are ten to fifty
  times that.

Alpha cutouts (owner, 2026-11-22: "in KSA is there alpha cutouts setup so the gear can be hidden inside
a mesh and you can still see the inside of the gear bay?"). Read from the install's shaders
(`Content/Core/Shaders/Mesh`, v2026.11), not tried in game:

- vessel parts draw with `MeshIndirect.frag`: no `discard`, no alpha read. A part's texture cannot
  cut a hole in the part;
- `ModelPbr.frag` discards where the albedo's alpha is under 0.1 (characters, the parachute canopy);
- `StaticObject.frag` reads an alpha texture (`<Alpha Ref>` in a `PbrMaterial`, used once, by
  `CoreLaunchPadB`) and writes it as the pixel's alpha: launch pads, not vessels;
- nothing in the part XML or in `KSA.dll`'s names lets one part cut an opening in another (the
  `CutAway` there is the parachute's).

So a gear bay cannot be sunk into a stock part and seen through its skin. The bay's opening has to
be real geometry in a mesh of our own: the pod or fairing (as built), or a wing or body this mod
generates, with the opening cut into it by the generator.

The atlases were decoded to look at them with `zstandard` and `texture2ddecoder` (KTX2, BC7 and BC5,
zstd): the decoded pictures stay out of the repository.

## Open

- The targets are the dense meshes as generated (the nose fairing: about 26k faces), not reduced.
- Faces hidden between a flange and the skin still take atlas space.
- Texel density, 2026-11-22 (px/m; stock KSA is about 350, 160 to 250 on large parts). One atlas:
  twist 398, nose 388, trailing link 364, large nose 234, four-wheel bogie 188, C-5 nose 163. Two
  atlases (`--split`: "outside" is the painted skin, "inside" everything else; files
  `shell_<gear>_outside_<map>.png` and `_inside_`, targets "<gear> bake: <group> (outside)" and
  "(inside)"): six-wheel bogie 262 outside and 172 inside (141 in one atlas), C-5 main 196 and 109 (89).
- KSA's map packing (which channels the game reads) is not applied: five plain PNGs.
