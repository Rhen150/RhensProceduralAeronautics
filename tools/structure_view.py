"""Review pictures of one gear's fairing, doors and structure, without touching the owner's 3D view:
a throwaway scene holding links to the gear's objects, drawn by Workbench from a camera of its own.

Inside the open Blender, over the Blender MCP:
    exec(compile(open(p, encoding="utf-8").read(), p, "exec"),
         {"__name__": "__main__", "ARGS": ["asm_nose", out_dir, "frame=100", "skin=0", "az=35", "el=-25", "zoom=1.0", "at=x,y,z"]})
ortho=<width m> draws without perspective, slab=<half thickness m> only a slice about `at`.
frame: the timeline frame (doors open 40 to 475); skin=0 leaves the fixed skin out; az/el: where the
camera stands (degrees round Z from +X, and above the horizon: negative looks up from below); at: the
point looked at (the gear's middle if not given); zoom above 1 closes in. Returns PATH.
"""
import math
import os
import bpy
from mathutils import Vector

gid, out_dir = ARGS[0], ARGS[1]
opt = dict(a.split("=") for a in ARGS[2:])
frame = int(opt.get("frame", 100))
az, el, zoom = math.radians(float(opt.get("az", 35))), math.radians(float(opt.get("el", -25))), float(opt.get("zoom", 1.0))
want = [o for o in bpy.data.objects if o.type == 'MESH' and (o.name.startswith(gid + " door") or o.name.startswith(gid + " structure") or o.name.startswith(gid + " detail") or o.name.startswith(gid + " bake"))]
if opt.get("skin", "1") == "0":
    want = [o for o in want if "shell with opening" not in o.name]
if opt.get("only"):
    want = [o for o in want if any(k in o.name for k in opt["only"].split("|"))]
if opt.get("gear", "0") == "1":
    want += [c for c in bpy.data.objects[gid + " (animated)"].children_recursive if c.type == 'MESH']
main = bpy.context.window.scene
main_frame = main.frame_current
main.frame_set(frame)      # the parents' animation is read through the window's scene
tmp = bpy.data.scenes.new("structure view (temporary)")
try:
    for o in want:
        tmp.collection.objects.link(o)
        p = o.parent
        while p is not None and p.name not in tmp.collection.objects:
            tmp.collection.objects.link(p)
            p = p.parent
    tmp.frame_set(frame)
    dg_objs = [o for o in want]
    pts = []
    for o in dg_objs:
        pts += [o.matrix_world @ Vector(c) for c in o.bound_box]
    lo = Vector([min(p[i] for p in pts) for i in range(3)])
    hi = Vector([max(p[i] for p in pts) for i in range(3)])
    at = Vector([float(x) for x in opt["at"].split(",")]) if "at" in opt else (lo + hi) / 2
    size = (hi - lo).length / zoom
    cam_d = bpy.data.cameras.new("structure view cam")
    cam_d.lens = 50
    cam = bpy.data.objects.new("structure view cam", cam_d)
    tmp.collection.objects.link(cam)
    d = Vector((math.cos(el) * math.cos(az), math.cos(el) * math.sin(az), math.sin(el)))
    cam.location = at + d * (size * 1.25)
    cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
    cam_d.clip_start, cam_d.clip_end = 0.01, 500
    if "ortho" in opt:       # ortho=<width in m>; slab=<half thickness in m> shows only a slice about `at`
        cam_d.type = 'ORTHO'
        cam_d.ortho_scale = float(opt["ortho"])
        if "slab" in opt:
            dist = (cam.location - at).length
            cam_d.clip_start, cam_d.clip_end = dist - float(opt["slab"]), dist + float(opt["slab"])
    tmp.camera = cam
    tmp.render.engine = 'BLENDER_WORKBENCH'
    tmp.display.shading.light = 'STUDIO'
    tmp.display.shading.color_type = opt.get("color", 'RANDOM')
    tmp.display.shading.show_cavity = True
    tmp.display.shading.show_object_outline = True
    tmp.render.resolution_x, tmp.render.resolution_y = int(opt.get("w", 1400)), int(opt.get("h", 900))
    tmp.render.film_transparent = False
    PATH = os.path.join(out_dir, opt.get("name", f"{gid}_f{frame}_az{int(math.degrees(az))}_el{int(math.degrees(el))}.png"))
    tmp.render.filepath = PATH
    tmp.render.image_settings.file_format = 'PNG'
    bpy.ops.render.render(write_still=True, scene=tmp.name)
finally:
    for o in list(tmp.collection.objects):
        tmp.collection.objects.unlink(o)
    if "cam" in dir():
        bpy.data.objects.remove(cam)
        bpy.data.cameras.remove(cam_d)
    bpy.data.scenes.remove(tmp)
    if bpy.context.window.scene != main:
        bpy.context.window.scene = main
    main.frame_set(main_frame)
