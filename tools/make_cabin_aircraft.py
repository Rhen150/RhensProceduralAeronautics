"""
Writes three aircraft built from this mod's own parts, one a body diameter, to be flown by
tools/scenario_ksa.sh's "flight" mode (a take-off and two and a half minutes of climb):

    python tools/make_cabin_aircraft.py      ->  tools/testcraft/<name>/ and the game's Vehicles/<name>/

Owner, 2026-11-28: "can you make 3 different vehicles and fly them using all of our proc-aero parts?"

    CabinFlyer_1m_Kestrel   Kestrel nose | inline cockpit F | crew cabin H | three 1 m tanks | PAJ-10 turbojet
    CabinFlyer_2m_Heron     Heron nose | frame K: crew half M over gear half Q | frame K: inline cockpit I over fuel
                            half S | frame K: fuel half O over fuel half S | a 2 m tank | PAJ-20 turbofan with a pair
                            of shock-cone intakes
    CabinFlyer_3m_Pelican   Pelican nose | frame L: crew half N over gear half R | frame L: inline cockpit J over fuel
                            half T | frame L: fuel half P over fuel half T | a 3 m tank | PAJ-30 turbofan

Between them: all 14 modules, a cockpit of each diameter, procedural wings (main wing, canard, fin), four kinds of gear
pod, three jet engines and the procedural intake. The cockpits B, C and G are noses of the same diameters and are not
aboard: a craft has one nose.

HOW THEY ARE LAID OUT. Each is the owner's own flyer (FlyerTest_001: a canard, main wing aft, a fin, three gear pods,
standing about 5 degrees nose up on its gear) in the proportions that flyer flies with, worked out again for each
craft's own weights:

  * the main wing's area is the craft's mass over WING_LOADING; the canard is CANARD of that, the fin FIN of it;
  * the canard sits on the first module behind the nose, and the main wing is put where it brings the lift of wing
    and canard together to MARGIN x sqrt(mass / the flyer's) behind the centre of mass (the flyer's: 1.05 m);
  * the main gear stands MAIN_BACK of the fuselage's length behind the centre of mass, under the wing where the wing
    is there to stand under and against the fuselage's side where it is not; the nose gear under the back of the nose;
  * the nose leg is longer by what stands the craft GROUND_DEG nose up.

The masses are the parts' own (cockpits.json, modules.json, the part files), with two guesses: WING_KG a square metre
of wing and TANK_KG a square metre of a stock tank's skin (both from the flyer's 6 t without engine or fuel).

WHAT IS NOT REAL YET. The fuel is in the stock tanks: a frame's stack connectors carry no fluid, so nothing in a fuel
half can reach an engine (the halves fly empty; a thing to put right in the part files). The gear halves' own gear is
a model with no wheels in the physics: the craft stands on gear pods. Canopies and doors stay shut.

Stock parts are copied from saved craft, as tools/make_spaceplane.py does it (and with its helpers): a saved part
carries its pieces and what its tanks hold. The craft lies along Z, nose to +Z, top to +X, as the owner's planes do.
"""
import copy
import datetime
import json
import math
import os
import re
import shutil
import xml.etree.ElementTree as ET

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
USER = os.path.join(os.path.expanduser("~"), "Documents", "My Games", "Kitten Space Agency")
GAME = r"C:\Program Files\Kitten Space Agency\Content\Core"
HALF = math.pi / 2.0
FUSE = (0.0, -HALF, math.pi)            # a part's own +X to the nose (+Z), its +Z up (+X): stock parts and this mod's alike
WING_LOADING = 160.0                    # kg a square metre of main wing (the flyer: 154 with the turbofan's fuel, 235 full)
CANARD, FIN = 0.26, 0.17                # of the main wing's area (the flyer: 16 and 10.4 m2 to 62)
MARGIN, FLYER_KG = 1.05, 9550.0
MAIN_BACK = 0.18
GROUND_DEG = 3.5
WING_KG, TANK_KG = 15.0, 16.0

# what the game will load: the deployed mods, not the source (which another session is changing)
mod_assets = "".join(open(os.path.join(USER, "mods", "ProcAeroParts", f), encoding="utf-8").read()
                     for f in ("ProcAeroPartsAssets.xml", "ProcAeroPartsJetAssets.xml", "ProcAeroPartsDuctAssets.xml"))
