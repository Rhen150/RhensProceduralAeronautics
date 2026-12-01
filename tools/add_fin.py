"""
Adds a vertical stabiliser (a procedural wing stood on end, with a rudder) to a saved craft.

Written for the owner's FlyerTest_001 (2026-11-23: "can you add a vertical stabilizer?"): the craft
lies along vehicle Z with its nose toward +Z and its top toward +X, so the fin's span goes up +X and
its leading edge points at +Z. The fin is hung on the part given by --on (its LocalInstanceId), at the
position given, and its shape is packed into its Scale exactly as the game mod's WingCodec does.

    python tools/add_fin.py --craft FlyerTest_001 --on 50 --at -2.10,0.266,-11.3
"""
import argparse
import math
import os
import re
import shutil

p = argparse.ArgumentParser()
p.add_argument("--craft", required=True)
p.add_argument("--on", type=int, required=True, help="LocalInstanceId of the part the fin stands on")
p.add_argument("--at", required=True, help="x,y,z of the fin's root (middle of its root chord), vehicle frame")
p.add_argument("--span", type=float, default=4.0)
p.add_argument("--chord", type=float, default=3.6)
p.add_argument("--tip", type=float, default=0.45)
p.add_argument("--sweep", type=float, default=35.0)
p.add_argument("--thickness", type=float, default=0.10)
a = p.parse_args()

FOLDER = os.path.join(os.path.expanduser("~"), "Documents", "My Games", "Kitten Space Agency", "Vehicles", a.craft)
FILE = os.path.join(FOLDER, "vehicle.xml")

# WingCodec's layout, version 1 (src/ProcAeroParts/Geometry/WingCodec.cs): (lowest value, step, bits), low bits first.
FIELDS = [("version", 0, 1, 2), ("span", 0.5, 0.02, 12), ("chord", 0.2, 0.02, 11), ("tip", 0.02, 0.01, 7), ("sweep", -30.0, 0.5, 8),
          ("thickness", 0.04, 0.005, 6), ("twist", -15.0, 0.5, 6), ("dihedral", -20.0, 0.5, 7), ("mirrored", 0, 1, 1),
          ("inner", 0.0, 0.02, 6), ("outer", 0.0, 0.02, 6), ("share", 0.10, 0.01, 6), ("deflection", 0.0, 2.5, 4), ("roles", 0, 1, 8),
          ("camber", 0.0, 0.01, 4), ("camber_pos", 0.1, 0.1, 3)]
shape = dict(version=1, span=a.span, chord=a.chord, tip=a.tip, sweep=a.sweep, thickness=a.thickness, twist=0.0, dihedral=0.0, mirrored=0,
             inner=0.1, outer=0.9, share=0.30, deflection=25.0, roles=0, camber=0.0, camber_pos=0.4)
bits, at = 0, 0
for name, lo, step, n in FIELDS:
    k = max(0, min((1 << n) - 1, round((shape[name] - lo) / step)))
    bits |= k << at
    at += n
mask = (1 << 33) - 1
scale = [repr(1.0 + ((bits >> (33 * i)) & mask) * 1e-12) for i in range(3)]

# The fin's attitude: part +Y (span) onto vehicle +X (up), part +X (leading edge) onto vehicle +Z (the nose),
# part +Z onto vehicle +Y. As the game's angles (QuaternionEx.CreateFromXyzRadians: turn about X, then Y, then Z).
# Those angles are -90, -90, 0 degrees. (Worked out by trying the quarter turns against the game's own
# formula: the middle angle is -90 degrees, where the first and last cannot be told apart from the
# rotation alone, and a formula for them gave 0, -90, 0, a fin lying on its side.)
rot = (-math.pi / 2.0, -math.pi / 2.0, 0.0)

s = open(FILE, encoding="utf-8").read()
if "<!-- fin added by tools/add_fin.py -->" in s:
    raise SystemExit("this craft already has the fin")
shutil.copyfile(FILE, FILE + ".before_fin")
host = re.search(rf'^( *)<PartRef InstanceOf="[^"]+" LocalInstanceId="{a.on}" [^>]*>\n', s, re.M)
if not host:
    raise SystemExit(f"no part with LocalInstanceId {a.on}")
ind = host.group(1) + "  "
nid = max(int(v) for v in re.findall(r'LocalInstanceId="(\d+)"', s)) + 1
px, py, pz = (float(v) for v in a.at.split(","))
fin = (f'{ind}<!-- fin added by tools/add_fin.py -->\n'
       f'{ind}<PartRef InstanceOf="ProcAeroParts_Wing" LocalInstanceId="{nid}" Stage="0">\n'
       f'{ind}  <Transform>\n'
       f'{ind}    <Position X="{px:.4f}" Y="{py:.4f}" Z="{pz:.4f}" />\n'
       f'{ind}    <Rotation X="{rot[0]:.4f}" Y="{rot[1]:.4f}" Z="{rot[2]:.4f}" />\n'
       f'{ind}    <Scale X="{scale[0]}" Y="{scale[1]}" Z="{scale[2]}" />\n'
       f'{ind}  </Transform>\n'
       f'{ind}  <PartConnectorRef Index="0" ConnectedLocalInstanceId="{a.on}" />\n'
       f'{ind}  <SubPartRef InstanceOf="ProcAeroParts_Wing_Panel" LocalInstanceId="{nid + 1}" Stage="0" />\n'
       f'{ind}  <SubPartRef InstanceOf="ProcAeroParts_Wing_Surface" LocalInstanceId="{nid + 2}" Stage="0" />\n'
       f'{ind}</PartRef>\n')
# Just inside the host part, after its own transform and connector lines: before its first child part or sub-part.
tail = s[host.end():]
first = re.search(r'^ *<(PartRef|SubPartRef) ', tail, re.M)
cut = host.end() + (first.start() if first else 0)
s = s[:cut] + fin + s[cut:]
open(FILE, "w", encoding="utf-8", newline="\n").write(s)
print(f"fin {nid} added to {a.craft} on part {a.on} at {a.at}: span {a.span} m, root chord {a.chord} m, rotation {rot[0]:.4f} {rot[1]:.4f} {rot[2]:.4f}, scale {' '.join(scale)}")
print(f"the craft as it was: {FILE}.before_fin")
