"""Hinge cover plates: where a door's hinge strap (or the foot under its pad) passes through the fixed
skin as the door swings, that patch of the fixed skin is cut out and handed to the door.

Owner, 2026-11-22: 'the hinges on the "asm_c5_main door: shell with opening" stick out a bit so they
clip into the main fairing when opening'. The strap of the owner's concealed hinge wraps round the
lip of the fixed skin; where the lip reaches further than the strap's inside radius the strap went
straight through it. An aircraft answers this with a slot in the skin and a cover plate that rides on
the hinge arm, flush when the door is shut. So here: per hinge, the box round every point at which
the strap or the foot is in the skin during the swing, as far in as the strap's inside radius about
the hinge line; the fixed skin loses that (plus a panel gap), and the piece inside becomes "<gear> door <k> slot cover <j>", carried by the door's
pivot. Shut, the outside looks as before but for the cover's outline.

Inside the open Blender, over the Blender MCP, doors shut (frame 1), after tools/shell_doors.py and
tools/shell_structure.py (it reads the hinge feet):
    exec(compile(open(p, encoding="utf-8").read(), p, "exec"), {"__name__": "__main__", "ARGS": ["asm_c5_main"]})
Run again it starts from the fixed skin as it was (kept as the mesh "<name> (before hinge covers)").
tools/shell_doors.py rebuilds the fixed skin: delete that kept mesh after a door rebuild.
RESULT: per gear, per hinge, the slot's size.
"""
import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

if "ARGS" not in globals():
    ARGS = []
SKIN = 0.008             # as tools/shell_doors.py
GAP = 0.004              # the panel gap round a cover
CLEAR = 0.006            # the cover's edge beyond the furthest point of contact
F_SWING = (20, 40)       # the doors open over these frames (tools/retime_gears.py)
GRID = 0.008             # spacing of the points tried on the hinge's faces


def surface_points(o):
    """Points over the object's faces (world), GRID apart."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.transform(o.matrix_world)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    out = [v.co.copy() for v in bm.verts]
    for f in bm.faces:
        a, b, c = (v.co for v in f.verts)
        n = max(1, int(max((b - a).length, (c - a).length, (c - b).length) / GRID))
        for i in range(n + 1):
            for j in range(n + 1 - i):
                out.append(a + (b - a) * (i / n) + (c - a) * (j / n))
    bm.free()
    return out


def box(M, lo, hi):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co = M @ Vector(tuple(lo[i] + (hi[i] - lo[i]) * (v.co[i] + 0.5) for i in range(3)))
    bm.normal_update()
    me = bpy.data.meshes.new("hinge cover cutter")
    bm.to_mesh(me)
    bm.free()
    return me


def cut(obj, cutter, how, col, check=True):
    """obj's mesh after a boolean with the cutter mesh (a new mesh; obj is left as it was). The exact
    solver now and then takes the skin inside out (a slot left 23 vertices of a 13 000 vertex skin:
    the piece that should have gone), so the result is checked by its size (a slot takes little, a
    cover is little) and the other solvers are tried in turn."""
    c = bpy.data.objects.new("hinge cover cutter", cutter)
    col.objects.link(c)
    n0 = len(obj.data.vertices)
    me = None
    for solver in ('EXACT', 'MANIFOLD', 'FLOAT'):
        m = obj.modifiers.new("hinge cover", 'BOOLEAN')
        m.operation = how
        try:
            m.solver = solver
        except TypeError:
            obj.modifiers.remove(m)
            continue
        m.object = c
        dg = bpy.context.evaluated_depsgraph_get()
        dg.update()
        me = bpy.data.meshes.new_from_object(obj.evaluated_get(dg))
        obj.modifiers.remove(m)
        n = len(me.vertices)
        if not check or (how == 'DIFFERENCE' and n > 0.8 * n0) or (how == 'INTERSECT' and n < 0.2 * n0):
            break
        bpy.data.meshes.remove(me)
        me = None
    bpy.data.objects.remove(c)
    if me is None:
        raise RuntimeError(f"no solver cut {obj.name} ({how})")
    return me


def cutter(M, lo, hi, P, u, R, col):
    """The slot's shape: the box, less the cylinder of radius R about the hinge axis. The strap is
    in the skin from its own inside radius outwards, so the skin inside that radius stays and the
    joint between it and the cover is a surface of revolution about the hinge: the cover turns out of
    the slot along the joint, never into it (a square end slid up to 34 mm into the slot's end)."""
    bx = box(M, lo, hi)
    if R < 0.02:
        return bx
    c = M.translation
    mid = c.dot(u) + (lo[0] + hi[0]) / 2
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=96, radius1=R, radius2=R, depth=(hi[0] - lo[0]) + 0.1)
    e1 = u.orthogonal().normalized()
    A = Matrix((e1, u.cross(e1), u)).transposed().to_4x4()
    A.translation = P + u * (mid - P.dot(u))
    bm.transform(A)
    cy = bpy.data.meshes.new("hinge cover cutter")
    bm.to_mesh(cy)
    bm.free()
    o = bpy.data.objects.new("hinge cover cutter", bx)
    col.objects.link(o)
    me = cut(o, cy, 'DIFFERENCE', col, check=False)
    bpy.data.objects.remove(o)
    me.name = "hinge cover cutter"
    return me