cabin_assets = "".join(open(os.path.join(USER, "mods", "ProcAeroPartsCockpits", f), encoding="utf-8").read()
                       for f in ("ProcAeroPartsCockpitAssets.xml", "ProcAeroPartsModuleAssets.xml"))
PARTS = json.load(open(os.path.join(REPO, "blender", "out", "cockpits", "cockpits.json"), encoding="utf-8"))
PARTS.update(json.load(open(os.path.join(REPO, "blender", "out", "modules", "modules.json"), encoding="utf-8")))
rocket = ET.parse(os.path.join(GAME, "defaultvehicles", "Rocket", "vehicle.xml")).getroot()
flyer = ET.parse(os.path.join(REPO, "tools", "testcraft", "JetFlyerTest_turbofan", "vehicle.xml")).getroot()
GEAR_DROP = {"nose": 0.955, "nose_l": 2.008, "twist": 0.711, "trail": 1.280, "bogie": 2.111, "bogie6": 2.566, "c5_main": 3.754, "c5_nose": 2.031}   # the axle under the pod's own origin (the mod's log)
GEAR_KG = {"nose": 143, "nose_l": 630, "twist": 143, "trail": 143, "bogie": 635, "bogie6": 840, "c5_main": 3015, "c5_nose": 1111}

_next = [1]


def new_id():
    _next[0] += 1
    return str(_next[0] - 1)


def transform(pos, rot, scale=None):
    t = ET.Element("Transform")
    ET.SubElement(t, "Position", X=f"{pos[0]:.4f}", Y=f"{pos[1]:.4f}", Z=f"{pos[2]:.4f}")
    ET.SubElement(t, "Rotation", X=f"{rot[0]:.4f}", Y=f"{rot[1]:.4f}", Z=f"{rot[2]:.4f}")
    s = scale or ("1", "1", "1")
    ET.SubElement(t, "Scale", X=s[0], Y=s[1], Z=s[2])
    return t


def stock(instance, pos, rot, source):
    """A stock part as a saved craft has it: its pieces and what its modules hold; not its place, its joins or what hung on it."""
    found = next(e for e in source.iter() if e.tag in ("PartRef", "RootPartRef") and e.get("InstanceOf") == instance)
    part = copy.deepcopy(found)
    part.tag = "PartRef"
    for child in list(part):
        if child.tag in ("Transform", "PartConnectorRef", "SymmetryRef", "PartRef"):
            part.remove(child)
    for e in part.iter():
        if e.get("LocalInstanceId"):
            e.set("LocalInstanceId", new_id())
        if e.get("Stage"):
            e.set("Stage", "0")
    part.insert(0, transform(pos, rot))
    return part


def written(instance, pos, rot, assets, scale=None, extra=()):
    """A part written from its part file: every piece it has, in the file's order."""
    block = re.search(r'<Part Id="%s"[^>]*>(.*?)\n  </Part>' % re.escape(instance), assets, re.S)
    assert block, instance
    part = ET.Element("PartRef", InstanceOf=instance, LocalInstanceId=new_id(), Stage="0")
    part.append(transform(pos, rot, scale))
    for ref in re.findall(r'<SubPart Key="[^"]+" Ref="([^"]+)"', block.group(1)):
        ET.SubElement(part, "SubPartRef", InstanceOf=ref, LocalInstanceId=new_id(), Stage="0")
    for e in extra:
        part.append(e)
    return part


def join(a, a_index, b, b_index):
    """Two parts joined node to node: each names the other at its connector. b goes into a's branch of the tree."""
    for part, index, other in ((a, a_index, b), (b, b_index, a)):
        ref = ET.Element("PartConnectorRef", Index=str(index), ConnectedLocalInstanceId=other.get("LocalInstanceId"))
        part.insert(1 + sum(1 for c in part if c.tag == "PartConnectorRef"), ref)
    nest(a, b)


def hang(child, host):
    """A part mounted on another's surface: only the mounted part says so."""
    child.insert(1, ET.Element("PartConnectorRef", Index="0", ConnectedLocalInstanceId=host.get("LocalInstanceId")))
    nest(host, child)


