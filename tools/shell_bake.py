"""Bake targets and baked maps for the owner's hand-made gear fairings (owner, 2026-11-21: "next work
on the textures, in particular the details like bolts and seems that will get baked in the eventual
lowpoly. we will also need a lowpoly to bake on to (again doesn't need to actually be lowpoly just the
thing that receives the baked textures)").

Runs in a Blender of its own, in the background, on a saved file that tools/shell_doors.py and
tools/shell_structure.py have been run in (never in the owner's open window: unwrapping switches
modes and a bake holds the window for minutes):
    blender -b --factory-startup <file.blend> --python tools/shell_bake.py -- --gear asm_nose [--res 2048] [--out blender/bake] [--cpu] [--split] [--low] [--inside metal] [--frames]
--frames: the frames are baked into the skin's maps and left out of the game mesh (see kept()).
--low: the targets are reduced to game meshes first (see lowpoly()); without it they are the dense
meshes as generated.

Per gear, with the doors shut:
  bake source  the fixed skin and each door's skin with their structure and hinge hardware, in
               procedural materials (paint outside, primer inside and on the frames, plated steel on
               the hinges and fasteners), plus the floaters of "<gear> detail: ..." (flush fasteners
               and seams outside, raised heads on the frames inside)
  targets      "<gear> bake: fixed" and "<gear> bake: door <k>": the same geometry without the
               floaters, each one mesh; all of a gear's targets unwrapped into one square atlas at
               one texel density
  maps         <out>/shell_<gear>_normal.png (tangent space), _ao, _color, _rough, _metal, baked
               group by group with the other groups hidden (a door's shadow on the shell would be
               wrong once it opens)
  file         <out>/shell_<gear>.blend: the targets alone, in a material that shows the maps
"""
import math
import os
import sys
import time
import bpy
import bmesh
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default=None):
    return argv[argv.index(name) + 1] if name in argv else default


GEAR = arg("--gear")
FRAMES = "--frames" in argv
RES = int(arg("--res", "2048"))
# Baked at SS times the size and scaled down (owner, 2026-11-22: "the seems don't look great"): a
# seam is one to two pixels wide, and baked straight at that size a line crossing the pixel grid on
# a slant came out as dashes. Averaged down from four samples a pixel it is an even grey line.
SS = int(arg("--ss", "2"))
# The inside and the hardware get this share of the outside's pixels per metre (owner, same message:
# "are you sure the texture space is used efficiently"): the bay is seen through the doors, mostly
# in shadow, and at full density it took as much of the sheet as the painted outside.
INSIDE_DENSITY = float(arg("--inside-density", "0.6"))
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(arg("--out", os.path.join(HERE, "..", "blender", "bake")))
SKIN = 0.008
lib = {"__name__": "shell_structure_lib", "ARGS": []}
exec(compile(open(os.path.join(HERE, "shell_structure.py"), encoding="utf-8").read(), os.path.join(HERE, "shell_structure.py"), "exec"), lib)

# ---- materials -------------------------------------------------------------------------------
# name: base colour, colour variation, roughness, roughness variation, metallic, noise scale (1/m)
MATS = {
    "Fairing paint": ((0.74, 0.75, 0.74), 0.05, 0.42, 0.10, 0.0, 9.0),
    "Primer": ((0.36, 0.43, 0.17), 0.10, 0.62, 0.12, 0.0, 14.0),
    "Hinge steel": ((0.52, 0.53, 0.55), 0.08, 0.34, 0.14, 1.0, 40.0),
    "Fastener": ((0.60, 0.57, 0.46), 0.08, 0.40, 0.10, 1.0, 60.0),
    "Flush fastener": ((0.66, 0.67, 0.66), 0.03, 0.36, 0.05, 0.0, 9.0),
    "Seam": ((0.10, 0.10, 0.10), 0.0, 0.80, 0.0, 0.0, 9.0),
    "Rubber": ((0.035, 0.035, 0.035), 0.0, 0.85, 0.05, 0.0, 30.0),
}
# Owner, 2026-11-22: "the green inside is a nice pick. lets make some of them green some of them grey
# metal". "--inside metal" bakes the inner skin and the frames as stock KSA's bare landing-leg metal
# (tools/ksa_stock_palette.json: sRGB 116, roughness 0.63, fully metallic) in place of the green primer.
# Grey: asm_twist, asm_bogie, asm_c5_main, asm_nose_l. Green: the other four.
if arg("--inside", "primer") == "metal":
    MATS["Primer"] = ((0.177, 0.175, 0.175), 0.05, 0.63, 0.10, 1.0, 14.0)


