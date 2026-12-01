"""Renders the four folding gear side by side at true scale, down and stowed, from the animated
copies in blender/ProcAeroParts_models.blend (frames 1 and 41), into blender/renders/lineup.png.

    blender -b blender/ProcAeroParts_models.blend --python tools/lineup_render.py
"""
import math
import os

import bpy
from mathutils import Vector

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_shadows = True
scene.render.resolution_x, scene.render.resolution_y = 1800, 700
out = os.path.join(os.path.dirname(bpy.data.filepath), "renders")
keep = [o for o in scene.objects if o.type == "MESH" and "(animated)" in o.name]
for o in scene.objects:
    if o.type in ("MESH", "FONT"):
        o.hide_render = o not in keep and o.name != "Ground"
cam = bpy.data.objects.new("LineupCam", bpy.data.cameras.new("LineupCam"))
scene.collection.objects.link(cam)
scene.camera = cam
for frame, tag in ((1, "down"), (41, "stowed")):
    scene.frame_set(frame)
    pts = [o.matrix_world @ Vector(c) for o in keep for c in o.bound_box]
    lo, hi = Vector(map(min, *pts)), Vector(map(max, *pts))
    centre = (lo + hi) / 2
    # Straight side-on and orthographic, so the sizes compare directly.
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = max(hi.x - lo.x, (hi.z - lo.z) * 1800 / 700) * 1.08
    cam.location = Vector((centre.x, lo.y - 30.0, centre.z))
    cam.rotation_euler = (math.radians(90), 0.0, 0.0)
    scene.render.filepath = os.path.join(out, f"lineup_{tag}.png")
    bpy.ops.render.render(write_still=True)
