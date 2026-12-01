# Modules: frames, half modules, the 1 m cabin and the inline cockpits, as finished parts

Work order of 2026-11-27, sent by another session (session b9) under the owner's goal there. The
owner's words: "can you finish all modelling/texturing related tasks? make sure everything including
the passenger cabin parts and landing gear are all on par in quality with our previous assets. before
you begin list everything you'll work on as numbered task items." The numbered list was shown to
him. What these parts are and how they came about as trials is in `22_cockpits.md` (sections of
2026-11-27); this file is their build as real parts. **Read "State" first.**

## State (keep this current)

2026-11-28, small hours. **Every step of the work order is built, baked, exported and passing its checks**
in `blender/out/modules/` (16 parts). Nothing is installed in the game and nothing is committed.

| Step | What | State |
| --- | --- | --- |
| 1 | The pipeline taught to build modules (sets, trim, both ends, no cabin, openings, a part's own pieces and movers, pieces on a material of the mod's) | done |
| 2 | Frames, 2 m (K) and 3 m (L) | done |
| 3 | Crew halves, 2 m (M) and 3 m (N) | done |
| 4 | Fuel halves: upper O, P and lower S, T (two a diameter since the review) | done |
| 5 | Gear halves, 2 m (Q) and 3 m (R) | done as a standing part; nothing turns in the game (no code, see "Gear halves") |
| 6 | Crew cabin 1 m (H) | done |
| 7 | Inline cockpit 1 m (F), top halves 2 m (I) and 3 m (J) | done |
| 8 | Overview from the exported files | `blender/Modules_overview_v1.png`; in stealth grey `blender/Modules_overview_stealth_v1.png`; both on one sheet `blender/Modules_overview_both_v1.png` |
| + | Way-out test, every crewed part old and new (`blender/egress_test.py`) | done; **every part passes** since 2026-11-28, when the doors of cockpits A, C, D and E were made bigger (`cockpit_specs.py`, "THE DOORS") |
| + | Paint id and shading maps on every sheet; repaint tool (`tools/paint_cockpits.py`) | done for the modules and the cockpits |
| + | The owner's schemes: stealth grey, C-130 grey, white | **superseded: the scheme set is the six cockpit palettes** (see "Paint"); the three inventions were removed 2026-11-28, tables and sheets. Cockpits and modules repainted in the six, `blender/paint_schemes/`; not wired into the game |
| + | Stripes on the modules a third as wide (owner, 2026-11-27) | done: `band_of` in `blender/module_specs.py` (33 mm at 2 m, 50 mm at 3 m; the cockpits' own bands untouched). M N O P S T Q R I J rebuilt, baked and staged; checks, way-out test and fit test pass. **Two faults found on the way, both fixed:** the first rebake put NO stripe on eight parts and every check passed (`build_cockpits.stations` let a stripe's second edge replace its first as "the nearest section"; it now never replaces a paint line and raises if one is missing; measure the id map's stripe share, about 2 % of a half's sheet), and `tools/paint_cockpits.py` called a scheme with a thin stripe the same as one with none (it now compares region by region). `blender/module_overview.py` now shows the sheet the report says serves a scheme that has none of its own. Pictures: `blender/Paint_schemes_compare_v3.png`, `blender/Modules_overview_v2.png` |
| + | The owner's review of the overview scene (2026-11-27, late) and his "keep working until the bakes are clean" | **done, 2026-11-28.** All 22 parts (six cockpits, sixteen modules) rebuilt and rebaked by the corrected pipeline and looked at close up, six views a part plus crops of the textures. Every check passes, with three new ones (joining face on its circle, no stretched texture map, no vertex with a wild normal); the way-out and fit tests pass as before. Read "The review of 2026-11-27" below: ten faults, each with its cause, the fix and what now catches it. Scene: `blender/Modules_overview_v4.blend`; pictures `blender/Modules_overview_v4.png`, `blender/Paint_schemes_compare_v5.png`, and the cockpits with their doors open in `blender/renders/cockpits/<X>_open.png`. Then, the same night, the two things still owed: **the four cockpits' doors now pass the kitten test** (`cockpit_specs.py`, "THE DOORS"; exported parts: A 0.84, B 0.81, C 0.80, D 0.83, E 0.84, G 1.07 m against the 0.76 needed, no open door cutting its own part; `blender/out/cockpits/egress.json`) and the three invented schemes are gone. Still open with him: nothing of this is in the game |
| + | The owner's "show high contrast on areas that aren't included in the cage ... confirm there are no areas that are getting missed" (2026-11-28) | **tool built, four faults found and fixed, all 20 parts rebaked** (the cockpits also rebuilt, for the Harrier's fairing). Read "Bake coverage" below. Checks, way-out test, fit test pass; the six schemes repainted. Scenes for him to judge: `blender/Bake_coverage_v1.blend` (what each ray met) and `blender/Modules_overview_v5.blend` (the parts as textured). **The verdict on the bake is his, in Blender** (his words, same day) |
| + | The owner's "go ahead and start working on integrating the parts into KSA" (2026-11-28) | **started; content installed, not yet seen in the game.** `tools/deploy_cockpits_ksa.sh` now installs the modules beside the cockpits, in the content mod `ProcAeroPartsCockpits` in the game's user mods folder (no code, the main mod's source untouched: another session was building and testing it the same hour). Installed 2026-11-28: 20 parts, 40 mesh files, 119 textures, 163 MB. Test craft: `tools/make_cockpit_testcraft.py` (CockpitTest_A to G) and the new `tools/make_module_testcraft.py` (ModuleTest_1, _2crew, _2fuel, _2inline, _3crew, _3fuel, _3inline: a cockpit, one frame and its two halves, each half placed by its exported connectors). Checked offline: no id declared twice across the two mods, every file a part names is there, every piece a test craft names exists. **Next: one batched launch for pictures** (`bash tools/scenario_ksa.sh batch CockpitTest_A:look ... --no-deploy`; `--no-deploy` so the main mod is not rebuilt from another session's work), which needs the owner's word because it takes the screen. After that, code of its own for what moves (canopies, hatches, doors, the gear halves' gear) and for paint schemes |


