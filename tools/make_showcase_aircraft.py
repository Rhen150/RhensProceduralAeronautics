"""
Writes four aircraft that show the mod's engines, intakes, wings and cockpits, each loosely after a real one:

    python tools/make_showcase_aircraft.py      ->  tools/testcraft/<name>/ and the game's Vehicles/<name>/

Owner, 2026-11-28, of the first three (tools/make_cabin_aircraft.py: a canard flyer's proportions on a row of
modules): "the current test aircraft you have looks pretty lame, can you try making some aircraft loosely based off of
real aircraft with what you can? mainly we're showcasing the engines, intakes, wings and cockpits here." And: "only fly
with one pilot cockpit at a time". So: one cockpit a craft, no inline cockpit behind a nose.

    Showcase_Viper       after the F-16: the Kestrel nose, one afterburning PAJ-10 turbojet fed by a chin intake under
                         the belly, a cropped delta wing at mid height, all-moving tailplanes, one fin.
    Showcase_Blackbird   after the SR-71: the chined Harrier nose on a long slim body with a pointed tail, a delta wing
                         with a chine ahead of it, two PAJ-10 turbojets in the wing behind shock-cone intakes, and a
                         fin on each nacelle leaning inward.
    Showcase_Concordia   after Concorde: the Albatross nose, a slender low delta, four PAJ-10 turbojets under it in
                         two pairs behind ramp intakes, one fin, a pointed tail.
    Showcase_Skylifter   after the C-17 and the twin-engined Kawasaki C-2: the Pelican flight deck, a 3 m body of two stock tanks, a high swept wing with two PAJ-20 turbofans (the 2 m ones) under it,
                         a T-tail on an upswept tail.

HOW A CRAFT IS BALANCED. Its body is laid out from the nose back; the wing (and the engines that ride on it) is then
slid along the body until the wing's lift stands `margin` of its mean chord behind the centre of mass, the two worked
out in turn until they agree. The main gear goes a little behind the centre of mass (0.08 of the wheelbase), so the
craft sits on its nose wheel but can lift it; the nose leg is longer by what stands the craft GROUND_DEG nose up.

WHAT THE FIRST FLIGHTS TAUGHT (2026-11-28, the mod's log, read line by line).
  * A surface on the MAIN wing of a craft with a tailplane must not answer pitch. Left automatic it does (it is behind
    the centre of mass), and with the stick back all four surfaces went up 10 degrees: the wing's lift went from 0 to
    -35 kN of a 55 kN craft while it ran along the ground. `roles=PITCH_NO` on such a wing.
  * A delta lifts its nose only if the main wheels are close behind the centre of mass: the elevons push down a few
    metres behind the wheels, and with the wheels 0.57 m behind the centre of mass they needed 0.16 of the craft's
    weight and had 0.12. `back` is how far behind, in metres at least and as a share of the wheelbase.
  * The Kilimanjaro runway is about 650 m long from where a craft is put, with a drop at its end, and 3 700 m up
    (air at 0.83 of sea level's). A craft is going about 75 m/s when it gets there, so it has to fly at that: about
    180 kg a square metre of wing or less.
  * A stock interstage is a decoupler. Written with no stage of its own it let go when the engines' stage was fired,
    and the tail it carried fell off. It is written with a stage that is never reached.

  * NOBODY LIFTS THE NOSE HERE: THE WING IS SET AT AN ANGLE. With the wheels close behind the centre of mass the
    Blackbird came up so hard that it broke its tail on the runway; with them further back the Viper's tailplanes
    (10 degrees is all 0.4 of the stick gives) did not lift its nose at all, and it ran the whole runway level. And a
    tail strong enough to lift it made the stability assist swing the craft harder and harder once it was fast. So,
    as the owner's own flyer does it, a craft leaves the ground by itself: the wing is set `incidence` degrees nose up
    on the body and the body stands `ground` degrees nose up on its gear, enough between them to carry the craft at
    about 80 m/s; the main wheels stand well behind the centre of mass, and the pitch surfaces are kept small.

  * AN ENGINE OUT ON A WING HANGS ON THE WING, WITH A TANK OF ITS OWN. The transport's four 2 m fans were joined to the
    body's tank, 5 and 10 m away: at half throttle (94 kN each) all four tore off before the craft had gone 11 m. With
    `own_tank` an engine stands on a small tank of its own, hidden inside its casing, and that tank is mounted on the
    wing beside it: a short joint, and fuel that does not have to cross a wing.
  * A six-wheel bogie carries a craft by itself if the centre of mass is over it: the nose wheel hung 15 cm in the
    air. `back` for such a gear is at least 1.9 m.

FUEL. Every engine is joined straight to a tank: a frame's connectors carry no fluid, and an engine out on a wing has
no stack to draw through. Whether the game feeds an engine hung that way is one of the things the first flight tests.

Stock parts are written from the game's part files (tanks, nose cones used as tail cones, one adapter) with their
pieces in the file's order, as tools/make_spaceplane.py writes this mod's.
"""
import math
import os
import sys
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_cabin_aircraft as B                          # noqa: E402  (the helpers and the part tables; it builds nothing when imported)

