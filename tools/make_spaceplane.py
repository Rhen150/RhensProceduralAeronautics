"""
Writes a large spaceplane for the launch catapult into the game's vehicle library.

    python tools/make_spaceplane.py            ->  Vehicles\\Catapult_Spaceplane_1\\{vehicle.xml, meta.toml}

Owner, 2026-11-25: "are you confident that you can make some of your own aircraft? can you design a
spaceplane that launches from the catapult? make it as large as you can reasonably."

What it is. One 3 m dual-mode engine (DMR3-990 Sphinx: 990 kN on air, about 1.7 MN on its oxygen), which is
the biggest engine there is, behind three of the game's 3 m x 6 m tanks, a 3-to-2 m adapter, the Mk1 command pod
and a nose cone: 34 m from nose to nozzle. A swept, thin wing of 23 m span low on the rear tank, a fin, and three
landing gear. About 146 t at launch, 118 t of that hydrogen and oxygen.

Why this size. The catapult lets the craft go at 650 m/s, 30 degrees up, 5.3 km high. From there one engine has
to hold it in the air on air-breathing thrust (about 860 kN there) and then push it to orbit on oxygen:

    orbit wants about 7.1 km/s more after the air-breathing run (to about Mach 5), losses counted
    hydrogen and oxygen at about 440 s gives that for a craft that burns 81 % of its mass
    three tanks hold 118 t; engine, tanks, wings, gear and pod come to about 27 t: 81 %
    on its oxygen the engine lifts 1.2 times that weight; on air, 0.6 times, with the wing carrying the rest

A fourth tank would be more than one engine can carry on air, and two engines want two fuselages. So three.

How it is put together. Stock parts are copied out of the game's own example craft "Rocket" (their saved form
carries a list of every piece and of what each tank holds, and the pod's cabin, which is not worth writing by
hand). This mod's parts are written from its part files. The craft lies along Z, nose to +Z, top to +X, as the
owner's planes do. Nothing here is flown: tools in the LaunchCatapult mod launch it (ksa_static_test.sh --sled).
"""
import copy
import datetime
import math
import os
import re
import xml.etree.ElementTree as ET

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(REPO, "src", "ProcAeroParts.Ksa")
GAME = r"C:\Program Files\Kitten Space Agency\Content\Core"
VEHICLES = os.path.join(os.path.expanduser("~"), "Documents", "My Games", "Kitten Space Agency", "Vehicles")
NAME = "Catapult_Spaceplane_1"
HALF = math.pi / 2.0

rocket = ET.parse(os.path.join(GAME, "defaultvehicles", "Rocket", "vehicle.xml")).getroot()
mod_assets = "".join(open(os.path.join(MOD, f), encoding="utf-8").read() for f in ("ProcAeroPartsAssets.xml", "ProcAeroPartsJetAssets.xml", "ProcAeroPartsDuctAssets.xml"))
core_assets = "".join(open(os.path.join(GAME, f), encoding="utf-8").read() for f in os.listdir(GAME) if f.endswith("Assets.xml"))

_next = [1]


def new_id():
    _next[0] += 1
    return str(_next[0] - 1)


def transform(pos, rot):
    t = ET.Element("Transform")
    ET.SubElement(t, "Position", X=f"{pos[0]:.4f}", Y=f"{pos[1]:.4f}", Z=f"{pos[2]:.4f}")
    ET.SubElement(t, "Rotation", X=f"{rot[0]:.4f}", Y=f"{rot[1]:.4f}", Z=f"{rot[2]:.4f}")
    ET.SubElement(t, "Scale", X="1", Y="1", Z="1")
    return t


flyer = ET.parse(os.path.join(REPO, "tools", "testcraft", "JetFlyerTest_combined_huge", "vehicle.xml")).getroot()


