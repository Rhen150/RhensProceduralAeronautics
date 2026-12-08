"""
Writes the jet engines' and intakes' KSA part files from src/ProcAeroParts.Ksa/jets.json (which
blender/export_jet_engine.py writes):

    python tools/gen_jet_xml.py

    src/ProcAeroParts.Ksa/ProcAeroPartsJetAssets.xml      meshes, textures, materials, sub-parts, parts
    src/ProcAeroParts.Ksa/ProcAeroPartsJetGameData.xml    names, masses, engines, nozzles, gimbals, feeds

Both are listed in mod.toml (a file left out of that list is never loaded, and nothing reports it).

How an engine is put together for KSA (2026.11):
  - Every rigid piece is a sub-part with its own mesh. Sixteen petals are sixteen sub-parts of one
    mesh. They are listed in jets.json's order, which the mod's code (JetParts.cs) relies on, and a
    saved craft pairs sub-parts by position: once shipped, the list may only be added to at its end.
  - A sub-part is given where it rests: jets.json holds each piece in its parent's frame, so the tree
    is worked down here, the same way the code does it each frame. A turn is written as KSA reads it
    (TransformReference: QuaternionEx.CreateFromXyzRadians, X first, then Y, then Z, the same as
    Blender's "XYZ" Euler).
  - KSA has no engine that breathes air and no air to feed one, and a mod cannot add a new kind of
    module to its XML (XmlHelper only knows KSA's own types). So an engine is written as a rocket,
    which gives it the game's throttle, staging, fuel feed, gimbal, sound and plume, burning a
    one-propellant reaction defined here: kerosene, or hydrogen, with the air taken as free. The
    thrust and fuel flow that rocket works out are then replaced by the mod's own jet model
    (JetEngine.cs), which is where the numbers in ENGINES are used. The reactions' gas properties are
    written from first principles here, not copied from the game's tables.
  - The game's gimbal turns thrust, and turns only meshes of the kind PartModelDynamic. These are
    plain PartModel, so the game steers the thrust and the mod's code turns the nozzle to match.
"""
import json
import os as _os, sys as _sys
_sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
from editor_tags import refs as editor_tag_refs  # the mod's own editor category
import math
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
MOD = os.path.normpath(os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa"))

# What each engine is, for the part files. Thrust and fuel numbers live in JetEngine.cs.
#   nozzles      the nodes that carry a nozzle (and the gimbal, when gimbal > 0)
#   exit         the nozzle's exit, metres behind that node's own origin, and its diameter
#   rockets      (key, reaction, plume, chamber pressure in bar): one for each way of burning
#                The air-breathing ones are given 2 bar. The pressure does not set their thrust (the jet
#                model does), but the game will not push a chamber past what its tanks can feed: at 14 bar
#                the large engine reached only 62 % throttle on tanks a quarter full (in-game test,
#                2026-11-24). A jet's burner is fed by a pump from an unpressurised tank; 2 bar always feeds.
ENGINES = {
    "turbojet": dict(id="ProcAeroParts_Jet_Turbojet", name="Jet engine: afterburning turbojet, kerosene, 1 m", controller="PAJ-10 Turbojet", diameter=1.0, mass=1650.0,
                     nozzles=["nozzle carrier"], gimbal=10.0, slew=25.0, exit=(0.72, 0.70),
                     rockets=[("Burner", "ProcAero_KeroseneAir", "ProcAero_JetDry", 2.0)]),
    "turbofan": dict(id="ProcAeroParts_Jet_Turbofan", name="Jet engine: turbofan, kerosene, 1 m", controller="PAJ-10 Turbofan", diameter=1.0, mass=1150.0,
                     nozzles=["nozzle"], gimbal=0.0, slew=0.0, exit=(2.62, 0.62),
                     rockets=[("Burner", "ProcAero_KeroseneAir", "ProcAero_FanHaze", 2.0)]),
    "combined": dict(id="ProcAeroParts_Jet_Combined", name="Jet engine: air and oxygen dual mode, 1 m", controller="PAJ-10 Dual mode", diameter=1.0, mass=2100.0,
                     nozzles=["bell 1", "bell 2", "bell 3", "bell 4"], gimbal=5.0, slew=20.0, exit=(0.68, 0.30),
                     rockets=[("Air", "ProcAero_HydrogenAir", "ProcAero_CombinedAir", 2.0), ("Rocket", "Hydrolox", "ProcAero_CombinedRocket", 120.0)]),
    # On methane (the engines' roles, JetModel.Specs): KSA's CH4. Three fuel families, three kinds of tank.
    "bigjet": dict(id="ProcAeroParts_Jet_Large", name="Jet engine: supersonic cruise turbojet, methane, 2 m", controller="PAJ-20 Turbojet", diameter=2.0, mass=5100.0,
                   nozzles=["nozzle frame"], gimbal=8.0, slew=15.0, exit=(2.12, 1.70),
                   rockets=[("Burner", "ProcAero_MethaneAir", "ProcAero_JetDry", 2.0)]),
    # The dual-mode engine at half and at twice the size (Rhen, 2026-11-24: the small one "a single large
    # bell", the large one "4 of those large single bells"). Thrust goes by frontal area: a quarter and four
    # times the 1 m engine's. Mass goes as the turbojets' does, 3.1 times for twice the size (1650 kg at
    # 1 m, 5100 kg at 2 m): at four times, 8400 kg, the 2 m engine outweighed Rhen's flyer, whose gear
    # sank under it and which stood on its tail once off the ground (in-game tests, 2026-11-24). The oxygen side's thrust is the game's own sum from chamber
    # pressure and throat: the 1 m engine's four 0.30 m bells give 192 kN at 120 bar, and these bells
    # are 1.163 times as wide for their engine, so 89 bar should give them 48 and 768 kN. It gave 43 and
    # 692 (in-game test, 2026-11-24: the thrust does not quite go with the pressure), so 99 bar.
    "combined_small": dict(id="ProcAeroParts_Jet_CombinedSmall", name="Jet engine: air and oxygen dual mode, 0.5 m", controller="PAJ-05 Dual mode", diameter=0.5, mass=680.0,
                           nozzles=["bell 1"], gimbal=5.0, slew=20.0, exit=(0.791, 0.349),
                           rockets=[("Air", "ProcAero_HydrogenAir", "ProcAero_CombinedAir", 2.0), ("Rocket", "Hydrolox", "ProcAero_CombinedRocket", 99.0)]),
    "combined_large": dict(id="ProcAeroParts_Jet_CombinedLarge", name="Jet engine: air and oxygen dual mode, 2 m", controller="PAJ-20 Dual mode", diameter=2.0, mass=6500.0,
                           nozzles=["bell 1", "bell 2", "bell 3", "bell 4"], gimbal=5.0, slew=20.0, exit=(1.582, 0.698),
                           rockets=[("Air", "ProcAero_HydrogenAir", "ProcAero_CombinedAir", 2.0), ("Rocket", "Hydrolox", "ProcAero_CombinedRocket", 99.0)]),
    # The hybrid: half the length of the long engines and a good deal lighter (Rhen, 2026-11-24). Its
    # nozzle is flat: two flaps that swing together, so the thrust is steered up and down only
    # (pitch_only), about the flaps' hinge line (pivot, in the nozzle body's frame), 20 degrees, fast.
    # The gimbal is on the fixed nozzle body; the mod's code swings the flaps to match (JetParts.ReadGimbals).
    # "Up and down only" is written as 20 degrees of pitch and 2 of yaw, not 0. KSA's allocator
    # (TvcAllocation.SolveStep) takes a step only if the torque it gives lies within about half a degree of
    # the torque still wanted, and what is wanted includes whatever the thrust's own offset from the centre
    # of mass leaves over. With no yaw at all one gimbal can only ever turn the craft about one line, so on
    # any craft whose centre of mass sat a few centimetres to one side the game commanded it NOTHING: the
    # 0.5 m hybrid never moved for the pitch key, nor the 1 m one on a light craft, while the same engine on
    # a heavier craft went to its stop (in-game tests, 2026-11-25). Two degrees of yaw lets the allocator
    # take up that leftover. The flaps do not show it: only their pitch is posed.
    # motor: a stock PowerConsumer on the part, which the mod's code sets the draw of (JetParts.Electricity).
    "hybrid": dict(id="ProcAeroParts_Jet_Hybrid", name="Jet engine: electric-assisted fan, 1 m", controller="PAJ-10 Hybrid", diameter=1.0, mass=780.0,
                   nozzles=["nozzle"], gimbal=20.0, slew=60.0, exit=(2.30, 0.50), pivot=(-1.96, 0.0, 0.0), pitch_only=True, motor=True,
                   rockets=[("Burner", "ProcAero_KeroseneAir", "ProcAero_FanHaze", 2.0)]),
    # The hybrid at half and at twice the size (Rhen, 2026-11-25: "make sure to make different scale ones").
    # The same meshes scaled, wearing the 1 m engine's textures. Mass as the other families: 3.1 times for
    # twice the size. The battery goes with the mass (battery, J): 235 and 2259 MJ against the 1 m engine's 729
    # (2.024 times the first figures, 116, 1116 and 360 MJ, as the motors' powers are: JetModel.Electrics, 2026-11-25).
    "hybrid_small": dict(id="ProcAeroParts_Jet_HybridSmall", name="Jet engine: electric-assisted fan, 0.5 m", controller="PAJ-05 Hybrid", diameter=0.5, mass=250.0,
                         nozzles=["nozzle"], gimbal=20.0, slew=60.0, exit=(1.15, 0.25), pivot=(-0.98, 0.0, 0.0), pitch_only=True, motor=True, battery=235e6,
                         rockets=[("Burner", "ProcAero_KeroseneAir", "ProcAero_FanHaze", 2.0)]),
    "hybrid_large": dict(id="ProcAeroParts_Jet_HybridLarge", name="Jet engine: electric-assisted fan, 2 m", controller="PAJ-20 Hybrid", diameter=2.0, mass=2420.0,
                         nozzles=["nozzle"], gimbal=20.0, slew=60.0, exit=(4.60, 1.00), pivot=(-3.92, 0.0, 0.0), pitch_only=True, motor=True, battery=2259e6,
                         rockets=[("Burner", "ProcAero_KeroseneAir", "ProcAero_FanHaze", 2.0)]),
    # 3 m engines, for KSA's largest tanks (3W). Owner, 2026-11-25: "the largest doesn't look like it fits the
    # largest tank size". Each is its family's 2 m engine at one and a half times the size, wearing the same
    # textures: thrust by frontal area (2.25 times), mass as the families go (3.1 times for twice the size,
    # so 1.94 times here), every length 1.5 times.
    "bigjet_huge": dict(id="ProcAeroParts_Jet_Large3m", name="Jet engine: supersonic cruise turbojet, methane, 3 m", controller="PAJ-30 Turbojet", diameter=3.0, mass=9900.0,
                        nozzles=["nozzle frame"], gimbal=8.0, slew=15.0, exit=(3.18, 2.55),
                        rockets=[("Burner", "ProcAero_MethaneAir", "ProcAero_JetDry", 2.0)]),
    "combined_huge": dict(id="ProcAeroParts_Jet_CombinedHuge", name="Jet engine: air and oxygen dual mode, 3 m", controller="PAJ-30 Dual mode", diameter=3.0, mass=12600.0,
                          # seven 0.9 m bells (Rhen, 2026-11-25): seven of that size are 14.5 times the 1 m engine's four in throat
                          # area, and nine times its oxygen thrust is wanted, so 83 bar in place of its 120
                          nozzles=["bell 1", "bell 2", "bell 3", "bell 4", "bell 5", "bell 6", "bell 7"], gimbal=5.0, slew=20.0, exit=(1.779, 0.863),
                          rockets=[("Air", "ProcAero_HydrogenAir", "ProcAero_CombinedAir", 2.0), ("Rocket", "Hydrolox", "ProcAero_CombinedRocket", 83.0)]),
    "hybrid_huge": dict(id="ProcAeroParts_Jet_HybridHuge", name="Jet engine: electric-assisted fan, 3 m", controller="PAJ-30 Hybrid", diameter=3.0, mass=4700.0,
                        nozzles=["nozzle"], gimbal=20.0, slew=60.0, exit=(6.90, 1.50), pivot=(-5.88, 0.0, 0.0), pitch_only=True, motor=True, battery=4380e6,
                        rockets=[("Burner", "ProcAero_KeroseneAir", "ProcAero_FanHaze", 2.0)]),
}


def sized(source, factor, **over):
    """An engine's entry at another size: its nozzle's exit and its pivot go with the size, the rest is given."""
    spec = dict(ENGINES[source])
    spec["exit"] = tuple(round(v * factor, 4) for v in spec["exit"])
    if "pivot" in spec:
        spec["pivot"] = tuple(round(v * factor, 4) for v in spec["pivot"])
    spec.update(over)
    return spec


# Every family at every size (Rhen, 2026-11-25: "all engines and air intakes should be available at all
# sizes"): 0.5, 1, 2 and 3 m. These are the sizes the turbojet, the turbofan and the large turbojet did
# not have; their meshes are their family's, scaled (blender/export_jet_engine.py, SIZED). Mass goes as
# it does for the others, 3.1 times for twice the size: a third at half, six times at three times.
# Thrust goes by frontal area (JetModel.Specs).
ENGINES.update({
    "turbojet_small": sized("turbojet", 0.5, id="ProcAeroParts_Jet_TurbojetSmall", name="Jet engine: afterburning turbojet, kerosene, 0.5 m", controller="PAJ-05 Turbojet", diameter=0.5, mass=530.0),
    "turbojet_large": sized("turbojet", 2.0, id="ProcAeroParts_Jet_TurbojetLarge", name="Jet engine: afterburning turbojet, kerosene, 2 m", controller="PAJ-20 Turbojet", diameter=2.0, mass=5100.0),
    "turbojet_huge": sized("turbojet", 3.0, id="ProcAeroParts_Jet_TurbojetHuge", name="Jet engine: afterburning turbojet, kerosene, 3 m", controller="PAJ-30 Turbojet", diameter=3.0, mass=9900.0),
    "turbofan_small": sized("turbofan", 0.5, id="ProcAeroParts_Jet_TurbofanSmall", name="Jet engine: turbofan, kerosene, 0.5 m", controller="PAJ-05 Turbofan", diameter=0.5, mass=370.0),
    "turbofan_large": sized("turbofan", 2.0, id="ProcAeroParts_Jet_TurbofanLarge", name="Jet engine: turbofan, kerosene, 2 m", controller="PAJ-20 Turbofan", diameter=2.0, mass=3570.0),
    "turbofan_huge": sized("turbofan", 3.0, id="ProcAeroParts_Jet_TurbofanHuge", name="Jet engine: turbofan, kerosene, 3 m", controller="PAJ-30 Turbofan", diameter=3.0, mass=6900.0),
    "bigjet_small": sized("bigjet", 0.25, id="ProcAeroParts_Jet_Large05m", name="Jet engine: supersonic cruise turbojet, methane, 0.5 m", controller="PAJ-05 Turbojet", diameter=0.5, mass=530.0),
    "bigjet_mid": sized("bigjet", 0.5, id="ProcAeroParts_Jet_Large1m", name="Jet engine: supersonic cruise turbojet, methane, 1 m", controller="PAJ-10 Turbojet", diameter=1.0, mass=1650.0),
})
# The engines' names in the parts list (Rhen, 2026-11-25: "can you come up with names for all of the engines?").
# In the game's own style ("LR91 Vac", "VTR-10", "RAIR-1 Antimatter Ramjet"): a short designation, a name, and what
# it is. The designation is the family's letters, the engine's width in metres, and its greatest thrust standing
# still at sea level in kilonewtons, with the afterburner if it has one (Rhen: "lets also use designations like
# TJA1-200 to indicate 1m at 200KN for example (dont take that as values to change)"). The thrust is read from
# JetModel.cs, the one place it is set, so a retuned engine renames itself the next time this script is run.
#
# The names go by SIZE (Rhen again, of a first set that gave each family one cat: "are cat names too on the
# nose? what about rodent names for the small ones, small cat names, medium cats and big cats for the big ones?"):
# rodents at 0.5 m, small wild cats at 1 m, the middle-sized cats at 2 m, the big cats at 3 m. So the animal says
# how big the engine is, and the letters say what kind. Within a size each family has the animal that does what the
# engine does:
#
#   afterburning turbojet, the sprinter    chipmunk, caracal, cheetah, lion (whose roar is the afterburner's)
#   turbofan, the long-range cruiser       dormouse (quiet, and frugal), lynx, cougar, tiger: the wide roamers
#   methane cruise turbojet, the heavy one marmot, bobcat, leopard, sabretooth: the stocky ones
#   dual mode, air and then space          chinchilla (the rodent that lives highest), margay (the highest climber),
#                                          irbis (the snow leopard's other name: the cat that lives highest), sphinx
#                                          (a cat with wings)
#   electric-assisted fan, the lifter      jerboa and serval (the two great upward jumpers), panther (a leopard,
#                                          which carries its kill up a tree), jaguar (the strongest for its size)
#
# One word each (Rhen, of "Flying Squirrel", "Snow Leopard" and "Clouded Leopard": "lets do less 2 word names").
#
# Keep JetModel.Title (JetModel.cs) in step: the mod's windows use it. A part's Id and its controller's name are NOT
# changed: saved craft name both.
FAMILIES = {
    "turbojet": ("TJA", "afterburning turbojet", {5: "Chipmunk", 10: "Caracal", 20: "Cheetah", 30: "Lion"}),
    "turbofan": ("TFC", "turbofan", {5: "Dormouse", 10: "Lynx", 20: "Cougar", 30: "Tiger"}),
    "bigjet": ("TJM", "methane cruise turbojet", {5: "Marmot", 10: "Bobcat", 20: "Leopard", 30: "Sabretooth"}),
    "combined": ("DMR", "dual mode, air and oxygen", {5: "Chinchilla", 10: "Margay", 20: "Irbis", 30: "Sphinx"}),
    "hybrid": ("HEF", "electric-assisted fan", {5: "Jerboa", 10: "Serval", 20: "Panther", 30: "Jaguar"}),
}


def thrusts():
    """Each engine kind's greatest static thrust, kN, from JetModel.Specs (its WetThrust, the second number)."""
    import re
    source = open(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "src", "ProcAeroParts.Ksa", "Ksa", "JetModel.cs"), encoding="utf-8").read()
    found = {kind: float(wet) / 1000.0 for kind, wet in re.findall(r'\["(\w+)"\] = new Spec\([0-9.e]+, ([0-9.e]+),', source)}
    assert len(found) >= 20, f"only {len(found)} engine specs read from JetModel.cs"
    return found