def material(name, show):
    """One of MATS as a node material: show = "pbr", or "color"/"rough"/"metal" as plain emission
    (how those three are baked: a metal's diffuse colour pass is black)."""
    col, dc, r, dr, metal, scale = MATS[name]
    m = bpy.data.materials.new(f"{name} ({show})")
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = scale
    noise.inputs["Detail"].default_value = 6.0
    nt.links.new(geo.outputs["Position"], noise.inputs["Vector"])
    # colour = base * (1 + dc * (noise - 0.5) * 2); roughness = r + dr * (noise - 0.5) * 2
    k = nt.nodes.new("ShaderNodeMapRange")
    k.inputs["To Min"].default_value, k.inputs["To Max"].default_value = 1 - dc, 1 + dc
    nt.links.new(noise.outputs["Fac"], k.inputs["Value"])
    mul = nt.nodes.new("ShaderNodeVectorMath")
    mul.operation = 'SCALE'
    mul.inputs[0].default_value = col
    nt.links.new(k.outputs["Result"], mul.inputs["Scale"])
    rr = nt.nodes.new("ShaderNodeMapRange")
    rr.inputs["To Min"].default_value, rr.inputs["To Max"].default_value = r - dr, r + dr
    nt.links.new(noise.outputs["Fac"], rr.inputs["Value"])
    if show == "pbr":
        sh = nt.nodes.new("ShaderNodeBsdfPrincipled")
        nt.links.new(mul.outputs["Vector"], sh.inputs["Base Color"])
        nt.links.new(rr.outputs["Result"], sh.inputs["Roughness"])
        sh.inputs["Metallic"].default_value = metal
        nt.links.new(sh.outputs["BSDF"], out.inputs["Surface"])
    else:
        sh = nt.nodes.new("ShaderNodeEmission")
        if show == "color":
            nt.links.new(mul.outputs["Vector"], sh.inputs["Color"])
        elif show == "rough":
            nt.links.new(rr.outputs["Result"], sh.inputs["Color"])
        else:
            sh.inputs["Color"].default_value = (metal, metal, metal, 1)
        nt.links.new(sh.outputs["Emission"], out.inputs["Surface"])
    return m


def material_of(name):
    """Which material a source object is made of ("skin" is split per face: paint outside)."""
    if "panel" in name or "shell with opening" in name or "slot cover" in name:
        return "skin"
    if "detail:" in name:
        return "Seam" if "seams" in name else "Flush fastener" if "skin fasteners" in name else "Fastener"
    if "door seal" in name:
        return "Rubber"
    if "hinge pins" in name or "hinge bolts" in name:
        return "Fastener"
    if "hinge lugs" in name or "hinge feet" in name or " hinge " in name:
        return "Hinge steel"
    return "Primer"


# ---- gathering ---------------------------------------------------------------------------------
def groups(gid):
    """The gear's bake groups: name -> (solid objects, floater objects)."""
    out = {"fixed": ([], [])}
    for o in bpy.data.objects:
        if o.type != 'MESH' or not o.name.startswith(gid + " "):
            continue
        rest = o.name[len(gid) + 1:]
        if not rest.startswith(("door", "structure", "detail")):     # not the gear, the owner's shells, old targets
            continue
        if rest.startswith("door ") and not rest.startswith("door:"):
            g = "door " + rest.split(" ")[1]
        elif rest.startswith("detail: door "):
            g = "door " + rest.split(" ")[2]
        else:
            g = "fixed"
        out.setdefault(g, ([], []))[1 if rest.startswith("detail:") else 0].append(o)
    return out


REACH = {}        # target object name -> how far its bake rays start off the surface (m); 1.6 mm if not here