HALF = math.pi / 2.0
FUSE, AFT = B.FUSE, (0.0, HALF, 0.0)                     # a part's own +X to the nose; or to the tail (a cone used as a tail cone)
PITCH_NO = 3                                             # SurfaceRoles: two bits an input (pitch, roll, yaw, flap); 3 = does not answer
# THE CENTRE OF MASS IS MEASURED, NOT ONLY RECKONED. The first flights (2026-11-28) stood the Skylifter and the Concordia
# on their tails and lost the Blackbird as it lifted its nose: the weights reckoned here put the centre of mass 0.2 m
# (the 1 m craft) to more than 0.5 m (the larger) too far forward. So each craft is first stood on the runway with its
# main gear well back (`--calibrate`, then tools/scenario_ksa.sh ... <craft>:spawn), tools/showcase_calibrate.py reads
# the three wheel loads from the mod's log and writes how far the real centre of mass is from the reckoned one into
# tools/showcase_com.json, and every later build adds that.
import json
_FIX = os.path.join(os.path.dirname(os.path.abspath(__file__)), "showcase_com.json")
COM_FIX = json.load(open(_FIX, encoding="utf-8")) if os.path.exists(_FIX) else {}
CALIBRATE = "--calibrate" in sys.argv
core_assets = "".join(open(os.path.join(B.GAME, f), encoding="utf-8").read() for f in os.listdir(B.GAME) if f.endswith("Assets.xml"))
TANK = {  # id: (length, radius, its own mass: 4 mm of aluminium over the tank the game reckons with, which is twice the radius of the one drawn)
    "CoreFuelTankA_Prefab_LF1W1HA": (1.0, 0.5, 141.0), "CoreFuelTankA_Prefab_LF2W4HA": (4.0, 1.0, 844.0),
    "CoreFuelTankA_Prefab_LF2W2HA": (2.0, 1.0, 563.0), "CoreFuelTankA_Prefab_LF3W3HA": (3.0, 1.5, 1270.0),
    "CoreFuelTankA_Prefab_LF3W6HA": (6.0, 1.5, 1900.0), "CoreFuelTankA_Prefab_LF1WHalfHA": (0.5, 0.5, 80.0),
}
ENGINE = {  # id: (controller, length, kg, thrust at full throttle on the ground)
    "ProcAeroParts_Jet_Turbojet": ("PAJ-10 Turbojet", 3.0, 1650.0, 155e3),
    "ProcAeroParts_Jet_Turbofan": ("PAJ-10 Turbofan", 2.0, 1150.0, 46e3),
    "ProcAeroParts_Jet_TurbofanLarge": ("PAJ-20 Turbofan", 4.0, 3570.0, 184e3),
}
RADIUS = {"ProcAeroParts_Jet_Turbojet": 0.5, "ProcAeroParts_Jet_Turbofan": 0.5, "ProcAeroParts_Jet_TurbofanLarge": 1.0}


def under_wing(wshape, wing_x, R, y, radius):
    """Where an engine's middle line hangs so that its top lies in the wing's under side at y out from the middle (no gap: the
    owner, 2026-11-28, of four small fans set ahead of the leading edge: "the engines ... are floating")."""
    out = abs(y) - R
    chord = wshape["chord"] * (1.0 - (1.0 - wshape["tip"]) * out / wshape["span"])
    return wing_x + out * math.tan(math.radians(wshape.get("dihedral", 0.0))) - radius - 0.30 * wshape["thickness"] * chord