THRUST_KN = thrusts()


def display(kind, spec):
    letters, what, animals = FAMILIES[kind.split("_")[0]]
    tenths = round(spec["diameter"] * 10)
    return f"{letters}{spec['diameter']:g}-{math.floor(THRUST_KN[kind] + 0.5)} {animals[tenths]}, {what} {spec['diameter']:g} m"


# Every jet burning in air has a contrail to leave (Rhen, 2026-11-25: "can you get conditional contrails working?";
# until then only the turbofans had one, and Rhen's turbojet could never trail). When it does is JetContrail's rule
# (JetModel.cs). The dual-mode engine's oxygen nozzles ("Rocket") have none: a rocket's own plume is the game's.
def trails(rocket_key):
    return rocket_key != "Rocket"
INTAKE_NAMES = {"pitot": "Air intake: pitot, subsonic", "cone": "Air intake: shock cone, supersonic", "ramp": "Air intake: ramp, supersonic",
                "chin": "Air intake: chin, bean mouth"}
INTAKE_MASS = {"pitot": 90.0, "cone": 140.0, "ramp": 260.0, "chin": 160.0}     # kg at the 1 m outlet; goes with the square of the size


# ---------------------------------------------------------------- quaternions (x, y, z, w), as jets.json has them
def qmul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx, aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def qrot(q, v):
    x, y, z, w = q
    vx, vy, vz = v
    tx, ty, tz = 2 * (y * vz - z * vy), 2 * (z * vx - x * vz), 2 * (x * vy - y * vx)
    return (vx + w * tx + y * tz - z * ty, vy + w * ty + z * tx - x * tz, vz + w * tz + x * ty - y * tx)