def kept(name):
    """With --frames: the pieces that stay geometry in the game mesh. The skin (shell, doors, slot
    covers), the mounts (beams that cross the bay), and the hinges with their lugs and pins (they
    stand off the skin and move). Everything else that lies on the skin (rings, stringers, surround,
    hinge ribs, door stiffeners, feet, seals, bolts) is baked into the skin's maps."""
    if material_of(name) == "skin":
        return True
    if name.endswith(("structure: mounts", "structure: hinge lugs", "structure: hinge pins")):
        return True
    return " hinge " in name and "structure" not in name and "detail" not in name


def joined(name, objs, slots, mats, stree, col):
    """The objects as one mesh in world space, each face in its material's slot."""
    bm = bmesh.new()
    closed = []
    is_skin = bm.faces.layers.int.new("skin")
    for o in objs:
        n0 = len(bm.faces)
        v0 = len(bm.verts)
        bm.from_mesh(o.data)
        bm.verts.ensure_lookup_table()
        bm.faces.ensure_lookup_table()
        M = o.matrix_world
        for v in bm.verts[v0:]:
            v.co = M @ v.co
        new = bm.faces[n0:]
        if M.determinant() < 0:
            bmesh.ops.reverse_faces(bm, faces=new)
        kind = material_of(o.name)
        if "detail:" not in o.name:       # floaters are open: they keep the sense they were made with
            closed += new
        for f in new:
            f[is_skin] = int(kind == "skin")
            if kind == "skin":
                c = f.calc_center_median()
                on = stree.find_nearest(c, 0.0015)[0] is not None and all(stree.find_nearest(v.co, 0.0015)[0] is not None for v in f.verts)
                f.material_index = slots.index("Fairing paint" if on else "Primer")
            else:
                f.material_index = slots.index(kind)
    bmesh.ops.recalc_face_normals(bm, faces=closed)
    me = bpy.data.meshes.new(name)
    for m in mats:                    # the slots first: a mesh without them puts every face in slot 0
        me.materials.append(m)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    col.objects.link(o)
    return o


def wall_strips(bm, stree, longest=0.5):
    """The skin's edge walls (the 8 mm faces round every panel and opening) unwrapped as straight
    strips into the "Strip" UV map: length along the rim across, thickness up, cut every `longest`
    metres (owner, 2026-11-22: "a lot of improvement can be made with UV packmaster as well as
    straightening curved UVs and cutting strips that are too long"). Unwrapped by angle they were
    thin curved bands as long as a door's whole outline, each one claiming the box round its curve."""
    is_skin = bm.faces.layers.int["skin"]
    uvl = bm.loops.layers.uv.get("Strip") or bm.loops.layers.uv.new("Strip")
    depth = {}

    def dep(v):
        if v not in depth:
            loc, nrm, _, d = stree.find_nearest(v.co)
            depth[v] = d
        return depth[v]
    walls = []
    for f in bm.faces:
        if not f[is_skin]:
            continue
        c = f.calc_center_median()
        loc, nrm, _, d = stree.find_nearest(c)
        if 0.0012 < d < SKIN - 0.0012 and abs(f.normal.dot(nrm)) < 0.35 and all(dep(v) < 0.001 or dep(v) > SKIN - 0.001 for v in f.verts):
            walls.append(f)
    wall = set(walls)
    seen = set()
    lane = 0
    for f0 in walls:
        if f0 in seen:
            continue
        comp, stack = [], [f0]
        seen.add(f0)
        while stack:
            g = stack.pop()
            comp.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h in wall and h not in seen:
                        seen.add(h)
                        stack.append(h)
        # the rim on the outer surface: the wall's edges between two outer vertices
        nb = {}
        for g in comp:
            for e in g.edges:
                a, b = e.verts
                if dep(a) < 0.001 and dep(b) < 0.001:
                    nb.setdefault(a, set()).add(b)
                    nb.setdefault(b, set()).add(a)
        if not nb:
            continue
        s_of, total = {}, 0.0
        done = set()
        for start in sorted(nb, key=lambda v: len(nb[v])):       # open chains from their ends first
            if start in done:
                continue
            v, s_, prev = start, total, None
            while v is not None and v not in done:
                done.add(v)
                s_of[v] = s_
                nxt = next((w for w in nb[v] if w is not prev and w not in done), None)
                if nxt is not None:
                    s_ += (nxt.co - v.co).length
                prev, v = v, nxt
            total = s_ + 0.02
        for g in comp:                                             # inner vertices take their outer partner's place
            for e in g.edges:
                a, b = e.verts
                for inner, outer in ((a, b), (b, a)):
                    if dep(inner) > SKIN - 0.001 and outer in s_of and dep(outer) < 0.001:
                        if inner not in s_of or (inner.co - outer.co).length < s_of[inner][1]:
                            s_of[inner] = (s_of[outer], (inner.co - outer.co).length)
        lanes = {}
        for g in comp:
            ss = []
            for v in g.verts:
                x = s_of.get(v)
                ss.append(None if x is None else (x[0] if isinstance(x, tuple) else x))
            if any(x is None for x in ss):
                continue
            if max(ss) - min(ss) > 0.3 * total and total > 0.1:    # the face that closes a loop
                ss = [x + total if x < 0.5 * total else x for x in ss]
            k = int(min(ss) / longest)
            if k not in lanes:
                lanes[k] = lane
                lane += 1
            for lp, x in zip(g.loops, ss):
                lp[uvl].uv = (x - k * longest, lanes[k] * 0.03 + (0.0 if dep(lp.vert) < 0.001 else SKIN))