def tank(tid, zc, fuel_kg, x=0.0, y=0.0):
    part = B.written(tid, (x, y, zc), FUSE, core_assets)
    data = ET.SubElement(part, "TankData", InstanceOf="Tank", LocalInstanceId=B.new_id())
    ET.SubElement(data, "RoleAffinity").text = "Engine"
    if fuel_kg > 1.0:
        mole = ET.SubElement(data, "Mole", SubstancePhaseId="Kerosene(l)")
        ET.SubElement(mole, "Mass", Kg=f"{fuel_kg:.4f}")
        ET.SubElement(mole, "MassFraction", Value="1.0000")
    return part


def engine(eid, pos):
    ctl = ENGINE[eid][0]
    return B.written(eid, pos, (-HALF, -HALF, -HALF), B.mod_assets,
                     extra=[ET.Element("EngineController", InstanceOf=ctl, LocalInstanceId=B.new_id(), ActiveInStage="false", Sequence="1")])


def duct(pos, **shape):
    full = dict(side=0.0, up=0.0, roll=0.0, twin=False, joined=0.0)
    full.update(shape)
    return B.written("ProcAeroParts_Duct", pos, FUSE, B.mod_assets, scale=B.duct_scale(**full))


def engine_z(e, wshape, z_wing, R):
    """An engine's front face along the craft: `ahead` of the wing's leading edge where it hangs, or (at_te) with its nozzle 0.3 m past the root's trailing edge."""
    if e.get("at_te"):
        return z_wing - wshape["chord"] / 2.0 + 0.3 + ENGINE[e["id"]][1]
    return z_wing + wshape["chord"] / 2.0 - (abs(e["y"]) - R) * math.tan(math.radians(wshape["sweep"])) + e["ahead"]


def wing_pair(shape, x, y, z, host, incidence=0.0):
    """B.pair with the wing set `incidence` degrees nose up on the body (a turn about the craft's Y, which is the wing part's second angle)."""
    a = math.radians(incidence)
    right = B.wing((x, y, z), (0.0, -HALF + a, 0.0), dict(shape, mirrored=1))
    left = B.wing((x, -y, z), (0.0, -HALF - a, -math.pi), dict(shape, mirrored=0))
    both = ET.Element("SymmetryRef")
    layer = ET.SubElement(both, "Layer", BaseLocalInstanceId=host.get("LocalInstanceId"), Order="2")
    for w in (right, left):
        ET.SubElement(layer, "PartRef").text = w.get("LocalInstanceId")
    right.insert(1, both)
    for w in (right, left):
        B.hang(w, host)
    return right, left


def lift_centre(shape, z_mid):
    """Where a wing part's lift acts along the craft, and its area (one side), from its middle-of-root place."""
    span, root, taper = shape["span"], shape["chord"], shape["tip"]
    mac = 2.0 / 3.0 * root * (1.0 + taper + taper * taper) / (1.0 + taper)
    y_m = span / 3.0 * (1.0 + 2.0 * taper) / (1.0 + taper)
    return z_mid + root / 2.0 - y_m * math.tan(math.radians(shape["sweep"])) - 0.25 * mac, span * root * (1.0 + taper) / 2.0, mac


