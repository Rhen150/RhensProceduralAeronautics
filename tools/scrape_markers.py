"""Red see-through spheres where a door's hinge strap or foot is in the fixed skin during the swing
(owner, 2026-11-22: "can you place red spheres on the places where they scrape? make the sphers
mostly transparent though"). One sphere per hinge that touches, round all its points of contact, in
the collection "Scrape markers" (rebuilt on each run; nothing else is changed).

Inside the open Blender, over the Blender MCP, at frame 1 (doors shut):
    exec(compile(open(p, encoding="utf-8").read(), p, "exec"), {"__name__": "__main__", "ARGS": ["asm_nose", ...]})
Contact is a triangle of the strap or foot cutting a face of the fixed skin (a first version asked
whether sample points lay behind the nearest face: near the skin's edges that answers wrongly, and
it marked the C-5 main's slots as scrapes). The swing's frames are tools/hinge_covers.py's (which
must lie beside this file).
"""
import os
import sys
import bpy
import bmesh
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

if "ARGS" not in globals():
    ARGS = []
HERE = os.path.dirname(os.path.abspath(globals().get("__file__") or sys._getframe().f_code.co_filename))
HC = {"__name__": "lib", "ARGS": []}
_p = os.path.join(HERE, "hinge_covers.py")
exec(compile(open(_p, encoding="utf-8").read(), _p, "exec"), HC)
COL = "Scrape markers"


def material():
    m = bpy.data.materials.get("Scrape marker")
    if m is None:
        m = bpy.data.materials.new("Scrape marker")
        m.use_nodes = True
        b = m.node_tree.nodes.get("Principled BSDF")
        b.inputs["Base Color"].default_value = (1.0, 0.02, 0.02, 1.0)
        b.inputs["Alpha"].default_value = 0.2
        m.diffuse_color = (1.0, 0.02, 0.02, 0.2)      # the solid view's colour
        try:
            m.surface_render_method = 'BLENDED'
        except AttributeError:
            m.blend_method = 'BLEND'
    return m


def tri_soup(o, inv):
    """The object's faces as triangles, in the frame `inv` leads to from the world."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.transform(inv @ o.matrix_world)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    out = [[v.co.copy() for v in f.verts] for f in bm.faces]
    bm.free()
    return out


def mark(gids):
    sc = bpy.context.scene
    col = bpy.data.collections.get(COL)
    if col is None:
        col = bpy.data.collections.new(COL)
        sc.collection.children.link(col)
    for o in list(col.objects):
        me = o.data
        bpy.data.objects.remove(o)
        if me.users == 0:
            bpy.data.meshes.remove(me)
    jobs = []
    for gid in gids:
        fixed = bpy.data.objects[gid + " door: shell with opening"]
        fbm = bmesh.new()
        fbm.from_mesh(fixed.data)
        fbm.transform(fixed.matrix_world)
        ftree = BVHTree.FromBMesh(fbm)
        for pv in sorted((o for o in bpy.data.objects if o.name.startswith(gid + " door ") and o.name.endswith(" pivot")), key=lambda o: o.name):
            k = pv.name[len(gid) + 6:].split(" ")[0]
            inv = pv.matrix_world.inverted()
            hinges = sorted((o for o in pv.children if o.type == 'MESH' and o.name.startswith(f"{gid} door {k} hinge ")), key=lambda o: o.name)
            if not hinges:
                continue
            u = pv.parent.matrix_world.to_3x3().col[2].normalized()
            # each hinge's triangles, and its foot's, in the pivot's frame
            tris = [tri_soup(hg, inv) for hg in hinges]
            feet = bpy.data.objects.get(f"{gid} door {k} structure: hinge feet")
            if feet is not None:
                at = [hg.matrix_world.translation.dot(u) for hg in hinges]
                for t3 in tri_soup(feet, inv):
                    mid = pv.matrix_world @ ((t3[0] + t3[1] + t3[2]) / 3)
                    tris[min(range(len(hinges)), key=lambda i: abs(mid.dot(u) - at[i]))].append(t3)
            jobs.append(dict(gid=gid, k=k, pv=pv, tris=tris, ftree=ftree, hits=[[] for _ in hinges], frames=[set() for _ in hinges]))
    f0 = sc.frame_current
    for fr in range(HC["F_SWING"][0], HC["F_SWING"][1] + 1):
        sc.frame_set(fr)
        for jb in jobs:
            M = jb["pv"].matrix_world.copy()
            for j, T in enumerate(jb["tris"]):
                vs = [M @ v for t3 in T for v in t3]
                tree = BVHTree.FromPolygons(vs, [(3 * i, 3 * i + 1, 3 * i + 2) for i in range(len(T))])
                for i in {a_ for a_, _ in tree.overlap(jb["ftree"])}:      # triangles that cut the skin's faces
                    mid = (vs[3 * i] + vs[3 * i + 1] + vs[3 * i + 2]) / 3
                    jb["hits"][j].append(jb["ftree"].find_nearest(mid)[0])
                    jb["frames"][j].add(fr)
    sc.frame_set(f0)
    out = {}
    mat = material()
    for jb in jobs:
        for j, H in enumerate(jb["hits"]):
            if not H:
                continue
            H = np.array(H)
            c = H.mean(axis=0)
            r = max(0.10, float(np.linalg.norm(H - c, axis=1).max()) * 2.0)      # big enough to find: at 3 cm the owner did not see them
            bm = bmesh.new()
            bmesh.ops.create_uvsphere(bm, u_segments=24, v_segments=12, radius=r)
            for f in bm.faces:
                f.smooth = True
            name = f"{jb['gid']} scrape: door {jb['k']} hinge {j}"
            me = bpy.data.meshes.new(name)
            bm.to_mesh(me)
            bm.free()
            me.materials.append(mat)
            o = bpy.data.objects.new(name, me)
            o.location = Vector(c)
            o.color = (1.0, 0.02, 0.02, 0.2)
            o.show_transparent = True
            o.hide_render = True
            col.objects.link(o)
            fr = sorted(jb["frames"][j])
            out[name] = dict(frames=(fr[0], fr[-1]), radius_mm=round(r * 1000))
    return out


if __name__ == "__main__":
    assert bpy.context.mode == 'OBJECT'
    RESULT = mark(ARGS)
    print(RESULT)
