"""
Pictures of the cockpits AS EXPORTED: the glb files and textures in blender/out/cockpits/ are read
back in, so what is drawn is what the game is handed, not what stands in the design file.

    blender -b --factory-startup --python blender/cockpit_overview.py -- [out folder]

Writes <out>/lineup.png and, for each cockpit, <X>_outside.png, <X>_open.png (the canopy, hatch or
door turned open about its hinge), <X>_cabin.png (shell, glass and mover taken away, looking down in)
and <X>_seat.png (from the first pilot's eyes), and open_report.json. Then

HOW A MOVER OPENS (the rule the game's code has to follow, set down here because this is the first
thing that turns one): its pieces are written about the hinge line's first point, so each stands at
"hinge_a". Opening turns them by "open_deg" LEFT-handed about the line from hinge_a to hinge_b
(clockwise for someone looking from a toward b). Every spec's hinge is written that way round. The
open mover is tested against the fixed pieces triangle by triangle, and what it cuts is counted.

Then
tools/cockpit_overview_sheet.py puts them on one sheet. Rendered on the processor only.

The importer takes a glb as Y-up and turns it; these files are written Z-up as KSA wants them, so the
meshes are turned back after import.
"""
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cockpit_set as CS                                # noqa: E402

STAGE = os.path.join(HERE, *CS.STAGE)
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
# abspath: Blender given a relative render path with no file open writes to the drive's root (C:\blender\renders\...)
OUT = os.path.abspath(argv[0] if argv else os.path.join(HERE, "renders", CS.STAGE[1]))
SPACING = 5.0
UNTURN = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, -1, 0, 0), (0, 0, 0, 1)))


