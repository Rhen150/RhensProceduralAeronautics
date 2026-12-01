# Cockpits: six crewed noses with interiors

Owner, 2026-11-25: "create cockpits with interiors for the procedural aerodynamics mod ... all for
pilots and operators. make 5 unique versions at different sizes from 1 pilot to the largest at 6
operators. 3 of the 5 should be high speed aerodynamic and the other 2 should be more utility
focussed. focus on making the blender model in a prepared state for KSA, you don't need to focus too
heavily on functional interiors but a basic interior is desireable. don't use KSA unless the
autolander agent is done working." Then: "execute this plan except with no review, you are fully
autonomous on this task ... goal is finished when you have 5 baked game ready assets, KSA
integration is optional but ideal."

State, 2026-11-26: all five are built, unwrapped, baked and exported, pass the offline checks, and
**load and draw correctly in KSA** (one launch, below). They are in the game as a content mod of
their own, "ProcAeroPartsCockpits", and **not in the main mod**: its `src/` held the autolander
session's uncommitted work, and that session asked for it to be left as it was.

| | Name | Kind | Crew | Base | Long | Mover | Game triangles | Sheets (2048) | px per m, outside |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | CK-1 Kestrel | high speed | 1 pilot | 1 m | 4.4 m | canopy, hinged at the top of its rear edge | 5,400 | outside, inside | 457 |
| B | CK-2 Harrier | high speed | 1 pilot, 1 operator | 1 m | 5.6 m | one long canopy | 6,900 | outside, inside | 406 |
| C | CK-4 Albatross | high speed | 2 pilots, 2 operators | 2 m | 6.0 m | crew hatch, left | 8,200 | outside, inside, kit | 299 |
| D | CU-3 Heron | utility | 2 pilots, 1 operator | 2 m | 3.5 m | crew door, left | 9,900 | outside, inside | 336 |
| E | CU-6 Pelican | utility | 2 pilots, 4 operators | 3 m | 5.2 m | roof escape hatch | 11,000 | outside, inside, kit | 243 |
| G | CV-1 Kite | utility, jump jet | 1 pilot | 1 m | 3.6 m | canopy, hinged along its right rail | 6,200 | outside, inside | 458 |

Every seat is a pilot's or an operator's: an operator has a station (a second panel in B, a console
with screens and a keyboard in C, D and E). There are no passenger seats.

Against the stock game (measured from its files, `Content/Core/Meshes`): the Mk1 capsule is 9,800
triangles outside and 55,000 inside with its hatches, before props. These are at the top of the
stock range outside and far under it inside, which is what "a basic interior" asked for.

Overview picture: `blender/Cockpits_overview_v8.png` (2026-11-27: six cockpits, the landing windows in
D and E, the thinner window frames, a column with every canopy, hatch and door turned open, and
seams that end on what they stop at; v7 is the same before the seam ends were fixed; v6
is five cockpits before all that, v5 before the seam fix, v4 the trapezoid rows he turned down),
drawn from the exported files, not from the design file. `blender/Cockpits_review.blend` is the owner's open Blender session with the five baked
cockpits appended (collection "Cockpits (baked game meshes, 2026-11-26)", the bake sources there but
left out of the view layer). The pipeline never writes that file.

## The pipeline

    cd KSA_Modding/ProcAeroParts
    bash tools/build_cockpits.sh                    # everything below, about 25 minutes, no graphics card
    bash tools/build_cockpits.sh --from export      # or from a later step: build, uv, bake, assemble, export
    python tools/check_cockpits.py                  # the export checked without the game
    blender -b --factory-startup --python blender/cockpit_overview.py && python tools/cockpit_overview_sheet.py

| Step | Script | Reads | Writes |
| --- | --- | --- | --- |
| build | `blender/build_cockpits.py` (+ `cockpit_geo.py`, `cockpit_specs.py`, `cockpit_kit.py`) | the specs | `blender/Cockpits_design.blend`: bake sources and game meshes |
| uv | `blender/uv_cockpits.py` (no `--factory-startup`: UVPackmaster) | the design file | `blender/Cockpits_game_uv.blend`, `blender/bake_cockpits/<X>_<sheet>_uv.png` |
| bake | `blender/bake_cockpits.py -- <X>` (five at once, six threads each) | the uv file | `blender/bake_cockpits/ProcAeroParts_Cockpit_<X>_<sheet>_{albedo,normal,orm,emissive}.png` |
| assemble | `blender/bake_cockpits.py -- --assemble` | the uv file, the maps | `blender/Cockpits_game_baked.blend`: the game meshes wearing their maps |
| export | `blender/export_cockpits.py`, `tools/gen_cockpit_xml.py` | the baked file | `blender/out/cockpits/`: glb, textures, `cockpits.json`, the two part files |

`tools/check_cockpits.py` lists what it checks at its top. `blender/cockpit_preview.py` renders the
design or baked file from named views (outside, cut away, from a seat) for looking at work in
progress.

In the game they are a mod of their own, with no code:

    bash tools/deploy_cockpits_ksa.sh               # installs blender/out/cockpits/ as "ProcAeroPartsCockpits" and enables it
    bash tools/deploy_cockpits_ksa.sh --remove      # takes it out again, with its line in the manifest and its test craft

Moving them into the main mod is two more commands and has **not** been done. Run `--remove` first:
the same part ids must not be declared by two mods.

    blender -b blender/Cockpits_game_baked.blend --python blender/export_cockpits.py -- --install
    python tools/gen_cockpit_xml.py --install       # copies the part files and adds them to mod.toml

## In the game (2026-11-26, KSA 2026.11.16, one launch)

    python tools/make_cockpit_testcraft.py          # CockpitTest_A to _E: the gear test craft with one cockpit on it
    bash tools/deploy_cockpits_ksa.sh
    bash tools/scenario_ksa.sh batch CockpitTest_A:look CockpitTest_B:look CockpitTest_C:look CockpitTest_D:look CockpitTest_E:look --no-deploy

`--no-deploy`: the main mod is used as it stands installed, not rebuilt. Each craft passed (twelve
pictures each, `Documents/My Games/Kitten Space Agency/exports/screenshots/ksa_20261126_0245*` to
`0248*`), the game's log has no error from the parts, and four pictures of each are on
`blender/Cockpits_in_KSA_v1.png`. What they show:

- every part loads, and its pieces sit together, level, canopy up, nose forward;
- the baked colour, panel seams, fastener rows and paint lines are where they belong, so the UVs
  and the textures' way up are right; no face is see-through, so the meshes face the right way;
- the glass draws as dark glass and the cabin shows through it: seats, belts, panels (D and E);
- the craft stands on its gear without the cockpit's hull collider upsetting it.

Those pictures are of the first export. The same day the windscreens of C, D and E were redrawn
as rows of trapezoid panes, the hatches were cleared of panel lines and C's nose tip was mended
(see the faults below); the new export was installed over the old with `deploy_cockpits_ksa.sh`
and passed `tools/check_cockpits.py`, but has not been photographed in the game. Later that day C, D
and E were given the window patterns the owner picked (next section) and installed the same way: also
checked, also not yet photographed in the game.

What they do not show. The scenario's camera is the jets' (GearScenario.cs, `Looks`: half a craft
radius away, which on these small craft is a close-up), and that file was not to be changed: there is
no picture of a whole cockpit, and none from a seat. A test craft with no gear pod is failed by the
scenario at once ("no gear parts on the craft"), which is why the test craft carry gear.

## 2026-11-27, inline cockpits: a 1 m one, and the 2 m and 3 m ones as top halves

Relayed from the owner by another session: "can you make a 1m cockpit? also for the 2m and 3m
cockpit can you make it only the top half of the cylidner to work with the other modular bays im
working on (the one that can fit either a gear, fuel or crew into 2m and 3m sections)? also for
this message i'm specifically only refering to the cylinder pieces not any of the forward cockpits."
Read as the inline Su-7 cockpits F1 and F2 (`blender/inline_cockpit.py`); A to E and G untouched.
Still trials: plain bodies with the glazing drawn on. Picture `blender/InlineCockpit_v2.png`; in
the scene at y = 26, x = 18, 26, 34.

| Code | What | Long | Canopy drawn at (length, height and width) | Canopy over the body | Does a pilot sit up |
| --- | --- | --- | --- | --- | --- |
| F1 | 2 m, top half only | 2.5 m with its frame | 0.73, 0.84 | 0.35 m | yes, 0.05 m to spare |
| F2 | 3 m, top half only | 3.3 m with its frame | 1.00, 1.15 | 0.48 m | yes, 0.68 m to spare |
| F3 | 1 m, a whole body, new | 3.06 m | 0.90, 0.90 | 0.38 m | yes, 0.02 m to spare |

Assumed, since he did not say:

- **The frame is the crew cabins' frame** (`crew_cabins.frame`: a ring at each end, a beam each
  side, split level), which is the only modular bay this session knows of. So a top half is as long
  as that frame's halves (the 2 m cabin 2.5 m, the 3 m one 3.3 m), stops at the beam, and has no
  joining faces: the frame has them. If his bays are another length, it is one number (`HALVES`).
- **The canopy is shortened to fit between the rings** (to 0.73 of its length on the 2 m), and
  made no bigger across than 1.15 times that. The 2 m one is therefore smaller than the full
  cylinder's was.
- **The 1 m one is a whole cylinder**, as he asked nothing else of it and his bays are 2 m and 3 m.
  Its canopy is at 0.9: the largest whose hump is not wider than the body.

Whether a pilot sits up is `inline_cockpit.pilot_fit`: the seat on the half's own deck (floor
0.07 m over the split), the head under the hump, by cockpit A's own measure (the canopy's inside
0.35 m over the seat point near the middle, 0.10 m at the headrest's corners). **At 2 m the top
half alone has 0.88 m of room and a seated kitten needs 1.09 m: it is the canopy's hump that makes
it fit**, with 5 cm to spare. So a 2 m top half cockpit works; a 2 m top half crew cabin without
a hump does not (H2 above).

## 2026-11-27, later: seams that meet what they stop at; the cabin picks and a larger gear

**Seam ends.** The owner: "some of the seems appear to end abruptly instead of cleanly meeting the
panels that they're not suppsoed to cross over." Four causes, all in `build_cockpits.lay_outside`,
all fixed and re-baked (overview v8):

- A seam stopped 30 mm short of a hatch or panel on purpose (`MOVER_CLEAR`). It now ends ON the
  outline it stops at, in that outline's own seam: a T, not a gap. `lay` finds the exact place
  between the last sample that stays and the first that does not.
- `cockpit_geo.resample` steps along a run and drops what is left after the last whole step, so
  every open seam lost up to 2 cm at its end, whatever it was running up to (a ring, a panel). The
  run's own last point is put back (`loops.whole`).
- A canopy's outline, drawn in the side view, was traced from the left and from the right and each
  trace stopped at its last 12 mm sample: a gap of 3 to 10 cm across the top of every canopy's seam
  and frame (A, B, G). Each trace is now followed to the last point still on the skin, the crest
  (`last_on`), so the two meet.
- Strakes were given end stations that were on nothing (A's belly line stopped 8 cm before the
  radome ring, D's side line ran 4 cm past a ring, E's top line stopped 12 cm before the hatch).
  Every strake now ends on a ring or runs into the first window it meets; it passes under a hatch
  or a panel and goes on, but does not go on past glass. (And a belly strake was being laid twice:
  its angle, in degrees, was taken modulo pi.)

The build now counts loose ends: every end of an open seam must lie within 22 mm of another seam, of
a pane's edge, or of the joining face. Before: A 5, B 4, G 4 (C, D, E none by that measure, though
their ends were up to 2 cm short). Now 0 on all six; the line is in `blender/bake_cockpits/build.log`.

**Crew cabins: the owner's picks.** "h2 h1 and h4 look good as concepts to me. the landing gear
should be larger though taking as much space as possible while being physically realistic (no
coliding or anything)." So: 1 m in one piece, 2 m and 3 m split level (upper and lower half). H3 and
H5 (split upright) are dropped from `crew_cabins.py`. He picked H2 knowing a kitten cannot sit up in
its crew half (one, lying down); that was on the sheet.

