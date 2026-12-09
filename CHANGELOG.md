# Changelog

## 0.5.4 (2026-12-09)

- **T takes the current heading and climb.** Each press of T (flight assist on) sets HEADING's heading and climb
  to the ones the craft is flying, so the hold no longer pulls a fast craft back to an old target. The climb is
  no longer limited to 15 degrees either way when it is taken.
- **LOCK** on the flight panel, above SYNC: with it on, T leaves the heading and climb as set.
- A press of T with HEADING selected now engages HEADING for the craft flown. It no longer asks for HEADING to be
  clicked again for each craft.
- Brighter text in every panel, to match the flight panel.

## 0.5.3 (2026-12-09)

- **Four sample aircraft come with the mod:** Concordia, K15, K20_Harpia and Albatross. On its first start the
  mod copies them into your vehicle library, once each: a craft you delete stays deleted, and a craft of yours
  with the same name is never overwritten. They are also in the repository's `craft/` folder, and as
  `SampleAircraft.zip` on each release for players who only want the aircraft.

## 0.5.2 (2026-12-08)

- **No more crash when resizing the window with many mods.** KSA holds at most 1024 textures on the graphics card,
  for the game and every mod together, and loads every mod texture at start. With this mod, its cockpits and
  Launch Facilities, the table was 969 full, and resizing the window ran it out and closed the game. The mod's
  textures now go on the graphics card only while a part wearing them is drawn, and come off again after two
  minutes unseen. The table now sits near 600 of 1024. A part seen for the first time can cause a very short pause.
- **The kite paint scheme is retired.** The five schemes left are kestrel, harrier, albatross, heron and pelican.
  Craft saved in kite still load, in the default kestrel paint.
- Bridge command `textures` reports how full the texture table is (for testing with KsaBridge).

## 0.5.1 (2026-12-08)

- **All the mod's parts in one place.** The editor's parts list has a category of its own, **PROC AERO**, holding
  every wing, engine, intake, landing gear, cockpit and fuselage module. They were spread over the stock Capsules,
  Engines, Fuel Tanks, Landing and Structural categories. Each part keeps its old rules (which parts can be the
  root part, face snapping, the diameter filter), so building works as before.

## 0.5.0 (2026-12-08)

- **Now Rhenium Aerospace Procedural Aeronautics**, the label Rhen publishes his KSA mods under. The folder, the DLL
  and every part id keep the name ProcAeroParts, so saved craft load as before.
- **One folder.** The cockpits and fuselage modules are now inside `ProcAeroParts`. When updating, **delete the old
  `ProcAeroPartsCockpits` folder** and its line in `manifest.toml`, or every cockpit part is there twice.