A count put right, 2026-11-28: there are **14 modules and 20 parts**, not 16 and 22 as written above and said to
the owner more than once (`cockpit_set.MODULES` has 14 letters).

The session that sent the work order (session b9) could not be reached when the reports were due (it
was no longer listed, 2026-11-27 afternoon). This file is the report in its place.

### What is open, for the owner

1. **Finished cockpits a kitten cannot leave** (table under "The way out"): A Kestrel, C Albatross,
   E Pelican fail, D Heron is 2 cm tight. Not changed: the rule set for this work was to report a finished
   cockpit with the size it needs first.
2. **Which paint schemes ship**, and their colours. His list is in "Paint" below.
3. **Gear: which pair.** The gear halves are the changed wide-stance gear (trials H2, H4), session b9's
   choice on his "looks good to me". The unchanged-gear trials H2A, H4A still stand in the scene.
4. **Nothing has been seen in the game.** The modules' part files are untested there, so they are
   staged only. A gear half's doors and gear do not move in the game: that needs code in `src/`,
   which is another session's.

## The parts, as exported

| | Part | Long | Triangles | Sheets | Outside px/m | Crew | Way out (needs 0.76 m) | Mass |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| K | frame, 2 m | 2.50 m | 928 | outside 1024 | 311 | 0 | no crew | 450 kg |
| L | frame, 3 m | 3.30 m | 1056 | outside 1024 | 252 | 0 | no crew | 680 kg |
| M | crew half, 2 m | 2.21 m | 1794 | inside 2048, outside 2048 | 469 | 1 | 0.78 m, passes | 1040 kg |
| N | crew half, 3 m | 3.01 m | 3809 | inside 2048, kit 2048, outside 2048 | 313 | 6 | 0.82 m, passes | 3180 kg |
| O | fuel half, 2 m, upper | 2.21 m | 346 | outside 1024 | 247 | 0 | no crew | 770 kg |
| P | fuel half, 3 m, upper | 3.01 m | 518 | outside 2048 | 322 | 0 | no crew | 1630 kg |
| S | fuel half, 2 m, lower | 2.21 m | 346 | outside 1024 | 247 | 0 | no crew | 770 kg |
| T | fuel half, 3 m, lower | 3.01 m | 518 | outside 2048 | 322 | 0 | no crew | 1630 kg |
| Q | gear half, 2 m | 2.21 m | 27802 | inside 1024, outside 1024 | 251 | 0 | no crew | 1010 kg |
| R | gear half, 3 m | 3.01 m | 29524 | inside 2048, outside 2048 | 327 | 0 | no crew | 2540 kg |
| H | crew cabin, 1 m | 2.40 m | 2506 | inside 2048, outside 1024 | 277 | 2 | 0.78 m, passes | 1030 kg |
| F | inline cockpit, 1 m | 3.06 m | 4838 | inside 2048, outside 2048 | 476 | 1 | 0.86 m, passes | 880 kg |
| I | inline cockpit, 2 m top half | 2.21 m | 3238 | inside 2048, outside 2048 | 438 | 1 | 0.82 m, passes | 1050 kg |
| J | inline cockpit, 3 m top half | 3.01 m | 4314 | inside 2048, outside 2048 | 302 | 1 | 0.84 m, passes | 1910 kg |

Every sheet: 0 % overlap, 0 % black texels, 73 to 89 % used; every part 0 loose seam ends and 0 kit
points through a wall (`blender/bake_modules/build<X>.log`, `uv<X>.log`, `<X>_bake.json`).
Outside density is inside the cockpits' band (243 to 458 px per metre) except M (469) and F (476),
a few per cent over it on a 2048 sheet: halved they would be under the band. The gear halves'
triangles are the gear's: 11,336 a leg, the mod's own game meshes.

## The fit (`blender/module_fit_test.py`, from the exported files; `out/modules/fit.json`)

Every half in its frame at the place the specs give (4 mm from each ring and from the beams), every
upper half over every lower one, everything that opens standing open, and each gear half's gear
through the 51 steps of its own movement. Each test has a control that must fail (the half pushed
6 mm into a ring; the gear 8 % bigger).

