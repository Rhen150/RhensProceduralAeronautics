"""Self-collision check for the animated landing gear in blender/ProcAeroParts_models.blend.

At every other frame of the timeline, for each animated gear, every pair of pieces is tested for
overlapping triangles (BVH). Pairs joined on purpose (a pin, a slider, an axle) are skipped: contact
there is the design. Prints and returns {gear: {"A x B": "n frames, first-last"}}; empty is clean.

Inside Blender (headless or over the Blender MCP):

    exec(open(r"<repo>/tools/collision_check.py").read(), g := {"__name__": "__main__"}); g["RESULT"]
"""
from collections import defaultdict

import bmesh
import bpy
from mathutils.bvhtree import BVHTree

JOINED = {frozenset(p) for p in [
    ("Fitting", "Piston"), ("ActBarrel", "ActRod"), ("ShockBarrel", "ShockRod"),
    ("BraceUpper", "BraceLower"), ("BraceLower", "Fitting"), ("BraceLower", "Leg"), ("BraceLower", "Collar"),
    ("ActRod", "Fitting"), ("ActRod", "Leg"), ("ActRod", "Yoke"),
    ("TorqueUpper", "TorqueLower"), ("TorqueUpper", "Fitting"), ("TorqueUpper", "SteerCollar"), ("TorqueLower", "Piston"),
    ("Wheel", "Piston"), ("Wheel1", "Piston"), ("Wheel2", "Piston"),
    ("Arm", "Leg"), ("ShockBarrel", "Leg"), ("ShockRod", "Arm"),
    ("Collar", "Fitting"), ("Yoke", "Fitting"), ("SteerCollar", "Fitting"), ("SteerCollar", "Piston"),
    ("Airframe", "Fitting"), ("Airframe", "Yoke"), ("Airframe", "Leg"), ("Bogie", "Piston"),
    ("Wheel", "Arm"), ("Wheel1", "Arm"), ("Wheel2", "Arm"),
] + [(f"Wheel{i}", "Bogie") for i in range(1, 7)]
  + [(w, b) for i in ["", "1", "2", "3", "4", "5", "6"] for w, b in [(f"Wheel{i}", f"Brake{i}")]]
  + [(f"Brake{i}", m) for i in ["", "1", "2", "3", "4", "5", "6"] for m in ("Piston", "Arm", "Bogie")]
  # Part 1, main wheel: bearings on the axle, beads on the rim, bolts through the halves and disc.
  + [("Axle", "WheelOutboard"), ("Axle", "WheelInboard"), ("Axle", "TorquePlate"), ("Brake", "TorquePlate"),
     ("Tyre", "WheelOutboard"), ("Tyre", "WheelInboard"), ("WheelOutboard", "WheelInboard"),
     ("WheelHardware", "WheelOutboard"), ("WheelHardware", "WheelInboard"), ("WheelHardware", "Disc"),
     ("Disc", "WheelInboard"), ("Axle", "WheelHardware")]
  # Parts 5, 6, 7, 12: pins through their lugs, the piston in its cylinder, bolts through plates.
  + [("Pin", "Clevis"), ("Pin", "Lug"),
     ("UpperPin", "StrutCylinder"), ("UpperPin", "UpperLink"), ("LowerPin", "StrutPiston"), ("LowerPin", "LowerLink"),
     ("ApexPin", "UpperLink"), ("ApexPin", "LowerLink"), ("StrutCylinder", "StrutPiston"),
     ("BasePin", "AirframeFitting"), ("BasePin", "UpperArm"), ("KneePin", "UpperArm"), ("KneePin", "LowerArm"),
     ("StrutPin", "LowerArm"), ("StrutPin", "Strut"),
     ("Bolt", "Plates"), ("Bolt", "Washer"), ("Bolt", "Nut"), ("Bolt", "Cotter"), ("Nut", "Cotter"), ("Washer", "Plates"),
     ("Washer", "Nut"), ("Pin", "Joint"), ("RodEnd", "Pin"),
     ("PivotPin", "TrailLeg"), ("PivotPin", "TrailArm"), ("ShockTopPin", "TrailLeg"), ("ShockTopPin", "ShockBody"),
     ("ShockArmPin", "TrailArm"), ("ShockArmPin", "ShockPiston"), ("ShockBody", "ShockPiston"),
     ("BogiePin", "BogiePiston"), ("BogiePin", "BogieBeam"), ("TrimTopPin", "BogiePiston"), ("TrimTopPin", "TrimBody"),
     ("TrimBeamPin", "BogieBeam"), ("TrimBeamPin", "TrimRod"), ("TrimBody", "TrimRod"),
     ("OleoCylinder", "OleoPiston"), ("UpperPin", "OleoCylinder"), ("LowerPin", "OleoPiston"),
     ("SteerFork", "NoseStrut"), ("Axle", "SteerFork"), ("DamperFixPin", "NoseStrut"), ("DamperFixPin", "DamperBody"),
     ("DamperArmPin", "SteerFork"), ("DamperArmPin", "DamperRod"), ("DamperBody", "DamperRod")]
  + [p for t in "LR" for p in [(f"Bungee{t}HornPin", "SteerFork"), (f"Bungee{t}HornPin", f"Bungee{t}Rod"),
     (f"Bungee{t}AnchorPin", "Firewall"), (f"Bungee{t}AnchorPin", f"Bungee{t}Body"), (f"Bungee{t}Body", f"Bungee{t}Rod")]]
  # Part 11: the leg turns in its housing, the housing on its stubs. The two bevel gears are not
  # exempt: their tapered teeth clear each other all the way round.
  + [("FixedGear", "KnuckleAirframe"), ("KnuckleHousing", "KnuckleAirframe"), ("KnuckleHousing", "KnuckleLeg"),
     ("LegGear", "KnuckleLeg"), ("Axle", "KnuckleLeg")]
  # Gear assemblies (docs/parts/14_gear_assemblies.md): the wheels on the oleo's axle, the brace's
  # strut pin in its collar on the cylinder, the trunnion stubs in their blocks, the actuator's pins.
  + [("OleoPiston", w) for w in ("WheelInboard", "WheelOutboard")]
  + [("OleoCylinder", "StrutPin"), ("OleoCylinder", "Airframe"), ("ActuatorBarrel", "ActuatorRod"),
     ("ActuatorStrutPin", "OleoCylinder"), ("ActuatorStrutPin", "ActuatorRod"),
     ("ActuatorFramePin", "Airframe"), ("ActuatorFramePin", "ActuatorBarrel"),
     ("ActuatorStrutPin", "KnuckleHousing"), ("ActuatorStrutPin", "TrailLeg"), ("StrutPin", "TrailLeg"), ("TrailLeg", "Airframe"),
     ("BraceCollar", "KnuckleLeg"), ("StrutPin", "BraceCollar"), ("BogiePin", "OleoPiston"), ("TrimTopPin", "OleoPiston")]
  + [(c, w) for c in ("OleoPiston", "TrailArm", "BogieBeam") for w in ("WheelInboard", "WheelOutboard", "TorquePlate", "Brake")]
  # Nose-wheel steering: the collar turns on the cylinder, the actuators' eyes in their brackets and horns.
  + [("OleoCylinder", "SteerCollar"), ("SteerCollar", "UpperPin")]
  + [p for t in "LR" for p in [("OleoCylinder", f"SteerBody{t}"), ("OleoCylinder", f"SteerFixPin{t}"), (f"SteerBody{t}", f"SteerFixPin{t}"),
     (f"SteerBody{t}", f"SteerRod{t}"), ("SteerCollar", f"SteerHornPin{t}"), (f"SteerHornPin{t}", f"SteerRod{t}")]]
  # C-5 three-arm bogie: the pitch pin through the piston's fork and the hub, the positioner's pins.
  + [("PitchPin", "OleoPiston"), ("PitchPin", "TriBogie"), ("PitchTopPin", "OleoPiston"), ("PitchTopPin", "PitchBody"),
     ("PitchArmPin", "TriBogie"), ("PitchArmPin", "PitchRod"), ("PitchBody", "PitchRod")]
  + [("TriBogie", w) for w in ("WheelInboard", "WheelOutboard", "TorquePlate", "Brake")]}


