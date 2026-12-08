# Showcase aircraft: the mod's parts flown in the game (2026-11-28)

Rhen, 2026-11-28, once the cockpits and modules were installed: "can you make 3 different vehicles and fly
them using all of our proc-aero parts?" Then, watching the first three fly: "the current test aircraft you have
looks pretty lame, can you try making some aircraft loosely based off of real aircraft with what you can? mainly
we're showcasing the engines, intakes, wings and cockpits here." And as they flew:

- "only fly with one pilot cockpit at a time" (no inline cockpit behind a nose cockpit);
- "for future tests use the runway for aircraft" (`GEAR_LOCATION="site:Kilimanjaro_Runway"`);
- "make sure to match the colors of all the parts to one color";
- "the engines on the osprey are floating and need to be the bigger size" (taken to mean the high-wing
  transport; he did not say otherwise).

## State

| Craft | After | What it shows | In the game |
| --- | --- | --- | --- |
| `Showcase_Viper` | F-16 | Kestrel nose; one afterburning PAJ-10 turbojet with a chin intake; cropped delta wing, tailplanes, one fin | **flies a circuit and lands itself** on the runway (touched down 736 m along the strip, on its line, 18 of 18 parts) |
| `Showcase_Skylifter` | C-17, and the twin-engined Kawasaki C-2 | Pelican flight deck; high swept wing with two PAJ-20 turbofans (the 2 m ones) under it; T-tail on an upswept tail | **flies a circuit and lands itself** (touched down 436 m along, on its line, 18 of 18 parts) |
| `Showcase_Concordia` | Concorde | Albatross nose; slender low delta; four PAJ-10 turbojets under it behind ramp intakes; one fin; pointed tail | **flies a circuit and lands itself** (touched down 2 345 m along, 0.8 m off the line, 21 of 21 parts); the 150 s straight climb passes too (3 905 m to 7 629 m) |
| `Showcase_Blackbird` | SR-71 | chined Harrier nose; long slim body; delta wing; two PAJ-10 turbojets in the wing behind shock-cone intakes; a fin on each nacelle leaning inward | **not yet**: see "The Blackbird" |