| Test | Result |
| --- | --- |
| F open against itself | movers 1, cuts 35, farthest from hinge mm 35 |
| H open against itself | movers 1, cuts 0, farthest from hinge mm 0 |
| I open against itself | movers 1, cuts 30, farthest from hinge mm 72 |
| J open against itself | movers 1, cuts 45, farthest from hinge mm 85 |
| M open against itself | movers 1, cuts 0, farthest from hinge mm 0 |
| N open against itself | movers 1, cuts 0, farthest from hinge mm 0 |
| Q open against itself | movers 6, cuts 326, farthest from hinge mm 76 |
| R open against itself | movers 6, cuts 204, farthest from hinge mm 48 |
| M in K, upper bay | cuts 0, gap mm 4.0, control cuts 96 |
| M in K, upper bay, open | cuts with the frame 0 |
| I in K, upper bay | cuts 0, gap mm 4.0, control cuts 80 |
| I in K, upper bay, open | cuts with the frame 0 |
| O in K, upper bay | cuts 0, gap mm 4.0, control cuts 82 |
| S in K, lower bay | cuts 0, gap mm 4.0, control cuts 83 |
| Q in K, lower bay | cuts 0, gap mm 4.0, control cuts 77 |
| Q in K, lower bay, open | cuts with the frame 0 |
| M over S in K | cuts 0, gap mm 108.0, open cuts 0 |
| M over Q in K | cuts 0, gap mm 108.0, open cuts 0 |
| I over S in K | cuts 0, gap mm 108.0, open cuts 0 |
| I over Q in K | cuts 0, gap mm 108.0, open cuts 0 |
| O over S in K | cuts 0, gap mm 108.0, open cuts 0 |
| O over Q in K | cuts 0, gap mm 108.0, open cuts 0 |
| Q gear fold in K | steps 51, moving pieces 16, cuts 0, control cuts 3096 |
| N in L, upper bay | cuts 0, gap mm 4.0, control cuts 108 |
| N in L, upper bay, open | cuts with the frame 0 |
| J in L, upper bay | cuts 0, gap mm 4.0, control cuts 94 |
| J in L, upper bay, open | cuts with the frame 0 |
| P in L, upper bay | cuts 0, gap mm 4.0, control cuts 92 |
| T in L, lower bay | cuts 0, gap mm 4.0, control cuts 94 |
| R in L, lower bay | cuts 0, gap mm 4.0, control cuts 92 |
| R in L, lower bay, open | cuts with the frame 0 |
| N over T in L | cuts 0, gap mm 108.0, open cuts 0 |
| N over R in L | cuts 0, gap mm 108.0, open cuts 0 |
| J over T in L | cuts 0, gap mm 108.0, open cuts 0 |
| J over R in L | cuts 0, gap mm 108.0, open cuts 0 |
| P over T in L | cuts 0, gap mm 108.0, open cuts 0 |
| P over R in L | cuts 0, gap mm 108.0, open cuts 0 |
| R gear fold in L | steps 51, moving pieces 16, cuts 0, control cuts 3785 |

## The way out (`blender/egress_test.py`; `out/modules/egress.json`, `out/cockpits/egress.json`)

The owner: "also make sure the doors are big enough for the kittens to get out". The kitten is read
from the game's own files (KSA 2026.11, `Content/Core/Characters`): body 0.70 m across, 0.57 deep,
1.06 tall; helmet 0.81 across, 0.76 deep, 0.72 tall. A kitten can turn, so an opening has to pass
the helmet's two smaller measures: **0.76 m**. The test finds the widest ball that can be taken
from each seat to the open air with the door open (a widest-path search on a 3 to 4 cm grid over
the exported meshes, the open door standing in it at its own angle; the interior kit left out), and
runs the same search with the door shut as its control, which found no way out on every part.
0.72 to 0.76 is marked "tight": a ball is a little strict for a long slot.

What the test changed on the new parts:

- **Crew halves M, N.** The door was hinged along its top, to swing up. A door is as thick as the
  wall, and hinged on the outer skin at its top it swings its thick upper edge 11 cm down into the
  opening: 0.64 m on M. Now hinged on its front edge, 100 degrees; M's door is 0.80 m tall (0.74 before).
- **1 m cabin H.** No side of a 1 m body is 0.76 m wide. Its way out is a hatch over the top, 0.84 m
  across (112 degrees of the skin), hinged along its right edge. The floor is at -0.32 so that the
  cabin itself is 0.785 m high inside.
- **Inline cockpits F, I, J.** The canopy opens 85 degrees on its right rail (65, the Kite's angle,
  left 0.74 m). The 2 m half's canopy is 13 % wider than the trial drew (its rails were 0.70 m apart inside).

The finished cockpits, **reported, not changed**:

| Cockpit | What opens | Way out | Verdict | Narrowest at (x, y, z) |
| --- | --- | --- | --- | --- |
| A Kestrel | Canopy, 50 deg | 0.59 m | FAILS | [2.0, 0.42, 0.6] |
| B Harrier | Canopy, 42 deg | 0.81 m | passes | [2.9, 0.34, 0.87] |
| C Albatross | Hatch, 100 deg | 0.60 m | FAILS | [1.78, 1.02, -0.1] |
| D Heron | Hatch, 100 deg | 0.74 m | tight | [1.38, 1.01, -0.06] |
| E Pelican | Hatch, 80 deg | 0.48 m | FAILS | [2.9, -0.08, 1.4] |
| G Kite | Canopy, 65 deg | 1.07 m | passes | [1.76, 0.44, 0.66] |

- A Kestrel: the canopy lifts 50 degrees at the back; the way out is sideways between the rail and the
  raised canopy. It needs the canopy to open wider or to hinge on its side as the Kite's does.
- C Albatross: its side door is 0.70 m wide; it needs 0.86.
- D Heron: its side door is 0.80 m wide; about 0.05 m more.
- E Pelican: its only mover is the roof hatch, 0.60 by 0.68 m; it needs 0.88 across, or a side door.

## The review of 2026-11-27 (the owner, looking at the overview scene in Blender)

His words, then what each turned out to be. Every cause is in the shared builder, so the six
finished cockpits are rebuilt with the modules.

1. **"H Shell has some bad bakes on the starboard side with the seems."** Two causes.
   - The unwrap. Blender's angle-based unwrap gave the starboard upper strip of the cylinder back
     sheared to twice its length one way (its mirror image on the port side came out true). It was
     packed at half the density and everything on it baked smeared. `uv_cockpits.mend` now measures
     every island's stretch after the unwrap and unwraps a bad one again by the conformal method;
     it stops the build if neither is good. `tools/check_cockpits.py` fails a part with more than
     0.05 m2 of stretched map. A scan of all 22 staged parts found H alone.
   - The padding. A sheet is halved after it is packed (the packer leaves 8 texels between islands
     at 2048, so 4 at 1024), and the bake padded every island by 6 texels whatever the sheet. The
     groups (fixed pieces, the hatch or canopy, each gear leaf) are baked one after another into
     the same images, so a later group's padding was written 2 texels into its neighbours: 0.78 %
     of H's shell, along frames and seams. The padding is now the gap less 2
     (`bake_cockpits.py`). Any part on a 1024 sheet with a mover had this: H and Q.
