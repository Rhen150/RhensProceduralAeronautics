"""
Renders baked parts with a scheme's repainted albedo swapped in. Opens the baked .blend read-only
(never saves it). Background Blender, Cycles on the processor.

    blender -b <baked.blend> --factory-startup --python scheme_proof.py -- <jets|shell> <schemes dir> <out dir> <scheme,scheme,...>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
KIND, SCHEMES_DIR, OUT = argv[0], argv[1], argv[2]
SCHEMES = argv[3].split(",")
os.makedirs(OUT, exist_ok=True)

sc = bpy.context.scene
sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = 32
sc.cycles.use_denoising = True
sc.render.resolution_x, sc.render.resolution_y = 1000, 600
sc.render.film_transparent = False
sc.view_settings.view_transform = "Standard"
for o in list(bpy.data.objects):
    if o.type in ("LIGHT", "CAMERA"):
        bpy.data.objects.remove(o)
w = bpy.data.worlds.new("proof"); sc.world = w; w.use_nodes = True
bg = w.node_tree.nodes["Background"]; bg.inputs[0].default_value = (0.62, 0.66, 0.72, 1); bg.inputs[1].default_value = 0.9
sun = bpy.data.lights.new("sun", "SUN"); sun.energy = 3.4; sun.angle = math.radians(3)
so = bpy.data.objects.new("sun", sun); sc.collection.objects.link(so)
so.rotation_euler = (math.radians(42), math.radians(10), math.radians(-40))
cam = bpy.data.cameras.new("proof"); cam.lens = 55
co = bpy.data.objects.new("proof", cam); sc.collection.objects.link(co); sc.camera = co


def bounds(objs):
    lo, hi = Vector((1e9,) * 3), Vector((-1e9,) * 3)
    for o in objs:
        for c in o.bound_box:
            p = o.matrix_world @ Vector(c)
            lo = Vector(map(min, lo, p)); hi = Vector(map(max, hi, p))
    return lo, hi


def frame(objs, direction=(1.0, -1.25, 0.6), fill=1.25):
    lo, hi = bounds(objs)
    centre = (lo + hi) / 2
    radius = (hi - lo).length / 2
    d = Vector(direction).normalized()
    dist = radius * fill / math.tan(math.atan(0.5 * 36 / cam.lens))
    co.location = centre + d * dist
    co.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    cam.clip_end = dist * 4 + 100


def show_only(objs):
    keep = set(objs)
    for o in bpy.data.objects:
        if o.type == "MESH":
            o.hide_render = o not in keep
    # a collection switched off in the view layer hides its objects whatever they say
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        lc.collection.hide_render = False
        for c in lc.children: walk(c)
    walk(bpy.context.view_layer.layer_collection)


def swap(match, scheme):
    """Points every albedo image whose file name matches at the scheme's repaint, or back at the original."""
    n = 0
    for img in bpy.data.images:
        base = os.path.basename(bpy.path.abspath(img.filepath))
        orig = img.get("proof_orig") or img.filepath
        ob = os.path.basename(bpy.path.abspath(orig))
        if not match(ob):
            continue
        img["proof_orig"] = orig
        if scheme == "orig":
            img.filepath = orig
        else:
            stem = ob.replace("_albedo.png", "").replace("_color.png", "")
            if not stem.startswith("ProcAeroParts_"): stem = "ProcAeroParts_" + stem
            p = os.path.join(SCHEMES_DIR, f"{stem}_{scheme}_albedo.png")
            if not os.path.exists(p):
                print("MISSING", p); continue
            img.filepath = p
        img.reload(); n += 1
    return n


if KIND == "jets":
    game = [o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith("Game ")]
    kinds = {}
    for o in game:
        kinds.setdefault(o.name.split(":")[0], []).append(o)
    print("KINDS", {k: len(v) for k, v in kinds.items()})
    want = [k for k in ("Game turbofan", "Game turbojet", "Game combined", "Game bigjet", "Game hybrid") if k in kinds]
    for scheme in SCHEMES:
        n = swap(lambda b: b.startswith("ProcAeroParts_Jet_") and b.endswith("_albedo.png") and "_inside" not in b, scheme)
        for k in want:
            show_only(kinds[k])
            frame(kinds[k], direction=(-1.0, -1.3, 0.55))
            sc.render.filepath = os.path.join(OUT, f"{k.split()[1]}_{scheme}.png")
            bpy.ops.render.render(write_still=True)
            print("RENDERED", k, scheme, "images swapped", n)
else:
    objs = [o for o in bpy.data.objects if o.type == "MESH"]
    print("OBJS", [o.name for o in objs])
    for o in objs:                                   # the bake's own file keeps its targets in no collection
        if not o.users_collection:
            sc.collection.objects.link(o)
    bpy.context.view_layer.update()
    outside = [o for o in objs if "(inside)" not in o.name]
    for scheme in SCHEMES:
        n = swap(lambda b: b.endswith("_color.png") or b.endswith("_albedo.png"), scheme)
        show_only(objs)
        frame(objs, direction=(1.0, -1.2, -0.45))
        sc.render.filepath = os.path.join(OUT, f"shell_{scheme}.png")
        bpy.ops.render.render(write_still=True)
        print("RENDERED shell", scheme, "images swapped", n)