def covers(gid):
    sc = bpy.context.scene
    note = {"gear": gid}
    fixed = bpy.data.objects[gid + " door: shell with opening"]
    kept = fixed.name + " (before hinge covers)"
    for o in [o for o in bpy.data.objects if o.name.startswith(gid + " door ") and (" slot cover " in o.name or " hinge cover " in o.name)]:
        me = o.data
        bpy.data.objects.remove(o)
        if me.users == 0:
            bpy.data.meshes.remove(me)
    if kept in bpy.data.meshes:
        old = fixed.data
        fixed.data = bpy.data.meshes[kept].copy()
        fixed.data.name = old.name + " (cut)"
        if old.users == 0:
            bpy.data.meshes.remove(old)
    else:
        keep = fixed.data.copy()
        keep.name = kept
        keep.use_fake_user = True
    col = fixed.users_collection[0]
    fbm = bmesh.new()
    fbm.from_mesh(fixed.data)
    fbm.transform(fixed.matrix_world)
    ftree = BVHTree.FromBMesh(fbm)

    pivots = sorted((o for o in bpy.data.objects if o.name.startswith(gid + " door ") and o.name.endswith(" pivot")), key=lambda o: o.name)
    # the doors shut: where everything is now, in each pivot's frame
    jobs = []
    for pv in pivots:
        k = pv.name[len(gid) + 6:].split(" ")[0]
        inv = pv.matrix_world.inverted()
        hinges = sorted((o for o in pv.children if o.type == 'MESH' and o.name.startswith(f"{gid} door {k} hinge ") and "cover" not in o.name and "bracket" not in o.name), key=lambda o: o.name)
        if not hinges:
            continue
        u = pv.parent.matrix_world.to_3x3().col[2].normalized()
        pts = [[inv @ p for p in surface_points(hg)] for hg in hinges]
        feet = bpy.data.objects.get(f"{gid} door {k} structure: hinge feet")
        if feet is not None:        # each foot's points go with the hinge nearest along the axis
            at = [hg.matrix_world.translation.dot(u) for hg in hinges]
            for p in surface_points(feet):
                j = min(range(len(hinges)), key=lambda i: abs(p.dot(u) - at[i]))
                pts[j].append(inv @ p)
        panel = bpy.data.objects.get(f"{gid} door {k} panel")
        pbm = bmesh.new()
        pbm.from_mesh(panel.data)
        pbm.transform(panel.matrix_world)
        jobs.append(dict(k=k, pv=pv, u=u, hinges=hinges, pts=pts, ptree=BVHTree.FromBMesh(pbm), hits=[[] for _ in hinges], inv=inv, Ms=[], P=pv.parent.matrix_world.translation.copy()))
        pbm.free()
    f0 = sc.frame_current
    for fr in range(F_SWING[0], F_SWING[1] + 1):
        sc.frame_set(fr)
        for jb in jobs:
            M = jb["pv"].matrix_world.copy()
            jb["Ms"].append(M)
            for j, P in enumerate(jb["pts"]):
                for q in P:
                    w = M @ q
                    loc, nrm, _, d = ftree.find_nearest(w, SKIN + 0.004)
                    if loc is not None and (d < 0.004 or nrm.dot(w - loc) < 0):       # at the skin, or in it
                        jb["hits"][j].append(w)
    sc.frame_set(f0)
    bpy.context.view_layer.update()

    slots = {}
    todo = []
    for jb in jobs:
        for j, H in enumerate(jb["hits"]):
            key = f"door {jb['k']} hinge {j}"
            if not H:
                continue
            H = np.array(H)
            c = Vector(H.mean(axis=0))
            u = jb["u"]
            loc, nrm, _, _ = ftree.find_nearest(c)
            n = nrm - nrm.dot(u) * u
            n.normalize()
            t = n.cross(u)          # u, t, n right-handed: the cutter's faces look outwards
            pd = jb["ptree"].find_nearest(c)[0]
            if (pd - c).dot(t) < 0:      # t towards the door: the slot is open at that end
                t, n = -t, -n
            M = Matrix((u, t, n)).transposed().to_4x4()
            M.translation = c
            L = (H - np.array(c)) @ np.array([u, t, n]).T
            t_end = max(float(L[:, 1].max()) + CLEAR, (pd - c).dot(t) + GAP)
            lo = [float(L[:, 0].min()) - CLEAR, float(L[:, 1].min()) - CLEAR, -0.06]
            D = H - np.array(jb["P"])
            Rc = float(np.linalg.norm(D - np.outer(D @ np.array(u), np.array(u)), axis=1).min()) - CLEAR
            hi = [float(L[:, 0].max()) + CLEAR, t_end, 0.06]
            todo.append((jb, j, key, M, lo, hi, Rc))
            slots[key] = dict(points=len(H), joint_radius_mm=round(Rc * 1000), along_mm=round((hi[0] - lo[0]) * 1000), into_lip_mm=round((float(L[:, 1].max()) - float(L[:, 1].min())) * 1000), to_edge_mm=round((hi[1] - lo[1]) * 1000))
    # the covers first (out of the uncut skin), then the skin loses the slots
    whole = bpy.data.objects.new("hinge cover source", fixed.data)
    whole.matrix_world = fixed.matrix_world
    col.objects.link(whole)
    made = []
    back = {}
    for jb, j, key, M, lo, hi, Rc in todo:
        me = cut(whole, cutter(M, [lo[0], lo[1] - 0.05, lo[2]], hi, jb["P"], jb["u"], Rc, col), 'INTERSECT', col)
        if len(me.vertices) == 0:
            bpy.data.meshes.remove(me)
            slots[key]["cover"] = "nothing in the box"
            continue
        me.name = f"{gid} door {jb['k']} slot cover {j}"
        o = bpy.data.objects.new(f"{gid} door {jb['k']} slot cover {j}", me)
        col.objects.link(o)
        o.parent = jb["pv"]
        o.matrix_parent_inverse = jb["pv"].matrix_world.inverted()
        o.matrix_basis = fixed.matrix_world.copy()
        made.append(o.name)
        # The cover's inner end turns about a pivot that lies under the skin, so it first slides
        # along the skin into the slot's end before it lifts clear: the slot's end stands back by
        # as much as the cover comes, on top of the panel gap.
        Bi = M.inverted()
        rest = [Bi @ (fixed.matrix_world @ v.co) for v in me.vertices]
        n_lo, n_hi = min(q.z for q in rest) - 0.001, max(q.z for q in rest) + 0.001
        t_lo = min(q.y for q in rest)
        r_lo = min(((p - jb["P"]) - (p - jb["P"]).dot(jb["u"]) * jb["u"]).length for p in (fixed.matrix_world @ v.co for v in me.vertices))
        bpy.context.view_layer.update()
        local = [jb["inv"] @ p for p in surface_points(o)]
        come = 0.0
        for Mf in jb["Ms"]:
            for q in local:
                w = Mf @ q
                x = Bi @ w
                if n_lo <= x.z <= n_hi:
                    d = w - jb["P"]
                    come = max(come, min(t_lo - x.y, r_lo - (d - d.dot(jb["u"]) * jb["u"]).length))
        back[key] = max(0.0, come)
        slots[key]["end_gap_mm"] = round((GAP + max(0.0, come)) * 1000, 1)
    bpy.data.objects.remove(whole)
    for jb, j, key, M, lo, hi, Rc in todo:
        g = GAP
        me = cut(fixed, cutter(M, [lo[0] - g, lo[1] - 0.05 - g - back.get(key, 0.0), lo[2]], [hi[0] + g, hi[1] + 0.02, hi[2]], jb["P"], jb["u"], Rc - g - back.get(key, 0.0), col), 'DIFFERENCE', col)
        old = fixed.data
        fixed.data = me
        me.name = old.name
        if old.users == 0:
            bpy.data.meshes.remove(old)
    for me in [m for m in bpy.data.meshes if m.name.startswith("hinge cover cutter") and m.users == 0]:
        bpy.data.meshes.remove(me)
    fbm.free()
    note["slots"] = slots
    note["covers"] = made
    return note


if __name__ == "__main__":
    assert bpy.context.mode == 'OBJECT'
    RESULT = [covers(g) for g in ARGS]
    print(RESULT)