- **The Cape airfield moved to Rhenium Aerospace Launch Facilities** (the electromagnetic catapult on Kilimanjaro
  and the Cape airfield, https://github.com/Rhen150/RhensSpaceLaunchCatapult). **Delete the old `RhensCapeAirfield`
  folder** before installing it, or the airfield is placed twice.
- **Works in a Borea instance.** The mod kept its settings, logs and reports in `Documents\My Games\Kitten Space
  Agency` by a fixed path, so in a Borea instance (a game profile in a folder of its own) it read and wrote the
  wrong folder. It now asks the game for the profile folder, which StarMap moves to the instance.
- The release zip is `ProcAeroParts-<version>.zip`, one folder, as mod managers expect.

## 0.4.0 (2026-12-08)

- **Mirror buttons on the part.** In the editor a part placed with symmetry shows a mirror button for each axis
  under it; a click mirrors the part across that plane, and the buttons can be combined. Wings, ducts and other
  parts get the mirror image of their shape where the count of planes makes it the other hand.
- **The editor froze for minutes** the first time a fuselage module was placed in a session (a landing-gear layout
  search ran on the game's main thread). Fixed.
- RATE: the ASSIST row is split in two. **PITCH** is the pitch rate a full pitch key asks for, 3 to 100 deg/s
  (default 30); **STALL** is the stall protection, 0 to 100 %, shared with HEADING.
- The G limit for pitch and yaw can be set up to 50 g (was 20) and starts at 18 g (was 6). Craft with a value
  saved keep it.
- **The stall is rounder.** Lift bends over before the peak and falls off without a corner past it, more gently on
  swept and low-aspect-ratio wings; a stalled control surface keeps some effect. The limiters all hold a share of
  the same stall angle.
- **The Cape airfield lights up at night**: runway edge, centre line and threshold lights, taxiway lights, guard
  lights, obstruction lights and the hangar floodlights.
- **AUTOLAND knows the Cape's three runways**, and the bridge command `autoland go` picks the nearest runway at least
  2 km long.
- The Cape airfield package no longer reads files from an installed Rhen's Space Launch Catapult beside it.
- **The stall limiter no longer hunts on brisk aircraft.** On a craft whose nose answers fast (the Harpia) it cut the
  stick in and out about twice a second in a hard pull; it now holds at the limit.
- **SAVE REPORT** (bottom of the FLY tab): one zip with the craft, the last 2.5 minutes of the flight recorder, the
  versions, mods, settings and logs, for bug reports. Your user folder name is taken out of it.
- The plume preview test window is gone.

## 0.3.0 (2026-12-08)

- **The Cape airfield**, a separate optional folder (`RhensCapeAirfield`): a military-style airfield with eight
  hangars, an airship hangar and runways 09R, 09L and 06, every one a launch site where a craft starts on its wheels.
- **Spontaneous rolls at the stall fixed.** Angle-of-attack and sideslip limiters (FLY tab, on by default) hold the
  wing under its stall angle and the craft out of a sideslip spin; the engine gimbal is held while the sideslip
  limiter works, and the roll stick is eased when it feeds sideslip.
- **Mirrored fins stacked in one place fixed.** A fin attached with symmetry to one of a mirrored tailplane pair put
  hidden extra fins on top of each other, all of them lifting. The editor now places them right, and
  `tools/unstack_mirrored_fins.py` repairs craft saved with the fault.
- Wings: the lift is spread along the span by Schrenk's method over 24 strips a wing (was 6), so each planform
  stalls where a real one does; wing collision shapes are now built by the mod and fit the wing.
- RATE: a new law flown on the heading hold's loops, and an **ASSIST** row that sets its strength (0 is direct).
- HEADING: its own **ASSIST** row for the stall protection on the climb (0 is none); the climb can be set from
  -90 to +90 degrees (was 30).
- Jets: the game's G-load throttle cap no longer limits a craft whose engines are all the mod's jets.
- Flight panel and editor window redrawn: a top bar with icons and a menu, and settings that are kept.
- Landing gear: taxi motors (the TAXI button on the WHEELS tab) to move on the ground without engine thrust.
- Paint schemes for the jet engines; intakes of their own size; mirrored intakes wear the mirror image of their shape.
- Performance: textures ship as compressed KTX2 (about a quarter of the video memory of 0.2.0), the landing gear no
  longer rebuilds its bounds every step, and the mod skips craft that carry none of its parts.
- A flight recorder writes `procaeroparts_roll_*.csv` to the game's logs folder after an uncommanded roll.

## 0.2.0 (2026-12-01)

- Wings are flown as six slices along the span: the stall spreads from where the wing meets the air steepest, twist
  (washout) now counts, and a rolling wing damps the roll along its whole span. One point per wing made a half-wing
  stall all at once and snap the craft over.
- The heading hold flies the take-off: HOLD HEADING, T and the throttle past half on the runway (see the README).
- Automatic landing: gentler height corrections on the circuit and glide path, so a craft that answers slowly no
  longer swings up and down the approach.
- Heading hold: T takes the current heading and climb; a SET GUIDANCE menu with heading, climb, bank, turn rate and
  key-rate steppers; stall look-ahead and gentler glide when slow.
- Example craft: SimplePassenger_007 (NACA 2412 main wing with 4 degrees of washout) replaces SimplePassenger_004.

## 0.1.0 (2026-12-01)

First public release, for KSA v2026.11.16.5901 and StarMap 0.5.4.

- Procedural wings with built-in control surfaces and an all-moving variant; editor window and drag handles.
- Eight landing gear designs in pods with strut, tyre, brake and steering physics, door sequencing, per-gear control,
  stored state, start-retracted option, and landing on launch pads and runways.
- Jet engines in five families and thirteen sizes, with intakes, procedural ducts, plumes and contrails.
- Nine crewed cockpits, inline cockpits, crew cabins and a modular bay frame with crew, fuel and gear halves; six
  paint schemes as editor variants.
- Flight panel: G limiter, stability assist (RATE), heading and climb hold (HEADING, works to 30x warp on most craft),
  automatic landing, and a jets readout.