def nest(parent, child):
    """Child parts come after a part's connections and before its pieces."""
    at = 0
    for k, c in enumerate(list(parent)):
        if c.tag in ("Transform", "PartConnectorRef", "PartRef", "SymmetryRef"):
            at = k + 1
    parent.insert(at, child)


def fill(tank, kerosene_kg):
    """A copied tank holding kerosene and nothing else (its first tank; any other it has, empty)."""
    first = True
    for data in tank.findall("TankData"):
        for mole in data.findall("Mole"):
            data.remove(mole)
        role = data.find("RoleAffinity")
        if role is None:
            role = ET.SubElement(data, "RoleAffinity")
        role.text = "Engine"
        if first and kerosene_kg > 1.0:
            mole = ET.SubElement(data, "Mole", SubstancePhaseId="Kerosene(l)")
            ET.SubElement(mole, "Mass", Kg=f"{kerosene_kg:.4f}")
            ET.SubElement(mole, "MassFraction", Value="1.0000")
        first = False
    assert not first, "the copied tank has no TankData"


# WingCodec's layout, version 1 (src/ProcAeroParts/Geometry/WingCodec.cs; tools/make_spaceplane.py has the same table)
FIELDS = [("version", 0, 1, 2), ("span", 0.5, 0.02, 12), ("chord", 0.2, 0.02, 11), ("tip", 0.02, 0.01, 7), ("sweep", -30.0, 0.5, 8),
          ("thickness", 0.04, 0.005, 6), ("twist", -15.0, 0.5, 6), ("dihedral", -20.0, 0.5, 7), ("mirrored", 0, 1, 1),
          ("inner", 0.0, 0.02, 6), ("outer", 0.0, 0.02, 6), ("share", 0.10, 0.01, 6), ("deflection", 0.0, 2.5, 4), ("roles", 0, 1, 8),
          ("camber", 0.0, 0.01, 4), ("camber_pos", 0.1, 0.1, 3)]


def wing_scale(**shape):
    full = dict(version=1, twist=0.0, dihedral=0.0, mirrored=0, inner=0.0, outer=0.0, share=0.25, deflection=25.0, roles=0, camber=0.0, camber_pos=0.4)
    full.update(shape)
    bits, at = 0, 0
    for name, lo, step, n in FIELDS:
        bits |= max(0, min((1 << n) - 1, round((full[name] - lo) / step))) << at
        at += n
    mask = (1 << 33) - 1
    return [repr(1.0 + ((bits >> (33 * i)) & mask) * 1e-12) for i in range(3)]


def wing(pos, rot, shape):
    part = ET.Element("PartRef", InstanceOf="ProcAeroParts_Wing", LocalInstanceId=new_id(), Stage="0")
    part.append(transform(pos, rot, wing_scale(**shape)))
    for piece in ("Panel", "Surface"):
        ET.SubElement(part, "SubPartRef", InstanceOf=f"ProcAeroParts_Wing_{piece}", LocalInstanceId=new_id(), Stage="0")
    return part


def pair(shape, x, y, z, host):
    """A mirrored pair of wing parts on the fuselage's sides, a symmetry pair in the editor as a hand-made pair is."""
    right = wing((x, y, z), (0.0, -HALF, 0.0), dict(shape, mirrored=1))
    left = wing((x, -y, z), (0.0, -HALF, -math.pi), dict(shape, mirrored=0))
    both = ET.Element("SymmetryRef")
    layer = ET.SubElement(both, "Layer", BaseLocalInstanceId=host.get("LocalInstanceId"), Order="2")
    for w in (right, left):
        ET.SubElement(layer, "PartRef").text = w.get("LocalInstanceId")
    right.insert(1, both)
    for w in (right, left):
        hang(w, host)


def duct_scale(length, side, up, roll, size, intake, twin, joined, symmetry=0):
    """A duct's shape packed into its Scale, as DuctCodec does it (DuctGeometry.cs; tools/make_jet_testcraft.py has the same)."""
    fields = [(1, 0, 1, 2), (length, 0.4, 0.02, 10), (side, -5.1, 0.01, 10), (up, -5.1, 0.01, 10), (roll, -180, 1, 9), (size, 0, 1, 2), (intake, 0, 1, 2),
              (1 if twin else 0, 0, 1, 1), (joined, 0, 0.05, 5), (symmetry, 0, 1, 3)]
    bits, at = 0, 0
    for value, low, step, width in fields:
        bits |= min((1 << width) - 1, max(0, round((value - low) / step))) << at
        at += width
    mask = (1 << 33) - 1
    return [repr(1.0 + ((bits >> (33 * k)) & mask) * 1e-12) for k in range(3)]