def arc(a, b):
    """The shortest turn that takes direction a to direction b."""
    la, lb = math.sqrt(sum(c * c for c in a)), math.sqrt(sum(c * c for c in b))
    a, b = [c / la for c in a], [c / lb for c in b]
    d = sum(p * q for p, q in zip(a, b))
    if d < -0.999999:
        return (0.0, 0.0, 1.0, 0.0)
    c = (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
    q = (*c, 1.0 + d)
    n = math.sqrt(sum(e * e for e in q))
    return tuple(e / n for e in q)


def xyz(q):
    """The X, Y, Z angles KSA's CreateFromXyzRadians turns back into this quaternion."""
    x, y, z, w = q
    return (math.atan2(2 * (w * x + y * z), 1 - 2 * (x * x + y * y)), math.asin(max(-1.0, min(1.0, 2 * (w * y - z * x)))),
            math.atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)))


def rest(nodes):
    """Every node's place in the engine's frame with every control at nothing: {key: (pos, quat)}. JetParts.cs does the same, each frame."""
    out = {}
    for n in nodes:                                   # parents come first in the list
        p, q = tuple(n["pos"]), tuple(n["rot"])
        if n["parent"]:
            pp, pq = out[n["parent"]]
            p = tuple(a + b for a, b in zip(pp, qrot(pq, p)))
            q = qmul(pq, q)
        out[n["key"]] = (p, q)
    for n in nodes:                                   # struts: pointed at what they hold
        if "aim" in n:
            p, q = out[n["key"]]
            target = out[n["aim"]["target"]][0]
            d = tuple(a - b for a, b in zip(target, p))
            q = qmul(arc(qrot(q, (0.0, 1.0, 0.0)), d), q)
            if n["aim"]["slide"]:
                length = math.sqrt(sum(c * c for c in d))
                p = tuple(a + c / length * (length - n["aim"]["rest"]) for a, c in zip(p, d))
            out[n["key"]] = (p, q)
    return out