**The gear half** is now a real hollow bay, not a solid with doors drawn on: a wall, a deck, end
walls, an opening with two doors hinged along its edges, and one leg on the centre line with two
wheels that folds forward into the bay about a pin across it. Picture `blender/CrewCabins_v2.png`
(the fourth column is the gear half alone from below, doors open, gear folded away; the cross
section shows the folded wheels to scale). `crew_cabins.gear_fit` takes the largest wheels that
stand in the bay with 30 mm of room all round; `gear_test` then turns the gear from down to folded
in 2 degree steps and tries its triangles against the bay, the mounts and the open doors, and when
folded against the shut doors. A control (the same gear with wheels 120 mm bigger across) must
fail, and does (132 and 184 touches).

| | Wheels | Tyre | Leg | Belly over the ground | Doors | Test |
| --- | --- | --- | --- | --- | --- | --- |
| H2, 2 m | two, 0.77 m across (were 0.52) | 0.23 m wide | 1.11 m | 1.0 m | two, 1.65 x 0.38 m | 46 positions, 0 touches |
| H4, 3 m | two, 1.24 m across (were 0.72) | 0.37 m wide | 1.64 m | 1.5 m | two, 2.45 x 0.56 m | 46 positions, 0 touches |

What limits the wheels is the bay's height between deck and doors (0.86 m and 1.36 m at the
middle); the bay's length would let the legs be 0.4 m and 0.2 m longer. Chosen without him: one leg
with two wheels (not a bogie, not a leg each side), folding forward, the belly half a diameter over
the ground, no drag brace or door links drawn. These are still trials: nothing unwrapped or baked,
and the mod's own procedural gear (`docs/parts/14_gear_assemblies.md`) is not used in them.

**Then a leg each side.** The owner, on seeing that: "for H2 and H4 can you give them double gear
instead of inline gear?" Read as: two legs, one each side, in place of the one on the centre line
(that reading is mine; the other would be two wheels side by side, which the first gear already
had). `crew_cabins.py` now builds that and only that (the one-leg version is in the table above and
in `blender/CrewCabins_v2.png`): a leg each side with one wheel outboard of it, the wheels' middles
half the body's diameter apart (`TRACK`), each under an opening of its own with a keel between the
two, one door an opening hinged along its outer edge. Both legs fold forward. Picture
`blender/CrewCabins_v3.png`.

| | Wheels | Apart | Tyre | Leg | Belly over the ground | Doors | Test |
| --- | --- | --- | --- | --- | --- | --- | --- |
| H2, 2 m | two, 0.62 m across | 1.0 m | 0.19 m wide | 1.26 m | 1.0 m | two, 1.71 x 0.47 m | 46 positions, 0 touches |
| H4, 3 m | two, 0.99 m across | 1.5 m | 0.30 m wide | 1.89 m | 1.5 m | two, 2.54 x 0.66 m | 46 positions, 0 touches |

The wheels are smaller than the one leg's (0.77 and 1.24 m) because the bay is lower away from the
middle: a wider stance costs wheel size, and half a diameter apart is the number chosen without
him. H4's came out 10 mm smaller in radius than the fit said, because the turning test found a
touch at the first size. The control fails as it must (92 and 56 touches with wheels 120 mm bigger).

**Then the mod's own twist gear.** With the gear review file open
(`blender/parts/asm2_recovered_2026-11-21.blend`, opened for him in a second Blender window), the
owner: "can you use asm_twist bake: fixed (outside) style landing gear for the 2x landing gear on
the 2m and 3m landing gear?" That object is the baked fixed shell of the pod the twist gear lives
in. Read as: use that gear for the two legs (the reading is mine). The pod itself cannot go into a
cylinder: its doors hinge 13 cm under its top and swing out sideways, so it has to hang clear under
whatever carries it, and a gear half would then be an empty shell with two pods under it. So the
half's own bay stands in for the pod, and the gear inside it is the mod's, whole and unchanged:

- `blender/extract_gear_poses.py` (new; reads the review file, writes nothing into it) writes one
  animated gear out as numbers: each piece's triangles and its place at every step from down to
  folded (`blender/out/asm_twist_poses.npz`: 22 pieces, 44,642 triangles, 51 distinct steps).
- `crew_cabins.gear_fit` stands two of it in the bay, a left one and its mirror image with the
  wheels outboard, and scales them together to the largest size at which the folded gear is 30 mm
  inside the bay's wall all round. What comes out through the wall on the way down gives each
  opening (50 mm larger all round); two doors an opening.
- `gear_test` takes the gear through every step of its own animation and tries its moving pieces,
  triangle against triangle, against the bay, the mounts and the open doors, and folded against
  the shut doors. The control (the gear 8 % bigger) must fail and does (3,349 and 2,302 touches).

Picture `blender/CrewCabins_v4.png`.

| | Scale | Wheels | Apart | Belly over the ground | Open doors over the ground | Doors (two an opening) | Test |
| --- | --- | --- | --- | --- | --- | --- | --- |
| H2, 2 m | 0.905 | two, 0.70 m across, 0.27 wide | 1.33 m | 0.51 m | 0.23 m | 1.50 m long, 0.36 and 0.54 m wide | 51 steps, 0 touches |
| H4, 3 m | 1.484 | two, 1.15 m across, 0.44 wide | 2.06 m | 0.90 m | 0.41 m | 2.40 m long, 0.57 and 0.86 m wide | 51 steps, 0 touches |

The wheel turns a quarter turn as the leg swings aft and lies flat under the deck, which is why
this gear gives larger wheels and a wider stance than the plain legs did (0.62 and 0.99 m, 1.0 and
1.5 m apart). What it costs: the leg is the twist gear's own, which is short, so the belly stands
only half a metre and 0.9 m off the ground; and the wheel comes out through the side of the belly,
so each opening runs from 16 degrees to about 70 degrees round from the keel. Not done, and it
would be needed before this is a part: the gear's fixed pieces hang from plain plates (`mounts`),
the doors have no links, the mirror-image gear is a mirrored mesh and not a second build of the
generator, and nothing is unwrapped or baked. The generator can also make this gear at any size
with a longer leg (`src/ProcAeroParts/Geometry/Parts`); here it is only scaled.

**Then the gear optimized.** The owner set it as a goal: "keep working on the gear until it is
optimized, it needs a wider footprint with the gear being as large as it can be within that space.
it also needs a decent ground clearance." Picture `blender/CrewCabins_v5.png` (its first two columns
are new: the cabin standing on its gear, and the stance from straight ahead).

The gear as it was could not give that. Scaled whole, its leg is short for its wheel: whatever its
size, the belly stood half a metre up on the 2 m body, and the stance was the bay's own width. Four
things were set free, and `crew_cabins.gear_fit` now settles them in this order:

1. **Lean.** Each gear leans outward, its foot further out than its head, which is how
   fuselage-mounted main gear gets a stance wider than its bay. The lean is the least whole number
   of degrees at which the wheels' middles stand as far apart as the body is wide (`TRACK_WISH`),
   30 at most. The least, because every degree costs size: the folded wheel no longer lies level.
2. **Upright wheels.** On a leaning leg the wheel would lean too, so the axle and wheel are turned
   back by the same angle about the leg's foot (`twist(upright)`): the wheel stands upright on an
   axle that meets the leg at an angle. Folded, that tips the flat wheel a little; it costs under 1 %.
3. **Size.** At that lean, the largest scale at which the folded gear is 30 mm inside the bay's wall
   all round, under the deck at every step and clear of the other gear; then as far out and as low
   as it still fits.
4. **Leg.** Made longer (`twist(longer)`) until the belly is 0.4 of the body's diameter over the
   ground (`CLEAR_WISH`), or until the folded leg takes the bay's whole length.

Making the leg longer is the one change to the mod's gear, and it is made on the extracted numbers,
not in the generator: everything that works the leg (bearing, twisting gears, brace collar,
actuator) is at its head, so the tube is drawn out below the collar and the axle and wheel go down
with its foot at every step. The wheel is tested against the rest of its own gear at every step
(0 touches, as before the change). **A real part needs this in the generator**: `TwistSpec` has no
leg length (it follows from the strut's diameter) and no axle angle; both are small additions to
`src/ProcAeroParts/Geometry/Parts/TwistKnuckle.cs` and `GearAssembly.cs`, which this work did not
touch.

| | Lean | Scale | Wheels | Apart | Belly over the ground | Leg made longer by | Open doors over the ground | Test |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| H2, 2 m | 21 deg | 0.80 | 0.62 m across | 2.01 m (1.0 of the body) | 0.80 m (0.4) | 0.48 m | 0.55 m | 51 steps, 0 touches |
| H4, 3 m | 20 deg | 1.31 | 1.01 m across | 3.02 m (1.0) | 1.20 m (0.4) | 0.60 m | 0.83 m | 51 steps, 0 touches |

Against the gear before (plain, scaled, upright legs): stance 1.33 to 2.01 m and 2.06 to 3.02 m,
belly 0.51 to 0.80 m and 0.90 to 1.20 m, wheels 0.70 to 0.62 m and 1.15 to 1.01 m. The wheels are
smaller because the lean costs size; that is the trade, and `scan()` prints it:

| Lean | H2 wheel | H2 apart | H4 wheel (3.0 m long) | H4 apart |
| --- | --- | --- | --- | --- |
| 0 | 0.72 m | 1.27 m | 1.17 m | 2.00 m |
| 8 | 0.69 | 1.56 | 1.12 | 2.38 |
| 16 | 0.64 | 1.83 | 1.04 | 2.70 |
| 20 | 0.63 | 1.97 | 1.01 | 2.85 |
| 24 | 0.61 | 2.13 | 0.99 | 3.03 |
| 28 | 0.60 | 2.29 | 0.97 | 3.19 |

**The 3 m cabin is now 3.3 m long, not 3.0.** The leg folds along the bay, so the bay's length caps
the belly's height: at 3.0 m that was 0.94 to 1.04 m whatever the gear's size (a smaller gear with
a longer leg comes out the same). 3.3 m gives the 0.4 of a diameter wished for. The length was this
session's choice in the first place; the crew half still seats six.

**The owner on this result (2026-11-27, after `CrewCabins_v5.png`): "looks good to me".** So the stance, the
clearance and the 3.3 m length stand as shown. Still his to say: whether the generator gets a leg length and
an axle angle so this gear can be built as a real part (the generator was read for this, not changed).

What "optimized" was taken to mean, since he gave no numbers: stance equal to the body's width,
belly 0.4 of it over the ground, and inside those the largest gear that folds away. Both are one
constant each (`TRACK_WISH`, `CLEAR_WISH`). The control fails as it must (a gear 8 % bigger: 5,607
and 6,773 touches).

**Then the doors, made the way the pods' doors are.** The owner: "can you work on making the doors
more interesting? reference how our original gear was made. also use the gear that i instructed you
to use before for the crew modules." Read as: redo the bay's doors after `docs/parts/16_pod_doors.md`
(`PodDoors.cs`), for the twist gear as it now stands in the cabins. (The second sentence could also
mean the pods themselves, shell and all, hung under the half; that was not built, for the reason
given above.) Picture `blender/CrewCabins_v6.png`: two new columns, the left gear's doors open, and
the belly from below with the gear up.

The doors had been two flat rectangles an opening. Now, phase for phase as the original:

1. **The opening** (`crossings`, `door_cut`): every triangle edge of a moving piece that crosses
   the skin, at each of the 51 steps, gives a point on the unrolled skin (x along, s round from the
   keel). Stamped into 15 mm cells, joined across the gaps between steps, holes filled, grown by
   4.5 cm. It comes out as a frying pan: a round patch where the wheel goes through, and a long
   slot 0.2 m wide where the leg swings.
2. **The cut**: each side the tightest line outside the opening that runs only along the body or
   at 45 degrees, the end corners cut off at 45 degrees as far as the opening lets them. **Twelve
   edges on both bodies**, as the original's rule asks ("12 is a good target"), 1.11 times the
   opening's area (the original's cuts are 1.15 to 1.30).
3. **Leaves and hinges**: the wheel's part opens as two leaves parting along the middle (the leg's
   slot's own centre line), each hinged along the body at its outer edge; the slot is one leaf,
   hinged along its outboard edge. Each opens at the least angle from 90 to 160 degrees, in steps
   of 5, at which it touches the gear at no step, does not come back into the body, stays 10 cm
   off the ground and on its own side of the centre line (`open_angle`). All six came out at 90.