The first three (`CabinFlyer_1m_Kestrel`, `_2m_Heron`, `_3m_Pelican`, `tools/make_cabin_aircraft.py`: Rhen's
canard flyer's proportions on a row of modules) all passed the 150 s flight at Kennedy and are what he called lame.
They are kept because they carry every module and prove a frame with its halves flies; they break the one-cockpit
rule (each has an inline cockpit behind its nose) and are not to be shown.

## How to build and fly them

    cd <repo>
    bash tools/deploy_cockpits_ksa.sh                      # the cockpits and modules into the game, in white (KSA closed)
    python tools/make_showcase_aircraft.py                 # the four craft into tools/testcraft/ and the game's Vehicles/
    GEAR_LOCATION="site:Kilimanjaro_Runway" GEAR_TIMEOUT=900 bash tools/scenario_ksa.sh Showcase_Viper autoland --no-deploy

- **Always `--no-deploy`.** Without it the script rebuilds the main mod from `src/`, which holds another
  session's work.
- **One craft a launch** when a failure is possible: a part coming off ends a batch with "The shapes registry
  cannot be mutated ...", and the craft after it never run.
- `autoland` (a take-off, 700 m of climb, then the mod's automatic landing back onto the strip) takes about
  ten minutes and needs `GEAR_TIMEOUT=900`. `flight` (150 s straight ahead) flies into Kilimanjaro unless the
  craft climbs fast: the Viper and the transport were both lost that way while flying perfectly well.
- `spawn` stands a craft on the runway and prints its wheel loads: thirty seconds a craft, batch them.

## The balance is measured

`tools/make_showcase_aircraft.py` reckons each craft's centre of mass from the parts' masses, and it was wrong by
0.25 m (the 1 m craft) to 0.66 m (the larger), always too far forward: two craft sat on their tails. So:

    python tools/make_showcase_aircraft.py --calibrate     # main gear well back
    GEAR_LOCATION=... bash tools/scenario_ksa.sh batch Showcase_Viper:spawn ... --no-deploy
    python tools/showcase_calibrate.py                     # wheel loads -> tools/showcase_com.json
    python tools/make_showcase_aircraft.py                 # every build adds the measured offset

Do this again after any change that moves weight (engines, body sections, fuel). A change of wing position
alone is followed by the model.

## What the flights taught (each one cost a launch)

1. **Nobody lifts the nose: the wing is set at an angle.** With the main wheels close behind the centre of mass
   the Blackbird came up so hard it broke its tail on the runway; with them further back the Viper's tailplanes
   (10 degrees is all the test's 0.4 of the stick gives) did not lift its nose at all; and a tail strong enough
   to lift it made the stability assist swing the craft harder and harder once it was fast. As Rhen's own
   flyer does, a craft leaves the ground by itself: the wing is set `incidence` degrees nose up on the body, the
   body stands `ground` degrees nose up on its gear, and the main wheels stand well behind the centre of mass.
2. **The main wing of a craft with a tailplane must not answer pitch** (`roles=PITCH_NO`). Left automatic it
   does, and with the stick back the wing's own surfaces went up and took its lift from 0 to -35 kN of 55.
3. **The runway is short where a craft is put**: about 650 m before the ground falls away (the strip is 4 200 m;
   the landing uses all of it), and it is 3 700 m up, so the air is 0.83 of sea level's. A craft is doing about
   80 m/s there. About 180 kg a square metre of wing or less for a straight wing; a delta gives far less lift
   an angle (1.7 a radian, measured) and wants 115 to 155.
4. **A stock interstage is a decoupler.** With no stage of its own it fired with the engines and the tail fell
   off. Written with a stage that is never reached.
5. **An engine out on a wing hangs on the wing, on a tank of its own.** Joined to the body's tank 5 to 10 m
   away, four 2 m fans tore off at half throttle before the craft had gone 11 m. `own_tank` puts a small tank
   inside the engine's casing, mounted on the wing, with the engine stacked on it.
6. **Four 2 m fans on a 3 m body cost more than they give**: the game charged the body 200 kN of drag at
   122 m/s, the test held them at half throttle (their thrust was 2.3 times the weight), and the craft climbed
   9 m/s. Two fly it well.
7. **A six-wheel bogie carries a craft by itself** if the centre of mass is over it: the nose wheel hung in the
   air. `back` is at least 1.9 m for one.
8. **Engines under a wing touch it.** Set a metre ahead of the leading edge they read as floating; their back
   half goes under the wing and their top into its under side (`under_wing`).

## Colours

As baked, each cockpit wears its own colours; the main mod's wings, gear pods, engine casings and intakes and the
game's own tanks are white (sRGB 198 to 234). `tools/deploy_cockpits_ksa.sh` now installs every outside sheet
of the cockpits and modules in one scheme, `heron` (white, sRGB 217) unless `COCKPIT_SCHEME` says otherwise
(`baked` for each part's own). This is a stand-in until schemes can be picked in the game. The Albatross keeps
its dark belly: the repaint tool finds its white top already within reach of `heron`.

## The Blackbird

A delta with elevons is the hard case for this test: pulling the stick raises the elevons, which takes lift
off the wing just when it is needed, and it ran off the end of the 650 m twice. Tried, in order: wheels close
behind the centre of mass (broke its tail lifting the nose); wheels back and small elevons (stable on the
ground, 88 kN of the 91 it needed at 136 m/s); more angle and wing (54 of 82 kN at the runway's end); pitch
surfaces on a wide chine ahead of the wing with the wing's own answering roll only (it rocked on its wheels and
stuck at 70 m/s); pitch on the two fins leaning in 25 degrees (the nose went DOWN as it gathered speed, 13 degrees
to 6, as if they pushed the wrong way). The file holds the third of these, the calmest. What has not been tried:
a sea-level strip (Kennedy, where the first three flew), where the same craft has a fifth more lift and all the
room it wants; a lighter craft (one engine's weight is a fifth of it); and reading how the mod signs a leaning
fin's pitch. The lift a delta gives here was measured as 1.7 a radian, about two thirds of what a wing of its
shape should give: worth a question to whoever owns the wing code.

## Not done

- Canopies and doors do not open, the gear halves' gear does not move, schemes cannot be picked: all need
  code, to be written as an assembly of its own (the main mod's `src/` is another session's).
- ~~A frame's stack connectors carry no fluid, so a fuel half cannot feed an engine.~~ Fixed in the part files on
  2026-12-01 (`blender/module_specs.py`, "fluid"): frames and fuel halves carry `BulkFluid`. Checked again
  2026-12-06, see `19_ksa_mod.md`, "The `fuel` bridge command".
- The stock 1 m tanks in the fighters' bodies have dark bands. A plain 1 m body part of the mod's own would
  look better; none exists.
- The engines' and intakes' fit against the bodies has been judged from the game's window by Rhen only.