2. **"for all cockpits they have seems that don't meet at the half way point so they don't merge
   seemlessly with cylinder modules behind them."** The side seam left the joining face at 104
   degrees from the top on D, 100 on E, 75 on C, and B had none; a frame's beam and the split
   between its halves are at 90. All at 90 now (`cockpit_specs.py`, "SIDE SEAMS"; B gained one).
   The belly paint line is not a seam and stays where each cockpit has it; the modules already
   follow it.
3. **"A Shell doesn't have a proper circular connection so there is a seem there."** A's belly is
   a little squarer than a circle (`nb` 2.25) and was so all the way to the joining face: 19.6 mm
   outside the 1 m circle at 135 degrees. G the same (`nb` 2.2, 16 mm). Both now run out to a true
   circle over the last 0.4 m.
4. **"investigate if anything else has improper connections."** Every `_stack` face of all 22
   parts measured: A and G were the only two. `tools/check_cockpits.py` now fails any joining face
   whose rim is more than 1.5 mm off the body's circle.
5. **"the window frame on J Shell and I Shell look very strange."** Two causes.
   - The hump under the canopy is narrow against a 2 m or 3 m body. With the section's points
     evenly spaced the game mesh had 8 and 7 across it, 13 and 17 cm apart, and stood centimetres
     off the bake source, so frames baked onto the wrong places. A shape can now ask for more of
     the points over its top (`"top_boost"`, `cockpit_geo.theta_at`); I and J do (64 and 72 points
     round, 5 and 6 cm apart over the hump), and have a station every 10 cm, not 14. F (1 m) had 8
     cm already and is unchanged.
   - A quarter panel is a side view that BEGINS outside the centre panel's post, so its edge along
     that post is where its prism starts, not a line of its outline. The frame strip followed the
     outline only: frame on the centre panel's side of the post, bare paint on the other.
     `build_cockpits.lay_outside.cap_hits` lays that edge's strip.
6. **"a lot of the cockpit frames got really bad bakes especially on the window frames D Shell is
   the worst with 2 pairs of windows merging in spots into one window."** Not today's rebake: the
   picture of 09:47 shows it. The game mesh's window holes were not the holes the frames were
   modelled round. A pattern's pane (D's glazed nose, E's windscreen) was drawn again for the game
   mesh with a point every 22 cm and three steps a corner, on a board fitted to those few points;
   on a curving nose that is 7 to 15 mm off, and the posts are 40 mm. So glass was baked onto the
   posts and frame onto the glass. The game mesh's outline is now the bake source's own on the
   same board, thinned to 1.2 mm (`build_cockpits.thin_loop`), and every other window's corners
   have 5 steps, not 3 (3.4 mm at a 0.10 m corner, now 1.2). D's shell went from about 4,300 to
   5,045 triangles.

