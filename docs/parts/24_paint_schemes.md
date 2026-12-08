# Paint schemes for every part family

Owner, 2026-11-27, on a list that said only the new cabin modules would get paint: "for the paint
schemes, all parts will need paint schemes including gear fairings, wings and engines."

Read as (the reading is the coordinating session's): every part family carries paint the way the
cockpits do, and the schemes agree across families, so a craft built from a cockpit, cabin
modules, gear fairings, wings and engines reads as one aircraft. Until then each family had its own
look: six cockpits in six palettes, white fairings, cream engines with a red or blue ring, grey
wings.

State, 2026-11-27: the scheme set is drawn and repaints exist for the wing, every gear fairing
and every engine sheet. **No scheme is wired into the game, and Rhen has not picked which
schemes ship.** The cockpits and cabin modules bake a paint id map and a shading map beside their
albedo (`blender/bake_cockpits.py`, `blender/bake_modules/`), which is what their repaint will use.

Pictures: `blender/PaintSchemes_v1.png` (the six schemes, flat drawings, codes S1 to S6),
`blender/PaintSchemes_v2.png` (three of them on the real wing, a fairing and three engines, codes R1
to R4), `blender/WingSkin_v1.png` (W5 to W8).

## The schemes

They are the six palettes the cockpits already wore (`blender/cockpit_specs.py`), so nothing made
before is thrown away and each cockpit is the first part of its own scheme. Colours are linear, as
in the specs.

| Code | Name | From | Paint | Belly | Stripe | Leading edge of a wing |
| --- | --- | --- | --- | --- | --- | --- |
| S1 | kestrel | cockpit A | 0.36, 0.39, 0.42 | 0.50, 0.53, 0.56 | none | bare metal |
| S2 | harrier | cockpit B | 0.105, 0.115, 0.125 | 0.17, 0.18, 0.19 | 0.62, 0.50, 0.04 | dark |
| S3 | albatross | cockpit C | 0.66, 0.67, 0.66 | 0.035, 0.035, 0.04 | none | dark |
| S4 | heron | cockpit D | 0.70, 0.70, 0.68 | 0.55, 0.56, 0.56 | 0.70, 0.17, 0.02 | bare metal |
| S5 | pelican | cockpit E | 0.20, 0.25, 0.30 | 0.48, 0.51, 0.53 | 0.72, 0.56, 0.05 | bare metal |
| S6 | kite | cockpit G | 0.27, 0.31, 0.35 | 0.46, 0.50, 0.53 | none | bare metal |

The same table is in `tools/wing_skin.py` and `tools/paint_schemes.py`; a change goes into both and
into the specs.

S1 and S6 are close to one scheme (two greys). The recommendation put to Rhen is to keep four:
S1, S3, S4, S5.

What each family does with a scheme:

| Family | Paint | Belly | Stripe |
| --- | --- | --- | --- |
| Cockpit, cabin module | above the belly line | below it, the angle round the section its spec gives | band rings at its stations |
| Wing | upper surface | lower surface | a line behind the leading-edge skin, the whole span |
| Control surface | the wing's, 0.88 as bright | the same | none |
| Gear fairing | none: it hangs under the craft | all of its outside | none |
| Engine | the casing | none | the casing's ring |
| Intake | its outside | none | none |

## How a finished sheet is repainted (`tools/paint_schemes.py`)

    python tools/paint_schemes.py --mod src/ProcAeroParts.Ksa --out blender/paint_schemes
    python tools/paint_schemes.py --mod src/ProcAeroParts.Ksa --out <folder> --scheme heron --only shell_asm_twist,Jet_turbofan

A baked albedo is paint times shading: grime in the seams, wear, the bake's own variation. The
fairings and engines were baked before the schemes and have no map saying which texels are paint,
so it is read back from the sheet:

- **candidates** are texels that are colourless (chroma under 0.12), not metal (the ORM's blue
  under 0.35) and not near black;
- **the paint** is the commonest brightness among them (white on a turbofan's casing, mid grey on
  the hybrid's), and a paint texel is a candidate within 0.55 to 1.6 of it. Darker than that is a
  seam's shadow or another material and is left alone;
- **the accent** (engines only) is what is strongly coloured (chroma over 0.45) and not metal: the
  casing's ring. On a fairing strong colour is the zinc-chromate primer inside the bay, so fairings
  have no accent.

Each paint texel's shading is its brightness over the paint's usual brightness; its new colour is
the scheme's colour times that. So every seam, fastener and streak stays where the bake put it.
Under a very dark paint the shading's contrast is cut back a little, or grime would read as dust.
Everything that is not paint (bare metal, the hot section, rubber, primer, dark structure, the
small pale placards on an engine's casing) is the baked texel, untouched.

Only albedo is written. Roughness and metal are shared by every scheme: none of the paints is metal,
and they are within 0.42 to 0.50 rough with one exception. The albatross's black belly is 0.70 rough
on its cockpit, so a fairing in that scheme, which keeps its own baked roughness, is a little
glossier than the belly it sits under. A scheme's own ORM sheet would close that; it was not made.

Checked on the models, not only on the sheets: `blender/scheme_proof.py` opens a part's baked
.blend read-only in a background Blender, points its albedo at a scheme's repaint and renders it
(`blender -b <baked.blend> --factory-startup --python blender/scheme_proof.py -- <jets|shell>
blender/paint_schemes <out> orig,heron,pelican,albatross`). It never saves the file.

What the read-back finds, for the record (share of the sheet):

| Sheet | Paint | Accent |
| --- | --- | --- |
| shell_asm_twist, bogie, nose, nose_l, trail, c5_nose | 49 to 58 % | none used |
| shell_asm_bogie6_outside, c5_main_outside | 76 to 79 % | none used |
| Jet_turbofan, turbojet, combined, combined_small | 22 to 23 % | 0 to 1.4 % |
| Jet_bigjet_outside, combined_large_outside, combined_huge_outside | 30 to 31 % | 0.3 to 1.7 % |
| Jet_hybrid | 10 % | none |
| Jet_intakes | 46 % | none |

The inside sheets of the three two-sheet fairings and of the large engines are not repainted:
nothing on them is outside paint.

## A sheet with a paint id map (cockpits, cabin modules, the wing)

No guessing: the colour is the scheme's colour for the texel's id, times the shading map
(`paint_schemes.from_ids`; `tools/wing_skin.py --scheme <name>` for the wing). New parts should all
be made this way: one more emission pass at bake time is cheaper than reading paint back later.

## Getting schemes into the game: not done

KSA has no tint on a vessel material (`PbrMaterial` takes Diffuse, Normal, AoRoughMetal and an
optional Emissive; checked in `Content/Core/*Assets.xml`, 2026.11.16). It does have **variants**: a
`<Part>` may list other parts under `<Variants>` (the stock fuel tanks list their lengths so). A
scheme can therefore be a variant part that names the same meshes with a material whose Diffuse is
the scheme's albedo. That is XML only, written by the generators (`tools/gen_ksa_xml.py`,
`gen_jet_xml.py`, `gen_wing_assets.py`, `gen_cockpit_xml.py`); no game code.

Not done, and why it waits:

- **Which schemes.** Every scheme kept is one more 2048 albedo for each outside sheet (about 40
  sheets across the mod). The mod ships PNGs; stock ships compressed KTX2. Four schemes on every
  part is about 160 more albedo maps. Rhen picks from the trial sheets.
- **How variants behave in the editor** (whether a variant keeps a procedural part's shape, how
  the list is shown) has not been tried in the game.
- **The ducts and intakes are the plainest outside surfaces in the mod.** A duct is spread over a
  small patch of plain paint on the intakes' sheet (`paint_uv` in `jet_intakes.json`), so it takes
  a scheme's colour with that sheet's repaint and needs no code, but it has no skin lines. A strip
  of its own was looked at (2026-11-27, with the jets' session's leave to edit `DuctGeometry.cs`)
  and not made: the intakes' sheet is 87 % used and its largest free rectangle is 654 by 12 px;
  squeezing the intakes' charts would change their UVs and pixels outside the jets' bake and export,
  whose stamps would then disagree with the files; and duct and intake share one mesh slot, so one
  material. The intakes are as plain as the duct (the pitot's painted outside is one white chart
  with four pale squares; 2.6 % of the sheet carries relief, against 4 to 10 % on the casings), so
  the two match. Bringing both up means laying the intakes' sheet out again with a strip reserved,
  adding skin lines to the bake sources and re-baking that sheet in `blender/bake_jet_engine.py`'s
  pipeline, in a scene that holds Rhen's hand edits. Not started; put to Rhen.
- **The gear itself** (struts, wheels, hardware: the `asm_*` sheets) is not painted in a scheme. It
  is bare and anodised metal, primer and rubber on every aircraft, and was left as baked.

**2026-12-06: the wing's six schemes are in the game**, as variants of both wing parts. See
`23_wing_skin.md`, "In the game". The engines' and gear fairings' repaints were still only trial sheets then; see the next section.

## Fairings, engines and intakes in the game: a pilot of one each (2026-12-07)

Rhen asked for one fairing, one engine and one intake, to see what it costs. Done for
`ProcAeroParts_Gear_nose` (its fairing sheet, `shell_asm_nose`), `ProcAeroParts_Jet_Hybrid` (sheet
`Jet_hybrid`, shared by the four hybrid sizes, of which only the 1 m one has variants so far),
`ProcAeroParts_Intake_Pitot_1p0m` and the procedural duct `ProcAeroParts_Duct` (both on the sheet
`Jet_intakes`). Six schemes each, the same six as the cockpits and the wing.

**The tool is `tools/part_schemes.py`.** In the pilot its table had one row a part; since the
rollout below it is `SHEETS`, one row a painted sheet. It repaints the sheet into
`Textures/<sheet>_<scheme>_albedo.png`, and writes the texture, the material, scheme copies of the
sub-parts drawn in that material, the variant parts and the head's `<Variants>` list into the same
file, between two marker comments. It runs after the generators (`gen_ksa_xml.py`, `gen_jet_xml.py`,
`gen_duct_assets.py`), which write the files whole and so drop its work. `--remove` gives the files
back byte for byte. Run twice, it writes nothing the second time.

**Two rules of the game's that cost the first launch** (`VariantFamilyCheck.cs`, KSA 2026.11.16):

- A sub-part that only a variant has may hold nothing but what is drawn (`PartModel`,
  `PartModelDynamic`, `PartModelGlass`, `MeshView`). Anything else is "variant drift": the game logs
  an error and strikes the variant off its head's list. The fairing's shell, the engine's casing and
  the intake each also held the part's collision box. The tool therefore moves that box up onto the
  part (a `<Components>` block on the `<Part>`, marked `<!--part_schemes-->`), where every variant
  inherits it, and leaves the old one in place inside a comment so `--remove` can put it back. It is
  the same box in the same place because these sub-parts sit at the part's origin, unturned; the
  tool stops with an error if one does not. `GearDrag.FrontArea` reads `SubtreeModules`, which
  includes the part's own modules, so the fairing's drag is unchanged.
- A sub-part the game-data file patches is left as the head's in every variant. The hybrid's nozzle
  gets its rocket nozzle (`BurnerNozzle`) in `ProcAeroPartsJetGameData.xml`; a copy of the nozzle
  under another id had no such patch, and all six engine variants "failed to load". The nozzle
  carries no paint, so nothing is lost.

**Code that knows a part by its id** strips the scheme first: `PaintSchemes.Head(id)`
(`Ksa/PaintSchemes.cs`), used by `GearParts.TypeOf`, `JetParts.FaceOf`, `TypeOf` and `IntakeArea`,
and `DuctParts.Is`. A duct a jet makes for itself takes the engine's scheme
(`DuctParts.TemplateFor`). Sub-part pieces are found by their Key in the part, which the variants
keep, so the nozzle flaps, gear doors and gimbals needed nothing.

**Seen in the game, 2026-12-07** (test window, `Cape_Runway_09R`): no content errors at load; a
copy of SimplePassenger_016 with wings, gear, engines and ducts all in kestrel, and one with them
mixed (harrier and heron engines and ducts; albatross, kestrel and pelican fairings), both stand on
their gear with the pieces in their colours. In the air with a stage fired, both kestrel hybrids
gave 44.4 kN and 0.941 kg/s each and the three cabin tanks drained evenly. Not seen: the arrows in
the editor's parts list, and the pitot intake part itself (the craft uses ducts).

**What the sheets take.** A fairing is painted in the scheme's belly colour. The 23 % of the
fairing sheet that reads as accent is the green primer inside the doors, and `repaint` leaves a
fairing's accent alone for that reason. The hybrid's sheet is 10 % paint and the intakes' 46 %,
neither with any accent area: they change base colour only. The 18 new albedo maps are 11 MB together; the game's load went from
29 s to 31 s.

## The rollout: every fairing, engine and intake (2026-12-07)

Rhen said yes the same day. All 8 gear types, all 20 engines, all 16 intakes and the duct now
have the six schemes: 45 parts, 270 variants, on 17 sheets (102 albedo maps; with the wing's six,
108 scheme maps, 74 MB; the mod's `Textures` folder is 242 MB installed).

**`SHEETS` replaces the pilot's `PARTS`.** A row is a part file, a material and a family. Every part
in that file with a sub-part drawn in that material is a head. The eight fairing sheets are
`shell_asm_<type>` (the `_outside` sheet where a fairing has two); the eight engine sheets are
turbojet, turbofan, combined, combined small, combined large outside, combined huge outside, bigjet
outside and hybrid; the intakes' sheet serves the 16 intakes and the duct. A part on two listed
sheets stops the script.

**Only pieces that carry paint are copied.** An engine's nozzle petals, struts, seals and bells are
drawn on the same sheet as its casing: 133 placed sub-parts on a turbojet, 149 on the big jet.
Copying every one for every scheme would be some 1,500 sub-part rows of bare metal. The tool reads
each sub-part's mesh from its `.glb`, looks its triangles up in the sheet's paint mask
(`paint_schemes.classify`), and copies the sub-part when 5 % or more lies on paint (`PAINTED`).
Measured: every casing 0.15 to 0.31, every fairing shell and door 0.36 to 1.00, every intake 0.22
to 0.35, everything else 0.00 to 0.04 (and the hybrid's nozzle 0.13, which is patched in the
game-data file and so never copied). On every engine that leaves the casing alone. glTF's V runs
down the picture, as image rows do; the fairings' outside sheets read 1.00 that way and 0.5 to 0.9
flipped. A sub-part whose mesh is in no `.glb` (the duct, built in the game) counts as painted.

**The engines do have accents.** The pilot's hybrid sheet had none, but the turbojet, bigjet and
combined sheets carry a stripe (0.3 to 1.7 % of the sheet), and it takes the scheme's stripe colour:
yellow in harrier, orange in heron, none in kite. Sheets checked by eye in one overview
(original, harrier, heron, kite for all 17).

**Cost.** `ProcAeroPartsJetAssets.xml` grew from 0.5 MB to 2.5 MB, because a variant lists every
sub-part placement of its head again. The game still loads in 30 to 31 s (29 s before any of this).

**Seen in the game, 2026-12-07**, no content errors at load, on copies of saved craft made by
`tools/scheme_craft.py <craft> <scheme>` (it renames the craft file's references to the scheme's
copies; the copies were deleted afterwards): Skylifter in harrier (large turbofans, six-wheel bogie
and C-5 nose fairings), Concordia in kite (four turbojets, ducts, long nose-gear fairings), JetTest_006
in pelican (big jet, duct, fairings), all standing on their gear, and a combined-cycle flyer in
albatross in the air with its engine giving 190 kN. Not seen: the arrows in the editor's parts list.

**Trap: the `icons` scenario mode through the bridge closed the game** three seconds after it was
asked for, with nothing in the mod's log and a crash in the game's own shutdown
(`AtmosphereRenderer.Dispose`) as the only trace. Not looked into. It was written to run at game
start from `scenario_ksa.sh batch`, and the mod now has 400-odd parts for it to show.

## Rhen's own list (added 2026-11-27 by the cockpits' session; the session that wrote this file could not be reached)

Typed by Rhen to the cockpits' session: "don't forget stealth grey for all of the parts", then:
"for some of them the colors might be very close, don't worry about making extra materials for
those. if i recall right they should all be compatible with the C130 scheme, the white, the stealth
grey and another im not remembering (if not 2)".

No list with those names was on disk, so the six schemes above are not the set he has in mind.
Added to `SCHEMES` here and in `tools/wing_skin.py`, colours the cockpits' session's and
**unreviewed**: `stealth` (0.098, 0.105, 0.112; under 0.150, 0.158, 0.165; FS 36170), `c130` (0.178,
0.191, 0.208 all over; FS 36173), `white` (0.80, 0.80, 0.78; under 0.62, 0.63, 0.63). None has a
stripe. On the wing their leading edges are painted (stealth: a lighter grey; C-130: black boots).

Trial repaints of every family in the three are in `blender/paint_schemes/` (the wing's in
`blender/paint_schemes/wing/`); the cockpits and modules come from their id maps
(`tools/paint_cockpits.py`), which also does his "very close, no extra material": a scheme's sheet
is written only if it differs from the sheets already kept for that part by 6 of 255 or more.
Picture: `blender/Modules_overview_stealth_v1.png`.

### His ruling, later the same day: the set is the six cockpit palettes

He asked whether the schemes were "white, slightly darker/blue white, sky blue top with grey-blue
belly and grey". That was a question about what already existed. The cockpits' session misread it
as a request, added an `offwhite` and a `sky`, and he answered: "i wasn't suggesting you make new
ones, i was just asking if those were the ones we already had, the colors look off now. the source
color should be the original cockpit color variations you made."

So:

- **The scheme set is the six cockpit palettes at the top of this file** (kestrel, harrier,
  albatross, heron, pelican, kite), with their colours as they are. No scheme's colour is to be
  invented; a new scheme comes from him.
- `offwhite` and `sky` are gone from both tables and their sheets are deleted.
- `stealth`, `c130` and `white` are **removed** (2026-11-28) from both tables, with the 115 sheets and
  pictures painted in them. They were that session's inventions; their colours are kept in a comment in
  `tools/paint_schemes.py` should he ever want them. His "stealth grey" is `harrier`, near black.
- The cockpits and the modules, which had only been repainted in the three inventions, are now
  repainted in the six (`python tools/paint_cockpits.py --scheme kestrel,harrier,albatross,heron,pelican,kite`).
  Every part in the scheme it was baked in comes back within 1 of 255 of its bake and gets no
  sheet (the "very close" rule), which is also the proof that the id and shade maps reproduce a
  bake. With the engines, fairings and wing done earlier by this file's own session, every painted
  family now has all six.
- Picture: `blender/Paint_schemes_compare_v3.png`, the cockpits and modules in the six (v3: the modules' stripes at a
  third of their first width, his word the same day; see `23_modules.md` "State").
- "Very close" is now judged region by region (paint, belly, stripe), not over the whole sheet: over the whole
  sheet a thin stripe was averaged away and Heron on a 3 m half was served by Albatross, which has no stripe.

## First use by Rhen, and two fixes (2026-12-07)

Rhen built `K15_002` in the editor: cockpit, wings and turbojets in harrier, gear in albatross, and reported
"the landing gear is a much darker black than the rest of the grey theme". Nothing was wrong with the
textures: every fairing sheet's paint sits on its scheme's belly colour to the third decimal (measured), and
albatross's belly is near black (0.035) by its palette. With the gear in harrier the fairings match the
cockpit's grey (seen in the game on a copy, saved for him as `K15_003`; `K15_002` was left as he made it).
The fault was that he could not tell which of seven variants was harrier. Two changes:

- **The scheme's name in the editor** (`Ksa/VariantNameHook.cs`). The game shows a variant as a count, "3/7".
  A postfix on `VehicleEditor.PartWindow.VariantCountText` (private, KSA 2026.11.16) makes it "3/7 Harrier"
  for a part in a scheme. The log line `patched PartWindow.VariantCountText` says the hook is in. The order
  is the same on every part: 1 plain, 2 kestrel, 3 harrier, 4 albatross, 5 heron, 6 pelican, 7 kite. Not seen
  on screen by me (the game's screenshot command does not work in the editor); put in on my own reading of
  the cause, for him to keep or have taken out.
- **A duct wears its engine's scheme, whatever its own part says** (`DuctParts.MaterialFor`, called where the
  duct's model is made in `BeforeDraw`). His two ducts were the plain white part on harrier engines: an
  engine's scheme can be changed after its duct exists, and `TemplateFor` only acts when the duct is made.
  Seen in the game on the unchanged `K15_002`: both ducts dark. A duct on no engine keeps its own material.

Left alone: the fairing's colour is the scheme's belly, as the table above has it. In harrier that is 0.17
against 0.105 for the paint, so a harrier fairing is a little lighter than a harrier wing's upper side and
equal to its underside.