4. **Thickness and hinges** (`leaf`): leaves 20 mm thick with side walls, 4 mm clear of the cut; a
   frame round the inner face and a rib from each hinge across it; two hinges a leaf here (one
   every 0.6 m or so, 2 to 5), a knuckle on the leaf between two on the body, a strap from the
   knuckle onto the leaf, brackets on the body beside the cut. The bay's wall is rebuilt with the
   cut taken out of it, outside and in, with the opening's own walls through its thickness.
5. **Checks**: the gear through all its steps against the bay, the mounts and the open leaves, and
   folded against the shut leaves: 0 touches on both bodies. The control (the gear 8 % bigger)
   fails as it must: 5,682 and 7,128 touches.

| | Cut | Opening | Leaves a gear | Hinges a gear | Open leaves over the ground |
| --- | --- | --- | --- | --- | --- |
| H2, 2 m | 12 edges, 0.66 m2 | 0.60 m2 | 3 | 6 | 0.58 m |
| H4, 3 m | 12 edges, 1.46 m2 | 1.31 m2 | 3 | 6 | 0.87 m |

Not from the original, and not done: its dynamic programme over edge counts (here the cut is built
directly; it happens to land on twelve), its gooseneck arms (no leaf edge here steps in under a
hinge), its split of a stubborn leaf (none was stubborn), door links and actuators, and the detail
that is baked on the pods (rivets, seals).

**Then the gear as it was made.** The owner, on the doors above: "are you not using the ASM_Twist
landing gear that we already made?" The straight answer was: in part. H2 and H4 carry the twist
gear's moving pieces with its own animation, but scaled, leaning, with a longer leg and a turned
axle, in plain grey, and without its pod (the "fixed (outside)" shell he had named) and without the
pod's two doors; the bay and its doors were new. That was this session's reading of "use asm_twist
bake: fixed (outside) style landing gear", twice, and he meant the thing itself.

So there are now two more trials, **H2P and H4P**, beside H2 and H4 (picture
`blender/CrewCabins_v7.png`; scene x = 48 and 58), with the gear **exactly as made**: the baked
fixed shell, the pod's own two doors and their hardware, the gear inside, in their own textures
(the pod's baked maps from `blender/bake/shell_asm_twist_*.png`, the gear's palette), nothing
changed but the size, the right one a mirror image. `extract_gear_poses.py` now also writes the pod
(shell, doors, hardware, with the doors shut and open) and every piece's texture coordinates;
`crew_cabins.pod_fit` places two pods, `pod_half` builds the half. H2 and H4 wear the gear's own
palette now too.

What the pods' own shape decides (`pod_fit`):

- Their doors swing out sideways and up until they lie level with the pod's top, 0.72 m from its
  middle at full size. Two pods can stand only so near each other that their inner doors do not
  meet on the centre line. With the pod's outer side no wider than the body, that sets the size:
  0.87 of full size under the 2 m body, 1.32 under the 3 m.
- The open doors have to pass under the body, so a pod cannot be let into it: its top comes level
  with the keel line and a pylon (plain, this session's) fills the 0.2 to 0.3 m up to the skin.

| | Size | Wheels | Apart | Belly over the ground | Pod, long x wide x high |
| --- | --- | --- | --- | --- | --- |
| H2P, 2 m | 0.87 of full | 0.67 m across | 1.72 m (0.86 of the body) | 1.36 m (0.68) | 1.72 x 0.71 x 0.69 m |
| H4P, 3 m | 1.32 of full | 1.02 m across | 2.57 m (0.86) | 2.05 m (0.68) | 2.60 x 1.07 x 1.04 m |
| H2, for comparison | changed gear, 0.80 | 0.62 m | 2.01 m (1.0) | 0.80 m (0.4) | none: folds into the half |
| H4, for comparison | changed gear, 1.31 | 1.01 m | 3.02 m (1.0) | 1.20 m (0.4) | none |

So as made, the gear stands taller and narrower than the changed one, hangs outside the body, and
leaves the gear half itself empty. Which of the two he wants is his pick; nothing was dropped.

**The pods were not what he meant.** The owner, on H2P and H4P: "i think you misunderstood, i just
wanted the gear not the fairings too, they still need to fit inside the half cylinder completly like
they did before." So the two pod trials are gone from `crew_cabins.py`'s list and from the scene
(`pod_fit`, `pod_half` and the pod in the extract are kept, unused, as the record of what was tried),
and the gear folds inside the half on every trial, as it did.

What that leaves open is the earlier question, "are you not using the ASM_Twist landing gear that we
already made?": H2 and H4 carry his gear's own pieces, but with three changes (leaning legs, a longer
lower leg, a turned axle), which the stance and clearance he asked for and approved depend on. So
both now stand side by side (picture `blender/CrewCabins_v8.png`; the gear wears its own palette in
all four):

| | Gear | Size | Wheels | Apart | Belly over the ground | Door leaves a gear | Test |
| --- | --- | --- | --- | --- | --- | --- | --- |
| H2, 2 m | his, with the three changes | 0.80 | 0.62 m | 2.01 m | 0.80 m | 3, 12-edge cut | 51 steps, 0 touches |
| H4, 3 m | the same | 1.31 | 1.01 m | 3.02 m | 1.20 m | 3, 12-edge cut | 0 touches |
| **H2A**, 2 m | **his, unchanged**, only scaled | 0.93 | 0.72 m | 1.27 m | 0.55 m | 2, 10-edge cut | 0 touches |
| **H4A**, 3 m | the same | 1.51 | 1.17 m | 1.99 m | 0.94 m | 2, 10-edge cut | 0 touches |

The unchanged gear comes straight down under its bay, so its track through the skin has no separate
slot for the leg: one opening, two leaves. Its open inner leaf hangs 0.18 m off the ground on the
2 m body. Three things in the door code came out of building it: a slot has to be under a third of
the wheel part's width and a quarter metre long to count as one; a leaf hinges on its longest edge
that runs along the body and tries its other side if it cannot open clear (as the original does);
and joined levels are filled so they leave no notch.

In the scene: shut at y = 38, open at y = 47, the gear halves alone at y = 56, standing on their gear
at y = 65 (H1, H2, H4, H2A, H4A at x = 18, 28, 38, 48, 58).

## 2026-11-27: landing windows cut in, thinner frames, the jump jet built, doors that open, crew cabins

All of it is in the export (`blender/out/cockpits/`, all checks passed), in the content mod
"ProcAeroPartsCockpits", in the overview v7, and in the owner's open Blender scene (collection
"Cockpits (baked game meshes, 2026-11-27)", G at y = 25). Not looked at in the game.

**Landing windows D4 and E4 are cut in.** The owner's pick was "d4 e4" (relayed), and his own rule
for trials is that nothing is cut until a pick; so the pick was taken as the word. D's windscreen is
now pattern `12_Mi8_feet`, E's `01_B737_low1`. Checked in the built cockpits with rays from the
first pilot's eyes to the new glass: D's panes are seen 26 to 39 degrees down and -7 to 21 round
from straight ahead, E's 27 to 40 down and 35 to 84 round. Nothing else in D or E had to move.

**Window frames: thinner where panes share a post.** The owner, on the Heron: "the framing around
the windows is too thin and there's not enough space for the framing details, i think the framing
details could be a bit thinner to fix that." The frame strip laid round every pane was 38 mm wide
whatever stood next to it, and a post between two panes is 60 to 80 mm: two strips ran into each
other and their fastener rows lay on top of one another. `build_cockpits.lay_outside.frame_fit` now
measures the posts on the skin and sizes the strip from the usual one (the median), so two strips
lie side by side with a groove between:

| | Posts, narrowest | Posts, usual | Frame strip | Fasteners |
| --- | --- | --- | --- | --- |
| C windscreen | 39 mm | 60 mm | 18 mm (was 38) | 7.9 mm (was 9) |
| D glazed nose | 43 mm | 63 mm | 22 mm | 9 mm |
| E windscreen | 42 mm | 80 mm | 21 mm | 9 mm |
| G canopy and windscreen | 66 mm | 68 mm | 25 mm | 9 mm |
| G ground window | 92 mm | 93 mm | 37 mm | 9 mm |

A and B are unchanged (their panes are 100 mm apart: 38 mm strips fit). He named only the Heron;
C and E had the same fault and got the same rule. Sized from the narrowest post the strips came
out 10 to 13 mm with fasteners under two texels, which would not have baked: where the wrap
squeezes a post the two strips now run together into one member, and the strip is only narrowed
further to keep the two fastener rows apart. The posts themselves are the pattern's and were not
widened: he asked for thinner details, not for another pattern.

**The jump jet cockpit is built: G, "CV-1 Kite".** His pick: "for the jump jet g1 works best".
`cockpit_specs.spec_g` (its header has the detail): 1 m, 3.6 m long, one pilot, which he was shown
and did not object to but never confirmed in words. Every edge of trial G1's panes is a plane seen
edge-on from the side, so they went in as ordinary side-view windows with the trial's corner points.
Two things differ from the trial. The ground windows sit 90 mm under the canopy rail, not 65, so the
canopy's own edge and both frames fit between. And the cabin is laid out for the view: the side
consoles stop beside the seat (`kit["console_to"]`), the panel stands ahead of the ground windows.
Rays from the pilot's eyes to the ground window's glass in the built cockpit: 82 % of it in sight,
29 to 59 degrees down, 22 to 68 round from straight ahead. The canopy opens sideways about its
right rail. 6,185 triangles, 760 kg.

**Doors that open.** His words: "lastly can you add doors that open to all of these?" Two readings,
both acted on as far as the model goes:

- *The cockpits.* Each already had its canopy, hatch or door as its own pieces with a hinge line and
  an angle, but nothing had ever turned one. `cockpit_overview.py` now turns each open, draws it
  (the new column of the overview) and tests the open mover against the fixed pieces triangle by
  triangle. The rule it sets, for the game's code to follow: **a mover turns LEFT-handed about the
  line from hinge_a to hinge_b by open_deg**. First result: A's and B's canopies, hinged at the foot
  of their rear edge, swung that edge back into the spine (116 and 152 triangles cutting the shell,
  up to 0.37 m from the hinge), and C's hatch, its hinge line 30 mm inside the skin, cut its own
  frame (18 triangles). The hinges moved (A and B to the top of the rear edge, C to 20 mm outside
  the skin); now A, B, C and E cut nothing, D 11 triangles within 55 mm of the hinge line and G 26
  within 34 mm, which is a turned edge touching its own jamb at the hinge.
- *The crew cabins* (below): every crew half has a door and every gear half its bay doors, each
  its own object on its hinge, drawn shut and open.
- **In the game no door turns yet.** That needs code (a pose each frame, as `GearParts.Pose` does for
  the gear), and the code lives in the main mod's `src/`, which this work has left alone since the
  autolander session asked for that. It waits for the owner's word.

**Crew cabins: trials, waiting for a pick.** His words: "we will also need a 1m, 2m and 3m crew
cabines which are cylindrical. i'm thinking for the 2m and 3m they can be split in half, so the
halves can be crew, landing gear or fuel. the halves will be modules that get slotted into an empty
cylinder frame". `blender/crew_cabins.py` (its header has the design), picture
`blender/CrewCabins_v1.png` from `tools/crew_cabins_sheet.py`, and in the scene the collection "Crew
cabin trials (plain body)": a row shut at y = 38, the same ones open at y = 47. Plain bodies, nothing
cut. The frame is a ring at each end, two beams along the split and a spreader across each ring; a
half is a D-shaped solid flush with the rings.

What he did not say is which way the cylinder is split, so both are shown, and whether kittens fit
decides more than the look does (a kitten in the stock chair needs 0.67 m across and 1.09 m up; on
its back 0.67 across, 0.60 up, 1.09 along):