def stock(instance, pos, rot, keep_children=(), source=None):
    """A stock part as a saved craft has it (the game's example rocket, or the craft given): its pieces and what its
    modules hold. Its place, its connections and the parts hung on it are not kept (but for the kinds named in
    keep_children)."""
    found = next(e for e in (rocket if source is None else source).iter() if e.tag in ("PartRef", "RootPartRef") and e.get("InstanceOf") == instance)
    part = copy.deepcopy(found)
    part.tag = "PartRef"
    for child in list(part):
        if child.tag in ("Transform", "PartConnectorRef", "SymmetryRef") or (child.tag == "PartRef" and child.get("InstanceOf") not in keep_children):
            part.remove(child)
    ids = {}
    for e in part.iter():
        if e.get("LocalInstanceId"):
            ids[e.get("LocalInstanceId")] = new_id()
    for e in part.iter():
        if e.get("LocalInstanceId"):
            e.set("LocalInstanceId", ids[e.get("LocalInstanceId")])
        if e.tag == "PartConnectorRef":
            e.set("ConnectedLocalInstanceId", ids.get(e.get("ConnectedLocalInstanceId"), e.get("ConnectedLocalInstanceId")))
        if e.tag == "IVASeatData" and e.get("AssignedKittenName"):
            del e.attrib["AssignedKittenName"]          # nobody aboard in the file: a launch crews it
    part.set("Stage", "0")
    # a part kept inside it (the pod's cabin) sits exactly where its host does, as it does in the example rocket
    for child in part:
        if child.tag == "PartRef":
            child.remove(child.find("Transform"))
            child.insert(0, transform(pos, rot))
    part.insert(0, transform(pos, rot))
    return part


def written(instance, pos, rot, assets, scale=None, extra=()):
    """A part written from its part file: every piece it has, in the file's order."""
    block = re.search(r'<Part Id="%s"[^>]*>(.*?)\n  </Part>' % re.escape(instance), assets, re.S)
    assert block, instance
    part = ET.Element("PartRef", InstanceOf=instance, LocalInstanceId=new_id(), Stage="0")
    t = transform(pos, rot)
    if scale:
        t.find("Scale").attrib.update(X=scale[0], Y=scale[1], Z=scale[2])
    part.append(t)
    for ref in re.findall(r'<SubPart Key="[^"]+" Ref="([^"]+)"', block.group(1)):
        ET.SubElement(part, "SubPartRef", InstanceOf=ref, LocalInstanceId=new_id(), Stage="0")
    for e in extra:
        part.append(e)
    return part


def join(a, a_index, b, b_index):
    """Two parts joined node to node: each names the other at its connector."""
    for part, index, other in ((a, a_index, b), (b, b_index, a)):
        ref = ET.Element("PartConnectorRef", Index=str(index), ConnectedLocalInstanceId=other.get("LocalInstanceId"))
        part.insert(1 + sum(1 for c in part if c.tag == "PartConnectorRef"), ref)


def hang(child, host):
    """A part mounted on another's surface: only the mounted part says so. And it goes into the host's branch of the tree."""
    child.insert(1, ET.Element("PartConnectorRef", Index="0", ConnectedLocalInstanceId=host.get("LocalInstanceId")))
    nest(host, child)


def nest(parent, child):
    """Child parts come after a part's connections and before its pieces."""
    at = 0
    for k, c in enumerate(list(parent)):
        if c.tag in ("Transform", "PartConnectorRef", "PartRef", "SymmetryRef"):
            at = k + 1
    parent.insert(at, child)


def fill(tank, hydrogen_kg, oxygen_kg):
    data = tank.find("TankData")
    for mole in data.findall("Mole"):
        data.remove(mole)
    total = hydrogen_kg + oxygen_kg
    for phase, kg in (("H2(l)", hydrogen_kg), ("O2(l)", oxygen_kg)):
        if kg < 1.0:
            continue
        mole = ET.SubElement(data, "Mole", SubstancePhaseId=phase)
        ET.SubElement(mole, "Mass", Kg=f"{kg:.4f}")
        ET.SubElement(mole, "MassFraction", Value=f"{kg / total:.4f}")


