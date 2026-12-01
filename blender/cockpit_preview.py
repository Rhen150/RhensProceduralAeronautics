"""
Preview renders of the cockpits, on the processor only (Cycles, no graphics card):

    blender -b Cockpits_design.blend --python cockpit_preview.py -- <out dir> <tag> [A B ..] [--lod game|bake] [--views ext,side,top,front,in1,cut]

One PNG per cockpit and view: <out dir>/<X>_<view>_<tag>.png
Views: ext, ext2, rear, side, top, front, below (outside); cut (canopy and glass hidden, looking down in),
cut2 (the outer shell hidden too); in<N> (from seat N's eye point, looking the way it faces);
back<N> (looking back at seat N from in front of it).
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
out_dir, tagname = argv[0], argv[1]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cockpit_set as CS                                # noqa: E402

which = [a for a in argv[2:] if len(a) == 1 and a in CS.LETTERS] or list(CS.LETTERS)
lod = argv[argv.index("--lod") + 1] if "--lod" in argv else "game"
views = argv[argv.index("--views") + 1].split(",") if "--views" in argv else ["ext"]
res = (1500, 900)
if "--res" in argv:
    res = tuple(int(v) for v in argv[argv.index("--res") + 1].split("x"))
samples = int(argv[argv.index("--samples") + 1]) if "--samples" in argv else 24

sc = bpy.context.scene
sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = samples
sc.cycles.use_denoising = True
sc.render.resolution_x, sc.render.resolution_y = res
sc.render.film_transparent = False
sc.view_settings.view_transform = "Standard"
world = bpy.data.worlds.new("preview")
world.use_nodes = True
bg = world.node_tree.nodes["Background"]
bg.inputs[0].default_value = (0.55, 0.60, 0.68, 1.0)
bg.inputs[1].default_value = 0.9
sc.world = world
sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
sun.data.energy = 3.2
sun.data.angle = math.radians(4)
sun.rotation_euler = (math.radians(52), math.radians(8), math.radians(-40))
sc.collection.objects.link(sun)
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
sc.collection.objects.link(cam)
sc.camera = cam


def show(coll, on):
    lc = [c for c in bpy.context.view_layer.layer_collection.children]
    while lc:
        c = lc.pop()
        if c.collection == coll:
            c.exclude = not on
            c.hide_viewport = False
        lc.extend(c.children)
    coll.hide_render = not on
    coll.hide_viewport = not on


def look(frm, at, lens=50.0):
    cam.location = frm
    cam.rotation_euler = (Vector(at) - Vector(frm)).to_track_quat("-Z", "Y").to_euler()
    cam.data.lens = lens
    cam.data.clip_start = 0.02


for c in bpy.data.collections:
    show(c, True)
for o in bpy.data.objects:
    if o.type == "MESH":
        o.hide_render = True
for X in which:
    root = bpy.data.objects.get(f"Cockpit {X}")
    if root is None:
        continue
    obs = [o for o in bpy.data.objects if o.type == "MESH" and o.get("cockpit") == X and o.get("lod") == lod]
    if not obs:
        continue
    for o in obs:
        o.hide_render = False
        o.hide_viewport = False
    lo = Vector((1e9,) * 3)
    hi = Vector((-1e9,) * 3)
    for o in obs:
        for c in o.bound_box:
            w = o.matrix_world @ Vector(c)
            lo = Vector((min(lo[i], w[i]) for i in range(3)))
            hi = Vector((max(hi[i], w[i]) for i in range(3)))
    mid, size = (lo + hi) / 2, (hi - lo).length
    for e in [o for o in bpy.data.objects if o.name.startswith(f"Cockpit {X} light")]:
        if not bpy.data.objects.get("pv " + e.name):
            lamp = bpy.data.objects.new("pv " + e.name, bpy.data.lights.new("pv", "POINT"))
            lamp.data.energy = 14.0 * (1.0 + (hi.y - lo.y))
            lamp.data.shadow_soft_size = 0.08
            lamp.location = e.matrix_world.translation
            sc.collection.objects.link(lamp)
    seats = sorted([o for o in bpy.data.objects if o.name.startswith(f"Cockpit {X} seat")], key=lambda o: o.name)
    for v in views:
        hidden = []
        if v == "ext":
            look(mid + Vector((0.62, 0.60, 0.34)).normalized() * size * 1.25, mid, 50)
        elif v == "ext2":
            look(mid + Vector((0.75, -0.50, 0.12)).normalized() * size * 1.25, mid, 50)
        elif v == "rear":
            look(mid + Vector((-0.70, 0.55, 0.40)).normalized() * size * 1.3, mid, 50)
        elif v == "side":
            look(mid + Vector((0, 1, 0)) * size * 1.6, mid, 70)
        elif v == "top":
            look(mid + Vector((0, 0, 1)) * size * 1.6, mid, 70)
        elif v == "front":
            look(mid + Vector((1, 0, 0.12)).normalized() * size * 1.6, mid, 70)
        elif v == "below":
            look(mid + Vector((0.55, 0.45, -0.60)).normalized() * size * 1.3, mid, 50)
        elif v in ("cut", "cut2"):
            for o in obs:
                if any(k in o.name for k in ("Canopy", "Glass", "Hatch")) or (v == "cut2" and o.name.endswith(": Shell")):
                    o.hide_render = True
                    hidden.append(o)
            look(mid + Vector((0.20, 0.50, 0.85)).normalized() * size * 0.72, mid + Vector((0, 0, -0.1)), 40)
        elif v.startswith("in"):
            i = int(v[2:] or 1) - 1
            if i >= len(seats):
                continue
            eye = seats[i].matrix_world.translation + Vector((0, 0, 0.125))      # the kitten's eyes are 0.125 above the seat point
            fwd = seats[i].matrix_world.to_3x3() @ Vector((1, 0, 0))
            look(eye, eye + fwd + Vector((0, 0, -0.16)), 13)
        elif v.startswith("back"):
            i = min(int(v[4:] or 1) - 1, len(seats) - 1)
            eye = seats[i].matrix_world.translation
            fwd = seats[i].matrix_world.to_3x3() @ Vector((1, 0, 0))
            look(eye + fwd * 0.9 + Vector((0, 0, 0.25)), eye + Vector((0, 0, -0.2)), 14)
        else:
            continue
        sc.render.filepath = os.path.join(out_dir, f"{X}_{v}_{tagname}.png")
        bpy.ops.render.render(write_still=True)
        for o in hidden:
            o.hide_render = False
    for o in obs:
        o.hide_render = True
print("preview done")