7. **Found while checking the first rebake, close up** (the owner then: "keep working until the bakes
   are clean, look closer than you have been"). Heron's frames were continuous but still ragged at
   a few corners. The game mesh had needle triangles there (a vertex lying on another triangle's
   edge), and a vertex normal is weighted by corner angle: a needle with a corner of nearly 180
   degrees outvotes every real face. 10 skin vertices on the Heron and 12 on the Pelican had
   normals 90 to 147 degrees off the surface; the bake cage is pushed out along those normals, so
   it folded through the skin and everything near baked from the wrong direction. Three changes:
   `cockpit_geo.triangulate` cuts many-sided faces for shape ("BEAUTY", not ear clipping, which
   fanned every face round a window out of one corner), turns the long edge of any needle left
   (exact: the needle's third vertex lies on that edge) and drops flaps and specks;
   `bake_cockpits.joined` pushes the cage along `cockpit_geo.true_normal` (faces by area, needles
   left out); and the build prints any vertex still wild. All six cockpits: none.

8. **The barcode along every frame.** With the needles gone the frames were whole but their edges
   still wavered, and in the texture every window's rim was a row of bars: frame, wall, frame,
   wall. The two sides of a crease (the skin and the wall of an opening) shared their vertices, so
   a cage vertex on a rim went out along something between the two normals and every ray near the
   rim leaned into the opening. `bake_cockpits.joined` now cuts the mesh and its cage apart along
   every sharp edge (the edges the game mesh is shaded by), so each face's cage stands straight
   above it. The 3 m inline cockpit was the first part baked so; beside the 2 m one from minutes
   earlier the difference was plain. This is the change that made the frames crisp.
9. **Specks.** A ray from the very edge of a face can pass the bake source by; the texel keeps the
   sheet's fill colour and shows as a dark speck (one on the Heron's narrowest post). 820 texels
   over the six cockpits, none on most sheets. `tools/fill_bake_holes.py` gives each the value of
   its nearest baked neighbour, in every map, staged and in the bake folder; it runs after the
   export step and reports any hole too big to fill.
10. **Small things seen on the way.** The cabin H had its side seam from the back face only (a seam
    stops at the first window): it now runs in from both faces. The inline cockpits' anti-glare
    panel began 0.40 m back along the windscreen and painted the posts between its panes dark: it
    now begins at the windscreen's foot. J's collider hull missed the top of its hump by 61 mm
    once the hump was meshed at its true height: the hull now takes the body's crest every 12.5 cm.

**What this taught, in one line each** (the long form is in the modelling workflow notes):
the game mesh's openings must be derived from the bake source's, never drawn twice; padding
belongs to the packer's gap, not to a number; an unwrap is measured, not trusted; a joining face
is measured against its circle.

## Bake coverage (2026-11-28): what no ray reached, shown in red

The owner, after the review above: "there's still some missing baked pieces it seems, can you make something
to show high contrast on areas that aren't included in the cage? kind of like how substance painter does it,
then use that to confirm there are no areas that are getting missed". Later the same day: "when you're
finished let me make the judgement call for the bake in blender don't assume something is wrong". So the
tool marks and counts; **whether a bake is good enough is his call, made in the scene**.

    bash tools/bake_coverage.sh              all 20 parts (6 cockpits, 14 modules), about 15 minutes, then the scene
    bash tools/bake_coverage.sh A H          these parts only
    python tools/coverage_report.py [A H]    the table; with letters, where each part's marks are

`blender/bake_coverage.py` has the method and the colours in full. In short it stages every group exactly as
the bake does (`bake_cockpits.stage`: the same game mesh, cage, sources, ray length) and asks Blender's own
baker what each texel's ray met, with no padding to cover a miss. Results: a map a sheet in
`blender/bake_<cockpits|modules>/coverage/<id>_<sheet>_coverage.png`, numbers in `<X>_coverage.json`, and the
scene `blender/Bake_coverage_v1.blend`: front row the game meshes wearing their maps, back row (9 m ahead) the
bake sources coloured by whether a ray can meet them.

| Colour on the game mesh | Meaning |
| --- | --- |
| bright red | a hole: no ray met anything, and the source is straight over or under the texel, or nowhere near |
| dark red | no ray met anything because the game face runs a hair past the end of its source (an edge hairline, the square corner of a kit box, the rim of a pane); the neighbour's value, which is what such a texel gets, is the right one |
| orange | the ray met a face from behind |
| yellow | the ray met something more than 15 mm under the game mesh, or above the cage |
| grey | met; the part's own albedo in grey |

**What the first run found, on parts every other check had passed.** Blender hides a missed ray: the texel is
dropped from its island and the padding paints it from its neighbours, so a count of fill-coloured texels saw
446 where 20 000 rays had missed. Four causes, all fixed in `blender/bake_cockpits.py` except the third:

1. **The cage under the skin it was sent to fetch.** A flat game facet 0.2 m wide on a 0.5 m nose lies 10 mm
   under its curved source, and 10 mm was the cage's whole reach: lens-shaped holes in the middle of facets
   (D, E, B, F worst). `fit_cage` measures every face and lifts the cage where the source stands higher
   (4 mm of room, 30 mm at most; the kit's boxes are left alone).
2. **Cut walls running past the end of their source.** A door's jamb or a window's reveal ends on an arc in
   the bake source and on chords in the game mesh, and a chord lies up to 8 mm deeper. The deepest strip of
   every wall, 2 to 4 texels wide, had nothing to bake from. `skirt` carries every open edge of a source on by
   15 mm in its own plane, for the bake only.
3. **A step in the Harrier's bake source.** Its canopy fairing was `sin(...)^0.55`, which starts and ends
   upright: a step 15 to 25 mm high at x = 0.75 and 4.05 that the game mesh's wider sections stepped over.
   19 171 rays met skin far from the game face: the smeared dark marks on its spine and nose. The fairing
   now eases in at both ends (`cockpit_specs.spec_b`; unchanged between x = 1.08 and 3.885, so windows, door
   and way out are as they were) and the new spec key `"stations"` puts sections of both meshes on the eases.
4. **Window walls taking the glass.** A ray sent at the wall of an opening starts 10 mm off it, inside the
   opening, and where the pane curves it met the back of the pane first: glass colour and a sideways normal
   in a band round the opening (141 007 rays on I, 1 % of its sheet; this is what made I's and J's frames
   "strange"). `groups_of` now bakes each body with no glass among its sources and each pane with the pane
   alone.

**Numbers after the rebake of all 20 parts** (417 million rays): 138 986 missed, 0.033 %, of which 1 414 are
called holes. Outside sheets: 72 hole rays in all (C 20, G 16, F 34, I 2); every other outside sheet has none.
The rest are inside, on the kits. Met from behind on outside sheets: between 0 and 5 214 rays a sheet (it was
up to 141 007).

**Marks that are expected and are not faults of the bake:**

- Large orange areas on inside sheets: the underside of a cushion lying on its frame and other faces of the
  kit that lie against each other. They are hidden in the part. (They also take texture room: a later saving.)
- Dark red dots at the corners of seat frames and consoles: the game box has square corners, its source round
  ones (`cockpit_kit.box`).
- Dark red hairlines along the edges of islands, most of all on the frames K and L, which are nearly all edge.
- On the back row, `gap` strips where a cut meets the inside of a wall: the same 2 to 8 mm as cause 2, seen
  from the source's side.

A new part family gets this run before its bake is called done (`Done means`, below).

## Paint

**The owner's words, typed to this session, 2026-11-27:** "don't forget stealth grey for all of
the parts", then: "for some of them the colors might be very close, don't worry about making extra
materials for those. if i recall right they should all be compatible with the C130 scheme, the
white, the stealth grey and another im not remembering (if not 2)".

No list with those names was on disk (searched: this mod, the other KSA mods, saved notes). So the
set he remembers is his intent, and it is not the six cockpit palettes of `24_paint_schemes.md`.
What was done, this session's choices, **unreviewed**:

- `stealth`, `c130` and `white` added to `tools/paint_schemes.py` and `tools/wing_skin.py` (linear):
  stealth grey 0.098, 0.105, 0.112 (FS 36170) with 0.150, 0.158, 0.165 under; C-130 grey 0.178,
  0.191, 0.208 all over (FS 36173); white 0.80, 0.80, 0.78 with 0.62, 0.63, 0.63 under. No stripe
  in any of the three.
- **Superseded by his ruling later that day** ("the source color should be the original cockpit
  color variations you made"): the scheme set IS the six cockpit palettes, and the paragraph above
  that says otherwise was this session's misreading. The three schemes here were inventions and were
  removed 2026-11-28 (tables, sheets, pictures). Cockpits and modules are repainted in the six; see "His ruling" in
  `24_paint_schemes.md`. Picture: `blender/Paint_schemes_compare_v3.png`.
- Every family repainted in the three, into `blender/paint_schemes/` only: gear fairings and engines
  by `tools/paint_schemes.py` (read back from the sheet), the wing by `tools/wing_skin.py --all --out
  blender/paint_schemes/wing`, cockpits and modules by `tools/paint_cockpits.py` (from their id maps).
- "Very close, no extra material": `tools/paint_cockpits.py` writes a scheme's sheet only if its
  painted texels differ from every sheet already kept for that part by 6 of 255 or more on average;
  otherwise it writes nothing and `blender/paint_schemes/cockpits_report.json` says which sheet serves.
- The gear itself keeps the mod's baked gear sheet in every scheme (metal, primer, rubber).
- A tank's straps, fillers and hinges are the palette's bare metal and stay so in every scheme. On stealth grey
  the straps read as bright rings (`blender/Modules_overview_stealth_v1.png`); whether a scheme should paint them is open.

**The id maps.** Every sheet of a cockpit or module is baked with `_paint.png` and `_shade.png`
beside its albedo (in `blender/bake_cockpits/`, `blender/bake_modules/`; not sent to the game).
Entry i of `cockpit_specs.PALETTE`, in its order, is the flat colour R = 8(i+1), G = 97(i+1) mod 256,
B = 181(i+1) mod 256: paint (8, 97, 181), paint2, the belly tone (16, 194, 106), stripe (40, 229,
137); `paint_ids.json` in the bake folder lists them all. The paint map is baked at the sheet's own
size and never scaled, so a border is never a mixed colour. Shade 0.5 means exactly the entry's
colour: albedo = entry colour x 2 x shade.

**The modules' own paint** (the default, in the cockpits' family): a 2 m module wears D's colours
and a 3 m one E's, the belly tone below the same angle round the section as that cockpit (123.75 and
101.25 degrees from the top; 112.5 at 1 m, A's). Every half of a diameter carries the same stripe
0.10 m in from each end, a sixtieth of the diameter wide (33 mm at 2 m, 50 mm at 3 m; it was three
times that until the owner, 2026-11-27: "the orange and yellow stripes for most of them other than
cockpits are too thick, lets make them about 1/3"), so an upper half over a lower one closes a ring
(asked for in session b9's review of K to P; the inline halves carry it on their sides only, the
canopy being over the top).

## Choices that were NOT the owner's

Made by session b9 where this session would otherwise have waited for the owner, each shown to the
owner in the numbered list as that session's choice:

- **Gear:** the changed, wide-stance twist gear (trials H2, H4), since he said "looks good to me" to
  it. H2A and H4A (the gear unchanged) stay in the scene as trials.
- **`src/` is not touched.** The gear for the gear halves is a static mesh: the twist gear from the
  generator's game-level dump as it stands, with the lean, the longer lower leg and the turned axle
  applied in the Blender builder, the changed pieces unwrapped there.
- **Lengths:** 2.5 m (2 m body) and 3.3 m (3 m body), this session's.
- **Crew counts** as on the trial sheet: a 2 m crew half holds one kitten lying down.
- **F1, F2, F3:** go, as drawn.
- **Paint:** this session's, in the cockpits' family. **Unreviewed by the owner.**
- **No commits.**

Conditions that stand: anything long runs in a background Blender, not the owner's window; no
picture is opened while a game runs; no KSA launch for this work; the gear review file
(`parts/asm2_recovered_2026-11-21.blend`) and the owner's four objects in `Cockpits_review.blend`
are not touched.

## Two additions from the owner (2026-11-27, relayed after he read the list)

His words: (a) "also make sure the doors are big enough for the kittens to get out", (b) "for the
paint schemes, all parts will need paint schemes including gear fairings, wings and engines."

**(a) Doors.** A requirement on every crewed part, old and new. session b9's reading: on the ground
and in orbit alike, so a door that opens onto the frame's beam or into a gear door does not count.
What is to be done:

- The kitten's size from the game's own model if it can be read, not from the chair.
- **An egress test**, in the style of the fold test: a kitten-sized solid moved from each seat to
  the outside through the open door, triangle against triangle with the fixed pieces, the open
  mover, the frame and the gear doors of the half below. 0 touches, a stated margin, and a control
  that must fail (a kitten a little too big, or the door a little too small).
- On H (1 m cabin), M and N (crew halves), F, I, J (inline cockpits), and the finished cockpits
  A to E and G. **A finished cockpit that fails is reported with the size needed before it is
  changed.** The new parts' doors are simply sized to pass.

**(b) Paint.** session b9's reading, and its job: one scheme set across every part family, drawn as
trial sheets for the owner. What this build owes it:

- **Paint as a separable layer.** Beside albedo, normal and ORM, one more map a sheet that says
  which palette entry each texel wears (paint, paint2, stripe, dark, radome, frame, bare ...) as
  flat id colours with no shading, and the grime and wear as a grey map of its own. A scheme is
  then a recolour of the id map times the shading: no rebuild, no new bake. The same for A to E
  and G when their turn comes (one more emission pass on the existing uv file).
- **A scheme function for every module with the cockpits' regions at its diameter** (band
  stations, the belly tone above a given angle round the section, the dark panel), so a 2 m module
  continues C's or D's lines and a 3 m one E's. Current palettes as the default.
- Not waited on: built with the defaults, recoloured afterwards from the id maps.

## Done means (for every part)

- Sheets 2048 at most. Outside texel density 243 to 458 px per metre (the cockpits' band).
- UV sheets 65 to 80 % used, no overlap, no black texels.
- Bake supersampled, on the processor: normal, AO, colour, roughness, metal.
- The check script passes (`tools/check_cockpits.py`, run on the modules' stage).
- 0 loose seam ends. Every mover turned open: 0 triangles cutting a fixed piece away from the hinge.
- 0 interior kit points through a wall. Sightlines where a window is for looking through.
- For the gear: every step of its movement against bay and doors, 0 touches, with a control that fails.
- **For a module: a fit test of every half in its frame** (0 touches, the gap measured).
- **The egress test** for every seat of a crewed part, and **the paint id and shading maps** on every sheet (the two additions above).
- **The coverage run** (`tools/bake_coverage.sh`, "Bake coverage" above): every bright red, orange and yellow mark on an outside
  sheet looked at and either fixed or named. The owner then judges the bake in the scene it writes.
- **The cockpits' detail language on the outside** (panel seams, fastener rows, paint lines, frames
  round windows and doors), so a module is not plainer than the nose it sits behind.

## Letters, files, ids

The pipeline keys everything on one letter a part. The six cockpits are A B C D E G. The modules:

| Letter | Part | Trial it comes from | Body | Long |
| --- | --- | --- | --- | --- |
| K | frame, 2 m | H2's frame | 2 m | 2.5 m |
| L | frame, 3 m | H4's frame | 3 m | 3.3 m |
| M | crew half, 2 m | H2's crew half | 2 m | fits K |
| N | crew half, 3 m | H4's crew half | 3 m | fits L |
| O | fuel half, 2 m, upper bay | H2's fuel half | 2 m | fits K |
| P | fuel half, 3 m, upper bay | H4's fuel half | 3 m | fits L |
| S | fuel half, 2 m, lower bay | the same, turned over and repainted | 2 m | fits K |
| T | fuel half, 3 m, lower bay | the same | 3 m | fits L |
| Q | gear half, 2 m | H2's gear half | 2 m | fits K |
| R | gear half, 3 m | H4's gear half | 3 m | fits L |
| H | crew cabin, 1 m | H1 | 1 m | 2.4 m |
| F | inline cockpit, 1 m | F3 | 1 m | 3.06 m |
| I | inline cockpit, 2 m top half | F1 | 2 m | fits K |
| J | inline cockpit, 3 m top half | F2 | 3 m | fits L |

**A module is built in files of its own**, so that no run touches the finished cockpits or another
module: the environment variable `PROCAERO_SET` (read by `blender/cockpit_set.py`, which every
pipeline script imports) names the set.

| `PROCAERO_SET` | Letters | Files | Bake folder | Stage | Ids |
| --- | --- | --- | --- | --- | --- |
| unset | A B C D E G | `Cockpits_design.blend`, `_game_uv`, `_game_baked` | `bake_cockpits/` | `out/cockpits/`, `cockpits.json` | `ProcAeroParts_Cockpit_<X>` |
| one module letter | that one | `Module_<X>_design.blend`, `_game_uv`, `_game_baked` | `bake_modules/` | `out/modules/`, `module_<X>.json`, merged into `modules.json` | `ProcAeroParts_Module_<X>` |
| `modules` | all built | (none: for the part files, the checks and the overview) | | `out/modules/`, `modules.json` | |

    bash tools/build_modules.sh K L        # each letter through build, unwrap, bake, assemble, export; then part files and checks

Nothing of the modules is installed into the game: their part files are untested there (no KSA
launch for this work), and a part file the game cannot read can stop it loading.

## Design, part by part

Specs: `blender/module_specs.py` (everything but the gear halves), `blender/module_gear.py`.

### How a frame and its halves go together

A frame is as long as its body's modules (2.5 m at 2 m, 3.3 m at 3 m): a ring 0.14 m long and
0.10 m deep at each end, a beam 0.10 m square along each side where the level split meets the
skin, a spreader across each ring. A half fills one side between the rings. Its skin is the body's
own; it stops 4 mm short of each ring and of the beams; its flat face is 54 mm from the body's
axis. **A half's own x = 0 is its back end, 0.144 m from the frame's back face, on the body's
axis: a half placed in a frame is moved 0.144 m along x and nothing else** (`HALF_X0`).

Connectors (a connector points along its own +X): a frame has `_stack_back`, `_stack_front`,
`_bay_upper` (pointing up, 54 mm over the axis at mid length) and `_bay_lower`; a half has `_bay`
on its flat at mid length. **How the game turns a part about a connector's axis when two mate has
not been tried**: a half could come in back to front. That is one of the things to look at in the game.

### Frames K, L

Not a loft: a solid of its own (`frame_solid`), each ring, beam and spreader a shut piece butted
against the next with the hidden end left open, so that no two faces lie in the same place (joined
by booleans the beams' and rings' outer faces are one cylinder, which is what booleans cut slivers
from). The rings' end faces and bores are tagged in eight arcs: as one face each they unwrapped as
whole rings two metres across with nothing in the middle and the sheet was a third used.

### Crew halves M, N

An upper half: cabin, floor 84 mm over the axis, windows each side, a door on the left at the
front (see "The way out" for its hinge). M: one kitten lying down, head aft (the cabin is 0.87 m
high inside at its middle: a kitten sits 1.09 m). N: six seated, three rows of two. The lying seat
is the same cushions laid back (`cockpit_kit.py`, `"lying"`): its seat entry in the json has
forward pointing up and up pointing aft, read from the seat's own turn. Interior style `"cabin"`:
the seats, two lockers and a bottle at the back wall. **Whether the game seats a kitten on a seat
whose up is not up has not been tried.**

### Fuel halves O, P (upper) and S, T (lower)

A shut half, nothing inside to see. Two a diameter since the review: turned over, an upper half
would carry the upper paint under the body and its filler underneath. Outside: seams at two
stations and along the body, an access panel each side, the stripe, and a tank's own fittings as
baked relief with palette entries of their own (`"straps"`, `"fittings"` in the spec, laid by
`build_cockpits.lay_outside`): two holding straps in bare metal with a fastener row each edge, a
filler cap in the stripe colour with eight bolts high on the half, a vent beside it, a drain low
on it. The tank the game is given is a cylinder of the half's inner volume, written as the stock
tanks are (`<Tank><CylindricalTank>`, connector capability `BulkFluid`); 2 m: see `"tank"` in
`modules.json`.

### Gear halves Q, R (`blender/module_gear.py`)

Everything about the gear's size, lean, leg and doors is the trial's (`crew_cabins.py`, H2 and
H4, kept with its tests in `blender/out/crew_cabins_gear.json`); `module_gear.py` finds nothing
new and stops if those answers are missing or were made for other numbers.

- **The half** is the builder's: the body's lower half, a bay in it under a deck (`"cabin"` with a
  `"ceiling"`), and an opening each side that no piece is cut from (`"openings"`): a prism along the
  opening's own outward direction through the trial's twelve-edge cut.
- **The leaves** (three a gear: two over the wheel, one over the leg's slot) are pieces the part
  brings itself (`"extras"`). Each is a shut slab 20 mm thick with the trial's frame, ribs, straps
  and knuckles on it. The trial was only ever seen in Blender, which draws both sides of a face; the
  game draws one. So every island is made to face the way it is looked at: a shut one out of
  itself, an open one away from the middle of the leaf's thickness.
- **The gear** is the mod's game-level twist gear, read from
  `src/ProcAeroParts.Ksa/Meshes/ProcAeroParts_twist.glb` by `blender/extract_gear_game.py`
  (reads only) into `blender/out/asm_twist_game.npz`: 22 pieces, 11,336 triangles a leg, on the
  mod's baked gear sheet. Nothing of it is baked again: its pieces go into the part with their own
  texture coordinates and name `ProcAeroParts_asm_twist_Material`, which the mod's assets file
  already defines (`tools/check_cockpits.py` looks there for it). The trial's three changes are
  made in Blender: the lean and the scale are a placement, the turned axle a placement of the
  wheel's five pieces, and the longer leg moves the points of the leg's tube below the brace's
  collar, so the sheet is drawn out over that stretch of plain tube. **`src/` is not written.**
- **What the game is given.** A KSA mesh holds no animation, and the code that would turn these
  pieces is not written. The part is written standing: gear down, leaves shut about their hinges
  (as every mover is written). In the game it will therefore show its legs coming through shut
  doors until that code exists. For that code, the json holds every leaf's hinge line and angle
  (`"movers"`, left-handed about a to b like the cockpits') and `module_<X>_gear_poses.json`
  holds, for every gear piece, a 4x4 for each of 51 steps from down to folded, taking the piece as
  written to its place at that step.
- The collider's hull takes in the wheels (`"collider_points"`), so the part rests on them.
- The bay's inside sheet is asked for 240 px per metre, not a cabin's 420 (`"inside_px"`).

Numbers (trial's, unchanged): Q scale 0.802, lean 21 degrees, wheels 0.62 m, 2.01 m apart, belly
0.80 m up; R scale 1.309, lean 20 degrees, wheels 1.01 m, 3.02 m apart, belly 1.20 m up.

### Crew cabin H, inline cockpits F, I, J

H: a whole 1 m cylinder 2.4 m long, two kittens lying one behind the other, a window each side at
both ends and the middle, the hatch over the top. F, I, J: the trial's Su-7 kind of canopy as the
builder's kinds of window. Every edge of its panes is a plane seen edge-on from the side or from
above: the canopy is one side-view window cut through both sides, the windscreen's centre panel is
drawn from above, its quarter panels are side-view windows that begin outside the centre panel's
posts (`"from"`). Two things in the builder had to learn that a prism can begin off the centre
line: the window spacing check, and the frame strips, which followed a quarter panel's outline on
up the hump to its crest.

## What the pipeline learned (for the next part family)

Spec keys added to `blender/build_cockpits.py` (its header lists them): `solid`, `both_ends`,
`trim`, `cabin: None`, `ceiling`, `bay`, `round`, `connectors`, `openings`, `extras`,
`export_extra`, `collider_points`, `straps`, `fittings`, `inside_px`, `mass_add`, `tank`,
`wants_pilot`, `wants_mover`, a seat's `lying`. The cockpits build and check as before.

- `uv_cockpits.py`: a part with no cabin has no inside sheet; a sheet is halved while the smaller
  one still gives the density wanted (modules: 245 px per metre outside); a part's own pieces are
  unwrapped by projection (a knuckle with no seam flattens to a line by angle).
- `bake_cockpits.py`: the paint and shade passes; each of a part's own movers baked alone; a piece
  on a material of the mod's own is dressed from the mod's textures for pictures.
- `export_cockpits.py`, `tools/gen_cockpit_xml.py`, `tools/check_cockpits.py`: several connectors,
  parts with no cabin or crew, tanks, several movers (`"movers"`), pieces with `"material"`.

## Files

| What | Where |
| --- | --- |
| Specs | `blender/module_specs.py`, `blender/module_gear.py`, `blender/cockpit_set.py` |
| Build | `tools/build_modules.sh <letters>` (each through `tools/build_cockpits.sh` with `PROCAERO_SET`) |
| Tests | `blender/egress_test.py`, `blender/module_fit_test.py`, `tools/check_cockpits.py` |
| Pictures | `blender/module_overview.py`, `tools/module_overview_sheet.py` |
| Paint | `tools/paint_cockpits.py`; schemes in `tools/paint_schemes.py` |
| Gear data | `blender/extract_gear_game.py`, `blender/extract_gear_poses.py` |
| Staged parts | `blender/out/modules/` (`modules.json`, `Meshes/`, `Textures/`, the two part files, `egress.json`, `fit.json`) |