def joined(a, b):
    """Pieces of a sub-assembly carry a prefix ("WheelL.Tyre"): a pair inside one prefix is joined
    when its bare names are; a bare name is matched against the other's bare name too."""
    if frozenset((a, b)) in JOINED:
        return True
    pa, _, na = a.rpartition(".")
    pb, _, nb = b.rpartition(".")
    if (pa == pb or not pa or not pb) and frozenset((na, nb)) in JOINED:
        return True
    return False


def check(step=2):
    scene = bpy.context.scene
    roots = [o for o in bpy.data.objects if o.type == "EMPTY" and o.name.endswith("(animated)")]
    hits = defaultdict(lambda: defaultdict(list))
    frame0 = scene.frame_current
    for frame in range(scene.frame_start, scene.frame_end + 1, step):
        scene.frame_set(frame)
        for root in roots:
            trees = {}
            for c in root.children:
                if c.type != "MESH" or "VOLUME" in c.name:
                    continue
                bm = bmesh.new()
                bm.from_mesh(c.data)
                bm.transform(c.matrix_world)
                trees[c.name.split(" / ")[-1]] = BVHTree.FromBMesh(bm)
                bm.free()
            names = sorted(trees)
            for i, a in enumerate(names):
                for b in names[i + 1:]:
                    if joined(a, b):
                        continue
                    if trees[a].overlap(trees[b]):
                        hits[root.name.replace(" (animated)", "")][f"{a} x {b}"].append(frame)
    scene.frame_set(frame0)
    return {g: {k: f"{len(v)} frames, {v[0]}-{v[-1]}" for k, v in pairs.items()} for g, pairs in hits.items()}


if __name__ == "__main__":
    RESULT = check()
    print(RESULT if RESULT else "no self-collisions")