CRAFT = {
    "Showcase_Viper": dict(
        R=0.5, nose="A",
        body=[("tank", "CoreFuelTankA_Prefab_LF1W1HA", f) for f in (0.0, 350.0, 350.0, 350.0, 350.0, 0.0)],
        tail=("engine", "ProcAeroParts_Jet_Turbojet"),
        ducts=[dict(on="tail", length=6.4, up=-0.62, size=1, intake=3)],
        wing=dict(span=4.9, chord=5.8, tip=0.2, sweep=40.0, thickness=0.05, inner=0.12, outer=0.92, share=0.25, deflection=25.0, roles=PITCH_NO), wing_x=0.0, margin=0.03,
        incidence=4.0, ground=3.0, back=(0.5, 0.09),
        tailplane=dict(shape=dict(span=2.4, chord=2.6, tip=0.3, sweep=40.0, thickness=0.05, dihedral=-4.0, inner=0.0, outer=1.0, share=0.5, deflection=25.0), z=-1.2, x=-0.05),
        fins=[dict(shape=dict(span=3.0, chord=3.4, tip=0.3, sweep=47.0, thickness=0.05, inner=0.1, outer=0.9, share=0.3, deflection=25.0), z=-0.8, y=0.0, x=0.5, cant=0.0)],
        gear=("nose", "nose", 1.25)),
    "Showcase_Blackbird": dict(
        R=0.5, nose="B",
        body=[("tank", "CoreFuelTankA_Prefab_LF1W1HA", f) for f in (200.0, 200.0, 200.0, 200.0, 200.0, 0.0, 0.0, 0.0, 0.0, 0.0)],
        tail=("cone", "CoreFairingA_Prefab_Nosecone1WBallisticA", 0.8024, 100.0),
        wing=dict(span=6.0, chord=12.0, tip=0.06, sweep=60.0, thickness=0.04, inner=0.5, outer=0.95, share=0.12, deflection=25.0), wing_x=-0.05, margin=0.10,
        # 13 degrees between the two: this delta gives 1.7 of lift a radian (measured on the runway: 35 kN at 62 m/s and 10 degrees)
        incidence=7.0, ground=6.0, back=(0.9, 0.14),
        # NOT FLYING YET (docs/parts/25_showcase_aircraft.md, "The Blackbird"). This is the calmest of the five layouts tried:
        # small elevons, wheels well back, 13 degrees between the wing's set and the stand. It has 54 kN of the 82 it needs
        # where the runway ends. Tried and worse: pitch surfaces on a wide chine (it rocked on its wheels) and on fins
        # leaning in 25 degrees (the nose went down as it gathered speed, 13 degrees to 6).
        chine=dict(span=0.4, chord=3.5, tip=0.9, sweep=70.0, thickness=0.04),
        engines=[dict(id="ProcAeroParts_Jet_Turbojet", y=3.2, x=0.0, ahead=-0.4, duct=dict(length=2.6, size=1, intake=1))],
        fins=[dict(shape=dict(span=2.0, chord=2.8, tip=0.4, sweep=40.0, thickness=0.05, inner=0.1, outer=0.9, share=0.3, deflection=25.0), on_wing=-3.0, y=3.2, x=0.5, cant=-15.0),
              dict(shape=dict(span=2.0, chord=2.8, tip=0.4, sweep=40.0, thickness=0.05, inner=0.1, outer=0.9, share=0.3, deflection=25.0), on_wing=-3.0, y=-3.2, x=0.5, cant=15.0)],
        gear=("nose", "nose", 1.3)),
    # (The owner's own Showcase_Concordia_005, edited in the game from this one, is the Concordia now, 2026-12-01:
    # "make that one the default ... remove all of the older ones". It lives in tools/testcraft/Showcase_Concordia_005;
    # running this writes the older design back as Showcase_Concordia, which the owner had removed.)
    "Showcase_Concordia": dict(
        R=1.0, nose="C",
        body=[("tank", "CoreFuelTankA_Prefab_LF2W4HA", f) for f in (2000.0, 500.0, 0.0, 0.0)],
        tail=("cone", "CoreFairingA_Prefab_Nosecone2WBallisticA", 1.6051, 250.0),
        wing=dict(span=7.4, chord=16.2, tip=0.06, sweep=62.0, thickness=0.04, inner=0.1, outer=0.95, share=0.2, deflection=25.0), wing_x=-0.55, margin=0.08,
        incidence=6.0, ground=5.0, back=(0.5, 0.09),
        engines=[dict(id="ProcAeroParts_Jet_Turbojet", y=2.7, under=True, at_te=True, duct=dict(length=2.4, size=1, intake=2)),
                 dict(id="ProcAeroParts_Jet_Turbojet", y=3.9, under=True, at_te=True, duct=dict(length=2.4, size=1, intake=2))],
        fins=[dict(shape=dict(span=3.6, chord=5.0, tip=0.25, sweep=55.0, thickness=0.05, inner=0.1, outer=0.9, share=0.3, deflection=25.0), z=1.2, y=0.0, x=1.0, cant=0.0)],
        gear=("nose_l", "nose_l", 1.7)),
    "Showcase_Skylifter": dict(
        R=1.5, nose="E",
        body=[("tank", "CoreFuelTankA_Prefab_LF3W6HA", 0.0), ("tank", "CoreFuelTankA_Prefab_LF3W6HA", 1500.0),
              ("stock", "CoreFairingA_Prefab_InterstageBridgeHollow3W2WA", 1.7953, 300.0)],
        tail=("cone", "CoreFairingA_Prefab_Nosecone2WCantedA", 1.6521, 250.0),
        wing=dict(span=13.0, chord=7.0, tip=0.4, sweep=25.0, thickness=0.10, dihedral=-3.0, inner=0.2, outer=0.95, share=0.25, deflection=25.0, roles=PITCH_NO), wing_x=1.28, margin=0.05,
        incidence=5.0, ground=3.0, back=(1.9, 0.09),
        # four of the 2 m fans (the owner: "need to be the bigger size"), each with its back half under the wing and its top in the wing's under side
        # Two, not four: with four the game charged the body 200 kN of drag at 122 m/s (four blunt 2 m faces), the throttle was
        # held at half because their thrust was 2.3 times the weight, and the craft climbed 9 m/s into the mountain ahead.
        engines=[dict(id="ProcAeroParts_Jet_TurbofanLarge", y=5.4, under=True, ahead=0.8, own_tank=700.0)],
        fins=[dict(shape=dict(span=5.5, chord=5.5, tip=0.6, sweep=38.0, thickness=0.08, inner=0.1, outer=0.9, share=0.3, deflection=25.0), z=0.3, y=0.0, x=1.0, cant=0.0)],
        tailplane=dict(shape=dict(span=5.0, chord=3.2, tip=0.45, sweep=30.0, thickness=0.08, inner=0.0, outer=1.0, share=0.3, deflection=25.0), z=-2.9, x=6.5, y=0.15),
        gear=("bogie6", "c5_nose", 2.0)),
}


