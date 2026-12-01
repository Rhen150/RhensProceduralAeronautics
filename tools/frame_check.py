"""Checks each gear's bay structure (its "BayFrame" piece, BayFrame.cs) against the gear's moving pieces
over the whole animation. The airframe-side fittings themselves are expected to touch it.

    blender -b blender/parts/asm.blend --python tools/frame_check.py
"""
import bmesh
import bpy
from mathutils.bvhtree import BVHTree

scene = bpy.context.scene
FIXED = ("Airframe", "AirframeFitting", "KnuckleAirframe", "ActuatorFramePin", "FixedGear", "BayFrame")


def tree(o):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.transform(o.matrix_world)
    t = BVHTree.FromBMesh(bm)
    bm.free()
    return t


hits = {}
for root in [o for o in bpy.data.objects if o.type == "EMPTY" and o.name.endswith("(animated)")]:
    gid = root.name.replace(" (animated)", "")
    fr = next((c for c in root.children if c.name.split(" / ")[-1] == "BayFrame"), None)
    if fr is None:
        continue
    scene.frame_set(scene.frame_start)
    ft = tree(fr)
    moving = [c for c in root.children if c.type == "MESH" and c.name.split(" / ")[-1] not in FIXED]
    for f in range(scene.frame_start, scene.frame_end + 1, 3):
        scene.frame_set(f)
        for c in moving:
            if ft.overlap(tree(c)):
                hits.setdefault(gid, {}).setdefault(c.name.split(" / ")[-1], []).append(f)
for gid, d in hits.items():
    print(gid, {k: f"{len(v)} frames {v[0]}-{v[-1]}" for k, v in d.items()})
if not hits:
    print("frames clear of the moving gear")
