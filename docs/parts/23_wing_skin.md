# The wing's skin: a real texture for the procedural wing

Owner, 2026-11-27, on the paint schemes: "all parts will need paint schemes including gear fairings,
wings and engines." Until then the wing and its built-in surface wore a 64 px sheet of one flat grey
(`tools/gen_wing_assets.py`, "a plain skin until the wing's look is done"), mapped through one cell of
the palette (`Palette.Uv(Cell.WingPaint, ...)`).

State, 2026-11-27: the unwrap, the painter and the three maps are in the tree. 604 of 604 offline
tests pass and `src/ProcAeroParts.Ksa` builds. **Not yet looked at in the game.**

Picture: `blender/WingSkin_v1.png`.

## What the difficulty was

A wing is rebuilt by the game at whatever size the player picks (span 0.5 to 60 m, chord 0.2 to
30 m), so:

- its unwrap has to come from the generator, never from Blender (the rule in
  `~/.claude/docs/modelling_workflow.md`, "anything the game builds at run time must get its UVs from
  the same code");
- the unwrap cannot be in metres: there is one sheet and no largest wing;
- nothing in it may depend on size, or one sheet would not serve every wing.

## The layout (`src/ProcAeroParts/Geometry/WingSkin.cs`)

In shares. Across the sheet: span share, root at the left. Down the sheet: the way round the
section, unfolded about the leading edge.

| Rows of the sheet (v, glTF) | What | Folded at |
| --- | --- | --- |
| 0.005 to 0.685 | the panel: upper trailing edge at the top, lower trailing edge at the bottom | the leading edge, v = 0.345 |
| 0.705 to 0.955 | the built-in surface, the same way round, along its own span | its nose's front, v = 0.830 |
| 0.965 to 0.995 | a plain dark strip: end faces, and the cove the surface turns in | |

Span runs across u = 0.005 to 0.995 in all three.

Consequences, each of them wanted:

- **A line at a chord share follows the wing.** The leading edge is one row of the sheet whatever the
  taper and sweep, so the leading-edge skin, the spar lines and the stripe are straight rows in the
  painter and correct on a delta.
- **One seam.** Folding about the leading edge leaves only the trailing edge as a seam on a panel.
  The old mapping projected through the wing, so both surfaces wore the same texels.
- **Not mirrored.** Seen from outside, the sheet reads the same way round on the upper and the lower
  surface (upper: trailing edge at the top of the chart; lower: at the bottom). A Blender unwrap
  would give that too, and it keeps a normal map's green channel the way the baked parts have it.
  A wing with the Mirrored bit is the mirror image of all of it, as every mirrored part is; KSA's
  shader builds its frame from the UVs' slopes, which is what lets a mirrored part shade right.
- **Texel density depends on the wing.** A 6 m by 2.5 m panel gets about 340 px per metre along the
  span and 280 along the chord, stock KSA's density. A 20 m wing gets 100. That is the price of one
  sheet for every size and was accepted for the jets' scaled sizes too.

### The seam vertices

`Loft.Build` joins closed rings with one vertex a point, so a chart that folds round the section
would stretch its last band right across the sheet. `WingSkin.Skin` lofts one run of a panel in
bands: the chart's band (trailing edge, over the top, leading edge, back underneath), the cove's
band, and the two end faces. The trailing edge is in the chart's band twice and a cove's two lips
are in two bands each. Normals are still worked out round the closed ring, exactly as `Loft` does,
so the doubled vertices shade as the single one did.

| Piece | Vertices before | Now | Pool |
| --- | --- | --- | --- |
| Panel, no surface | 160 | 164 | Large, 768 |
| Panel with a built-in surface (three runs) | 464 | 478 | Large, 768 |
| Built-in surface | 112 | 116 | Medium, 256 |

Positions, normals and triangle shapes are unchanged. `WingParts.cs` copies `piece.Uvs` into the
slot mesh as before; no game code changed.

Not changed: `ControlSurface.Build` (the separate surface part). The game does not ship it (both
wing parts are built by `WingPanel.Build`), and it still maps to the palette. If it is ever shipped
it needs `WingSkin.Surface` for its skin and a patch of the sheet for its hinge rod.

## The painter (`tools/wing_skin.py`)

    python tools/wing_skin.py                 # the three maps into src/ProcAeroParts.Ksa/Textures, scheme "plain"
    python tools/wing_skin.py --scheme heron  # another scheme's colours
    python tools/wing_skin.py --all --out <folder>   # also every scheme's albedo, the paint id map and the shading map

Pure numpy and Pillow, about 15 seconds, no Blender. It carries the layout's numbers; the test
`TheSheetsLayoutIsWhatThePainterWasToldItIs` holds them on the C# side.

What is on the sheet:

- the leading-edge skin (4.5 % of chord, both surfaces): bare metal, rubbed along the span, in four
  lengths with butt joints;
- spar lines (upper at 25 and 62 % of chord, lower at 30 and 70 %) and rib lines (eight bays above,
  six below), each a groove in the normal map with a dark line and soft grime in the albedo and a row
  of flush fasteners either side;
- four access panels underneath, with fasteners round them;
- a closing strip at the trailing edge;
- on the surface: two ribs, a nose skin, a spanwise line, a trim tab let into the trailing edge,
  and its round nose shaded where it sits in the cove;
- wear: broad tone, streaks running back along the chord (stronger underneath), rougher where
  dirtier.

**Nothing belongs to a root or a tip.** Players join panels end to end, so a walkway or a tip band
would turn up in the middle of a wing. What runs along the span carries on from one panel into the
next (`blender/WingSkin_v1.png`, "two panels end to end").

Everything is drawn in texels and at least 2.6 texels wide, the rule from
`docs/parts/13_bake_detail.md`. Because the layout is in shares, a line is as wide in metres as the
wing is large: 8 mm on a 6 m panel, 8 cm on a 60 m one. Fasteners are round only where the wing's
texels are square; on a very long thin wing they are ovals.

The normal map is made from a height field with green up the image, the way Blender bakes it and
the way every baked part of the mod has it.

## Paint schemes

The sheet is painted from two things: which paint each texel wears (leading edge, upper paint,
belly, stripe, surface, surface belly, edge) and how it is shaded. A scheme is a colour for each.
The shipped albedo is "plain": the white of the jets' casings above, grey underneath, no stripe.
`--all` writes the other six, named after the cockpits whose colours they are
(`blender/PaintSchemes_v1.png`): kestrel, harrier, albatross, heron, pelican, kite. Which of them
ship, and as what (KSA has `<Variants>` on a part), waits for Rhen's pick.

### In the game (2026-12-06)

Rhen: "we don't have the other textures set up for the wings". Both wings (the plain one and the
all-moving one) now come in the six cockpit palettes besides their own plain paint, picked the way a cockpit's
scheme is: the arrows and dots under the wing's picture in the parts list.

    python tools/wing_skin.py --schemes    # each scheme's albedo into src/ProcAeroParts.Ksa/Textures, and an ORM where it needs its own
    python tools/gen_wing_assets.py        # the part files; a scheme is listed only when its sheet is there

- Each scheme is a variant part, `ProcAeroParts_Wing_<scheme>` with `Parent="ProcAeroParts_Wing"` (and the same
  for `ProcAeroParts_WingMoving`). It inherits the connector and everything the game-data file patches onto the
  wing, and has its own two sub-parts, `ProcAeroParts_Wing_<scheme>_Panel` and `_Surface`, drawn with the
  scheme's material. How the game treats variants is written up in `tools/paint_variants.py`.
- **The plain wing stays the head of the list**, so craft built before keep their look. The cockpits' head is
  heron; the wing's heron is the plain paint with heron's stripe. That choice is Claude's, not reviewed.
- Harrier and albatross paint the leading edge where the others leave it bare metal, so they have an ORM map of
  their own (metal 0 there). The rest share the plain wing's ORM. The normal map is shared by all.
- Code: `WingParts.IsWingId` knows a wing by its name or its name with a scheme after it (`Is`, `IsMoving`, the
  parts list's picture in `JetThumbnailHook`). A sub-part's name still has to END in `_Panel` or `_Surface`
  (`PieceOf`). A slot's mesh is drawn through one `PartModel` for each paint it has worn (`Slot.Models`): with
  one a slot, a slot handed on to a wing in another scheme would have kept the first wing's paint.
- Eight more 2048 px sheets in the mod's folder (six albedos, two ORMs).
- Seen in the game 2026-12-07: the craft `WingSchemeTest` in the vehicle library is SimplePassenger_016 with
  its ten wings in the six schemes (main wing heron, tailplane kestrel, fins harrier and albatross, struts
  pelican and kite). It loads with all its parts, each wing wears its own paint, and it flies on them. Not
  seen: the arrows under the wing's picture in the editor's parts list, and the all-moving wing's schemes.

## Tests (`tests/ProcAeroParts.Tests/WingSkinTests.cs`)

Every vertex lies in a chart; no triangle runs from one chart into another; none is folded to a
line on the sheet; upper is the chart's top half and lower its bottom half; the sheet is not
mirrored on either surface; the layout is the same at every size; the leading-edge row of the sheet
is on the leading edge of a tapered, swept panel.

## Not done

- **Not seen in KSA.** To check on the first launch: a groove reads as a groove on both the base
  wing and its mirrored copy, the leading edge is bright metal, and the surface's chart follows it
  when it turns.
- The ducts still wear a patch of plain paint on the intakes' sheet, with no skin lines. Why that
  was left, and what it would take, is in `docs/parts/24_paint_schemes.md`.
- The parts list's picture of a wing is a plain slab with every UV at one point; it shows as
  upper-surface paint.
- ~~No scheme is wired into the game yet.~~ Wired 2026-12-06, see "In the game" under "Paint schemes".