# WingCodec's layout, version 1 (src/ProcAeroParts/Geometry/WingCodec.cs; tools/add_fin.py has the same table)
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


def wing(pos, rot, **shape):
    return written("ProcAeroParts_Wing", pos, rot, "", scale=wing_scale(**shape)) if False else _wing(pos, rot, shape)


def _wing(pos, rot, shape):
    part = ET.Element("PartRef", InstanceOf="ProcAeroParts_Wing", LocalInstanceId=new_id(), Stage="0")
    t = transform(pos, rot)
    s = wing_scale(**shape)
    t.find("Scale").attrib.update(X=s[0], Y=s[1], Z=s[2])
    part.append(t)
    for piece in ("Panel", "Surface"):
        ET.SubElement(part, "SubPartRef", InstanceOf=f"ProcAeroParts_Wing_{piece}", LocalInstanceId=new_id(), Stage="0")
    return part


# ------------------------------------------------------------------ the craft
# Along Z from the engine's front face at 0: tanks at 3, 9 and 15, the adapter, the pod, the nose cone.
FUSE = (0.0, -HALF, math.pi)           # a stock part's own +X to the nose (+Z), its +Z up (+X)
R = 1.5                                # the fuselage's radius

# The nose is the one the owner's planes have: the Mk1 lander pod, a probe core and the 2 m ballistic nose cone,
# a slender point 4.7 m long. The first build had the Mk1 command pod as its nose, a blunt cone 2.5 m across; the
# game charges a blunt nose dearly, and that craft could not hold its speed on air (its drag came to 11 m2 of flat
# plate; a third of it was the nose).
NOSE_AT = 18.0 + 1.7953 + 0.8341                 # the pod's middle: the adapter's 2 m end, and the pod's connector behind its middle
pod = stock("CoreCommandB_Prefab_SmallLanderA", (0.0, 0.0, NOSE_AT), (0.0, -HALF, 0.0), source=flyer)
pod.tag = "RootPartRef"
probe = stock("CoreCommandC_Prefab_ProbeCoreMediumA", (-0.0044, 0.0, NOSE_AT + 1.0941), FUSE, source=flyer)
adapter = stock("CoreFairingA_Prefab_InterstageBridgeHollow3W2WA", (0.0, 0.0, 18.0 + 0.8977), FUSE)
tanks = [stock("CoreFuelTankA_Prefab_LF3W6HC", (0.0, 0.0, z), FUSE) for z in (15.0, 9.0, 3.0)]
# What they hold: 21.5 t of hydrogen and 96 t of oxygen. More hydrogen than the oxygen burns with (5.5 to 1),
# because the air-breathing run burns hydrogen alone, about 4 t of it.
# ALL the oxygen is in the rear tank, with the engine and the wing, and the two tanks ahead of it hold hydrogen
# only. Oxygen is four fifths of the weight in a quarter of the room, so this puts the weight
# where the wing is: the centre of mass is 4.1 m ahead of the engine's front face full and 2.3 m empty. Shared out
# evenly (the first build) it was 7.8 m full, the craft was so nose-heavy that full elevons could not lift the nose,
# and the wings carried a third of its weight at best.
#
# The amounts are for burning its oxygen from the release on (the craft cannot hold its speed on the engine's
# air-breathing thrust: tools' catapult test, 2026-11-25): 5.5 of oxygen to 1 of hydrogen, as much as the three
# tanks have room for. 114.2 t of oxygen and 2.2 t of hydrogen fill the rear tank; 9.3 t of hydrogen each the others.
fill(tanks[2], 2200.0, 114200.0)
fill(tanks[1], 9300.0, 0.0)
fill(tanks[0], 9300.0, 0.0)
nose = stock("CoreFairingA_Prefab_Nosecone2WBallisticA", (-0.0044, 0.0, NOSE_AT + 2.4793), (HALF, -HALF, HALF), source=flyer)
engine = written("ProcAeroParts_Jet_CombinedHuge", (0.0, 0.0, 0.0), (-HALF, -HALF, -HALF), mod_assets,
                 extra=[ET.Element("EngineController", InstanceOf="PAJ-30 Dual mode", LocalInstanceId=new_id(), ActiveInStage="false", Sequence="1")])