def material(sheet, maps):
    mat = bpy.data.materials.new(sheet)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    # CULL at 1 makes faces seen from behind vanish: for the cabin picture, where the camera looks in through the near wall
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    cull = nt.nodes.new("ShaderNodeMath")
    cull.name = "CULL"
    cull.operation = "MULTIPLY"
    cull.inputs[1].default_value = 0.0
    nt.links.new(geo.outputs["Backfacing"], cull.inputs[0])
    clear = nt.nodes.new("ShaderNodeBsdfTransparent")
    both = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(cull.outputs[0], both.inputs[0])
    nt.links.new(bsdf.outputs[0], both.inputs[1])
    nt.links.new(clear.outputs[0], both.inputs[2])
    nt.links.new(both.outputs[0], out.inputs["Surface"])

    def tex(what, colour):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = bpy.data.images.load(os.path.join(STAGE, "Textures", f"{CS.IDP}_{sheet}_{what}.png"))
        t.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
        return t
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(tex("orm", False).outputs["Color"], sep.inputs[0])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type, mix.blend_type = "RGBA", "MULTIPLY"
    mix.inputs["Factor"].default_value = 1.0
    nt.links.new(tex("albedo", True).outputs["Color"], mix.inputs["A"])
    nt.links.new(sep.outputs[0], mix.inputs["B"])
    nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
    nt.links.new(sep.outputs[1], bsdf.inputs["Roughness"])
    nt.links.new(sep.outputs[2], bsdf.inputs["Metallic"])
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(tex("normal", False).outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])
    if "emissive" in maps:
        nt.links.new(tex("emissive", True).outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 2.0
    return mat


def main():
    os.makedirs(OUT, exist_ok=True)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    data = json.load(open(os.path.join(STAGE, CS.MERGED), encoding="utf-8"))
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 48
    sc.cycles.use_denoising = True
    sc.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("overview")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.50, 0.56, 0.66, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
    sc.world = world
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy, sun.data.angle = 3.4, math.radians(3)
    sun.rotation_euler = (math.radians(50), math.radians(6), math.radians(-38))
    sc.collection.objects.link(sun)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.clip_start = 0.02
    sc.collection.objects.link(cam)
    sc.camera = cam
    glass = bpy.data.materials.new("glass")
    glass.use_nodes = True
    g = glass.node_tree.nodes["Principled BSDF"]
    g.inputs["Base Color"].default_value = (0.03, 0.05, 0.06, 1.0)
    g.inputs["Roughness"].default_value = 0.03
    g.inputs["Alpha"].default_value = 0.28

    def look(frm, at, lens):
        cam.location = frm
        cam.rotation_euler = (Vector(at) - Vector(frm)).to_track_quat("-Z", "Y").to_euler()
        cam.data.lens = lens

    def shot(name, res=(1100, 700)):
        sc.render.resolution_x, sc.render.resolution_y = res
        sc.render.filepath = os.path.join(OUT, name)
        bpy.ops.render.render(write_still=True)

    groups, opened = {}, {}
    for X in sorted(data):
        c = data[X]
        base = Vector((0.0, SPACING * sorted(data).index(X), 0.0))
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=os.path.join(STAGE, "Meshes", c["atlas"] + ".glb"))
        got = [o for o in bpy.data.objects if o not in before]
        mats = {s: material(s, v["maps"]) for s, v in c["sheets"].items()}
        obs = {}
        for o in got:
            if o.type != "MESH":
                continue
            p = next(p for p in c["pieces"] if p["mesh"] == o.data.name)
            o.matrix_world = Matrix.Identity(4)
            o.data.transform(UNTURN)
            o.location = base + Vector(p["pos"])
            o.data.materials.clear()
            o.data.materials.append(glass if p["glass"] else mats[p["sheet"]])
            obs[p["piece"]] = (o, p)
        lamps = []
        for l in c["lights"]:
            lamp = bpy.data.objects.new("lamp", bpy.data.lights.new("lamp", "POINT"))
            lamp.data.energy = 2.2 * c["diameter"] ** 3
            lamp.data.shadow_soft_size = 0.06
            lamp.location = base + Vector(l["pos"])
            sc.collection.objects.link(lamp)
            lamps.append(lamp)
        groups[X] = (c, base, obs, lamps, mats)

    def only(X):
        for Y, (c, base, obs, lamps, _) in groups.items():
            for o, _ in obs.values():
                o.hide_render = Y != X and X is not None
            for l in lamps:
                l.hide_render = Y != X and X is not None

    only(None)
    mid = Vector((2.6, 0.5 * (len(groups) - 1) * SPACING - 0.6, 0.0))
    look(mid + Vector((0.72, -0.42, 0.36)).normalized() * (42.0 + 7.0 * (len(groups) - 5)), mid, 58)
    shot("lineup.png", (2600, 760))
    for X, (c, base, obs, lamps, mats) in groups.items():
        only(X)
        lo, hi = Vector(c["lo"]), Vector(c["hi"])
        m = base + (lo + hi) / 2
        size = (hi - lo).length
        look(m + Vector((0.62, 0.60, 0.32)).normalized() * size * 1.22, m, 50)
        shot(f"{X}_outside.png")
        look(m + Vector((0.55, -0.62, 0.20)).normalized() * size * 1.22, m, 50)
        shot(f"{X}_outside2.png")
        mv = c.get("mover")
        if mv:
            a, b = Vector(mv["hinge_a"]), Vector(mv["hinge_b"])
            turn = Matrix.Rotation(-math.radians(mv["open_deg"]), 4, (b - a).normalized())     # left-handed about a -> b
            moving = [o for name, (o, p) in obs.items() if p["moves"]]
            for o in moving:
                o.rotation_mode = "QUATERNION"
                o.rotation_quaternion = turn.to_quaternion()
            bpy.context.view_layer.update()

            def tree(objs):
                bm = bmesh.new()
                for o in objs:
                    t = bmesh.new()
                    t.from_mesh(o.data)
                    t.transform(o.matrix_world)
                    vs = [bm.verts.new(v.co) for v in t.verts]
                    for f in t.faces:
                        bm.faces.new([vs[v.index] for v in f.verts])
                    t.free()
                bmesh.ops.triangulate(bm, faces=bm.faces)
                return BVHTree.FromBMesh(bm), bm
            tm, bm_m = tree(moving)
            tf, bm_f = tree([o for name, (o, p) in obs.items() if not p["moves"]])
            bm_m.faces.ensure_lookup_table()
            cuts = {i for i, _ in tm.overlap(tf)}
            far = [bm_m.faces[i].calc_center_median() for i in cuts]
            # how far from the hinge line the mover still cuts something fixed: at the hinge itself a turned edge always touches its jamb
            reach = max(((q - base - a).cross((b - a).normalized())).length for q in far) if far else 0.0
            opened[X] = {"mover": mv["name"], "open_deg": mv["open_deg"], "triangles of the open mover that cut a fixed piece": len(cuts),
                         "the farthest of them from the hinge line, m": round(reach, 3)}
            bm_m.free()
            bm_f.free()
            look(m + Vector((0.62, 0.60, 0.42)).normalized() * size * 1.30, m + Vector((0, 0, 0.12 * size)), 50)
            shot(f"{X}_open.png")
            for o in moving:
                o.rotation_quaternion = (1, 0, 0, 0)
        hidden = [o for name, (o, p) in obs.items() if p["glass"] or p["sheet"].endswith("outside")]
        for o in hidden:
            o.hide_render = True
        for sheet, m in mats.items():
            if sheet.endswith("_inside"):
                m.node_tree.nodes["CULL"].inputs[1].default_value = 1.0
        cab = c["cabin"]
        cm = base + Vector((0.5 * (cab["x0"] + cab["x1"]), 0.0, cab["floor"] + 0.40))
        look(cm + Vector((0.12, 0.52, 0.85)).normalized() * (cab["x1"] - cab["x0"] + c["diameter"]) * 0.86, cm, 38)
        shot(f"{X}_cabin.png")
        for m in mats.values():
            m.node_tree.nodes["CULL"].inputs[1].default_value = 0.0
        for o in hidden:
            o.hide_render = False
        s = next(s for s in c["seats"] if s["role"] == "pilot")
        eye = base + Vector(s["pos"]) + Vector((0, 0, 0.125))                  # the kitten's eyes are 0.125 above the seat point
        look(eye, eye + Vector(s["forward"]) + Vector((0, 0, -0.20)), 13)
        shot(f"{X}_seat.png")
        ops = [s for s in c["seats"] if s["role"] == "operator"]
        if ops:
            eye = base + Vector(ops[0]["pos"]) + Vector((0, 0, 0.125))
            look(eye, eye + Vector(ops[0]["forward"]) + Vector((0, 0, -0.30)), 13)
            shot(f"{X}_operator.png")
    json.dump(opened, open(os.path.join(OUT, "open_report.json"), "w", encoding="utf-8"), indent=1)
    print("open:", json.dumps(opened))
    return {"written": OUT}


print("overview:", main())
