# Rhen's Procedural Aeronautics

A Kitten Space Agency mod for building and flying aircraft: procedural wings and control surfaces, landing gear
with real springs and brakes, jet engines with intakes and ducts, crewed cockpits and fuselage modules, and a
flight panel with a stability assist, a heading hold and an automatic landing.

Inside the game and in saved craft the mod is called **ProcAeroParts**: its folders, its DLL and every part id
(`ProcAeroParts_Wing`, `ProcAeroParts_Gear_nose`, ...) keep that name, so craft built with earlier versions still
load.

**Rhen** (GitHub: Rhen150) is the author. The design notes in `docs\` and the comments in the code were written
while building it with Rhen, so "Rhen" there is the author and his requests, quoted with dates.

Built for **KSA v2026.11.16.5901** with **StarMap 0.5.4**. KSA changes quickly; a newer build may need an update.

## What is in it

- **Wings.** One wing part whose span, chords, sweep, dihedral, twist, airfoil (NACA four-digit thickness and
  camber) and built-in control surface are set in the editor, from a window or by dragging handles on the wing.
  Each wing is flown as 24 strips along its span, each meeting the air at its own angle and stalling on its own.
  Finite-wing lift slope from aspect ratio, sweep and Mach, lift spread along the span by Schrenk's method (so a
  rectangular wing stalls at the root and a sharply tapered one outboard), induced drag, a gentle stall,
  compressibility and a supersonic regime. An all-moving variant for tails and canards.
- **Landing gear.** Eight gear designs in streamlined pods (nose, main, bogie, trailing link, twist knuckle and
  more), each with an oleo strut, tyres, brakes, steering, and doors that open and close as it retracts. Gear can be
  set to start retracted, raised one at a time, and lands on launch pads and runways as well as the ground.
- **Jet engines.** Five families (turbojet, turbofan, afterburning, dual-mode and hybrid electric) in thirteen sizes,
  with swivelling nozzles where the design has them, air intakes, procedural ducts, afterburner plumes and contrails.
  Engines need air from their intakes, burn kerosene, and lose thrust with height and speed as real ones do.
- **Cockpits and fuselage modules.** Nine crewed cockpits, inline cockpits, crew cabins, and a modular bay frame that
  takes crew, fuel or landing-gear halves, each with six paint schemes to choose in the editor.
- **The flight panel.** Gear, brakes, flaps and airbrake; a G limiter for pitch, yaw and roll; a stability assist
  that holds the attitude the craft stops at (RATE) or flies a compass heading and climb angle, wings level
  (HEADING, with A/D and W/S turning the heading and climb); an automatic landing; and the jets' thrust and air.
  Angle-of-attack and sideslip limiters keep the craft out of the stall and the spin; a PITCH setting sets RATE's
  pitch rate and a STALL setting how strict the stall protection is. The heading hold works in time warp up to 30x on most craft.
- **The Cape airfield** (separate folder, optional). A military-style airfield with eight hangars, an airship
  hangar and three runways (09R, 09L and 06), each a launch site: a craft launched there starts on its wheels,
  facing out of the hangar door or down the runway. Its runway, taxiway, obstruction and floodlights come on at
  night, and the automatic landing knows its runways.

## Installing

1. Install [StarMap](https://github.com/StarMapLoader/StarMap) 0.5.4 or later and start KSA through it once.
2. Download the release zip and unpack it into `Documents\My Games\Kitten Space Agency\mods\`. You get three folders:
   - `ProcAeroParts` (the code and most parts)
   - `ProcAeroPartsCockpits` (the cockpits and fuselage modules)
   - `RhensCapeAirfield` (the Cape airfield, optional). Leave it out if you have Rhen's Space Launch Catapult
     installed: that mod already holds the same airfield.
3. Start KSA through StarMap. The mods should be listed and enabled in
   `Documents\My Games\Kitten Space Agency\manifest.toml`:

   ```toml
   [[mods]]
   id = "ProcAeroParts"
   enabled = true

   [[mods]]
   id = "ProcAeroPartsCockpits"
   enabled = true

   [[mods]]
   id = "RhensCapeAirfield"
   enabled = true
   ```

4. Optional: two example aircraft are in `tools\testcraft\`: `Showcase_Concordia_005` (a four-engine delta airliner)
   and `SimplePassenger_007` (a small twin-jet passenger plane). Copy a folder into
   `Documents\My Games\Kitten Space Agency\Vehicles\` to load it in the vehicle editor.

## Flying

- Press **T** for the stability assist. The panel's **HOLD** switch picks what it does: **RATE** holds the attitude
  the craft stops at; **HEADING** flies a heading and climb (clicking HOLD HEADING also switches the assist on).
  Set the numbers with the `<` `>` arrows, by dragging them, or with A/D (heading) and W/S (climb) while it flies;
  **LEVEL** holds the current heading and level flight. It takes over two seconds after the wheels leave the ground,
  once the craft is 20 % over its stall speed, so it can fly the climb-out. The climb can be set anywhere from -90
  to +90 degrees.
- **PITCH** (RATE only, under the HOLD switch) is the pitch rate a full pitch key asks for, 3 to 100 deg/s
  (default 30).
- **STALL** sets the stall protection, 0 to 100 %. In RATE it is the angle-of-attack limit (under 50 % a held pull
  can go past it); in HEADING, how much speed margin over the stall the climb keeps. 0 is none.
- **Limit angle of attack** and **Limit sideslip** on the FLY tab hold the wing under its stall angle and the craft
  out of a sideslip spin. They are on by default for each craft.
- **Take-off by the hold:** on the runway, click **HOLD HEADING**, press **T**, and open the throttle past half. The
  hold releases the parking brake, keeps the wings level and the nose on the heading, rotates at 1.15x the stall
  speed, holds the wing 3 degrees under its stall angle, and hands over to the climb. Pull the throttle under half or
  switch to RATE to fly it yourself.
- **G** raises and lowers all gear; each gear can also be set on its own from the panel.
- **AUTOLAND** picks a known runway and flies the circuit, approach, flare and roll-out. The runways it knows are
  Kilimanjaro's and the Cape's (with the Cape airfield or Rhen's Space Launch Catapult installed).

Something wrong in flight? Click **SAVE REPORT** at the bottom of the FLY tab right after it happens and attach the zip
it shows you (in `Documents\My Games\Kitten Space Agency\exports\ProcAeroPartseports`) to your report.

In the vehicle editor, a part placed with symmetry shows three mirror buttons under it, one for each axis (X red,
Y green, Z blue). Click one to mirror the part across that plane; hover to see the plane.

## Building from source

The mod is C# (.NET 10) with Harmony, built against the game's own assemblies.

```sh
dotnet build src/ProcAeroParts.Ksa/ProcAeroParts.Ksa.csproj -c Release -p:KsaDir="C:\Program Files\Kitten Space Agency\\"
```

The parts' meshes and textures are made by the Blender pipeline in `blender\` and `tools\` (Blender 5.1); the
generated art is not in this repository, only in the release zip. `docs\` holds the design notes for every part:
`docs\parts\19_ksa_mod.md` (the mod in the game) is the place to start.

Repository layout:

| Folder | What |
|---|---|
| `src\ProcAeroParts` | game-free geometry and physics (wings, gear, pods, doors), shared with the tests |
| `src\ProcAeroParts.Ksa` | the mod: Harmony hooks, flight model, panels, the in-game test runner |
| `tests\` | unit tests for the geometry and physics |
| `tools\` | build, export, deploy and test scripts; example craft in `tools\testcraft\` |
| `blender\` | the art pipeline (modelling, baking, paint schemes) |
| `docs\` | design notes and test results |

## Known issues

- At 30x warp some craft's engines stop giving thrust partway through and the craft stalls; 10x is reliable.
- Very long physics steps (30x) soften the wings' damping so the game's integrator can follow the craft.
- The automatic landing has been proven on one craft and runway; treat it as experimental. It does not know the
  Cape airfield's runways yet.
- Craft saved with 0.2.0 that have fins attached with symmetry to a mirrored tailplane pair may have extra fins
  stacked out of sight. `tools\unstack_mirrored_fins.py` finds and removes them from saved craft (dry run by
  default, `--write` to repair, the original kept beside it).

## License

MIT, see `LICENSE`.