def slug(text):
    return "".join(w[:1].upper() + w[1:] for w in re.split(r"[^A-Za-z0-9]+", text) if w)


def transform(p, q=None, pad="        "):
    s = f'{pad}<Transform><Position X="{p[0]:.5f}" Y="{p[1]:.5f}" Z="{p[2]:.5f}" />'
    if q is not None:
        a = xyz(q)
        if max(abs(c) for c in a) > 1e-6:
            s += f'<Rotation X="{a[0]:.6f}" Y="{a[1]:.6f}" Z="{a[2]:.6f}" />'
    return s + "</Transform>"


def reaction(rid, name, text, reactant, kelvin, gamma, molar):
    """
    A one-propellant reaction: the fuel alone, the air taken as free. The gas it makes is what leaves a
    jet's burner: mostly nitrogen, so about air's molar mass, at the turbine's inlet temperature. KSA
    wants the gas at fourteen pressures, evenly spaced in ln(Pa) from 0.2 to 1200 bar; a jet's gas
    hardly changes with pressure over the little of that range it uses, so the rows are the same.
    """
    rows = "".join(f'''      <PressureCondition>
        <LnPressure Value="{math.log(2.0e4) + i * (math.log(1.2e8) - math.log(2.0e4)) / 13:.12f}" />
        <Temperature K="{kelvin:.1f}" />
        <Gamma Value="{gamma:.3f}" />
        <MolarMass GPerMol="{molar:.2f}" />
      </PressureCondition>
''' for i in range(14))
    return f'''  <FixedReaction Id="{rid}" Category="Monopropellant">
    <Name Value="{name}" />
    <Description Value="{text}" />
    <Reactants>
      <Reactant Ref="{reactant}" Phase="Liquid" MassShare="1.0" />
    </Reactants>
    <PressureConditions>
{rows}    </PressureConditions>
  </FixedReaction>
'''