def build(name, spec):
    B._next[0] = 1
    R = spec["R"]
    fixed = []                                           # (kg, z) of what does not move with the wing
    nose_c = B.PARTS[spec["nose"]]

    # the body from the tail forward; z = 0 is its back end (an engine's front face, or a tail cone's base)
    z = 0.0
    sections = []                                        # (part, z of its back face, its length, the index of its back and of its front connector, is a tank)
    for sec in reversed(spec["body"]):
        if sec[0] == "tank":
            length, _, kg = TANK[sec[1]]
            part = tank(sec[1], z + length / 2.0, sec[2])
            fixed.append((kg + sec[2], z + length / 2.0))
            sections.append((part, z, length, 1, 0, True, []))
        elif sec[0] == "stock":
            length, kg = sec[2], sec[3]
            part = B.written(sec[1], (0.0, 0.0, z + length / 2.0), AFT, core_assets)       # its 2 m end to the tail
            part.attrib.update(Sequence="9", SequenceGroup="9", SequenceOrder="0")           # a decoupler: a stage that is never fired
            fixed.append((kg, z + length / 2.0))
            sections.append((part, z, length, 0, 1, False, []))
        else:
            body = B.PARTS[sec[1]]
            part = B.written(body["id"], (0.0, 0.0, z), FUSE, B.cabin_assets)
            fixed.append((body["mass_kg"], z + body["centre_of_mass"][0]))
            cons = B.connectors(body)
            halves = []
            for half, bay in zip(sec[2:], ("_bay_upper", "_bay_lower")):
                h = B.PARTS[half]
                a, b = dict(cons)[bay], dict(B.connectors(h))["_bay"]
                off = tuple(a[k] - b[k] for k in range(3))
                halves.append((B.written(h["id"], (off[2], -off[1], z + off[0]), FUSE, B.cabin_assets), [k for k, _ in cons].index(bay)))
                fixed.append((h["mass_kg"], z + off[0] + h["centre_of_mass"][0]))
            keys = [k for k, _ in cons]
            sections.append((part, z, body["length"], keys.index("_stack_back"), keys.index("_stack_front"), False, halves))
            length = body["length"]
        z += length
    z_nose = z
    nose = B.written(nose_c["id"], (0.0, 0.0, z_nose), FUSE, B.cabin_assets)
    fixed.append((nose_c["mass_kg"], z_nose + nose_c["centre_of_mass"][0]))
    nose.tag = "RootPartRef"
    ahead, ahead_back = nose, 0
    for part, _, _, back, front, _, halves in reversed(sections):
        B.join(ahead, ahead_back, part, front)
        for h, bay_index in halves:
            B.join(part, bay_index, h, 0)
        ahead, ahead_back = part, back
    tanks = [s[0] for s in sections if s[5]]
    feed = min(tanks, key=lambda t: float(t.find("Transform/Position").get("Z")))            # the rearmost tank: every engine is joined to it
    thrust, tail_len = 0.0, 0.0
    if spec["tail"][0] == "engine":
        ctl, e_len, e_kg, e_n = ENGINE[spec["tail"][1]]
        tail_engine = engine(spec["tail"][1], (0.0, 0.0, 0.0))
        B.join(ahead, ahead_back, tail_engine, 0)
        fixed.append((e_kg, -0.45 * e_len))
        thrust += e_n
        tail_len = e_len
        tail_part = tail_engine
    else:
        _, cone, reach, kg = spec["tail"]
        tail_part = B.written(cone, (0.0, 0.0, -reach), AFT, core_assets)
        B.join(ahead, ahead_back, tail_part, 0)
        fixed.append((kg, -0.6 * reach))
        tail_len = 2.0 * reach
    length = z_nose + nose_c["length"] + tail_len
    probe = B.stock("CoreCommandC_Prefab_ProbeCoreMediumA", (0.0, 0.0, sections[0][1] + sections[0][2] / 2.0), FUSE, B.flyer)      # inside the rearmost body section
    B.hang(probe, sections[0][0])
    fixed.append((60.0, sections[0][1] + sections[0][2] / 2.0))

    # what moves with the wing: the wing, its engines and ducts, fins set on it
    wshape = spec["wing"]
    _, w_area, w_mac = lift_centre(wshape, 0.0)
    wing_kg = B.WING_KG * 2.0 * w_area
    main_kind, nose_kind, y_gear = spec["gear"]
    z_ng = z_nose + 0.6
    chine = spec.get("chine")
    surfaces = [(B.WING_KG * 2.0 * lift_centre(f["shape"], 0.0)[1] / 2.0, f.get("z")) for f in spec.get("fins", [])]
    z_wing = 0.4 * z_nose
    fix = COM_FIX.get(name, 0.0)
    for _ in range(12):
        moving = [(wing_kg, lift_centre(wshape, z_wing)[0])]
        for e in spec.get("engines", []):
            _, e_len, e_kg, _ = ENGINE[e["id"]]
            ze = engine_z(e, wshape, z_wing, R)
            moving.append((2.0 * (e_kg + (e.get("own_tank", 0.0) + 80.0 if e.get("own_tank") else 0.0)), ze - 0.45 * e_len))
        others = [(kg, zz if zz is not None else z_wing - 2.0) for kg, zz in surfaces]
        if "tailplane" in spec:
            others.append((B.WING_KG * 2.0 * lift_centre(spec["tailplane"]["shape"], 0.0)[1], spec["tailplane"]["z"]))
        z_main_guess = z_wing - 0.5
        gear_m = [(2.0 * B.GEAR_KG[main_kind], z_main_guess), (B.GEAR_KG[nose_kind], z_ng)]
        everything = fixed + moving + others + gear_m
        total = sum(m for m, _ in everything)
        com = sum(m * zz for m, zz in everything) / total
        # the lift's place: the wing's, pulled forward by a chine's share
        ac, area = lift_centre(wshape, z_wing)[0], w_area
        if chine:
            c_mid = z_wing + wshape["chord"] / 2.0 + chine["chord"] / 2.0 - 0.3
            c_ac, c_area, _ = lift_centre(chine, c_mid)
            ac = (ac * w_area + c_ac * c_area) / (w_area + c_area)
        z_wing += (com + fix - spec["margin"] * w_mac) - ac
    model_com, com = com, com + fix
    back = spec.get("back", (0.5, 0.08))
    z_main = com - max(back[0], back[1] * (z_ng - com))
    if CALIBRATE:
        z_main = model_com - 0.12 * length
    x_main = -R + 0.17 if y_gear <= R + 0.6 else spec["wing_x"] - 0.45
    x_main = min(x_main, -R + 0.17) if y_gear <= R + 0.6 else x_main
    wheel_main = x_main - B.GEAR_DROP[main_kind]
    x_nose = wheel_main - (z_ng - z_main) * math.tan(math.radians(spec.get("ground", 3.0))) + B.GEAR_DROP[nose_kind]
    x_nose = min(x_nose, -R + 0.1)                           # never up inside the body

    host = min(((abs(s[1] + s[2] / 2.0 - z_wing), s[0]) for s in sections), key=lambda q: q[0])[1]
    wings = wing_pair(wshape, spec["wing_x"], R, z_wing, host, spec.get("incidence", 0.0))
    if chine:
        wing_pair(chine, spec["wing_x"], R, c_mid, sections[-1][0], spec.get("incidence", 0.0))
    for e in spec.get("engines", []):
        _, e_len, e_kg, e_n = ENGINE[e["id"]]
        ze = engine_z(e, wshape, z_wing, R)
        for side in (1.0, -1.0):
            ex = under_wing(wshape, spec["wing_x"], R, e["y"], RADIUS[e["id"]]) if e.get("under") else spec["wing_x"] + e["x"]
            en = engine(e["id"], (ex, side * e["y"], ze))
            if e.get("own_tank"):
                own = tank("CoreFuelTankA_Prefab_LF1WHalfHA", ze - 1.2, e["own_tank"], ex, side * e["y"])      # inside the engine's casing
                B.hang(own, wings[0] if side > 0 else wings[1])
                B.join(own, 1, en, 0)
            else:
                B.hang(en, feed)
            thrust += e_n
            if e.get("duct"):
                B.hang(duct((ex, side * e["y"], ze), **e["duct"]), en)
    for d in spec.get("ducts", []):
        B.hang(duct((0.0, 0.0, 0.0), **{k: v for k, v in d.items() if k != "on"}), tail_part)
    for f in spec.get("fins", []):
        zf = f["z"] if "z" in f else z_wing + f["on_wing"]
        B.hang(B.wing((f["x"], f["y"], zf), (-HALF + math.radians(f["cant"]), -HALF, 0.0), f["shape"]), tail_part if "z" in f else host)
    if "tailplane" in spec:
        t = spec["tailplane"]
        B.pair(t["shape"], t["x"], t.get("y", R), t["z"], tail_part)
    GEAR = (0.0, -HALF, math.pi)
    for side in (1.0, -1.0):
        B.hang(B.written(f"ProcAeroParts_Gear_{main_kind}", (x_main, side * y_gear, z_main), GEAR, B.mod_assets), host)
    B.hang(B.written(f"ProcAeroParts_Gear_{nose_kind}", (x_nose, 0.0, z_ng), GEAR, B.mod_assets), nose)

    doc = ET.Element("VehicleSaveData", Id=name, ActiveSequence="0")
    doc.append(nose)
    ET.SubElement(doc, "LaunchGameTime")
    ET.indent(doc, space="  ")
    import datetime
    now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.0000000")
    for folder in (os.path.join(B.REPO, "tools", "testcraft", name), os.path.join(B.USER, "Vehicles", name)):
        os.makedirs(folder, exist_ok=True)
        with open(os.path.join(folder, "vehicle.xml"), "w", encoding="utf-8", newline="\n") as f:
            f.write('<?xml version="1.0" encoding="utf-8"?>\n' + ET.tostring(doc, encoding="unicode") + "\n")
        with open(os.path.join(folder, "meta.toml"), "w", encoding="utf-8", newline="\n") as f:
            f.write(f'name = "{name}"\ncreated = {now}\nupdated = {now}\nversion = "v2026.11.16.5901"\nsystems = [ "Sol", ]\n')
    with open(os.path.join(B.REPO, "tools", "testcraft", name, "layout.json"), "w", encoding="utf-8") as f:
        json.dump({"z_main": z_main, "z_nose_gear": z_ng, "model_com": model_com, "fix_used": fix, "calibrating": CALIBRATE}, f, indent=1)
    n_parts = sum(1 for e in doc.iter() if e.tag in ("PartRef", "RootPartRef") and e.get("InstanceOf"))
    fuel = sum(s[2] for s in spec["body"] if s[0] == "tank")
    print(f"{name}: {n_parts} parts; {length:.1f} m long, {2 * (wshape['span'] + R):.1f} m across, {total / 1000:.1f} t ({fuel / 1000:.1f} t kerosene), "
          f"wing {2 * w_area:.0f} m2 = {total / (2 * w_area):.0f} kg/m2, thrust {thrust / 1000:.0f} kN = {thrust / (total * 9.81):.2f} of its weight")
    print(f"    centre of mass {com:.2f} m ahead of the tail's base (nose joint at {z_nose:.1f}); wing's middle at {z_wing:.2f}, its lift {spec['margin'] * w_mac:.2f} m behind the centre of mass; "
          f"main gear ({main_kind}) at {z_main:.2f}, {y_gear:.2f} m out, x {x_main:.2f}; nose gear ({nose_kind}) at {z_ng:.2f}, x {x_nose:.2f}")


if __name__ == "__main__":
    for craft, spec in CRAFT.items():
        if not [a for a in sys.argv[1:] if not a.startswith("--")] or craft in sys.argv[1:]:
            build(craft, spec)