def planform(area, aspect, taper):
    """One side of a wing of that area: (span, root chord, mean chord, how far out the mean chord lies)."""
    span = math.sqrt(area * aspect)
    root = 2.0 * area / (span * (1.0 + taper))
    mac = 2.0 / 3.0 * root * (1.0 + taper + taper * taper) / (1.0 + taper)
    return span, root, mac, span / 3.0 * (1.0 + 2.0 * taper) / (1.0 + taper)


def connectors(c):
    return [(k["key"], tuple(k["pos"])) for k in c["connectors"]]


CRAFT = {
    "CabinFlyer_1m_Kestrel": dict(
        R=0.5, nose="A", stack=[("F",), ("H",)],
        tank=("CoreFuelTankA_Prefab_LF1WHalfHB", 0.5, 3, 500.0, rocket),
        engine=("ProcAeroParts_Jet_Turbojet", "PAJ-10 Turbojet", 3.0, 1650.0, 155e3),
        gear=("nose", "nose"), duct=None, sweep=28.0, aspect=1.9),
    "CabinFlyer_2m_Heron": dict(
        R=1.0, nose="D", stack=[("K", "M", "Q"), ("K", "I", "S"), ("K", "O", "S")],
        tank=("CoreFuelTankA_Prefab_LF2W4HD", 4.0, 1, 1500.0, flyer),
        engine=("ProcAeroParts_Jet_TurbofanLarge", "PAJ-20 Turbofan", 4.0, 3570.0, 184e3),
        gear=("nose_l", "nose_l"), duct=dict(size=2, intake=1), sweep=14.0, aspect=3.0),
    "CabinFlyer_3m_Pelican": dict(
        R=1.5, nose="E", stack=[("L", "N", "R"), ("L", "J", "T"), ("L", "P", "T")],
        tank=("CoreFuelTankA_Prefab_LF3W3HA", 3.0, 1, 3000.0, rocket),
        engine=("ProcAeroParts_Jet_TurbofanHuge", "PAJ-30 Turbofan", 6.0, 6900.0, 414e3),
        gear=("bogie6", "c5_nose"), duct=None, sweep=18.0, aspect=3.2),
}