def sheet_assets(sheet):
    base = f"ProcAeroParts_Jet_{sheet}"
    return (''.join(f'  <Texture Id="{base}_{w}" Path="Textures/{base}_{w}.png" Category="Vessel" />\n' for w in ("albedo", "normal", "orm"))
            + f'''  <PbrMaterial Id="{base}_Material">
    <Diffuse Ref="{base}_albedo" />
    <Normal Ref="{base}_normal" />
    <AoRoughMetal Ref="{base}_orm" />
  </PbrMaterial>
''')


def subpart_def(mesh, collider=""):
    return f'''  <SubPart Id="{mesh["id"]}">
    <Components>
      <PartModel Key="{mesh["id"]}_Model">
        <Mesh Ref="{mesh["id"]}" />
        <Material Ref="ProcAeroParts_Jet_{mesh["sheet"]}_Material" />
      </PartModel>
      <MeshView>
        <Mesh Ref="{mesh["id"]}" />
      </MeshView>
{collider}    </Components>
  </SubPart>
'''


def connector_xml(key, pos, rot=None):
    r = f'<Rotation X="{rot[0]:.5f}" Y="{rot[1]:.5f}" Z="{rot[2]:.5f}" />' if rot else ""
    return f'''      <Connector Key="{key}">
        <Transform><Position X="{pos[0]:.5f}" Y="{pos[1]:.5f}" Z="{pos[2]:.5f}" />{r}</Transform>
      </Connector>
'''


