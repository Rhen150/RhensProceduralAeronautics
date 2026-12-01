# Paint schemes for every part family

Owner, 2026-11-27, on a list that said only the new cabin modules would get paint: "for the paint
schemes, all parts will need paint schemes including gear fairings, wings and engines."

Read as (the reading is the coordinating session's): every part family carries paint the way the
cockpits do, and the schemes agree across families, so a craft built from a cockpit, cabin
modules, gear fairings, wings and engines reads as one aircraft. Until then each family had its own
look: six cockpits in six palettes, white fairings, cream engines with a red or blue ring, grey
wings.

State, 2026-11-27: the scheme set is drawn and repaints exist for the wing, every gear fairing
and every engine sheet. **No scheme is wired into the game, and the owner has not picked which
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

S1 and S6 are close to one scheme (two greys). The recommendation put to the owner is to keep four:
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
  part is about 160 more albedo maps. The owner picks from the trial sheets.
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
  pipeline, in a scene that holds the owner's hand edits. Not started; put to the owner.
- **The gear itself** (struts, wheels, hardware: the `asm_*` sheets) is not painted in a scheme. It
  is bare and anodised metal, primer and rubber on every aircraft, and was left as baked.

## The owner's own list (added 2026-11-27 by the cockpits' session; the session that wrote this file could not be reached)

Typed by the owner to the cockpits' session: "don't forget stealth grey for all of the parts", then:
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
