"""Review renders of a baked fairing (tools/shell_bake.py): the targets alone in their baked maps.
    blender -b --factory-startup <out>/shell_<gear>.blend --python tools/shell_bake_view.py -- <png folder>
Writes <gear>_baked_outside.png (three quarters from above), <gear>_baked_below.png (doors shut, from
below) and <gear>_baked_inside.png (the doors left out, looking up into the bay).
"""
import math
import os
import sys
import bpy
from mathutils import Vector

out = sys.argv[sys.argv.index("--") + 1]
sc = bpy.context.scene
objs = [o for o in bpy.data.objects if o.type == 'MESH' and " bake: " in o.name]
for o in objs:
    if o.name not in sc.collection.objects:
        sc.collection.objects.link(o)
gear = objs[0].name.split(" bake: ")[0]
pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
lo = Vector([min(p[i] for p in pts) for i in range(3)])
hi = Vector([max(p[i] for p in pts) for i in range(3)])
mid, size = (lo + hi) / 2, (hi - lo).length
world = bpy.data.worlds.new("review")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.6, 0.7, 1)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.7
sc.world = world
for name, rot, power in (("key", (math.radians(50), 0, math.radians(30)), 3.0), ("fill", (math.radians(140), 0, math.radians(-120)), 1.2)):
    d = bpy.data.lights.new(name, 'SUN')
    d.energy = power
    o = bpy.data.objects.new(name, d)
    o.rotation_euler = rot
    sc.collection.objects.link(o)
cam_d = bpy.data.cameras.new("cam")
cam = bpy.data.objects.new("cam", cam_d)
sc.collection.objects.link(cam)
sc.camera = cam
sc.render.engine = 'CYCLES'
sc.cycles.samples = 48
sc.cycles.device = 'CPU'
try:
    prefs = bpy.context.preferences.addons["cycles"].preferences
    prefs.compute_device_type = 'OPTIX'
    prefs.get_devices()
    for d in prefs.devices:
        d.use = d.type == 'OPTIX'
    sc.cycles.device = 'GPU'
except Exception:
    pass
sc.render.resolution_x, sc.render.resolution_y = 1600, 1000
sc.view_settings.view_transform = 'Standard'
for tag, az, el, zoom, doors in (("outside", 50, 25, 1.0, True), ("below", -60, -40, 1.0, True), ("inside", -70, -55, 1.25, False)):
    for o in objs:
        o.hide_render = (not doors) and "door" in o.name
    a, e = math.radians(az), math.radians(el)
    d = Vector((math.cos(e) * math.cos(a), math.cos(e) * math.sin(a), math.sin(e)))
    cam.location = mid + d * (size * 1.15 / zoom)
    cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
    sc.render.filepath = os.path.join(out, f"{gear}_baked_{tag}.png")
    bpy.ops.render.render(write_still=True)
print("SHELL_BAKE_VIEW", gear)