join(pod, 1, probe, 0)            # the pod's front
join(probe, 1, nose, 0)
join(pod, 0, adapter, 1)          # the pod's back on the adapter's 2 m end
join(adapter, 0, tanks[0], 0)     # the adapter's 3 m end on the front tank's front
join(tanks[0], 1, tanks[1], 0)
join(tanks[1], 1, tanks[2], 0)
join(tanks[2], 1, engine, 0)
nest(probe, nose)
nest(pod, probe)
nest(pod, adapter)
nest(adapter, tanks[0])
nest(tanks[0], tanks[1])
nest(tanks[1], tanks[2])
nest(tanks[2], engine)

# The air intakes (owner, 2026-11-25, of the first craft, which had none: "the air intakes are missing. can you add
# some? ... maybe just add a long shock cone on the top or 2 on the side blended into the fuselage with 1.5m
# offset"). The mod's procedural intake and duct, on the engine's front: a pair of shock cones, one each side,
# their middles 1.5 m out, which is the fuselage's own skin, so each is half sunk into it, and 0.6 m up,
# so that each sits on the chine and the wing's root. They run 10 m forward along the two rear tanks. They are the craft's air supply as
# well as its looks: without an intake the engine gives nothing on air (it flew to orbit on its oxygen without).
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


intakes = written("ProcAeroParts_Duct", (0.0, 0.0, 0.0), FUSE, mod_assets,
                  scale=duct_scale(length=10.0, side=1.5, up=0.6, roll=0.0, size=3, intake=1, twin=True, joined=0.0))
hang(intakes, engine)

# The wing, the chine and the fin, as the owner asked for them after the first craft reached orbit (2026-11-25:
# "would F22 wings but longer and a chine be practical for this vehicle?", then "can you adjust the wings first? and
# make the tail a bit further back and smaller?"). The first craft had a narrow delta (10 m each side, a 9 m root,
# swept 50 degrees) and a 36 m2 fin over the rear tank.
#
# The wing is the F-22's shape, stretched in span: a clipped diamond, its leading edge swept 42 degrees back and its
# trailing edge 13 degrees forward, 11 m each side, a 14 m root tapering to 1.6 m. 86 m2 a side, for 54 before.
# Thin (4 %, the least there is). Its root runs from the rear tank back along the whole engine. A little dihedral,
# so it rights itself in roll. Elevons on the trailing edge from a fifth of the span out.
#
# The chine is a strake 0.9 m wide down each side of the fuselage, from the front of the front tank back into the
# wing's leading edge, its own front swept 70 degrees (the most a wing part has). A fixed wing part with no surface.
#
# WHERE THE WING IS. The first craft flew with its wing's lift acting 0.2 m behind the engine's front face, and
# broke up in pitch with it 1.4 m further forward (WING_AT 2.9: the body's own lift ahead of the centre of mass).
# The chine is 12 m2 a side of lift 13.5 m ahead of the engine's face, so the wing goes further back to keep the
# two together where the first wing alone was: (86 x (L - 6.0) + 11.7 x 13.5) / 97.7 = -0.2 gives L, the wing
# root's leading edge, 3.9 m ahead of the engine's face. 6.0 is how far behind its root's leading edge this wing's
# lift acts (a quarter of the way down its mean chord).
WING = dict(span=11.0, chord=14.0, tip=0.115, sweep=42.0, thickness=0.04, dihedral=3.0, inner=0.2, outer=0.95, share=0.25, deflection=25.0)
WING_LE = 3.9                          # the root's leading edge, ahead of the engine's front face
WING_AT = WING_LE - WING["chord"] / 2  # the middle of the root chord, which is where a wing part's own middle is
CHINE_FROM = 18.0                      # the front tank's front end
CHINE = dict(span=0.9, chord=CHINE_FROM - WING_LE + 0.2, tip=0.88, sweep=70.0, thickness=0.04, dihedral=3.0)
CHINE_AT = CHINE_FROM - CHINE["chord"] / 2


