# Changelog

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