def build(name, spec):
    _next[0] = 1
    R = spec["R"]
    masses = []                                   # (kg, z of its centre)

    def ours(X, z0, off=(0.0, 0.0, 0.0)):
        """One of this mod's cabin parts with its back face (its own x = 0) at z0, moved by `off` in its own axes."""
        c = PARTS[X]
        part = written(c["id"], (off[2], -off[1], z0 + off[0]), FUSE, cabin_assets)
        masses.append((c["mass_kg"], z0 + off[0] + c["centre_of_mass"][0]))
        return part

    # from the engine's front face (z = 0) forward: tanks, the modules, the nose
    e_id, e_ctl, e_len, e_kg, e_n = spec["engine"]
    engine = written(e_id, (0.0, 0.0, 0.0), (-HALF, -HALF, -HALF), mod_assets,
                     extra=[ET.Element("EngineController", InstanceOf=e_ctl, LocalInstanceId=new_id(), ActiveInStage="false", Sequence="1")])
    masses.append((e_kg, -0.45 * e_len))
    t_id, t_len, t_n, t_fuel, t_src = spec["tank"]
    tanks = []
    for i in range(t_n):
        zc = t_len * (i + 0.5)
        t = stock(t_id, (0.0, 0.0, zc), FUSE, t_src)
        fill(t, t_fuel)
        tanks.append(t)
        masses.append((TANK_KG * (2 * math.pi * R * t_len + 2 * math.pi * R * R) + t_fuel, zc))
    z = t_len * t_n
    built = []                                    # from the tail forward: (the stack part, [halves])
    for group in reversed(spec["stack"]):
        body = PARTS[group[0]]
        part = ours(group[0], z)
        halves = []
        for half, bay in zip(group[1:], ("_bay_upper", "_bay_lower")):
            a = dict(connectors(body))[bay]
            b = dict(connectors(PARTS[half]))["_bay"]
            halves.append((ours(half, z, tuple(a[k] - b[k] for k in range(3))), [k for k, _ in connectors(body)].index(bay)))
        built.append((group[0], part, halves, z))
        z += body["length"]
    nose_c = PARTS[spec["nose"]]
    nose = ours(spec["nose"], z)
    z_nose, length = z, z + nose_c["length"] + e_len

    # the tree: the nose is the root; each part forward of another holds it
    nose.tag = "RootPartRef"
    ahead = nose
    for X, part, halves, _ in reversed(built):
        own = [k for k, _ in connectors(PARTS[X])]
        join(ahead, 0 if ahead is nose else [k for k, _ in connectors(PARTS[ahead_name])].index("_stack_back"), part, own.index("_stack_front"))
        for h, bay_index in halves:
            join(part, bay_index, h, 0)
        ahead, ahead_name = part, X
    back = 0 if ahead is nose else [k for k, _ in connectors(PARTS[ahead_name])].index("_stack_back")
    join(ahead, back, tanks[-1], 0)
    for i in range(t_n - 1, 0, -1):
        join(tanks[i], 1, tanks[i - 1], 0)
    join(tanks[0], 1, engine, 0)
    # a probe core inside the rearmost module, for a craft with nobody aboard to have something that flies it
    probe = stock("CoreCommandC_Prefab_ProbeCoreMediumA", (0.0, 0.0, built[0][3] + 0.5 * PARTS[built[0][0]]["length"]), FUSE, flyer)
    hang(probe, built[0][1])
    masses.append((60.0, built[0][3] + 0.5 * PARTS[built[0][0]]["length"]))

    # wings and gear, where this craft's own weights put them
    main_kind, nose_kind = spec["gear"]
    z_can = built[-1][3] + 0.5 * PARTS[built[-1][0]]["length"]
    z_ng = z_nose + 0.5
    dry = sum(m for m, _ in masses) + 2 * GEAR_KG[main_kind] + GEAR_KG[nose_kind]
    area = (dry / (1.0 - WING_KG * (1 + CANARD + FIN) / WING_LOADING)) / WING_LOADING            # the wings carry themselves too
    span, root, mac, y_m = planform(area / 2.0, spec["aspect"], 0.45)
    c_span, c_root, c_mac, c_ym = planform(CANARD * area / 2.0, 2.2, 0.5)
    f_span, f_root, f_mac, f_ym = planform(FIN * area, 1.4, 0.45)
    sweep = math.tan(math.radians(spec["sweep"]))
    z_fin = -0.25 * e_len
    ac_can = z_can + c_root / 2 - c_ym * math.tan(math.radians(10.0)) - 0.25 * c_mac
    z_wing = z_main = com = 0.0
    for _ in range(8):
        all_m = masses + [(WING_KG * area, z_wing - 0.1 * root), (WING_KG * CANARD * area, z_can), (WING_KG * FIN * area, z_fin),
                          (2 * GEAR_KG[main_kind], z_main), (GEAR_KG[nose_kind], z_ng)]
        total = sum(m for m, _ in all_m)
        com = sum(m * zz for m, zz in all_m) / total
        margin = MARGIN * math.sqrt(total / FLYER_KG)
        ac_wing = ((1 + CANARD) * (com - margin) - CANARD * ac_can)
        z_wing = ac_wing - root / 2 + y_m * sweep + 0.25 * mac          # the middle of the root chord, where a wing part's own middle is
        z_main = com - MAIN_BACK * length
    # the main gear under the wing if the wing is over it there, else against the fuselage's side
    y_gear = R + 0.28 * span
    le, te = z_wing + root / 2 - 0.28 * span * sweep, z_wing - root / 2 + 0.28 * span * (root * 0.55 / span - sweep)
    if not (te + 0.3 < z_main < le - 0.3):
        y_gear = R + 0.45
    x_main = -R + 0.17
    wheel_main = x_main - GEAR_DROP[main_kind]
    x_nose = wheel_main - (z_ng - z_main) * math.tan(math.radians(GROUND_DEG)) + GEAR_DROP[nose_kind]

    wing_host = min([(abs(zz + 0.5 * PARTS[X]["length"] - z_wing), p) for X, p, _, zz in built] + [(abs(t_len * (i + 0.5) - z_wing), t) for i, t in enumerate(tanks)], key=lambda q: q[0])[1]
    pair(dict(span=span, chord=root, tip=0.45, sweep=spec["sweep"], thickness=0.10, dihedral=2.0, inner=0.26, outer=0.96, share=0.33, deflection=25.0),
         -0.4 * R, R, z_wing, wing_host)
    pair(dict(span=c_span, chord=c_root, tip=0.5, sweep=10.0, thickness=0.10, inner=0.2, outer=0.88, share=0.44, deflection=37.5), 0.0, R, z_can, built[-1][1])
    hang(wing((R, 0.0, z_fin), (-HALF, -HALF, 0.0), dict(span=f_span, chord=f_root, tip=0.45, sweep=35.0, thickness=0.10, inner=0.1, outer=0.9, share=0.3, deflection=25.0)), engine)
    GEAR = (0.0, -HALF, math.pi)
    for side in (1.0, -1.0):
        hang(written(f"ProcAeroParts_Gear_{main_kind}", (x_main, side * y_gear, z_main), GEAR, mod_assets), wing_host)
    hang(written(f"ProcAeroParts_Gear_{nose_kind}", (x_nose, 0.0, z_ng), GEAR, mod_assets), nose)
    if spec["duct"]:
        hang(written("ProcAeroParts_Duct", (0.0, 0.0, 0.0), FUSE, mod_assets,
                     scale=duct_scale(length=t_len * t_n + 1.5, side=R, up=0.45 * R, roll=0.0, twin=True, joined=0.0, **spec["duct"])), engine)

    doc = ET.Element("VehicleSaveData", Id=name, ActiveSequence="0")
    doc.append(nose)
    ET.SubElement(doc, "LaunchGameTime")
    ET.indent(doc, space="  ")
    now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.0000000")
    for folder in (os.path.join(REPO, "tools", "testcraft", name), os.path.join(USER, "Vehicles", name)):
        os.makedirs(folder, exist_ok=True)
        with open(os.path.join(folder, "vehicle.xml"), "w", encoding="utf-8", newline="\n") as f:
            f.write('<?xml version="1.0" encoding="utf-8"?>\n' + ET.tostring(doc, encoding="unicode") + "\n")
        with open(os.path.join(folder, "meta.toml"), "w", encoding="utf-8", newline="\n") as f:
            f.write(f'name = "{name}"\ncreated = {now}\nupdated = {now}\nversion = "v2026.11.16.5901"\nsystems = [ "Sol", ]\n')
    n_parts = sum(1 for e in doc.iter() if e.tag in ("PartRef", "RootPartRef") and e.get("InstanceOf"))
    print(f"{name}: {n_parts} parts, {sum(1 for e in doc.iter() if e.tag == 'SubPartRef')} pieces; {length:.1f} m long, {total / 1000:.1f} t "
          f"({t_fuel * t_n / 1000:.1f} t of it kerosene), thrust {e_n / 1000:.0f} kN = {e_n / (total * 9.81):.2f} of its weight")
    print(f"    main wing {area:.0f} m2 ({2 * span + 2 * R:.1f} m across, root {root:.1f} m), canard {CANARD * area:.0f} m2, fin {FIN * area:.0f} m2; "
          f"centre of mass {com:.2f} m ahead of the engine's face; wing's middle at {z_wing:.2f}, canard at {z_can:.2f}, lift {margin:.2f} m behind the centre of mass")
    print(f"    main gear ({main_kind}) at z {z_main:.2f}, {y_gear:.2f} m out{' (under the wing)' if y_gear > R + 0.5 else ' (on the fuselage)'}, "
          f"nose gear ({nose_kind}) at z {z_ng:.2f}, leg {x_main - x_nose + GEAR_DROP[nose_kind] - GEAR_DROP[main_kind]:+.2f} m longer; wheelbase {z_ng - z_main:.1f} m")


if __name__ == "__main__":
    for craft, spec in CRAFT.items():
        build(craft, spec)
