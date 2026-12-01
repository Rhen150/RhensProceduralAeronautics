"""Renders a saved review file for the overview sheet: each animated root (or the whole scene) from a
three-quarter view, at the frames given, EEVEE, labels hidden.

    blender -b <file.blend> --python tools/overview_render.py -- <out_prefix> <frame>[,<frame>...] [<view x,y,z>] [<part id>]

With a part id, only that part's objects are shown and framed (one size out of a row).
"""
import sys

import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:]
prefix, frames = args[0], [int(f) for f in args[1].split(",")]
view = Vector(tuple(float(v) for v in args[2].split(","))) if len(args) > 2 else Vector((0.7, -1.0, 0.45))
scene = bpy.context.scene
for o in scene.objects:
    if o.type == "FONT":
        o.hide_render = True
cam = bpy.data.objects.new("OverviewCam", bpy.data.cameras.new("OverviewCam"))
scene.collection.objects.link(cam)
scene.camera = cam
scene.render.engine = "BLENDER_EEVEE"
scene.eevee.taa_render_samples = 32
scene.render.resolution_x, scene.render.resolution_y = 1600, 900
only = args[3] if len(args) > 3 else None
if only:
    for o in scene.objects:
        if o.type in ("MESH", "FONT") and o.name != "Ground" and not o.name.startswith(only + " "):
            o.hide_render = True
objs = [o for o in scene.objects if o.type == "MESH" and o.name != "Ground" and not o.hide_render]
for f in frames:
    scene.frame_set(f)
    pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
    lo, hi = Vector(map(min, *pts)), Vector(map(max, *pts))
    c = (lo + hi) / 2
    size = (hi - lo).length
    cam.data.lens = 50
    # Fit the bounding sphere inside the narrower (vertical, at 16:9) field of view of a 50 mm lens.
    import math
    vfov = 2 * math.atan(18.0 * 9 / 16 / 50.0)
    cam.location = c + view.normalized() * (size / 2) / math.sin(vfov / 2) * 1.02
    cam.data.clip_start = size / 500
    cam.rotation_euler = (c - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = f"{prefix}_f{f}.png"
    bpy.ops.render.render(write_still=True)
    print("rendered", scene.render.filepath)
