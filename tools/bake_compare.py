"""Renders a bake file (blender/bake/<part>.blend) for review: the bake source beside the game mesh
with its baked maps, from the same camera, plus a close view.

    blender -b blender/bake/<part>.blend --python tools/bake_compare.py -- <out.png> [<view x,y,z>] [<piece>[:fill][,<piece>...]]

Writes one sheet: top row whole part (source | game baked | game bare), then one row per
named piece, close up.
"""
import math
import os
import sys

import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:]
out = args[0]
view = Vector(tuple(float(v) for v in args[1].split(","))) if len(args) > 1 else Vector((0.75, 1.0, 0.35))
closes = args[2].split(",") if len(args) > 2 else []
scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.eevee.taa_render_samples = 32
scene.render.resolution_x, scene.render.resolution_y = 900, 1000
if scene.world is None:
    scene.world = bpy.data.worlds.new("World")
scene.world.use_nodes = True
bg = scene.world.node_tree.nodes.get("Background")
bg.inputs["Color"].default_value = (0.35, 0.37, 0.4, 1.0)
bg.inputs["Strength"].default_value = 0.6
sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
sun.data.energy = 3.5
sun.data.angle = math.radians(8)
scene.collection.objects.link(sun)
sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(140))
cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
scene.collection.objects.link(cam)
scene.camera = cam

highs = [o for o in scene.objects if o.name.endswith("_high")]
lows = [o for o in scene.objects if o.name.endswith("_low")]
review = lows[0].data.materials[0]
bare = bpy.data.materials.get("ProcAeroParts_Palette")


def frame(objs, direction, fill=1.0):
    pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
    lo, hi = Vector(map(min, *pts)), Vector(map(max, *pts))
    c = (lo + hi) / 2
    size = (hi - lo).length * fill
    cam.data.lens = 50
    fov = 2 * math.atan(18.0 / 50.0) * min(1.0, scene.render.resolution_x / scene.render.resolution_y)
    cam.location = c + direction.normalized() * (size / 2) / math.sin(fov / 2)
    cam.data.clip_start = size / 500
    cam.rotation_euler = (c - cam.location).to_track_quat("-Z", "Y").to_euler()


def shot(name, show, mat=None):
    for o in highs + lows:
        o.hide_render = o not in show
    if mat is not None:
        for o in lows:
            o.data.materials[0] = mat
    scene.render.filepath = name
    bpy.ops.render.render(write_still=True)


tmp = os.path.splitext(out)[0]
tiles = []
# A close-up name may carry its own framing: "SteerCollar:1.6" (default 0.45 of the piece's size).
def parse(c):
    n, _, f = c.partition(":")
    return n, float(f) if f else 0.45


for row, (objs, fill) in enumerate([(highs, 1.0)] + [parse(c) for c in closes]):
    if isinstance(objs, str):
        frame([next(o for o in highs if o.name.startswith(objs))], view, fill)
    else:
        frame(objs, view, fill)
    for col, (show, mat) in enumerate(((highs, None), (lows, review), (lows, bare))):
        f = f"{tmp}_{row}{col}.png"
        shot(f, show, mat)
        tiles.append(f)
for o in lows:
    o.data.materials[0] = review

try:
    from PIL import Image, ImageDraw
    W, H = scene.render.resolution_x, scene.render.resolution_y
    sheet = Image.new("RGB", (3 * W, 2 * H + 40), (30, 32, 36))
    d = ImageDraw.Draw(sheet)
    for i, f in enumerate(tiles):
        sheet.paste(Image.open(f).convert("RGB"), ((i % 3) * W, 40 + (i // 3) * H))
    for k, t in enumerate(("Bake source (detailed)", "Game mesh, baked normal + AO", "Game mesh, no maps")):
        d.text((k * W + 12, 10), t, fill=(235, 235, 235))
    sheet.save(out)
    print("sheet", out)
except ImportError:
    print("tiles", tiles)
