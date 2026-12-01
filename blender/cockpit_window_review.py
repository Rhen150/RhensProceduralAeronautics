"""
Pictures for judging a cockpit's windows: the game meshes as built (an open design file), glass dark and half clear,
a kitten on every seat, from the side, from ahead of the left side, from ahead and from above. Workbench, seconds.

    blender -b --factory-startup blender/Cockpits_design.blend --python blender/cockpit_window_review.py -- <out dir> [letters]
    blender -b --factory-startup blender/Module_F_design.blend --python blender/cockpit_window_review.py -- <out dir> F

then  python tools/cockpit_window_review_sheet.py <out dir> <sheet.png>

Why it exists (2026-11-29): the first set of windows on the owner's reshaped cockpits was baked and installed after
being looked at only as dark patches on bare skins, small, from two angles. He found them wanting in the game: "some of
them look bad (panels not aligning, some windows too high etc.)". A window pattern is judged on the BUILT part, with its
canopy cut, its frames, its other windows and its kittens in the picture, from the side square on (where a sill that
steps or a pane that sits high shows at once) before anything is baked.

The kitten is the game's, frozen (taken from blender/cages/Cockpits_cages_owner_snapshot.blend), seated by the game's
rule at each spec seat.
"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cockpit_specs as S                                 # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(argv[0])
RK = Matrix(((0.0508768, -0.9987048, 0.0, 0.0), (0.9987048, 0.0508768, 0.0, 0.0), (0.0, 0.0, 1.0, 0.0), (0.0, 0.0, 0.0, 1.0)))     # the kitten model (it faces -Y) turned to face +X


def kitten_mesh():
    src = os.path.join(HERE, "cages", "Cockpits_cages_owner_snapshot.blend")
    with bpy.data.libraries.load(src, link=False) as (a, b):
        b.meshes = [m for m in a.meshes if m.startswith("kitten ")][:1]
    me = b.meshes[0]
    mt = bpy.data.materials.new("review kitten")
    mt.diffuse_color = (0.95, 0.45, 0.12, 1.0)
    me.materials.clear()
    me.materials.append(mt)
    for p in me.polygons:
        p.material_index = 0
    return me


def main():
    os.makedirs(OUT, exist_ok=True)
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_WORKBENCH"
    sh = sc.display.shading
    sh.light = "STUDIO"
    sh.color_type = "TEXTURE" if "--baked" in argv else "MATERIAL"       # --baked: an open *_game_baked.blend, its albedo shown
    sh.show_cavity = True
    sh.cavity_type = "BOTH"
    sh.show_object_outline = True
    sc.display.render_aa = "8"
    sc.render.film_transparent = False
    sc.world = bpy.data.worlds.new("review")
    sc.world.color = (0.34, 0.37, 0.41)
    sc.render.resolution_x, sc.render.resolution_y = 1500, 800
    cam = bpy.data.objects.new("review cam", bpy.data.cameras.new("review cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    for c in bpy.data.collections:
        if c.name.endswith(" bake") or c.name.endswith(" data"):
            c.hide_render = True
    for m in bpy.data.materials:
        if "glass" in m.name.lower():
            m.diffuse_color = (0.02, 0.04, 0.07, 0.55)
    kit = kitten_mesh()
    if "--baked" in argv:
        sh.light = "FLAT" if "--flat" in argv else "STUDIO"
        sh.show_cavity = False
    letters = [a for a in argv[1:] if len(a) == 1] or sorted(o.name[-1] for o in bpy.data.objects if o.type == "EMPTY" and o.name.startswith("Cockpit ") and len(o.name) == 9)
    for X in letters:
        root = bpy.data.objects[f"Cockpit {X}"]
        spec = S.SPECS[X]()
        obs = [o for o in bpy.data.objects if o.get("cockpit") == X and o.get("lod") == "game"]
        cats = []
        for s in spec["seats"]:
            yaw = math.radians(s.get("yaw", 0.0))
            seat = Matrix.Translation(Vector(s["eye"])) @ Matrix.Rotation(yaw, 4, "Z") @ (Matrix.Rotation(math.radians(-90.0), 4, "Y") if s.get("lying") else Matrix.Identity(4))
            k = bpy.data.objects.new("review kitten", kit)
            sc.collection.objects.link(k)
            k.matrix_world = root.matrix_world @ seat @ Matrix.Translation((0.0, 0.0, -0.63)) @ RK
            cats.append(k)
        # what each pilot sees: rays from the eyes; a direction sees out if the first thing met is glass
        from mathutils.bvhtree import BVHTree
        verts, tris, glass = [], [], []
        inv = root.matrix_world.inverted()
        for o in obs:
            me = o.data
            me.calc_loop_triangles()
            at = len(verts)
            M = inv @ o.matrix_world
            verts.extend(M @ v.co for v in me.vertices)
            tris.extend(tuple(at + i for i in lt.vertices) for lt in me.loop_triangles)
            glass.extend(["Glass" in o.name] * len(me.loop_triangles))
        tree = BVHTree.FromPolygons(verts, tris)
        for i, s in enumerate(spec["seats"]):
            if s["role"] != "pilot":
                continue
            yaw = math.radians(s.get("yaw", 0.0))
            e = Vector((s["eye"][0] + 0.14 * math.cos(yaw), s["eye"][1] + 0.14 * math.sin(yaw), s["eye"][2] + 0.125))
            side = 1.0 if s["eye"][1] >= -0.01 else -1.0
            row = []
            for label, az in (("ahead", 0.0), ("45 off", 45.0 * side), ("abeam", 90.0 * side)):
                seen = []
                for el in range(-60, 81):
                    a_, e_ = yaw + math.radians(az), math.radians(el)
                    h = tree.ray_cast(e, Vector((math.cos(e_) * math.cos(a_), math.cos(e_) * math.sin(a_), math.sin(e_))), 30.0)
                    if h[0] is not None and glass[h[2]]:
                        seen.append(el)
                row.append(f"{label} {min(seen)} to {max(seen)} ({len(seen)} deg of glass)" if seen else f"{label} NOTHING")
            print(f"[view] {X} seat {i + 1} eyes z {e.z:.3f}: " + "; ".join(row), flush=True)
        for o in bpy.data.objects:
            if o.type == "MESH":
                o.hide_render = not (o in obs or o in cats)
        if "--no-pictures" in argv:
            for k in cats:
                bpy.data.objects.remove(k, do_unlink=True)
            continue
        pts = [o.matrix_world @ Vector(b) for o in obs for b in o.bound_box]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        mid = 0.5 * (lo + hi)
        ext = hi - lo
        for tag, way, ortho, span in (("side", Vector((0.0, 1.0, 0.0)), True, max(ext.x, 1.9 * ext.z) * 1.08),
                                      ("quarter", Vector((0.72, 0.62, 0.36)), False, 0.0),
                                      ("front", Vector((1.0, 0.0, 0.0)), True, max(ext.y * 1.9, ext.z * 1.9) * 1.1),
                                      ("top", Vector((0.0, 0.0, 1.0)), True, max(ext.x, 1.9 * ext.y) * 1.08),
                                      ("rear_quarter", Vector((-0.55, 0.75, 0.40)), False, 0.0)):
            cam.data.type = "ORTHO" if ortho else "PERSP"
            dist = ext.length * (1.0 if ortho else 1.05) + 2.0 if ortho else ext.length * 1.02
            cam.location = mid + way.normalized() * dist
            up = "Y"
            q = (mid - cam.location).to_track_quat("-Z", up)
            cam.rotation_euler = q.to_euler()
            if tag == "top":                              # nose to the right, as in the side view
                cam.rotation_euler = (0.0, 0.0, 0.0)
            if ortho:
                cam.data.ortho_scale = span
            else:
                cam.data.lens = 55
            sc.render.filepath = os.path.join(OUT, f"{X}_{tag}.png")
            bpy.ops.render.render(write_still=True)
        for k in cats:
            bpy.data.objects.remove(k, do_unlink=True)
        print("[review]", X, spec.get("id"), "windows:", [w["name"] for w in spec["windows"]], flush=True)


main()