def lowpoly(o, stree, half):
    """The target reduced to a game mesh (owner, 2026-11-22: "i think we're good to bake the textures
    and work on the lowpoly"), in place, before it is unwrapped. Three things, none of which moves the
    surface by more than the bake's rays reach (1.6 mm):
      - the faces no one can see go: a member's face lying on the skin's inner face (a flange's
        underside, a foot's, a plate's), found by where it is (just under the skin) and which way it
        looks (out at the skin);
      - faces in one plane become one, and the stations of a swept member (25 mm apart for the
        sweep to follow the skin) are merged while the run stays within 0.8 mm of its arc: the angle
        between neighbours allowed for that is sqrt(2 * 0.8 mm / R), R taken as the shell's half
        size (3 degrees on the small nose fairing, under 2 on the C-5 main);
      - everything is triangulated, so the tangent frame the normal map is baked in is the one the
        game will build.
    Returns the face counts before (as triangles) and after."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    before = sum(len(f.verts) - 2 for f in bm.faces)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    hidden = []
    for f in bm.faces:
        c = f.calc_center_median()
        loc, nrm, _, d = stree.find_nearest(c)
        if SKIN - 0.0005 < d < SKIN + 0.0015 and nrm.dot(c - loc) < 0 and f.normal.dot(nrm) > 0.9:
            hidden.append(f)
    bmesh.ops.delete(bm, geom=hidden, context='FACES')
    ang = min(math.radians(4.0), math.sqrt(2 * 0.0008 / max(half, 0.1)))
    # The skin keeps the owner's own faces, cut into triangles the way Blender itself cuts them to
    # draw the dense skin (the fixed diagonal, ear clipping), so the two skins are the same surface.
    # Merged at the members' angle its faces, 10 cm and more across, left the surface by over the
    # rays' reach and the bake came out in black patches.
    # The members are merged piece by piece (a piece: faces joined by edges), and each piece is then
    # measured against the dense mesh: merging by the angle between neighbours has no bound of its
    # own (it runs on round a curve, face after face), and a door stiffener of the trailing link
    # came out as a flat blade through the door's skin. A piece whose reduced faces leave the dense
    # surface by more than 1.1 mm is merged again at half the angle, a quarter, an eighth, else left dense.
    is_skin = bm.faces.layers.int["skin"]
    isl = bm.faces.layers.int.new("piece")
    n_pieces = 0
    for f in bm.faces:
        f.tag = False
    for f in bm.faces:
        if f.tag or f[is_skin]:
            continue
        n_pieces += 1
        stack = [f]
        f.tag = True
        while stack:
            g = stack.pop()
            g[isl] = n_pieces
            for e in g.edges:
                for h in e.link_faces:
                    if not h.tag and not h[is_skin]:
                        h.tag = True
                        stack.append(h)
    dense = BVHTree.FromBMesh(bm)

    def attempt(plan):
        c = bm.copy()
        sk, pc = c.faces.layers.int["skin"], c.faces.layers.int["piece"]
        for a_, ids in plan:
            ed = [e for e in c.edges if e.link_faces and all(f[sk] == 0 and f[pc] in ids for f in e.link_faces)]
            vs = [v for v in c.verts if v.link_faces and all(f[sk] == 0 and f[pc] in ids for f in v.link_faces)]
            bmesh.ops.dissolve_limit(c, angle_limit=a_, use_dissolve_boundaries=False, verts=vs, edges=ed, delimit={'MATERIAL', 'UV'})
        bmesh.ops.triangulate(c, faces=[f for f in c.faces if f[sk]], quad_method='FIXED', ngon_method='EAR_CLIP')
        bmesh.ops.triangulate(c, faces=[f for f in c.faces if not f[sk]])
        return c

    def off(c, ids):
        sk, pc = c.faces.layers.int["skin"], c.faces.layers.int["piece"]
        out = set()
        for f in c.faces:
            if f[sk] or f[pc] not in ids or f[pc] in out:
                continue
            v = [x.co for x in f.verts]
            for q in ((v[0] + v[1] + v[2]) / 3, (v[0] + v[1]) / 2, (v[1] + v[2]) / 2, (v[2] + v[0]) / 2):
                if dense.find_nearest(q, 0.0011)[0] is None:
                    out.add(f[pc])
                    break
        return out

    pending, plan = set(range(1, n_pieces + 1)), []
    for a_ in (ang, ang / 2, ang / 4, ang / 8):
        if not pending:
            break
        c = attempt([(a_, pending)])
        bad = off(c, pending)
        c.free()
        plan.append((a_, pending - bad))
        pending = bad
    low = attempt(plan)
    bm.free()
    bm = low
    wall_strips(bm, stree)
    after = len(bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    return before, after


def only(objs, active):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active


def smooth(o, deg=35):
    only([o], o)
    try:
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(deg))
    except Exception:
        bpy.ops.object.shade_smooth()


def main():
    t0 = time.time()
    sc = bpy.context.scene
    sc.frame_set(1)
    bpy.context.view_layer.update()
    os.makedirs(OUT, exist_ok=True)
    col = bpy.data.collections.new("Bake targets")
    sc.collection.children.link(col)
    work = bpy.data.collections.new("Bake source")
    sc.collection.children.link(work)

    fixed = bpy.data.objects[f"{GEAR} door: shell with opening"]
    fbm = lib["world_bm"](fixed)
    surf, stree, _, _ = lib["shell_surface"](bpy.data.objects[lib["SHELLS"][GEAR]], fbm)
    slots = list(MATS)
    shown = {show: [material(n, show) for n in slots] for show in ("pbr", "color", "rough", "metal")}

    grp = groups(GEAR)
    sv = np.array([v.co for v in surf.verts])
    half = float(max(sv[:, 1].max() - sv[:, 1].min(), sv[:, 2].max() - sv[:, 2].min()) / 2)
    tris = [0, 0]
    # a frame's depth (tools/shell_structure.py: 5% of the half section, 25 to 90 mm), and a little
    deep = float(np.clip(0.05 * half, 0.025, 0.09)) + 0.006
    hardware = []
    targets, highs = {}, {}
    for g, (solid, floaters) in grp.items():
        if not solid:
            continue
        hw = None
        if FRAMES:
            # The frames are baked, not built: the target is the skin alone, and the hardware that
            # stays geometry is a second target, "<gear> bake: <group> hardware". The skin's rays
            # start a frame's depth off it (so the frames' tops are met first); the hardware's stay
            # at 1.6 mm, or a beam would take the print of a ring that passes near it.
            dense = joined(f"{GEAR} dense: {g}", solid, slots, shown["pbr"], stree, work)
            tris[0] += sum(len(p.vertices) - 2 for p in dense.data.polygons)
            me = dense.data
            bpy.data.objects.remove(dense, do_unlink=True)
            bpy.data.meshes.remove(me)
            tgt = joined(f"{GEAR} bake: {g}", [o for o in solid if material_of(o.name) == "skin"], slots, shown["pbr"], stree, col)
            tris[1] += lowpoly(tgt, stree, half)[1]
            hard = [o for o in solid if kept(o.name) and material_of(o.name) != "skin"]
            if hard:
                hw = joined(f"{GEAR} bake: {g} hardware", hard, slots, shown["pbr"], stree, col)
                tris[1] += lowpoly(hw, stree, half)[1]
                smooth(hw)
                hardware.append((g, hw))
        else:
            tgt = joined(f"{GEAR} bake: {g}", solid, slots, shown["pbr"], stree, col)
        if "--low" in argv and not FRAMES:
            b_, a_ = lowpoly(tgt, stree, half)
            tris[0] += b_
            tris[1] += a_
        high = joined(f"{GEAR} bake source: {g}", solid + floaters, slots, shown["pbr"], stree, work)
        smooth(tgt)
        smooth(high)
        targets[g], highs[g] = tgt, high

    # ---- one atlas, or two ("--split": the outside skin in one, everything inside in the other, for the
    # fairings too large for one 2048 atlas; owner, 2026-11-19: 2048 at most a texture). A split target
    # is two objects, "<gear> bake: <group> (outside)" and "(inside)", baked from the same source.
    sets = {"": list(targets.items()) + hardware}
    two = "--split" in argv
    if two or FRAMES:
        # With --frames the skin is always two objects, even in one atlas: only its inner face takes
        # the deep rays. Rays started a frame's depth off the painted outside smeared every fastener
        # and seam (the depth times the small angle between a face and its smoothed normal).
        sets = {"outside_": [], "inside_": []} if two else {"": []}
        paint = slots.index("Fairing paint")
        for g, tgt in targets.items():
            for tag, keep_paint in (("outside_", True), ("inside_", False)):
                bm = bmesh.new()
                bm.from_mesh(tgt.data)
                bmesh.ops.delete(bm, geom=[f for f in bm.faces if (f.material_index == paint) != keep_paint], context='FACES')
                if not len(bm.faces):
                    bm.free()
                    continue
                me = tgt.data.copy()
                bm.to_mesh(me)
                bm.free()
                o = bpy.data.objects.new(f"{tgt.name} ({tag[:-1]})", me)
                col.objects.link(o)
                smooth(o)
                if FRAMES and tag == "inside_":
                    REACH[o.name] = deep
                sets[tag if two else ""].append((g, o))
            me = tgt.data
            bpy.data.objects.remove(tgt, do_unlink=True)
            bpy.data.meshes.remove(me)
        sets["inside_" if two else ""] += hardware

    # ---- bake
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    if "--cpu" not in argv:
        try:
            prefs = bpy.context.preferences.addons["cycles"].preferences
            for kind in ("OPTIX", "CUDA"):
                try:
                    prefs.compute_device_type = kind
                    prefs.get_devices()
                    devs = [d for d in prefs.devices if d.type == kind]
                    if devs:
                        for d in prefs.devices:
                            d.use = d.type == kind
                        sc.cycles.device = 'GPU'
                        break
                except Exception:
                    pass
        except Exception:
            pass
    bk = sc.render.bake
    bk.use_selected_to_active = True
    bk.use_cage = False
    bk.cage_extrusion = 0.0016            # past the floaters (1.4 mm off the surface), under the thinnest gauge
    bk.max_ray_distance = 0.004
    bk.margin = 3 * SS                     # under half the gap between islands (8 px): a wider margin paints over its neighbours
    bk.normal_space = 'TANGENT'
    report, every = {}, []
    for tag, pairs in sets.items():
        report[tag or "all"] = atlas(tag, pairs, highs, shown, sc, bk)
        every += [o for _, o in pairs]

    path = os.path.join(OUT, f"shell_{GEAR}.blend")
    for img in bpy.data.images:
        if img.name.startswith(f"shell_{GEAR}_"):
            img.filepath = img.filepath_raw
    bpy.data.libraries.write(path, set(every), path_remap='RELATIVE_ALL', fake_user=True)
    print("SHELL_BAKE", dict(gear=GEAR, triangles_dense_and_low=tris, faces=sum(len(o.data.polygons) for o in every), res=RES,
                             px_per_m={k: v[0] for k, v in report.items()}, atlas_fill={k: v[1] for k, v in report.items()},
                             device=sc.cycles.device, seconds=round(time.time() - t0), file=path))


def atlas(tag, pairs, highs, shown, sc, bk):
    """One atlas: its targets unwrapped together, their material made, the five maps baked."""
    # ---- unwrap: every target into one atlas at one texel density
    # The swept members bring their own unwrap ("Strip", straight strips in metres, from
    # tools/shell_structure.py); only the rest (skins, plates, pins) is unwrapped by angle here.
    tl = [o for _, o in pairs]
    for o in tl:
        strip = o.data.uv_layers.get("Strip")
        bake_uv = o.data.uv_layers.new(name="Bake")
        # A new UV map starts with every face laid over the whole square, not empty: a target with no
        # "Strip" map (the skin alone, with --frames) must be zeroed, or no face counts as not yet
        # unwrapped and the bake lands on a heap of overlapping squares (smeared fasteners and seams).
        buf = np.zeros(len(bake_uv.data) * 2, dtype=np.float32)
        if strip is not None:
            strip.data.foreach_get("uv", buf)
        bake_uv.data.foreach_set("uv", buf)
        o.data.uv_layers.active = bake_uv
        bake_uv.active_render = True
    only(tl, tl[0])
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_mode(type='FACE')
    for o in tl:
        em = bmesh.from_edit_mesh(o.data)
        uvl = em.loops.layers.uv["Bake"]
        for f in em.faces:
            q = [lp[uvl].uv for lp in f.loops]
            a2 = abs(sum(q[i].x * q[(i + 1) % len(q)].y - q[(i + 1) % len(q)].x * q[i].y for i in range(len(q)))) / 2
            f.select_set(a2 < 1e-12)
        em.select_flush_mode()
        bmesh.update_edit_mesh(o.data)
    bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=0.0, area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.select_all(action='SELECT')
    bpy.ops.uv.average_islands_scale()
    if INSIDE_DENSITY != 1.0 and any("(outside)" in o.name for o in tl):
        bpy.ops.object.mode_set(mode='OBJECT')
        for o in tl:
            if "(outside)" in o.name:
                continue
            uvd = o.data.uv_layers["Bake"].data
            buf = np.empty(len(uvd) * 2, dtype=np.float32)
            uvd.foreach_get("uv", buf)
            uvd.foreach_set("uv", buf * INSIDE_DENSITY)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.uv.select_all(action='SELECT')
    packed = False
    if "--no-uvpm" not in argv:
        # UVPackmaster 3 (owner's licence, the engine is on this machine): it fits the pieces by
        # their true outlines, turns them in 5 degree steps and searches for 30 s. Blender's own
        # packer left the sheets 50 to 65% full. Needs Blender started without --factory-startup.
        try:
            mp = sc.uvpm3_props.default_main_props
            mp.pixel_margin_enable = True
            mp.pixel_margin = 8
            mp.pixel_margin_tex_size = RES
            mp.rotation_enable = True
            mp.pre_rotation_disable = False
            mp.rotation_step = 5
            mp.flipping_enable = False
            mp.normalize_scale = False
            mp.lock_overlapping_enable = False
            mp.heuristic_enable = True
            mp.heuristic_search_time = int(arg("--pack-seconds", "30"))
            mp.advanced_heuristic = True
            mp.precision = 1000
            ret = bpy.ops.uvpackmaster3.pack(mode_id='pack.single_tile')
            packed = 'FINISHED' in ret
            print("UVPM", ret, flush=True)
        except Exception as ex:
            print("UVPM not used:", ex, flush=True)
    for kw in () if packed else (dict(rotate=True, rotate_method='ANY', shape_method='CONCAVE', margin_method='FRACTION', margin=8.0 / RES),
               dict(rotate=True, margin_method='FRACTION', margin=8.0 / RES), dict(rotate=True, margin=8.0 / RES)):
        try:
            bpy.ops.uv.pack_islands(**kw)
            break
        except TypeError:
            continue
    bpy.ops.object.mode_set(mode='OBJECT')
    # texel density: the middle face's (pixels along a metre of surface), and how full the atlas is
    ratios, area2 = [], 0.0
    outs = [o for o in tl if "(outside)" in o.name]
    for o in tl:
        uv = o.data.uv_layers.active.data
        for p in o.data.polygons:
            q = [uv[i].uv for i in p.loop_indices]
            a2 = abs(sum(q[i].x * q[(i + 1) % len(q)].y - q[(i + 1) % len(q)].x * q[i].y for i in range(len(q)))) / 2
            area2 += a2
            if p.area > 1e-8 and (not outs or o in outs):      # the density reported is the painted outside's
                ratios.append(a2 / p.area)
    density = RES * math.sqrt(float(np.median(ratios)))

    # ---- the targets' material: the five maps
    images = {}
    for key, data in (("normal", True), ("ao", True), ("color", False), ("rough", True), ("metal", True)):
        img = bpy.data.images.new(f"shell_{GEAR}_{tag}{key}", RES * SS, RES * SS, alpha=False)
        img.colorspace_settings.name = 'Non-Color' if data else 'sRGB'
        if key == "normal":
            img.generated_color = (0.5, 0.5, 1.0, 1.0)
        img.filepath_raw = os.path.join(OUT, f"shell_{GEAR}_{tag}{key}.png")
        img.file_format = 'PNG'
        images[key] = img
    bm_ = bpy.data.materials.new(f"{GEAR} baked {tag}".replace("_", "").strip())
    bm_.use_nodes = True
    nt = bm_.node_tree
    pr = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    tex = {}
    for i, key in enumerate(images):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = images[key]
        n.location = (-700, 400 - 280 * i)
        tex[key] = n
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = 'RGBA'
    mix.blend_type = 'MULTIPLY'
    mix.inputs[0].default_value = 0.85
    nt.links.new(tex["color"].outputs["Color"], mix.inputs[6])
    nt.links.new(tex["ao"].outputs["Color"], mix.inputs[7])
    nt.links.new(mix.outputs[2], pr.inputs["Base Color"])
    nt.links.new(tex["rough"].outputs["Color"], pr.inputs["Roughness"])
    nt.links.new(tex["metal"].outputs["Color"], pr.inputs["Metallic"])
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nm.uv_map = "Bake"
    nt.links.new(tex["normal"].outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], pr.inputs["Normal"])
    for o in tl:
        if o.data.uv_layers.get("Strip") is not None:
            o.data.uv_layers.remove(o.data.uv_layers["Strip"])
            o.data.uv_layers.active = o.data.uv_layers["Bake"]
            o.data.uv_layers["Bake"].active_render = True
        o.data.materials.clear()
        o.data.materials.append(bm_)
        for p in o.data.polygons:
            p.material_index = 0

    first = True
    for key in ("normal", "ao", "color", "rough", "metal"):
        nt.nodes.active = tex[key]
        show = "pbr" if key in ("normal", "ao") else key
        sc.cycles.samples = 96 if key == "ao" else 8
        for g, tgt in pairs:
            high = highs[g]
            for i, m in enumerate(shown[show]):       # slot by slot: materials.clear() would put every face in slot 0
                high.data.materials[i] = m
            for o in bpy.data.objects:
                o.hide_render = o not in (tgt, high)
            only([high, tgt], tgt)
            # A deep bake goes through a cage (the target's own mesh, each vertex moved its reach along
            # its normal): every ray then runs from its cage point to its surface point. Without one
            # Blender starts the ray along the smoothed normal and sends it along the face's, and
            # over a frame's depth the two part by centimetres.
            reach = REACH.get(tgt.name, 0.0016)
            cage = None
            if reach > 0.002:
                cage = bpy.data.objects.new(tgt.name + " cage", tgt.data.copy())
                cage.matrix_world = tgt.matrix_world
                sc.collection.objects.link(cage)
                vn = [v.normal.copy() for v in cage.data.vertices]
                for v, n in zip(cage.data.vertices, vn):
                    v.co = v.co + n * reach
                cage.hide_render = True
            bk.use_cage = cage is not None
            bk.cage_object = cage
            bk.cage_extrusion = 0.0 if cage else reach
            bk.max_ray_distance = (1.6 * reach + 0.01) if cage else reach + 0.0024
            bk.use_clear = first
            first = False
            bpy.ops.object.bake(type={"normal": 'NORMAL', "ao": 'AO'}.get(key, 'EMIT'))
            if cage is not None:
                cm = cage.data
                bk.cage_object = None
                bpy.data.objects.remove(cage, do_unlink=True)
                bpy.data.meshes.remove(cm)
        first = True
        if SS > 1:
            images[key].scale(RES, RES)
        images[key].save()
    nt.nodes.active = tex["color"]

    nt.nodes.active = tex["color"]
    return round(density), round(area2, 2)


main()