def connectors_of(e):
    """
    (key, position, turn, is a stack end). A connector looks along its own +X: the front of the stack
    as it stands, the back turned half round, a hard point turned to look straight out of the casing
    (the gear's own mount is Rotation Y = -90 degrees, looking up).
    """
    out = []
    for c in e["connectors"]:
        k, p = c["key"], c["pos"]
        if k.startswith("stack front"):
            out.append(("_stack_front", p, None, True))
        elif k.startswith("stack back"):
            out.append(("_stack_back", p, (0.0, math.pi, 0.0), True))
        else:
            side, at = re.match(r"mount (\w+) x=(.+)", k).groups()
            turn = {"top": (0.0, -math.pi / 2, 0.0), "left": (0.0, 0.0, math.pi / 2), "right": (0.0, 0.0, -math.pi / 2)}[side]
            out.append((f"_mount_{side}_{'front' if not any(o[0] == f'_mount_{side}_front' for o in out) else 'back'}", p, turn, False))
    return out


def main():
    jets = json.load(open(os.path.join(MOD, "jets.json"), encoding="utf-8"))
    # The meshes and the textures must come from the same unwrap, or every piece draws the wrong patch
    # of its sheet (blender/uv_jet_engine.py, layout_stamp, has the story).
    stale = [k for k, v in jets.get("layouts", {}).items() if v["meshes"] != v["textures"]]
    if stale or "layouts" not in jets:
        raise SystemExit(f"the textures of {stale or 'every sheet'} were not baked on the layout the meshes carry: "
                         "run blender/bake_jet_engine.py on JetEngine_game_uv.blend, then blender/export_jet_engine.py, then this again")
    assets = ['<?xml version="1.0" encoding="utf-8"?>\n<!-- Generated by tools/gen_jet_xml.py; do not edit by hand. -->\n<Assets>\n']
    data = ['<?xml version="1.0" encoding="utf-8"?>\n<!-- Generated by tools/gen_jet_xml.py; do not edit by hand. -->\n<Assets>\n']
    assets.append(reaction("ProcAero_KeroseneAir", "Kerosene + air", "Jet fuel burned in the air the engine takes in. Only the fuel is carried.", "Kerosene", 1650.0, 1.33, 28.9))
    assets.append(reaction("ProcAero_MethaneAir", "Methane + air", "Liquid methane burned in the air the engine takes in. Only the fuel is carried.", "CH4", 1700.0, 1.33, 28.6))
    assets.append(reaction("ProcAero_HydrogenAir", "Hydrogen + air", "Hydrogen burned in the air the engine takes in. Only the fuel is carried.", "H2", 1750.0, 1.32, 26.5))
    report = {}
    sheets_written = set()
    for kind, spec in ENGINES.items():
        e = jets["engines"][kind]
        k = e["scale"]
        assets.append(f'  <MeshAtlas Id="{e["atlas"]}_Atlas" Path="Meshes/{e["atlas"]}.glb" />\n')
        for sheet in e["sheets"]:
            if sheet not in sheets_written:              # a sheet two engines wear is declared once
                sheets_written.add(sheet)
                assets.append(sheet_assets(sheet))
        at = rest(e["nodes"])
        drawn = [n for n in e["nodes"] if n["mesh"]]
        casing = next(n for n in drawn if n["key"] == "casing")
        cm = next(m for m in e["meshes"] if m["id"] == casing["mesh"])
        length, radius = cm["hi"][0] - cm["lo"][0], (cm["hi"][1] - cm["lo"][1]) / 2.0
        # The collider is as wide as the tank the engine goes behind, not as the casing's skin, which stands 5 % proud of
        # it (3.16 m on the "3 m" engine). The game makes its drag from colliders, and that lip, a ring standing square to
        # the air all round the tank's end, cost about 1 m2 of drag on the 3 m engine (the spaceplane's first flight,
        # 2026-11-25). Nothing rests on an engine's skin, so 8 cm of it outside its collider is not missed.
        radius = min(radius, spec["diameter"] / 2.0)
        collider = f'''      <Collider Key="CasingCollider">
        <Colliders>
          <Cylinder Key="Casing">
            <LocationAsmb X="{(cm["hi"][0] + cm["lo"][0]) / 2:.4f}" Y="0" Z="0" />
            <Collider2Asmb X="0" Y="0" Z="-1.5708" />
            <LengthY M="{length:.4f}" />
            <Radius M="{radius:.4f}" />
          </Cylinder>
        </Colliders>
      </Collider>
'''
        for m in e["meshes"]:
            assets.append(subpart_def(m, collider if m["id"] == casing["mesh"] else ""))
        keys = {n["key"]: n["sub"] for n in drawn}
        part = [f'  <Part Id="{spec["id"]}" CrashTolerance="6e7">\n    <SubParts>\n']
        for n in drawn:
            p, q = at[n["key"]]
            part.append(f'      <SubPart Key="{keys[n["key"]]}" Ref="{n["mesh"]}">\n{transform(p, q)}\n      </SubPart>\n')
        part.append("    </SubParts>\n")
        if spec["gimbal"] > 0:
            part.append("    <Gimbals>\n")
            for nz in spec["nozzles"]:
                # the pivot, in the gimballed sub-part's own frame: these pieces are modelled about their pivot
                part.append(f'      <Gimbal Key="{keys[nz]}">\n        <SubPart KeyRef="{keys[nz]}" />\n{transform(spec.get("pivot", (0.0, 0.0, 0.0)))}\n      </Gimbal>\n')
            part.append("    </Gimbals>\n")
        cons = connectors_of(e)
        part.append("    <Connectors>\n" + "".join(connector_xml(c[0], c[1], c[2]) for c in cons) + "    </Connectors>\n  </Part>\n")
        assets.append("".join(part))

        # ---- game data
        x_exit, d_exit = spec["exit"]
        for nz in spec["nozzles"]:
            mesh_id = next(n["mesh"] for n in drawn if n["key"] == nz)
            nozzles = "".join(f'''      <DeLavalNozzle Key="{rk}Nozzle">
        <ExitDiameter M="{d_exit:.3f}" />
        <FxExitDiameter M="{d_exit:.3f}" />
        <AreaRatio Value="{1.6 if rk != "Rocket" else 30.0}" />
        <FlowEfficiency Value="1" />
        <ExpansionEfficiency Value="1" />
        <ExhaustLocation X="{-x_exit:.4f}" Y="0.0" Z="0.0" />
        <ExhaustDirection X="-1" Y="0" Z="0" />
        <ReactionPlumes>
          <ReactionPlume Default="true">
            <VolumetricExhaust Ref="{plume}" />
{'            <PlumeTrail Ref="ProcAero_Contrail" />' + chr(10) if trails(rk) else ""}          </ReactionPlume>
        </ReactionPlumes>
        <SoundEvent Ref="DefaultEngineSoundBehavior" Action="On" />
      </DeLavalNozzle>
''' for rk, _, plume, _ in spec["rockets"])
            data.append(f'  <SubPart Id="{mesh_id}" Modify="Patch">\n    <RocketNozzles Modify="Extend">\n{nozzles}    </RocketNozzles>\n  </SubPart>\n')
        feeds = "".join(f'            <FeedsFrom><Connector KeyRef="{c[0]}" /></FeedsFrom>\n' for c in cons)
        rockets = "".join(f'''      <Rocket Key="{rk}">
        <Core KeyRef="{rk}Chamber" />
        <Nozzles>
{"".join(f'          <Nozzle SubPart="{keys[nz]}" KeyRef="{rk}Nozzle" />' + chr(10) for nz in spec["nozzles"])}        </Nozzles>
        <MinimumThrottle Value="0.05" />
      </Rocket>
''' for rk, _, _, _ in spec["rockets"])
        cores = "".join(f'''      <Combustor Key="{rk}Chamber">
        <FeedsFroms>
{feeds}        </FeedsFroms>
        <Reaction Ref="{reaction_id}">{"<MixtureRatio>5.5</MixtureRatio>" if reaction_id == "Hydrolox" else ""}</Reaction>
        <MaxPressure Bar="{bar:g}" />
        <ThermalEfficiency Value="1" />
      </Combustor>
''' for rk, reaction_id, _, bar in spec["rockets"])
        gimbals = ""
        if spec["gimbal"] > 0:
            gimbals = "    <Gimbals Modify=\"Extend\">\n" + "".join(f'''      <Gimbal Key="{keys[nz]}" Modify="Patch">
        <MaxAngleY Degrees="{spec["gimbal"]:g}" />
        <MaxAngleZ Degrees="{2.0 if spec.get("pitch_only") else spec["gimbal"]:g}" />
        <ConstrainToCircle Value="{"false" if spec.get("pitch_only") else "true"}" />
        <MaxSlewRate DegreesPerSecond="{spec["slew"]:g}" />
      </Gimbal>
''' for nz in spec["nozzles"]) + "    </Gimbals>\n"
        # the motor, the same motor as a generator, and the engine's own battery: 729 MJ on the 1 m engine (360 MJ until 2026-11-25),
        # the 100 kWh of a 100 kg pack of 1 kWh/kg cells (JetModel.Electric has the reasoning, and why the
        # stock batteries will not do). The other sizes' packs go with their engines' mass.
        # Its connectors carry no electricity (NoElectricity, above): the engine is a circuit of its own.
        # Joined to the craft's, its 2.9 MW motor emptied the probe core's 20 kJ battery in the first
        # hundredth of a second and the craft lost its flight computer (in-game test, 2026-11-25: the
        # gimbal stopped answering the stick).
        motor = f'''    <Components Modify="Extend">
      <PowerConsumer LightSwitch="true">
        <Consumed W="0" />
      </PowerConsumer>
      <Generator>
        <Produced W="0" />
      </Generator>
      <Battery>
        <MaximumCapacity J="{spec.get("battery", 729e6):.0f}" />
      </Battery>
    </Components>
''' if spec.get("motor") else ""
        # ThumbnailRotation: the engine's picture in the parts list is taken from behind, its nozzle to the camera and
        # its top up (JetThumbnailHook.cs has the rest: where the camera stands, and the smaller engines shown smaller).
        data.append(f'''  <Part Id="{spec["id"]}" Modify="Patch" DisplayName="{display(kind, spec)}">
    <ThumbnailRotation X="-1.5708" Z="-1.5708" />
    <EditorTags Modify="Extend">{editor_tag_refs("Engines")}</EditorTags>
    <Diameters Modify="Extend"><Diameter M="{spec["diameter"]:g}" /></Diameters>
    <RocketEngineControllers Modify="Extend">
      <RocketEngineController Key="{spec["controller"]}">
        <Rockets>
{"".join(f'          <Rocket KeyRef="{rk}" />' + chr(10) for rk, _, _, _ in spec["rockets"])}        </Rockets>
      </RocketEngineController>
    </RocketEngineControllers>
    <Connectors Modify="Extend">
{"".join(f'      <Connector Key="{c[0]}" Modify="Patch"><Capabilities>{"BulkFluid NoElectricity" if spec.get("motor") else "BulkFluid"}</Capabilities>{"" if c[3] else "<Flags>ToSurface</Flags>"}</Connector>' + chr(10) for c in cons)}    </Connectors>
    <Rockets Modify="Extend">
{rockets}    </Rockets>
    <RocketCores Modify="Extend">
{cores}    </RocketCores>
{gimbals}{motor}    <InertMasses Modify="Extend">
      <SolidCuboidMass>
        <Mass Kg="{spec["mass"]:g}" />
        <LocationAsmb X="{(cm["hi"][0] + cm["lo"][0]) / 2:.4f}" />
        <LengthX M="{length:.4f}" /><LengthY M="{1.4 * radius:.4f}" /><LengthZ M="{1.4 * radius:.4f}" />
      </SolidCuboidMass>
    </InertMasses>
  </Part>
''')
        report[kind] = {"sub-parts": len(drawn), "meshes": len(e["meshes"]), "connectors": len(cons), "nozzles": len(spec["nozzles"]) * len(spec["rockets"])}

    # ---- the intakes: one fixed piece each, at three sizes
    it = jets["intakes"]
    assets.append(f'  <MeshAtlas Id="{it["atlas"]}_Atlas" Path="Meshes/{it["atlas"]}.glb" />\n' + sheet_assets("intakes"))
    for m in it["meshes"]:
        lo, hi = m["lo"], m["hi"]
        mid, size = [(a + b) / 2 for a, b in zip(lo, hi)], [b - a for a, b in zip(lo, hi)]
        collider = f'''      <Collider Key="IntakeCollider">
        <Colliders>
          <Box Key="IntakeBox">
            <LocationAsmb X="{mid[0]:.4f}" Y="{mid[1]:.4f}" Z="{mid[2]:.4f}" />
            <LengthX M="{size[0]:.4f}" /><LengthY M="{size[1]:.4f}" /><LengthZ M="{size[2]:.4f}" />
          </Box>
        </Colliders>
      </Collider>
'''
        assets.append(subpart_def(m, collider))
        pid = m["id"].replace("ProcAeroParts_Jet_Intake_", "ProcAeroParts_Intake_")
        assets.append(f'''  <Part Id="{pid}" CrashTolerance="6e7">
    <SubParts>
      <SubPart Key="{m["id"]}_1" Ref="{m["id"]}">
{transform((0.0, 0.0, 0.0))}
      </SubPart>
    </SubParts>
    <Connectors>
{connector_xml("_outlet", (0.0, 0.0, 0.0), (0.0, math.pi, 0.0))}    </Connectors>
  </Part>
''')
        data.append(f'''  <Part Id="{pid}" Modify="Patch" DisplayName="{INTAKE_NAMES[m["kind"]]}, {m["outlet"]:g} m">
    <EditorTags Modify="Extend">{editor_tag_refs("Engines")}</EditorTags>
    <Diameters Modify="Extend"><Diameter M="{m["outlet"]:g}" /></Diameters>
    <InertMasses Modify="Extend">
      <SolidCuboidMass>
        <Mass Kg="{INTAKE_MASS[m["kind"]] * m["outlet"] ** 2:.0f}" />
        <LocationAsmb X="{mid[0]:.4f}" Y="{mid[1]:.4f}" Z="{mid[2]:.4f}" />
        <LengthX M="{size[0]:.4f}" /><LengthY M="{size[1]:.4f}" /><LengthZ M="{size[2]:.4f}" />
      </SolidCuboidMass>
    </InertMasses>
    <Connectors Modify="Extend"><Connector Key="_outlet" Modify="Patch"><Flags>ToSurface</Flags></Connector></Connectors>
  </Part>
''')
    assets.append("</Assets>\n")
    data.append("</Assets>\n")
    with open(os.path.join(MOD, "ProcAeroPartsJetAssets.xml"), "w", encoding="utf-8", newline="\n") as f:
        f.write("".join(assets))
    with open(os.path.join(MOD, "ProcAeroPartsJetGameData.xml"), "w", encoding="utf-8", newline="\n") as f:
        f.write("".join(data))
    report["intake parts"] = len(it["meshes"])
    print(json.dumps(report, indent=1))


if __name__ == "__main__":
    main()
    print("NOW RUN tools/part_schemes.py: this file was written afresh, without its paint schemes (a craft saved in a scheme will not load until it is run)")