| Code | What | Room in a crew half | Kittens a crew half | Doors |
| --- | --- | --- | --- | --- |
| H1 | 1 m, one piece, 2.4 m long | 0.93 m inside | 2, lying on their backs in file, under 20 mm to spare | side door 0.5 m |
| H2 | 2 m frame, upper and lower half, 2.5 m long | 0.88 m | 1, lying (sitting up does not fit) | crew door 0.55 x 0.76 m; two gear doors under |
| H3 | 2 m frame, left and right half | 0.88 m across | 2, sitting, in file | the same; one gear door low on the side |
| H4 | 3 m frame, upper and lower half, 3 m long | 1.37 m | 6, sitting, 2 abreast, 3 rows | crew door 0.62 x 0.95 m; two gear doors under |
| H5 | 3 m frame, left and right half | 1.37 m across | 3, sitting, in file | the same; one gear door low on the side |

So at 3 m the level split is the good one (six sitting kittens over a gear or fuel half). At 2 m no
half lets a kitten sit up under a level split; the upright split does, two to a half, but puts a
gear half on one side of the body. A 2 m cabin in one piece (the floor under the middle, as cockpit
D has it) would seat four sitting up; that was not drawn. Chosen without him: the lengths, the
doors' places and sizes, one door a crew half, the frame's members (0.10 m), the trial colours.

He also said, for context: "all of our proc-aero parts will need different versions like the ones
you made for the cockpits." Read as: every part family comes as a set of distinct variants, as the
cockpits do. Nothing was started on that.

Still open (the cabin pick has since come, see the section above): F1 and F2, the word on door code in the
main mod, and the cockpits have still not been looked at in the game.

## Open with the owner (2026-11-26, after the overview v5)

His words: "i think we will need a jump jet cockpit with a window like you described, as well as
landing window for the one you suggested. also some hatches and panels have riveted seems that
cross over still." And on D: "jump window on D would be cool but nothing extreme". ("Described" and
"suggested" refer to another session's answer to him: a ground-view requirement is a sightline, from
the pilot's eye past the floor and the panel; D and E should have one, E most.)

**Seams crossing hatches and panels: found and fixed, re-baked.** Three things, all in
`build_cockpits.lay_outside`:

- A closed outline (a hatch's seam, a panel's, a window's frame, a ring) was laid as an open strip
  whose two ends met at its start, each squared off its own way: a tick sticking out of every hatch
  and window frame. Such a line is now one shut loop (`loops`).
- Rings and strakes ran straight across the access panels (A's side strake through both of its
  panels, C's ring and strake through its forward one). They now stop 30 mm short of a panel as
  they do of a hatch (`spec["_on_panel"]`), and a stub under 15 cm left over is dropped.
- C's forward panel sat on the ring at 3.20 and, since the anti-glare panel moved, on its edge at
  3.42. It is now at x 2.60 to 3.05.

**Landing windows: the owner picked D4 and E4 (2026-11-26). Cut in on 2026-11-27, see the section above.** His words, after
seeing the trial picture with the figures below and the session's own suggestion (D5, E5): "d4 e4".
That is a pick of codes only. (Written before the cut-in:) the word to cut them into the finished D
and E has not come, so D and E are unchanged and nothing was rebuilt. What the cut-in will take when it comes: `"pattern":
"12_Mi8_feet"` in D's windscreen and `"pattern": "01_B737_low1"` in E's (`build_cockpits.pattern`
already looks patterns up with `window_patterns.find`, which covers the landing variants), then the
usual check that the new panes clear the frames, the floor and the interior, then the full rebuild
and bake. D4's pane is the stretched one (1.6 times across, on the nose front): he chose it knowing
that, so it is not a reason to reopen the pick. No pick yet among G1, G2, G3, and no word on F1, F2.

**Landing windows: the trials.** `blender/LandingWindows_v1.png`, five trials on the
plain bodies, the added panes in amber. They are the picked patterns with cells added below
(`window_patterns.LANDING`) on the wraps the cockpits are built with. Each trial's figures come
from `window_wrap.sight`: lines from the first pilot's eyes to points on the new panes, tested
against the built cabin (`Cockpits_game_baked.blend`: interior and walls).

| Code | What is added | In the pilot's sight | Looking down | Round from ahead |
| --- | --- | --- | --- | --- |
| D4 | a pane by the feet, each side, under the lower inner pane | all of it | 27 to 38 deg | 0 to 22 deg |
| D5 | a pane by the knee, each side, under the lower outer pane | all of it | 30 to 42 deg | 33 to 75 deg |
| E4 | one pane under the first side window, each side | all of it | 30 to 38 deg | 37 to 82 deg |
| E5 | two panes under the side windows, each side | all of it | 16 to 38 deg | 37 to 118 deg |
| E6 | three: also one under the windscreen's outer half | 81 % | 16 to 38 deg | -3 to 118 deg |

What the sightline map showed first (rays from the pilot's eyes over the whole lower field, built
cabin): in E nothing ahead and below can be seen at all, the panel and then the floor fill it, so a
chin window under the nose would look into the back of the panel; the wall that IS in sight below
the glass is beside the pilot, 32 to 52 degrees down and 40 to 80 round. That is where a C-130 has
its lower windows. In D the wall ahead of the pedals and beside the knee are both in sight. D4's
pane is the larger and is stretched (1.6 times across, on the nose front); D5 is the modest one.
E6's forward pane runs ahead of the cabin's front wall (x up to 4.78; the cabin ends at 4.38), so
picking it means a longer cabin.

**Jump jet cockpit: trials, waiting for a pick.** `blender/JumpJetCockpit_v1.png`, from
`blender/jumpjet_cockpit.py` (its header has the reasoning). Chosen without the owner: 1 m base,
3.6 m long, one pilot. A fighter nose like A's, shorter and drooped, with a low canopy rail that
slopes down toward the nose: 41 degrees down over the side, 16 over the nose. Ground windows in
amber: **G1** a pane low on each side under the rail (34 to 57 degrees down, 24 to 69 round),
**G2** a pane each side of the keel under the nose (39 to 62 down, 4 to 29 round), **G3** both.
These angles are geometry only: there is no cabin yet, and the panel, consoles and floor of the
built cockpit must be kept out of those lines.

All eight trials stand in the review file: D4, D5 and E4 to E6 at the ends of the D and E rows
(x = 42, 50, 58), G1 to G3 at y = 31 (collection "Jump jet cockpit trials (plain body)").

## Window patterns: the owner turned the windscreens down and picked new ones (2026-11-26)

The trapezoid rows on C, D and E (`band`, item 3 under "How a cockpit is built") were judged dull:
equal panes fanned round the body. The owner drew a flat example, "ExampleWindow" in
`blender/Cockpits_review.blend`, and asked for the look to be worked out on its own first:

1. **Flat patterns first.** `blender/window_patterns.py` holds twelve, each after a real aircraft
   (737, A320, 787, CRJ, Concorde, Shuttle, B-1B, Vulcan, C-130, Il-76, UH-60, Mi-8), written as
   cells that share edges and are then moved in by half a post, so every post is 55 mm. Its header
   says what the example does that the rows did not. They stand in the review file beside the
   example (collection "Window patterns (flat, after real aircraft)"), and
   `python tools/window_pattern_sheet.py` draws them on `blender/WindowPatterns_v1.png`.
2. **Then on the aircraft, as a pattern only.** The owner's words: the exterior fuselage shape
   "without punching anything in, just the pattern". So the next step lays chosen patterns on the
   plain outer solid of the bake source. No cutting, no cabin, no unwrap, no bake, no export until a
   look is chosen.

   Done as trials, 2026-11-26: `blender/window_wrap.py` lays a pattern on the bare loft as thin dark
   patches. The owner's favourites of the twelve are 01, 02, 04, 06, 07, 09, 10, 11 and 12 (not the
   787, Concorde or Vulcan), and each stands on one cockpit: C with 06, 07, 04; D with 11, 12, 02;
   E with 09, 10, 01. They are in the review file (collection "Window pattern trials (on the plain
   fuselage)", in rows at x = 18, 26, 34 beside C, D and E) and on `blender/WindowWrap_v2.png`.
   Each has a short code for talking about it, on the picture and flat on the ground beside it in
   Blender: C1 = 06 Shuttle, C2 = 07 B-1B, C3 = 04 CRJ; D1 = 11 UH-60, D2 = 12 Mi-8, D3 = 02 A320;
   E1 = 09 C-130, E2 = 10 Il-76, E3 = 01 737. The codes follow the order of `TRIALS`
   (`blender -b --factory-startup --python blender/window_wrap.py`, then
   `python tools/window_wrap_sheet.py`).

   **The owner's pick (2026-11-26, from `WindowWrap_v2.png`): C2, D2, E3.** That is 07 B-1B on C,
   12 Mi-8 on D and 01 737 on E. The pick came as the three codes only, with no change asked for in
   size, height or position. Still open at the time of the pick: D2's lower panes sit on the nose
   front and stretch to about 1.6 to 1.8 times their drawn width.

3. **Cut in, baked and exported the same day**, on the owner's word: "go ahead and finish the
   cockpits with the new windows". `build_cockpits.pattern` (item 3 under "How a cockpit is built")
   cuts a pattern's panes through the wall; the three windscreens in `cockpit_specs.py` are now
   `"pattern"` windows carrying the wrap settings of their trials. All five cockpits were rebuilt,
   unwrapped, baked and exported, `tools/check_cockpits.py` passed, and the export is installed in
   the "ProcAeroPartsCockpits" mod. What had to change with the windows, none of it asked for:

   - **D's wrap is not the trial's as picked.** A scan of the wrap's settings at the same scale
     found centre (1.60, 0.40), anchor (2.65, 0.06), phi_ref 30, w_ref 0: every pane within 0.81 to
     1.19 of its drawn size (it was up to 1.85) and rows within 3.5 degrees of level. The lower tier
     is smaller for it and the whole pattern sits about 0.12 m higher. `WindowWrap_v2.png` still
     shows the old D2; the trial in the review file is the new one.
   - **D's hatch stands 0.40 m further aft** (x 1.00 to 1.80, was 1.40 to 2.20): the glazed nose's
     side panes reach back to x = 1.92. Its window moved with it, the fixed window opposite mirrors
     it, and the small aft windows moved aft of the hatch and are narrower. D's chin and brow
     windows are gone (the pattern glazes the nose), and its cabin runs forward to x = 3.28 so the
     lower tier has cabin behind it.
   - **E's chin and brow windows are gone**: the 737 pattern has eyebrow panes of its own and no
     chin windows.
   - **E's pilots sit 0.18 m lower** (seat point z 0.44). The 737 windscreen is shallower than the
     row it replaced; its head came out below the pilots' eyes, and level ahead they saw wall. Now
     they see from 17 degrees down to 10 up straight ahead. Found by casting rays from the kitten's
     eyes at the game pieces, old build against new; nothing else would have caught it.
   - **C's dark anti-glare panel starts at x = 3.42** (was 3.70), so the side panes' aft tips are
     inside it.

   **A sixth cockpit asked for the same day: inline, canopy on top.** The owner's words: "one with a
   front node and a back node so the canopy is on top", then "su-7, 2m, 3m". Read as: a part with a
   joining face at both ends, the glazing a canopy standing on top of the body as on the Sukhoi
   Su-7 (whose nose is an air intake), in two body diameters. "2m, 3m" was taken as diameters
   because every cockpit here is sized that way; the owner has not confirmed it.

   Trials only so far, in the style of the nine: `blender/inline_cockpit.py` builds the plain body
   (a cylinder with cockpit_geo's bump on top: a fairing rising from the back, a level run, a raked
   windscreen) and lays four dark panes on it, a flat centre windscreen panel between two posts, a
   three-cornered quarter pane each side, and one canopy pane over the top behind the bow. Codes
   **F1** (2 m across, 3.4 m long, glass 2.06 by 0.77 m, canopy 0.42 m above the body) and **F2**
   (3 m across, 4.42 m long, the same canopy 1.3 times larger: glass 2.69 by 1.02 m, 0.55 m above
   the body). Picture `blender/InlineCockpit_v1.png` (`blender -b --factory-startup --python
   blender/inline_cockpit.py`, then `python tools/inline_cockpit_sheet.py`); in the review scene
   they stand at x = 18 and 26, y = 26, in the collection "Inline cockpit trials (canopy on top,
   plain body)". The two end faces are orange in the trials so the joining faces read.

   The panes are not laid with the visor wrap. A canopy on top is bounded by planes, so each pane
   is a loop of three kinds of line: a sill (a level plane), a frame (a plane seen edge-on from the
   side, crossing over the top) and a post (a plane seen edge-on from above). They are drawn on a
   chart of the body's top (station, true length round the section), cut where they cross, and the
   corners rounded. Choices made without the owner, to be confirmed from the picture: the canopy
   is one size of design scaled 1.3 times for the 3 m body (not the same size on both, and not two
   seats side by side); the lengths; one seat's worth of glass on the 2 m body. Not yet a spec in
   `cockpit_specs.py`: no cabin, seats, hatch, masses or nodes exist for it.

   **The wrap direction** is the owner's rule: "mostly horizontal with the ground plane rather than
   wrapped around the bridge of the nose's normal", without too much distortion. The first rows ran
   round the body like hoops, a collar on the sloping nose. Now the sheet turns about an upright
   axis through a point inside the nose, like a visor: across the sheet is the bearing round that
   axis, up the sheet is the elevation seen from the point. Lengths are taken true along one
   reference row and one reference column, so panes there are their drawn size and the rest drift
   only as the body changes shape. `window_wrap.py`'s header has the reasoning; it prints, per
   trial, how much drawn lengths changed and how far the rows are from level (1 to 5 degrees on
   average). A pane on the roof apart from the windscreen (the Shuttle's overhead pair) is laid
   along the roof instead, since the visor wrap pinches everything near its axis.

Nothing below this point in the pipeline is to be re-run for a question of looks.

## Frame and sizes

+X forward (the nose), +Z up, +Y left, metres, the same as the rest of the mod. The joining face is
the circle at x = 0, of the stock diameters 1, 2 and 3 m. One connector, on that face.

Kitten sizes are measured, not guessed. From the stock capsule (`CoreIVASpaceA`, `CoreIVAPropA`) and
the game's code (`IVASeat`, `KittenLocomotionTuning`, decompiled with ilspycmd):

- A seat's `Position` is the game's seat point. The kitten's model stands 0.63 m below it along the
  seat's up, and its eyes are 0.755 m above the model's origin: **the eyes are 0.125 m above the seat
  point**, the hips 0.63 m below.
- The stock chair is 0.57 long, 0.67 wide, 0.60 tall, its middle 0.44 below the seat point. The
  headrest stands 0.30 behind the point, 0.45 wide and 0.42 tall. A kitten's head is big.
- So a seat here is one point in `cockpit_specs.py` ("eye", which is the seat point), the cushion's
  top 0.615 below it, and at least 0.32 m of clear cabin above it. Everything a crew member uses
  (panel, stick or yoke, pedals, console) is placed from that point, so moving a seat moves them.

## How a cockpit is made (`cockpit_geo.py`, `build_cockpits.py`)

The same code builds each cockpit twice, at two levels: "bake" (dense: 144 to 192 sections round,
every seam, fastener and frame as geometry) and "game". One switch, as in the gear and the jets.

1. **The outside is one solid**, lofted through sections. A section is a superellipse with its own
   power for the top and the bottom half (2 is an ellipse, more is boxier, less comes to an edge at
   the side: B's chine), plus a bump on top for a bubble canopy (A, B). `cockpit_specs.py` gives each
   body as a function of the station.
2. **The cabin is a second, smaller solid** (the same sections shrunk by the wall thickness, between
   two bulkheads, cut flat at the floor), **cut out of the first**. What is left is a shell with a
   real wall: 35 mm on the 1 m bodies, 50 and 60 mm on the larger.
3. **Windows are prisms cut through the wall**, so every opening has a real edge (KSA has no cutout
   transparency on vessel parts). A window is drawn either in the side view (A and B's canopies, the
   doors' windows, E's round ports), on a board lying on the body at a station and an angle
   (`patch_frame`: roof and chin windows), or as one pane of a windscreen (`pattern`: C, D and E;
   `band` is the earlier kind, kept but used by no cockpit now). The
   glass is the piece of the outside surface the prism takes, set 8 mm under the skin, with a second
   pane 16 mm under that facing in.

   **A windscreen is a row of panes with a post between each pair** (`build_cockpits.band`). The
   spec lists the posts of the left half from the centre line outward, each as two points on the
   body, at the sill and at the head: `(x, th)`, th in degrees round from the top. A pane is the
   four-sided piece between two neighbouring posts, so its sides lean with the posts and it is a
   trapezoid. Its board passes through its four corners, and each side with a neighbour is moved in
   by half the strut width (80 mm on C, 90 on D, 100 on E). Two neighbours are drawn from the same
   two points, so they cannot run into each other. `check_windows` refuses a build in which any two
   windows come within 30 mm of each other. The owner turned these rows down as dull.

   **A windscreen is now a flat pattern wrapped onto the nose** (`build_cockpits.pattern`): panes of
   different shapes after a real aircraft (`window_patterns.py`), wrapped like a visor
   (`window_wrap.Wrap`). Each pane's outline is curved in space, so it gets a board of its own,
   through the middle of its outline and facing the way the skin faces on average over the pane.
   The outline is laid flat on the board along the board's axis and the prism cuts along that axis,
   so on the outside of the skin the hole is exactly the wrapped outline and a post is as wide as
   the pattern draws it (60 to 80 mm). The bake source's outline has a point every 4 cm so an edge
   follows the body; the game mesh's has fewer.
4. **The mover** (canopy or hatch) is the part of the shell inside one more prism. It is a piece of
   its own with its glass, because a KSA mesh file holds no animation.
5. **Face tags.** Every face carries a number saying what it is (skin, liner, a window's edge and
   which stretch of it, floor, bulkhead) through every cut. That is how, after a dozen booleans, the
   builder still knows which faces go on which sheet, where the unwrap may put a seam, and what
   paint a face wears.
6. **The interior kit** (`cockpit_kit.py`) is boxes and cylinders: seats (cushions, frame, belts and
   buckles), an instrument panel with a glare shield, stick or yoke, pedals, side consoles and a
   throttle in the fighters, a centre pedestal and an overhead panel where two pilots sit side by
   side, an operator's console. In the game mesh a box is a box; in the bake source it is rounded and
   carries screens, gauges, switches and knobs.
7. **Detail laid on the bake source**: panel seams as shallow sloped grooves, fastener heads, a
   raised frame with a row of fasteners round every window, the line where the mover meets the
   shell; inside, ring frames and stringers on the walls, floor plates with a screw at each corner,
   a door with a hand wheel on the back wall. All of it is geometry a hair off its surface, found by
   casting rays at the built solid, so it follows whatever the body's shape turns out to be.
8. **Paint** is by face on the bake source: a cockpit's `scheme(station, angle)` names the paint. A
   paint line across the body is made a section of the loft (`bands`), and lines along it sit on
   whole steps of the loft's angle, so every edge of a colour is an edge of the mesh.

## UVs (`uv_cockpits.py`)

Seams go where the tags change: the body in quarters round and a few lengths along, a window's wall
in strips of about half a metre (two at least: one strip all the way round is a ring, and a ring
does not unwrap). The kit is unwrapped by angle. Every island gets the same density, then the back
face (against the next part) is shrunk to 0.35 and glass (one flat tint) to 0.5. UVPackmaster packs
without changing sizes, 8 px margin at 2048.

Sheets are 2048 at most (the mod's rule). An inside sheet under 300 px per metre gives the kit a
sheet of its own (C and E): two sheets before a 4096. Result: 70 to 81% of every sheet used, no
overlaps, drawn in `blender/bake_cockpits/<X>_<sheet>_uv.png`.

E's outside comes to 240 px per metre, C's to 298. The stock game's large round parts are 160 to
250, so this is in range, but it is under the mod's 350 target and only a second outside sheet would
raise it. Not done: a question for the owner.

## Bake (`bake_cockpits.py`)

On the processor (a bake on the graphics card and a KSA launch at the same moment crashed the bake,
2026-11-24, and the game was in use). Selected to active, by group, every other group hidden. The
game pieces of a group are joined into one throwaway mesh with a cage: the same mesh, every point
moved out along its normal by its piece's reach.

| Group | Baked from | Reach |
| --- | --- | --- |
| Shell + Glass | their bake sources, the outside detail | 10 mm |
| the mover + its glass | the same detail, which lies across the cut | 10 mm |
| Shell_in, the mover's inside (+ Interior where it shares the sheet) | the liner, the detail on it, the kit | 23 to 33 mm, the frames' height |
| Interior, where it has its own sheet | the kit | 20 mm |

Normal, occlusion, and colour, roughness and metal as emission, at twice the sheet's size and scaled
down. Occlusion reaches 0.25 m. A fourth map, emissive, where something glows (screens, lamps).
About four minutes a sheet with five cockpits baking side by side.

"Normals turned round" in the bake's report is the share of texels where the ray met a face from
behind. On an outside sheet it is under 1.5% (the mover's cut face lies back to back with the
shell's). On a sheet holding the kit it is 10 to 15%: faces of one box that lie against or inside
another (a cushion on its frame). Those are hidden, and they are also wasted sheet. Not fixed.

## What KSA is handed (`export_cockpits.py`, `tools/gen_cockpit_xml.py`)

Read from the game's own capsule and its code, KSA 2026.11:

- A mesh is found by its glTF **mesh** name. Vertices are taken as they stand, so the file is
  written Z up (`export_yup` off). Every piece is its own mesh: `ProcAeroParts_Cockpit_<X>_<Piece>`
  with pieces Shell, ShellIn, Canopy or Hatch (+ In), Glass, CanopyGlass or HatchGlass, Interior.
- **One part, no separate interior part.** The stock capsule's cabin is a second, hidden part whose
  models are marked `Internal`, and KSA draws those only from inside the craft
  (`viewport.RendersInterior()`). These cockpits are mostly glass, so the cabin's pieces are ordinary
  models of the one part and show from outside.
- **Seats are `IVASeat` components on the part itself.** The game looks for seats over the whole
  craft (`tree.Modules.Get<IVASeat>()`), not through the interior part.
- **Glass** is a sub-part with a `PartModelGlass`, as the stock windows are, on the outside sheet's
  material (its patch of the sheet is one dark tint).
- **The mover** is written about its hinge: its mesh's origin is the hinge line's first point and
  its sub-part stands there, so code can turn the sub-part about its own origin. `cockpits.json` has
  the hinge line and the opening angle. Nothing turns it yet.
- **The collider** is a convex hull of 89 to 99 points from a coarse loft (the stock capsules' have
  74 to 130), in a second glb marked `HostOnly`, named `_ColMesh_...` as the stock ones are. KSA
  builds its aerodynamic mesh from colliders, so the hull follows the nose.
- **Mass**: 260 kg a seat and 55 kg a square metre of skin (910 kg for A to 4,300 kg for E; the
  stock two-seat capsule is 1,800), at the skin's own centre, with its moments. A guess to be flown.
- Life support, battery, lights and `Control` follow the stock capsule's entries, sized by crew: one
  kitten-day a seat on the 1 m noses, three on the larger.

## Faults found on the way, and what caught them

- **Plane cuts for flat windscreens.** A plane tipped 36 degrees on a nearly level nose took a 1.6 m
  slice. Measured from where a plane first touches the body instead, it landed on the nose tip, not
  ahead of the pilots. On a stepped nose a windscreen's plane cuts the nose ahead of it. The flat
  panes were dropped: windows are cut through the curved wall and the glass follows the body.
- **Windscreen panes drawn one by one ran into each other.** The first windscreens of C, D and E
  were rectangles, each on a board of its own lying on the body. Where two boards met, the
  rectangles overlapped and three panes became one ragged hole with no post in it. The owner caught
  it in the overview picture (2026-11-26); no check had. A windscreen is now one row of panes drawn
  from shared posts (item 3 above), and the build measures the gap between every pair of windows.
  The same change turned on the raised frame and fasteners round these windows: the test for
  "which side of the body does this window's prism reach" had been written for side-view windows
  and quietly skipped every window on a board.
- **Panel lines ran across the hatches.** Rings, strakes and (inside) frames and stringers are laid
  by casting rays at the body, and a hatch is part of the body. C's side hatch had a strake through
  it and E's roof hatch a ring. A hatch or door is one clean piece: every laid line now stops 30 mm
  short of the mover's outline (`spec["_on_mover"]`, `MOVER_CLEAR`), outside and in. A canopy keeps
  its inside bows, since those are what its glass sits in.
- **The top, widest point and belly of a nose must meet at one point.** C's top line drooped by
  0.25 m and its belly by 0.10 m, so 85 mm short of the tip the top passed under the belly and the
  last sections were inside out: a pinched crease on the nose tip. B and D had a milder form (the
  widest point passed under the belly and was clamped to it). All three now bring the three lines
  together over the last stretch. A check worth keeping: step along the body and confirm
  top > widest point > belly at every station short of the tip.
- **A boolean keeps a face's material slot only if every slot holds a different material.** With
  one placeholder in every slot, every face came out in the same slot and every tag was lost.
- **Recalculating normals can turn a whole solid inside out.** It did so to lofts with no error, and
  later to cockpit C's finished shell: skin facing in, walls facing out. Cycles draws both sides, so
  every picture was right; the game would have drawn a see-through nose. Now every solid's volume is
  checked for its sign, the build refuses a shell that faces the wrong way, and
  `tools/check_cockpits.py` checks the exported triangles.
- **The exact boolean solver returned a door cut with nothing left**, and nothing said so. Every
  boolean is now checked (closed, inside its own box, a volume the operation can give, and where the
  answer is known, that answer) and falls back to the manifold solver.
- **Cutters joined into one object**, where two overlapped, made a shell the next boolean could not
  read. One cutter at a time.
- **A box bevelled in place** handed back only its new corner faces. The six big faces kept tag 0,
  and most of the bake source's interior baked as bare metal. Boxes are built on their own and
  copied in.
- **A strip laid on the cabin's wall faced the wall**, because the wall faces inward: every frame
  baked black. Strips and fastener heads are now turned to face the way their surface does.
- **The seat point is not the eye point.** The first seats put kittens' ears in the canopy.
- **The exporter drops a few triangles too thin for it** and cuts a stray quad its own way. The
  export triangulates the way the bake does, drops slivers under 0.1 mm itself, and reads the counts
  back from the file.

## Not done

- **Not yet seen in KSA**: the parts in the editor's Capsules list and joined to a body by hand;
  kittens in the seats (on the cushions, facing the way the seat does, at the right height); the
  view from a seat; a whole cockpit in one picture; how the mass flies.
- The mover does not open in the game: it needs code like the gear doors' (`GearParts.Pose`), which was
  out of bounds while the autolander was being flown. Since 2026-11-27 it is turned open and tested in
  the overview (left-handed about hinge a to b), so the hinge lines and angles are known to be good.
- The test craft are for pictures only (a probe core on gear with a cockpit on top), not for flying.
- Colours and schemes are mine and were not reviewed. They are one dict a cockpit in
  `cockpit_specs.py` ("palette", "scheme"), and a change means a rebake.
- The cockpits are fixed sizes, not sliders. That was the plan's choice: hand-style shapes, static
  meshes, UVPackmaster allowed. Other sizes would be the same meshes scaled, as the jets' are.

## 2026-11-27, later: the way out, and paint as a layer (found while building the modules)

Both came with the modules' work order and are written up in `23_modules.md`; what they mean for
the six cockpits:

- **Can a kitten get out** (`blender/egress_test.py`, `blender/out/cockpits/egress.json`). The
  owner: "also make sure the doors are big enough for the kittens to get out". A kitten's helmet,
  measured from the game's own model, needs 0.76 m. B Harrier (0.81 m) and G Kite (1.07 m) pass.
  D Heron is tight (0.74 m: its side door is 0.80 m wide). **A Kestrel (0.59 m), C Albatross
  (0.60 m) and E Pelican (0.48 m) fail.** None was changed: a finished cockpit that fails is put to
  the owner with the size it needs first. A: the canopy has to open wider than 50 degrees or hinge
  on its side, as the Kite's does. C: the door 0.86 m wide (it is 0.70). D: about 0.05 m wider.
  E: its only mover is the roof hatch, 0.60 by 0.68 m; 0.88 m across, or a side door.
- **Paint id and shading maps.** The cockpits were rebaked on their existing layouts
  (`bash tools/build_cockpits.sh --from bake`), which adds `_paint.png` and `_shade.png` beside
  every sheet in `blender/bake_cockpits/`. The staged parts came out the same as before (pieces,
  triangles, seats, movers, mass compared against the json from before the rebake; all checks
  pass). The copy installed in the game was not redeployed and does not need to be.
- **Schemes.** `python tools/paint_cockpits.py --scheme stealth,c130,white` repaints every
  outside sheet from those maps into `blender/paint_schemes/`. Not wired into the game.


## 2026-11-28: the six cockpits rebuilt and rebaked (the owner's review of the modules)

All six were rebuilt and rebaked with the modules. What changed on the cockpits themselves:

- Side seams leave the joining face at 90 degrees from the top on every cockpit (D had 104, E 100, C 75, B none), so a
  module frame's split line runs on into them (`cockpit_specs.py`, "SIDE SEAMS").
- A and G end in a true circle (their bellies were squarer than a circle right to the joining face: 19.6 and 16 mm out).
- The game mesh's window openings are the bake source's own outlines, thinned to 1.2 mm; corners have 5 steps, not 3.
- Game meshes are triangulated for shape, with no needle triangles; no vertex has a normal far off its faces.
- The bake cage is cut apart along sharp edges and pushed along area-weighted normals; texels no ray reached are filled.

Causes, measurements and the checks that now catch each: `23_modules.md`, "The review of 2026-11-27". Triangles now:
A 5,467, B 7,055, C 8,851, D 10,903, E 12,281, G 6,462 (see `blender/out/cockpits/cockpits.json` for the current figures).
**The doors were then made big enough for a kitten** (the owner's rule of 2026-11-27, owed since the test was written):

| Cockpit | Way out was | Change |
| --- | --- | --- |
| A Kestrel | 0.59 m | canopy's cut line 14 cm lower on the side (the opening was 0.69 m wide at the old sill); opens 85 degrees, was 50 (at 60 the raised canopy still roofed the way out over) |
| C Albatross | 0.60 m | door 0.90 m wide, was 0.70; opens 110 degrees, was 100 |
| D Heron | 0.74 m | door 0.885 m wide, was 0.80; opens 120 degrees, was 100; the small aft window 4.5 cm narrower to make room |
| E Pelican | 0.48 m | roof hatch 0.92 m square, was 0.60 by 0.68; opens 95 degrees, was 80 |

B and G passed as they were. Figures after the change: `blender/out/cockpits/egress.json`. The test's `--design` mode gives a
first look from the design file in two minutes but is not to be trusted (it read A 0.4 m too generously): an angle is tried by
changing `open_deg` in the staged `cockpits.json` and running the test on that; a size needs the part exported.

## 2026-11-28, later: the coverage check, and the six rebuilt and rebaked once more

The owner asked for a view of what the bake misses ("show high contrast on areas that aren't included in the cage").
`blender/bake_coverage.py` is that view; the write-up, the four faults it found and the numbers are in `23_modules.md`,
"Bake coverage". What changed on the cockpits:

- **B Harrier's canopy fairing eases in at both ends** (`spec_b`'s shape; it began and ended as a step 15 to 25 mm high
  in the bake source). Sections of both meshes stand on the eases (the new spec key `"stations"`, read by
  `build_cockpits.stations`). Nothing changes between x = 1.08 and 3.885. B has 7,538 triangles.
- **The bake** (`bake_cockpits.py`): the cage is lifted wherever the source stands above it (`fit_cage`), every open edge
  of a source is carried on by a skirt (`skirt`), and glass is baked apart from the body it sits in (`groups_of`). One
  function stages a group for the bake and for the coverage check alike (`stage`).
- All six rebuilt, unwrapped and rebaked; `tools/check_cockpits.py` passes; the way out is as before (A 0.84, B 0.81,
  C 0.80, D 0.83, E 0.84, G 1.07 m); the six schemes repainted.

The owner judges the result himself in `blender/Bake_coverage_v1.blend` and `blender/Modules_overview_v5.blend`.

## 2026-11-28: the kittens seated in the cockpits, and the seats too high (nothing changed yet)

The owner: "can you render all of the cockpits with the cats inside of them?" Then, shown that most kittens stand
through their canopies: "can you work a bit on lowering the seats and see how much of that it fixes?"

**The pictures.** `blender/cockpit_kittens.py` brings in the game's own kitten (`Content/Core/Characters/Kitten/
KSA_Cat.gltf`, posed by `ANI_CHA_KSA_Kitten_Seated_Idle.glb`, textures decoded once to
`KSA_Modding/assets/Textures/Characters_png/` by `KSA_Modding/scripts/ktx2_to_png.py`; the game's art stays out of this
repository), freezes it in its seated pose in four coats, and stands one at every seat by the game's own rule (model
0.63 m under the seat point along the seat's up, eyes 0.125 m above it; `--only-kitten` checks that). Two pictures a
cockpit in `blender/renders/cockpits_kittens/`, the sheet `blender/Cockpits_kittens_v1.png`
(`tools/cockpit_kittens_sheet.py`). Canopies shut, glass nearly clear, no helmets.

**The kitten is bigger than the seats were laid out for.** Measured from the frozen mesh: 1.06 m from its origin to
its ear tips, so **0.43 m above the seat point** (the specs' header had allowed 0.35), and **0.70 m across the
ears**. Its head is about as wide as a 1 m body's cabin.

**The fit test** (in the same script): from the kitten's eyes a straight line is drawn to every point of the kitten;
a point that lies beyond a wall, the liner, the canopy or the glass on that line is outside the cabin. The kit (seat,
floor fittings, consoles) is left out, since a kitten sits in its seat. Result with the seats as built (percent of the
kitten outside, and how far the furthest point is through): A 12 %, 29 cm; B 18 % and 15 %, 34 and 31 cm; C front
7 %, 32 cm, rear 3 %, 22 cm; D front 1.5 %, 16 cm, rear seat fits; E all six fit; G 11 %, 27 cm; F 8 %, 24 cm;
I 3 %, 15 cm; J fits. Of the crew modules only the 1 m cabin H's forward couch fails (6 %, 25 cm: the head through
the end wall); H's other couch and all of M and N fit.

**The seat study** (`blender/cockpit_kittens.py -- --study`, no pictures, a minute on one core for all twelve crewed
parts; `tools/kitten_seat_study.py` draws `blender/Cockpits_seat_study_v2.png`, two cuts through each failing seat
with the kitten now in red and lowered in green where that makes it fit, amber where it still does not). Every seat
is moved down its own up axis in 2 cm steps to 60 cm. At each step the head (above 0.45 m of the kitten's height)
and the body are counted apart: the head leaving the canopy is what a lower seat cures, the body going through the
cabin's floor liner is what stops it.

**"Fits" means 4 cm of air round the head, not merely nothing through.** The first table and drawing (v1) called a
seat cured at the first step with no point outside, which is a head touching the glass, and drew every lowered
kitten green. The owner, looking at it: "you have some of them as green as if they're good when they're clearly
sticking out", naming the Heron and the Albatross among them. So "needs" is now the least drop at which no head
point is outside AND the head's nearest point is 4 cm or more from any wall or glass (`MARGIN`); "room" is the most
at which no body point is through the liner; and a seat is fixed only if needs is within room.

| Seat | Needs | Room | At the drop used | Lowest line of sight ahead, now -> then |
| --- | --- | --- | --- | --- |
| A Kestrel | over 60 cm | 26 cm | not fixed: 3.2 % out, 14 cm through | -6 -> +14 degrees |
| B Harrier front | over 60 | 22 | not fixed: 6.8 %, 21 cm | -8 -> +10 |
| B Harrier rear | over 60 | 22 | not fixed: 5.6 %, 19 cm | -2 -> +4 |
| C Albatross front | 50 to 52 | 30 | not fixed: 0.3 %, 3 to 4 cm (ear tips) | -4 -> +18 |
| C Albatross rear | 40 to 42 | 38 | not fixed: nothing through, 3 to 4 cm of air | -4 -> +8 |
| D Heron front | 24 to 26 | 42 | **fits** at 24 and 26, 4 cm of air | -38 -> -28 |
| G Kite | over 60 | 24 | not fixed: 3.1 %, 14 cm | -20 -> -2 |
| F Inline 1 m | 56 | 26 | not fixed: 1.5 %, 9 cm | 0 -> +18 |
| I Inline 2 m | 38 | 22 | not fixed: 0.2 %, 3 cm | +8 -> +26 |
| H cabin, forward couch | 22 | 60 | **fits** at 22 (the couch moved 22 cm aft), 6 cm of air | no window ahead |

Seats that pass today but only just, and want a few centimetres for the same margin: the Pelican's two pilots
(1 and 3 cm of air now; 4 and 2 cm down) and all six of the 3 m crew half N's (1 cm; 4 cm down).

`--lowered <seat_study.json>` renders the cockpits with every kitten at its "drop used" (the kit is not moved, so
the kitten sits into its cushion): `blender/renders/cockpits_kittens_lowered/`, sheet
`blender/Cockpits_kittens_lowered_v1.png`. `--gentle` halves the threads and lowers the priority.

What it says:

- **Lowering alone cures two parts**: the Heron's front pair and H's couch. The Albatross's rear pair comes within
  a centimetre of the margin; its front pair and the 2 m inline cockpit keep a few centimetres of ear tip through.
- **It cannot cure a 1 m cockpit.** The kitten is 1.06 m tall seated, taller than a 1 m body is inside, so the
  head must stand in the canopy, and the canopies are peaked: in the drawing's cut across the body each comes to a
  point over the kitten's crown and is far narrower than the head at ear height (0.70 m over the ears; the canopies'
  widths were read off the drawing, not measured). With the seat on the floor a 1 m cockpit goes from 8 to 18 % of the
  kitten outside to 1.5 to 6 %, and 9 to 20 cm of ears and crown still stand through the glass. What is left is the
  canopy's width, which is the canopy's shape (a rounder, wider bubble), not the seat.
- **A lower seat costs the view.** The last column is the lowest angle, straight ahead, at which the eyes meet glass
  before anything else: the Kestrel's pilot goes from seeing 6 degrees under the horizon to nothing under 14 degrees
  above it. The Heron loses 8 degrees of 38 and does not notice.

Caveats. Bare-headed kittens: a helmet (0.76 m, `egress_test.py`) is wider than the ears. The drawing cuts the walls
on one plane and shows the kitten whole, so read the numbers, not the outlines, where they differ. The cabin's floor
liner is taken as the limit; the seat's own cushion and frame would have to be thinned or sunk to reach it.

**Not applied.** No spec was changed: a seat's height is built into the kit and the bake, and the owner was in a game
(no bakes). The specs' header note of 0.35 m of head room is corrected to the measured 0.43.

## 2026-11-28: a cage to reshape by hand (the Kestrel, as a trial)

The owner, shown the seat study: "can you open the lowpoly quaded version of the fuselages so i can expand them to fit
the ears?", "the lowpoly that is used to create the subdivided highpoly mesh". There is none: a cockpit's outside is the
spec's formula, lofted dense for the bake source and coarse for the game mesh. Then: "can you make lowpoly versions that
get a close approximation when subdivided?", "start with just 1 so we can see if that's practical".

`blender/cockpit_cage.py -- A` makes `blender/Kestrel_cage_v1.blend`:

- `Kestrel cage`: 256 quads and nothing else (16 points round, 15 rings, the nose closed by a 4 by 4 square of quads,
  the joining face left open), with a Subdivision Surface modifier and mirror editing across Y switched on.
- Its points are pushed out until the SUBDIVIDED surface passes through the skin points they stand for (twenty rounds).
  Measured against the real skin: mean 0.8 mm, 95 % under 2.7 mm, worst 5.2 mm (at the nose tip).
- A canopy's bump leaves the skin at an angle at its two ends, and a subdivided surface rounds that off: with evenly
  spaced rings the surface stood 17 to 24 mm off just ahead of the windscreen at any density tried. Three rings close
  together at each end (`KEEP`) bring it to 5 mm. `--try` prints the figures for seven densities.
- For reference, not selectable: the Kestrel's game pieces as built (wire, the interior solid) and its kitten, lowered
  26 cm (shown, orange) and as built (hidden, red).

**Not built: the way back.** The builder still takes its shape from the formula. A reshaped cage has to be read back
(its subdivided surface cut at each station in place of `section()`), and the builder reads `shape(x)`'s numbers (width,
top, bottom) in other places too (the cabin's inset, the windows' cuts). To be designed once the owner has finished with the cages.

### Later the same day: the owner's Kestrel, and the other eight

He reshaped the Kestrel's cage and asked: "can you check what i have and then set up the rest of the cockpits in this
way for me to adjust?", adding that "it won't work without the windows being cut much lower to allow kittens a decent
view" and "the windows being lower probably goes for most of them, we'll need to check new patterns for that".

What his Kestrel holds (read from his open window, unsaved at the time; nothing in it was changed):

- The canopy's bump made as wide as the body and a little lower: between x = 0.78 and 3.02 the subdivided surface
  stands up to 179 mm outside the skin as built at the sides and up to 72 mm inside it on the crown (top of the body
  0.78 m, was 0.87). Nothing else moved more than 6 mm.
- He raised the kitten to a seat 19 cm down (it was put at 26). There the ear tips just touch his outer skin (0.1 %
  of the kitten, 1.1 cm through). At 26 cm down nothing is through and the head has 4.4 cm of air to the OUTER skin,
  which the canopy's own thickness then eats into.
- One pair of points is not mirrored: at x = 2.213, z = 0.514 the left one is at y = 0.400 and the right at -0.457.
- Two loose rings of 16 points (edges, no faces) lie at x = 1.83 and 2.21, and the cage has a duplicate 2.63 m to
  one side. Neither changes the surface.
- With the seat down the eyes are at z = 0.31 to 0.37 and the glass begins at z = 0.33 to 0.42: the pilot looks at
  the sill. The windows are the spec's cuts and have to come down; new patterns are to be tried for most cockpits.

The other eight, each `blender/<Name>_cage_v1.blend`, made by `blender/cockpit_cage.py -- <letter>` (one letter a run:
the kitten script's materials do not survive a second file in one session). The script never writes over a file that
exists, since an opened one holds his work.

| Cockpit | Cage | Mean off the skin | Worst |
| --- | --- | --- | --- |
| A Kestrel (his) | 256 quads, 16 round | 0.8 mm | 5.2 mm |
| B Harrier | 336, 16 round | 1.4 | 8.4 |
| C Albatross | 300, 24 round | 1.2 | 8.3 |
| D Heron | 396, 24 round | 1.1 | 7.2 |
| E Pelican | 396, 24 round | 1.3 | 10.1 |
| G Kite | 224, 16 round | 1.3 | 7.8 |
| F Inline 1 m | 288, 16 round, open at both ends | 0.4 | 4.6 |
| I Inline 2 m | 208, a strip of 17 across the top half | 1.7 | 8.2 |
| J Inline 3 m | 312, a strip of 25 across | 1.1 | 10.6 |

The 2 m and 3 m bodies want 24 round (16 left their squarer bellies 15 to 20 mm off). The Harrier's fairing wants rings
on both of its eases (0.75 to 1.08 and 3.885 to 4.05), or the surface stood 50 mm off ahead of the windscreen. Every
cage but the Kestrel's has a point exactly on each side, where the Harrier has its chine.

**All nine in one file** (the owner: "can you open blender with all of these in one file?"):
`blender/Cockpits_cages_v1.blend`, made by `blender/cockpit_cages_all.py` run on the Kestrel's file. His Kestrel is at
the origin as he left it (and his linked copy of it 2.63 m to its -Y side); the others stand along +Y at 2.6 (Harrier),
5.2 (Kite), 7.8 (Inline 1 m), 10.9 (Inline 2 m), 14.5 (Albatross), 18.1 (Heron), 22.2 (Inline 3 m) and 26.8 m (Pelican),
each in a collection of its own. Only the objects are moved: a cage's own coordinates are still the part's, which is
what reading it back will go by. The single files stay as they were made and are now out of date for any cage he
reshapes in the combined file: **the combined file is the one to read back from.**

His Kestrel had never been saved: Blender was closed with the file on disk still as made. It was recovered from
Blender's autosave (`%TEMP%\Kestrel_cage_v1_<pid>_autosave.blend`, 20:41), kept as `blender/Kestrel_cage_v2.blend`,
and matches what was read from his window at 20:20. Look there first if a cage file ever seems to have lost his work.

### The check of his reshaped cages (2026-11-28, 21:30)

"ok i think i fixed all of them, can you double check? easiest check is to make all of the fuselages only include the
ones i modified opaque and make the kittens red." Done in his open file (the seven reshaped cages given one opaque
material, both kitten materials made red; nothing saved by me), and measured by `blender/cockpit_cage_check.py`:

1. In the open Blender, over the MCP and read only, dump to `%TEMP%/cages_live.json`: for every mesh object that is
   not a "Cockpit X game:" piece, either a kitten's `matrix_world` and whether it is shown, or a cage's points, faces
   and the points and faces of its evaluated (subdivided) mesh.
2. `blender -b --factory-startup blender/Kestrel_cage_v2.blend --python blender/cockpit_cage_check.py`
   (any file holding the frozen kitten mesh). Result in `blender/renders/cockpits_kittens/cage_check.json`.

The glass is 16 mm thick as built (measured through five glass pieces), a wall 35, 50 or 60 mm. Air from the head to
the OUTER skin he shaped, kittens where he has them:

| Cockpit | Reshaped | Air to the outer skin |
| --- | --- | --- |
| Kestrel | yes | none: an ear tip 1.1 cm through, at the side |
| Inline 2 m | yes | none: 0.4 cm through |
| Inline 1 m | yes (kitten raised to 6 cm under as built) | 0.1 cm |
| Kite | yes | 0.4 cm |
| Albatross front pair | yes | 0.6 and 1.7 cm |
| Inline 3 m | yes | 2.0 cm |
| Harrier front / rear | yes (rings removed) | 3.6 / 6.3 cm |
| Albatross rear pair | yes | 10.0 and 10.6 cm |
| Heron | no | 6.6 cm front pair (seats 24 and 26 cm down), 15.9 rear |
| Pelican | no | 9.5 cm and more |

So by eye nothing shows red, and by measure six heads are within the glass's own thickness of the outside. The
Kestrel still has its one unmirrored pair of points. The file had not been saved since it was made at 21:10.

### New window patterns on his reshaped cockpits, as patterns only (2026-11-28, 21:50)

"i fixed those 2, can you make a new window pattern for all of them?" As on 2026-11-26, the look first and nothing
cut: `blender/cockpit_windows.py` reads the dump of his cages (see the check above), subdivides each four levels, and
lays dark panes 3 mm off HIS surfaces. Its header has the method: a pane is a rounded polygon on a flat chart of the
body ("side": seen from the side, cut through both sides and over the top; "visor": bearing round an upright axis by
height), so sills and frames run straight and level as his rule of 2026-11-26 asks; the skin's triangles are clipped
where the polygon's distance function changes sign. Sized from each kitten's eyes where he has it, then measured by
rays from the eyes (a direction sees out if the first skin met is under a pane).

- `canopy()` for the Kestrel, Harrier, Kite and the three inline cockpits: a pane a seat and a windscreen. The sill is
  where the front pilot sees 25 degrees under level abeam (15 on the 2 m and 3 m inline ones, whose pilot sits far
  from the wall), falling 4 degrees toward the nose. The windscreen runs forward until the pilot sees 5 degrees under
  level over the nose, where the shape allows.
- `albatross()`: three panes a side round an upright axis at the front pilots' station, sills stepping down from the
  front pane to the side pane, and a side window each for the rear pair. It replaces the B-1B pattern, which was laid
  for eyes 30 cm higher.
- The Heron and the Pelican keep their windows: not reshaped, and the seat study measured their pilots seeing 28 to
  30 and 20 to 22 degrees under level ahead as they are.

What each pilot sees through the new panes (degrees from level, lowest to highest; `windows_view.json`):

| Cockpit | Ahead | 45 degrees off | Abeam |
| --- | --- | --- | --- |
| Kestrel | -4 to straight up | -22 | -24 |
| Harrier front / rear | -5 / -2 | -22 / -13 | -24 / -15 |
| Kite | -9 | -21 | -24 |
| Inline 1 m | 0 | -21 | -24 |
| Inline 2 m | +6 | -6 | -14 |
| Inline 3 m | -3 | -13 | -15 |
| Albatross front pair | -1 to +39 | -12 to +14 | -23 to +49 |
| Albatross rear pair | -1 to +13 (through the windscreen) | nothing | -18 to +34 |

Three limits no window cures: the Inline 2 m pilot's eyes (z 0.95) are under the top of the 2 m body ahead (1.00),
the Inline 1 m pilot's are 8 mm over the 1 m body's, and the Albatross's pilots look along a nose that stands higher
than their eyes for 1.3 m.

Out: `blender/Cockpits_windows_v1.blend` (an object a cockpit, in the part's coordinates), brought into his open file
as the collection "Window patterns v1 (proposal)" (each object given its cage's matrix); small check pictures on
`blender/Cockpits_windows_v1.png` (`-- --pictures`: the processor only, four threads, below-normal priority).
The Kite's two ground windows are not part of this: they are as built.


## 2026-11-28, night: the cockpits rebuilt from the owner's shapes (goal: baked, textured, in the game)

The owner's goal: "set up the cockpits until they're baked and textured like the previous set, then set them up in KSA
to replace the old ones." What his file holds became the cockpits as follows (`blender/owner_reshape.py` has the
reasoning in full; it is applied to every spec at the end of `cockpit_specs.py`, so every pipeline step sees it):

- **His file, kept.** `blender/cages/owner_cages_v1.json` (his nine cages and every kitten, read from his open window)
  and `blender/cages/Cockpits_cages_owner_snapshot.blend` (a copy of the whole file; his own was never saved).
- **Shape.** A, B, C, G, F, I, J take their outside from his cage, subdivided three levels: `CageShape` cuts it at each
  station and casts the builder's rays from the centre line; `cockpit_geo.section()` defers to it. Joining faces keep
  the formula's exact circle. D and E were not reshaped and keep their formulas.
- **Seats.** Each seat point is where his kitten stands (origin + 0.63 m along its up); mirrored pairs take the lower.
  The floor comes down to 0.71 m under the lowest seat. `cockpit_kit` now stops a seat at the floor (it had a 0.75 m
  deep frame), narrows it where the round cabin bottom is narrower than the seat, leaves out a cushion with no room
  under the kitten (the Kite, the Harrier), and keeps its floor out of the pencil-thin very bottom of a round cabin.
  The seat pans' corners had stood 0.25 m through the belly.
- **Windows.** Those of the trial `cockpit_windows.py` v1, as builder windows: canopy panes and a windscreen cut from
  the side on A, B, G, F, I, J, the frame between them upright; the Albatross's three panes a side round an upright
  axis (a new window kind, `visor` in `build_cockpits.py`) and a side window for each rear seat. D, E as they were.
- **Canopies.** Cut round the new panes, their lower edge 10 cm under the sill (4.5 cm on the side-hinged inline ones).
  The Kite and the 1 m inline cockpit now open at the back like the Kestrel: hinged on the right rail, low at the body's
  widest line, their canopies swung into the body (`egress_test --design`: 18 and 13 triangles, the Kite's way out
  0.39 m). After the change every part passes: A 1.01, B 1.39, C 0.86, D 0.88, E 0.89, G 1.01, F 1.02, I 1.01, J 1.01 m.
- **The old set** is in `backup_before_owner_reshape_2026-11-28/` (design, unwrapped and baked files, and the staged
  `out/`), not in git.
- **Trap paid for that night:** rebuilding ONE cockpit inside `Cockpits_design.blend` (`blender -b Cockpits_design.blend
  --python build_cockpits.py -- G`) clears the tag table and saves only that cockpit's tags, so the unwrap of the others
  fails (`uv_cockpits.mark_seams: IndexError`). After a one-letter rebuild, rebuild all six before `--from uv`.
- **Done 2026-11-29 morning.** The overnight run was cut off while writing textures; one map came out zeroed
  (`C_outside_orm.png`, the Albatross), found by checking every PNG's header, and the Albatross was baked again. All
  nine pass `tools/check_cockpits.py`; the door test on the exported parts passes for all nine (A 0.92, B 1.10,
  C 0.80, D 0.83, E 0.84, G 0.89, F 0.78, I 1.07, J 1.01 m; H, not touched by this rebuild, came out "tight" at 0.75 for one seat).
  `tools/deploy_cockpits_ksa.sh` installed them in the game (in the white `heron` scheme), replacing the old set.

## 2026-11-29: the windows done again (v2), after the owner saw v1 in the game

"can you fix the window patterns and show me how they look on the 3d models in blender when you're done? some of them
look bad (panels not aligning, some windows too high etc.) can you redo them and show me?"

**What was wrong with v1, and why it got through.** v1 was judged once, as dark patches on bare skins, small, from two
angles, and then built, baked and installed without another look at the built parts. Looked at properly (below), it had
eight faults; `blender/owner_reshape.py`'s header lists them with what v2 does about each. In short: the Heron's
windscreen 26 cm too high for its lowered pilots; the Albatross's panes each with a sill and head of its own, its
paint edge through the glass, an access panel behind a window, two side windows of two sizes; canopy panes leaning
inside upright canopy seams; anti-glare panels and ring seams still where the OLD windscreens ended (a ring ran into
the Kestrel's and the Harrier's glass and stopped); inline windscreens running to the joining face; ears in the glass.

**How a window pattern is judged now.** `blender/cockpit_window_review.py` on the BUILT design file (seconds, Workbench):
the game meshes, glass dark and half clear, a kitten on every seat, square from the side, from above, from ahead and
two quarters; `tools/cockpit_window_review_sheet.py` makes a sheet a cockpit and one of all the sides. It also casts
rays from every pilot's eyes at the built pieces and prints what is seen through glass ahead, 45 degrees off and
abeam. `--baked` on a `*_game_baked.blend` shows the albedo, which is where paint edges, seams and access panels that
do not line up with the glass show. Trials are named and kept: `blender/renders/window_review_v1*`, `_v2a` to `_v2e`.

**v2, by cockpit** (what each pilot sees, degrees from level, lowest to highest through glass):

| Cockpit | Windows | Ahead | 45 off | Abeam |
| --- | --- | --- | --- | --- |
| A Kestrel | canopy and windscreen as v1, frames upright; seat 3 cm down for the ears | -5 to 80 | -23 | -26 |
| B Harrier | the same, two canopy panes | -5 to 80 | -22 | -25 |
| G Kite | the same, and its ground windows | -10 to 80 | -56 | -26 |
| F Inline 1 m | the same, windscreen 0.30 m short of the front face; seat 4 cm down | +5 to 80 | -22 | -26 |
| I Inline 2 m | the same (0.12 m short: the part is 2.2 m long); seat 1 cm down | +8 to 80 | -7 | -15 |
| J Inline 3 m | the same; seat 2 cm down | +7 to 80 | -13 | -15 |
| C Albatross | `albatross_band`: three panes a side on one sill and one head line; front seats 5 cm down | -8 to 12 | -20 to 37 | -22 to 42 |
| D Heron | his Mi-8 pattern 33 cm lower (26 for the eyes, 7 more: trial e) | -30 to 57 | -27 to 57 | -10 to 44 |
| E Pelican | unchanged | -20 to 26 | -35 to 23 | -38 to 60 |

Trials that failed, so they are not tried again: the Albatross with its picked B-1B pattern 35 cm lower (v2a: panes a
metre ahead of the pilots, nothing abeam); the Heron's pattern moved 10 cm aft (v2d: the crown is higher there and the
panes went UP, abeam from 6 degrees over level).

**Not cured by windows.** The Kite's kitten sits on the cabin's liner already, so its seat cannot go down, and its ear
tips are 5 mm inside the outer skin: in the glass. It wants 3 cm more canopy height, which is the owner's shape. The
three inline pilots' eyes are at or under the top of the body ahead of them: nothing under 5 to 8 degrees over level
ahead, whatever the glass.

**Kit.** `cockpit_kit.Kit.box` cuts an upright box off where the cabin is wide enough for its foot: with the floor
0.72 m down in the Albatross's round belly, consoles and desks stood 0.19 m through the hull.

### The same day: two of his meshes made again (the Kite, the 2 m inline cockpit)

Shown the baked set in Blender (`blender/Cockpits_windows_v2_look_a.blend`, from `cockpit_kittens.py -- --blend`), the
owner: "the jump jet (i think Kite Shell) and Inline2 Shell need some work on the meshes. the jump jet cockpit has ears
sticking out and i did a bad job on the mesh for the 2m." Taken as a request (he was not asked): under a glossy light
his Kite cage has a crease behind the canopy, his 2 m cage a lumpy hump with a dip behind it, and the Kite's kitten
cannot sit lower.

`blender/cockpit_cage_smooth.py -- G I` (its header has the method) designs each canopy again as one smooth shape sized
from his, checks the kitten's head against it, fits a new regular cage, and writes `blender/cages/owner_cages_v2.json`
(v1 with those two cages replaced; `owner_reshape.SOURCE` takes the newest) and `blender/cages/Cages_v2_smoothed.blend`
(new cage, his own hidden beside it, kitten).

| | Shape | From his surface | Head inside the skin |
| --- | --- | --- | --- |
| Kite | the body's top half one superellipse to his top line, shoulders squared to n = 3.75 | 48 mm rms, +108 at the shoulders | 44 mm (wanted 34; was 5) |
| Inline 2 m | a dome on the cylinder as wide as his hump, flat-topped (p = 6) | 16 mm rms, +41 / -47 | 56 mm |

Two ways that did NOT work, so they are not tried again: smoothing the difference between his surface and the formula
(the 2 m's hump stayed wavy), and adding a local swelling where the head wanted room (two bumps over the Kite's ears,
and with a square-edged need field the loop never met it and pushed the skin 9 cm out).

Traps: `cockpit_kittens.py -- --blend` must make the colour map the ACTIVE image node of each material (solid view
showed the roughness map: every part yellow) and pack the textures (the next export writes over the staged ones under
an open Blender). A bake run stopped half way is restarted with `--from uv`; one was lost to the computer sleeping
(the owner's `1d_personal_projects/KeepAwake.py` now runs during long bakes).

**State, 2026-11-29 afternoon.** All nine rebuilt, unwrapped, baked and staged with windows v2 and the two smoothed
meshes; `tools/check_cockpits.py` passes for both sets and the door test passes for all nine (A 0.91, B 1.10, C 0.80,
D 0.83, E 0.84, G 0.89, F 0.78, I 1.07, J 1.01 m). Review pictures: `blender/renders/window_review_v3_baked/`. The
owner's look: `blender/Cockpits_windows_v2_look_b.blend`, loaded into his open Blender. **Not installed in the game**:
the game still has the first set (v1), until he has judged this one. `bash tools/deploy_cockpits_ksa.sh` installs it.

**Later the same afternoon: checked against the built parts, the Albatross's ears, installed.**
`cockpit_kittens.py -- --study --out blender/renders/cockpits_kittens_v4` measures every head against the STAGED
parts' own inner faces (glass and liner), which is the check that counts: `head_room` works from the outer skin
alone. It found the Albatross's left pilot with an ear tip 5 mm into the wall's liner: his ears are beside the 50 mm
WALL over the band of panes, not under 24 mm of glass. `HEAD_CLEAR_AT = {"C": 0.046}` and `HEAD_DROP_MAX = {"C":
0.08}`: the front pair is 7 cm down (was 5), nothing is through anywhere, and the pilots still see 8 degrees under
level ahead and 22 abeam. Clearances to the built inner faces now: A 13 mm, B 7 and 36, C 0 and 6 (front), 48 and 55
(rear), D 11 and 24, E 46 and more, G 12, F 4, I 31, J 11. Small, and none negative.

The six nose cockpits were rebuilt and rebaked for it; both sets pass `tools/check_cockpits.py`, the door test passes
for all nine. **Installed in the game** by `tools/deploy_cockpits_ksa.sh` (in `heron`), replacing the first set. The
owner's look is now `blender/Cockpits_windows_v2_look_c.blend`, loaded into his open Blender.

**Accepted.** The owner, 2026-11-29, having looked at the set in Blender: "looks good".