def pair(shape, at, host):
    """A mirrored pair of wing parts low on the fuselage's sides, a symmetry pair in the editor as a hand-made pair is."""
    right = _wing((-0.5, R, at), (0.0, -HALF, 0.0), dict(shape, mirrored=1))
    left = _wing((-0.5, -R, at), (0.0, -HALF, -math.pi), dict(shape, mirrored=0))
    both = ET.Element("SymmetryRef")
    layer = ET.SubElement(both, "Layer", BaseLocalInstanceId=host.get("LocalInstanceId"), Order="2")
    for w in (right, left):
        ET.SubElement(layer, "PartRef").text = w.get("LocalInstanceId")
    right.insert(1, both)
    for w in (right, left):
        hang(w, host)
    return right, left


right, left = pair(WING, WING_AT, tanks[2])
pair(CHINE, CHINE_AT, tanks[1])
# The fin: smaller and further back than the first craft's (36 m2, its middle 1 m behind the engine's front face):
# 25 m2, its middle 4.5 m behind. It stands on the engine. What keeps the nose in front is the fin's area times how
# far it is behind the centre of mass, and that is a little MORE than before (25 m2 at 9 m, for 36 at 5.4, with the
# tanks full), which matters: the second build's fin (20 m2, 3 m behind the centre of mass) did not hold the craft,
# and it was lost six seconds after its release, going sideways.
fin = _wing((R, 0.0, -4.5), (-HALF, -HALF, 0.0), dict(span=6.0, chord=6.5, tip=0.3, sweep=45.0, thickness=0.04, inner=0.1, outer=0.9, share=0.25, deflection=20.0))
hang(fin, engine)

# Landing gear, as the owner's 27 t jet has it (this craft lands at about that weight): the wide-body nose gear
# under the front tank and two of the lighter gear under the wing roots, behind the empty craft's centre of mass.
GEAR = (0.0, -HALF, math.pi)
hang(written("ProcAeroParts_Gear_c5_nose", (-R - 0.58, 0.0, 15.0), GEAR, mod_assets), tanks[0])
for side in (1.0, -1.0):
    hang(written("ProcAeroParts_Gear_nose_l", (-R + 0.68, side * 2.4, 0.5), GEAR, mod_assets), tanks[2])

doc = ET.Element("VehicleSaveData", Id=NAME, ActiveSequence="0")
doc.append(pod)
ET.SubElement(doc, "LaunchGameTime")
ET.indent(doc, space="  ")
folder = os.path.join(VEHICLES, NAME)
os.makedirs(folder, exist_ok=True)
with open(os.path.join(folder, "vehicle.xml"), "w", encoding="utf-8", newline="\n") as f:
    f.write('<?xml version="1.0" encoding="utf-8"?>\n' + ET.tostring(doc, encoding="unicode") + "\n")
now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.0000000")
with open(os.path.join(folder, "meta.toml"), "w", encoding="utf-8", newline="\n") as f:
    f.write(f'name = "{NAME}"\ncreated = {now}\nupdated = {now}\nversion = "v2026.11.16.5901"\nsystems = [ "Sol", ]\n')
parts = sum(1 for e in doc.iter() if e.tag in ("PartRef", "RootPartRef") and e.get("InstanceOf"))
print(f"{NAME}: {parts} parts, {sum(1 for e in doc.iter() if e.tag == 'SubPartRef')} pieces, in {folder}")
