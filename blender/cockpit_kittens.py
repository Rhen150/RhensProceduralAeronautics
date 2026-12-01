"""
The cockpits with their kittens aboard: one picture a cockpit, from the EXPORTED files (blender/out/cockpits and
blender/out/modules: the meshes and maps the game is given), each seat taken by the game's own kitten in the game's
own seated pose.

    blender -b --factory-startup --python blender/cockpit_kittens.py -- [letters] [--out <dir>] [--scheme heron] [--open] [--only-kitten]
    python tools/cockpit_kittens_sheet.py                      one sheet of them all: blender/Cockpits_kittens_v1.png

Owner, 2026-11-28: "can you render all of the cockpits with the cats inside of them?"

Letters: A B C D E G (the noses) and F I J (the inline cockpits) by default; H M N (the crew cabin and halves) if named.
--open: canopies, hatches and doors at their own angles. --only-kitten: the kitten alone, front and side (a check).
--blend <file>: NO PICTURES. A scene for the owner to look round in Blender: the staged parts (the baked, textured
game meshes, as the game gets them) side by side along Y, each in a collection of its own, a kitten on every seat. Opens
in solid view showing the textures. (2026-11-29: "show me how they look on the 3d models in blender when you're done".)
--study: NO PICTURES. Every seat is moved down its own up axis in 2 cm steps and the fit measured at each; written to
<out>/seat_study.json, with <out>/seat_study.npz (the walls' sections and the kitten's mesh) for tools/kitten_seat_study.py
to draw. One processor core, about a minute for all of them. Default letters then: every crewed part, ABCDEGFIJHMN.
A seat "fits" only with MARGIN (4 cm) of air between the kitten's head and the nearest wall or glass: a head that only
just does not pass through reads as touching, and the owner called exactly those "sticking out" (2026-11-28).
--lowered <seat_study.json>: the pictures with every kitten moved down by that study's "best" drop for its seat. The kit
is not moved, so a lowered kitten sits INTO its seat cushion; the pictures are for the head against the canopy.
--gentle: half the processor's threads and a below-normal priority, for rendering while the owner is in a game.

THE KITTEN is read from the game's install and never copied into this repository:
  model    Content/Core/Characters/Kitten/KSA_Cat.gltf                (a rig of 242 bones, in centimetres)
  pose     Content/Core/Characters/ANI_CHA_KSA_Kitten_Seated_Idle.glb (its first frame)
  colours  Content/Core/Textures/Characters/*.ktx2, which Blender cannot read: KSA_Modding/scripts/ktx2_to_png.py
           writes them as PNG into KSA_Modding/assets/Textures/Characters_png/ (BC1 and BC7 blocks under Zstandard)
The posed kitten is frozen into a plain mesh once and stood at every seat, so six kittens cost no more than one. Four
coats (the game's own: tabby, Bengal, Siamese, tuxedo) go round the seats in turn.

WHERE A KITTEN SITS. As the game does it (tools/gen_cockpit_xml.py has the reading): a seat's Position is the seat
point, the kitten's model stands SEAT_DROP under it along the seat's up, and its eyes come out 0.125 m above it. The
seat's forward and up are the part file's own (a couch in the 1 m cabin points its kitten at the roof).
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
GAME = r"C:\Program Files\Kitten Space Agency\Content\Core\Characters"
TEX = os.path.normpath(os.path.join(HERE, "..", "..", "assets", "Textures", "Characters_png"))
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(argv[argv.index("--out") + 1]) if "--out" in argv else os.path.join(HERE, "renders", "cockpits_kittens")
SCHEME = argv[argv.index("--scheme") + 1] if "--scheme" in argv else None
STAGES = {"cockpits": os.path.join(HERE, "out", "cockpits"), "modules": os.path.join(HERE, "out", "modules")}
SCHEMES = os.path.join(HERE, "paint_schemes")
UNTURN = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, -1, 0, 0), (0, 0, 0, 1)))        # the staged meshes are written Z up; the importer turns them once too often
DATA = {k: json.load(open(os.path.join(v, k + ".json"), encoding="utf-8")) for k, v in STAGES.items()}
SEAT_DROP = 0.63
COATS = (("KittenHead_A", "Kitten_Eye_Green_A"), ("KittenHead_Tuxedo_A", "Kitten_Eye_Yellow_A"), ("KittenHead_Siamese_A", "Kitten_Eye_Blue_A"), ("KittenHead_Bengal_A", "Kitten_Eye_Green2_A"))
_MATS, _MESH = {}, {}


def image(path, colour):
    im = bpy.data.images.load(os.path.abspath(path), check_existing=True)
    im.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    return im


def pbr(name, albedo, normal=None, orm=None, emissive=None, rough=0.6):
    if name in _MATS:
        return _MATS[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = rough

    def tex(path, colour):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = image(path, colour)
        return t
    if orm:
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(tex(orm, False).outputs["Color"], sep.inputs[0])
        mix = nt.nodes.new("ShaderNodeMix")
        mix.data_type, mix.blend_type = "RGBA", "MULTIPLY"
        mix.inputs["Factor"].default_value = 1.0
        nt.links.new(tex(albedo, True).outputs["Color"], mix.inputs["A"])
        nt.links.new(sep.outputs[0], mix.inputs["B"])
        nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
        nt.links.new(sep.outputs[1], bsdf.inputs["Roughness"])
        nt.links.new(sep.outputs[2], bsdf.inputs["Metallic"])
    else:
        nt.links.new(tex(albedo, True).outputs["Color"], bsdf.inputs["Base Color"])
    if normal:
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(tex(normal, False).outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])
    if emissive:
        nt.links.new(tex(emissive, True).outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 2.0
    _MATS[name] = mat
    return mat


def glass():
    """Clearer than the overview's glass: the kittens are what the picture is of."""
    if "glass" not in _MATS:
        g = bpy.data.materials.new("glass")
        g.use_nodes = True
        b = g.node_tree.nodes["Principled BSDF"]
        b.inputs["Base Color"].default_value = (0.55, 0.62, 0.66, 1.0)
        b.inputs["Roughness"].default_value = 0.02
        b.inputs["Alpha"].default_value = 0.10
        _MATS["glass"] = g
    return _MATS["glass"]


def sheet_material(c, kind, sheet, maps):
    stage, idp = STAGES[kind], c["id"].rsplit("_", 1)[0]
    base = os.path.join(stage, "Textures", f"{idp}_{sheet}_")
    albedo, tag = base + "albedo.png", ""
    if SCHEME and sheet.endswith("outside"):
        use, rep = SCHEME, os.path.join(SCHEMES, "cockpits_report.json")
        if not os.path.exists(os.path.join(SCHEMES, f"{idp}_{sheet}_{use}_albedo.png")) and os.path.exists(rep):
            said = json.load(open(rep, encoding="utf-8")).get(f"{idp}_{sheet}"[len("ProcAeroParts_"):], {}).get(SCHEME, "")
            if said.startswith("served by '"):
                use = said.split("'")[1]
        other = os.path.join(SCHEMES, f"{idp}_{sheet}_{use}_albedo.png")
        if use != "as baked" and os.path.exists(other):
            albedo, tag = other, " " + use
    return pbr(f"{idp}_{sheet}{tag}", albedo, base + "normal.png", base + "orm.png", base + "emissive.png" if "emissive" in maps else None)


def put(X, opened=False):
    """One part at the origin, as tools' overview puts it; -> (its objects, its entry)."""
    kind = "cockpits" if X in DATA["cockpits"] else "modules"
    c = DATA[kind][X]
    if c["id"] not in _MESH:
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=os.path.join(STAGES[kind], "Meshes", c["atlas"] + ".glb"))
        got = {}
        for o in [o for o in bpy.data.objects if o not in before]:
            if o.type == "MESH":
                o.data.transform(UNTURN)
                got[o.data.name] = o.data
                o.data.use_fake_user = True
            bpy.data.objects.remove(o, do_unlink=True)
        _MESH[c["id"]] = got
    got = _MESH[c["id"]]
    movers = {m["name"]: m for m in c.get("movers", [])}
    obs = []
    for p in c["pieces"]:
        ob = bpy.data.objects.new(f"{X} {p['piece']}", got[p["mesh"]])
        bpy.context.scene.collection.objects.link(ob)
        m = Matrix.Translation(p["pos"])
        h = movers.get(p.get("mover")) or (c["mover"] if p["moves"] and c.get("mover") else None)
        if opened and h:
            a, b = Vector(h["hinge_a"]), Vector(h["hinge_b"])
            m = m @ Matrix.Rotation(-math.radians(h["open_deg"]), 4, (b - a).normalized())
        ob.matrix_world = m
        if not ob.data.materials:
            ob.data.materials.append(glass() if p["glass"] else sheet_material(c, kind, p["sheet"], c["sheets"][p["sheet"]]["maps"]))
        obs.append(ob)
    return obs, c


def kittens():
    """The game's kitten in its seated pose, frozen: -> ([one mesh a coat], where its eyes are, which way it faces, which way is its up)."""
    def bring(path):
        before = set(bpy.data.objects)
        acts = set(bpy.data.actions)
        bpy.ops.import_scene.gltf(filepath=path)
        return [o for o in bpy.data.objects if o not in before], [a for a in bpy.data.actions if a not in acts]
    cat, _ = bring(os.path.join(GAME, "Kitten", "KSA_Cat.gltf"))
    pose, acts = bring(os.path.join(GAME, "ANI_CHA_KSA_Kitten_Seated_Idle.glb"))
    arm = next(o for o in cat if o.type == "ARMATURE")
    arm.animation_data_create()
    arm.animation_data.action = acts[0]
    try:
        if getattr(acts[0], "slots", None):
            arm.animation_data.action_slot = acts[0].slots[0]
    except Exception:
        pass
    bpy.context.scene.frame_set(0)
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    suit = pbr("kitten suit", os.path.join(TEX, "Kitten_EMU_A.png"), os.path.join(TEX, "Kitten_EMU_N.png"), os.path.join(TEX, "Kitten_EMU_ORM.png"))
    # the eye's outer shell is the wet, clear layer over the coloured iris (black and solid, it hid the iris: two black balls)
    black = bpy.data.materials.new("kitten eye shell")
    black.use_nodes = True
    black.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.9, 0.9, 0.9, 1.0)
    black.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.02
    black.node_tree.nodes["Principled BSDF"].inputs["Alpha"].default_value = 0.06
    parts, eyes = [], []
    for o in cat:
        if o.type != "MESH" or not o.name.startswith("model:"):
            continue
        me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
        me.transform(o.matrix_world)
        kind = o.data.materials[0].name if o.data.materials else ""
        parts.append((me, kind))
        if "Eye_" in o.name:
            eyes.append(sum((v.co for v in me.vertices), Vector()) / len(me.vertices))
    head = next(me for me, k in parts if "Kitten_Head" in k)
    head_mid = sum((v.co for v in head.vertices), Vector()) / len(head.vertices)
    eye = (eyes[0] + eyes[1]) / 2.0
    out = []
    for coat, iris in COATS:
        fur = pbr(coat, os.path.join(TEX, coat + ".png"), os.path.join(TEX, "KittenHead_N.png"), rough=0.75)
        ir = pbr(iris, os.path.join(TEX, iris + ".png"), rough=0.1)
        import bmesh
        bm = bmesh.new()
        mats = []
        for me, kind in parts:
            mat = suit if "Suit" in kind else ir if "KittyEye" in kind else black if "Sklera" in kind else fur
            if mat not in mats:
                mats.append(mat)
            tmp = me.copy()
            for p in tmp.polygons:
                p.material_index = mats.index(mat)
            at = len(bm.faces)
            bm.from_mesh(tmp)
            bm.faces.ensure_lookup_table()
            for f in bm.faces[at:]:
                f.material_index = mats.index(mat)
                f.smooth = True
            bpy.data.meshes.remove(tmp)
        whole = bpy.data.meshes.new("kitten " + coat)
        bm.to_mesh(whole)
        bm.free()
        for m in mats:
            whole.materials.append(m)
        out.append(whole)
    for o in cat + pose:
        bpy.data.objects.remove(o, do_unlink=True)
    forward = eye - head_mid
    forward.z = 0.0
    return out, eye, forward.normalized(), Vector((0.0, 0.0, 1.0))


def study(letters):
    """How far down must each seat go, and how far can it? See the header. Nothing is rendered."""
    import numpy as np
    from mathutils.bvhtree import BVHTree
    os.makedirs(OUT, exist_ok=True)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    coats, eye, k_fwd, k_up = kittens()
    k_left = k_up.cross(k_fwd)
    from_kitten = Matrix((k_fwd, k_left, k_up)).transposed().to_4x4().inverted()
    kit = coats[0]
    kit.calc_loop_triangles()
    kv = [from_kitten @ v.co for v in kit.vertices]                 # forward, left, up; the origin under the kitten
    ktri = [tuple(lt.vertices) for lt in kit.loop_triangles]
    top = max(v.z for v in kv)
    half = max(abs(v.y) for v in kv)
    print(f"[study] the kitten: {top:.3f} m from its origin to its ear tips ({top - SEAT_DROP:.3f} above the seat point), {2 * half:.3f} wide, {len(kv)} points", flush=True)
    HEAD = 0.45                                                     # above this in the kitten's own height it is head and ears
    STEPS = [round(0.02 * i, 2) for i in range(0, 31)]
    MARGIN = 0.04
    arrays = {"kitten_v": np.array([tuple(v) for v in kv], dtype=np.float32), "kitten_t": np.array(ktri, dtype=np.int32)}
    report = {"kitten": {"top above the seat point, m": round(top - SEAT_DROP, 3), "width, m": round(2 * half, 3)}}

    def section(V, T, axis, at):
        """Where the plane coordinate[axis] = at cuts the triangles: (n, 2, 3) segments."""
        d = V[:, axis] - at
        out = []
        for a, b, c in ((0, 1, 2), (1, 2, 0), (2, 0, 1)):
            da, db, dc = d[T[:, a]], d[T[:, b]], d[T[:, c]]
            lone = (da * db < 0) & (da * dc < 0)                   # corner a alone on its side of the plane
            if not lone.any():
                continue
            A, B, C = V[T[lone, a]], V[T[lone, b]], V[T[lone, c]]
            ta = (da[lone] / (da[lone] - db[lone]))[:, None]
            tc = (da[lone] / (da[lone] - dc[lone]))[:, None]
            out.append(np.stack((A + (B - A) * ta, A + (C - A) * tc), axis=1))
        return np.concatenate(out) if out else np.zeros((0, 2, 3), dtype=np.float32)

    for X in letters:
        obs, c = put(X)
        verts, tris, kind_of = [], [], []
        iv, it = [], []
        for o in obs:
            me = o.data
            me.calc_loop_triangles()
            inside_kit = o.name.endswith(" Interior")
            V_, T_ = (iv, it) if inside_kit else (verts, tris)
            at = len(V_)
            V_.extend(o.matrix_world @ v.co for v in me.vertices)
            T_.extend(tuple(at + i for i in lt.vertices) for lt in me.loop_triangles)
            if not inside_kit:
                kind_of.extend([2 if "Glass" in o.name else 1] * len(me.loop_triangles))
        walls = BVHTree.FromPolygons(verts, tris)
        Vn, Tn = np.array([tuple(v) for v in verts], dtype=np.float32), np.array(tris, dtype=np.int32)
        In, Jn = np.array([tuple(v) for v in iv], dtype=np.float32).reshape(-1, 3), np.array(it, dtype=np.int32).reshape(-1, 3)
        seats = c.get("seats", [])
        out = {}
        for n, st in enumerate(seats):
            f, u = Vector(st["forward"]).normalized(), Vector(st["up"]).normalized()
            to_seat = Matrix((f, u.cross(f), u)).transposed().to_4x4()
            rows = []
            for d in STEPS:
                m = Matrix.Translation(Vector(st["pos"]) - u * (SEAT_DROP + d)) @ to_seat
                e = m @ (from_kitten @ eye)
                head_out = body_out = 0
                head_far = body_far = 0.0
                for v in kv:
                    w = m @ v
                    dv = w - e
                    L = dv.length
                    if L < 1e-6:
                        continue
                    h = walls.ray_cast(e, dv / L, L)
                    if h[0] is not None and L - h[3] > 0.005:
                        if v.z > HEAD:
                            head_out += 1
                            head_far = max(head_far, L - h[3])
                        else:
                            body_out += 1
                            body_far = max(body_far, L - h[3])
                # what the eyes see straight ahead: the lowest and highest angle at which the first thing met is glass
                seen = []
                for deg in range(-40, 41, 2):
                    a = math.radians(deg)
                    ray = f * math.cos(a) + u * math.sin(a)
                    h = walls.ray_cast(e, ray, 30.0)
                    if h[0] is None or kind_of[h[2]] == 2:
                        seen.append(deg)
                clear = 0.0
                if head_out == 0:                                  # how much air is left round the head
                    clear = min(walls.find_nearest(m @ v)[3] for v in kv if v.z > HEAD)
                rows.append({"drop": d, "head out %": round(100.0 * head_out / len(kv), 2), "head through, cm": round(100.0 * head_far, 1), "head clear, cm": round(100.0 * clear, 1),
                             "body out %": round(100.0 * body_out / len(kv), 2), "body through, cm": round(100.0 * body_far, 1),
                             "sees ahead, deg": [min(seen), max(seen)] if seen else None})
            need = next((r["drop"] for r in rows if r["head out %"] == 0.0 and r["head clear, cm"] >= 100.0 * MARGIN), None)   # the least drop that clears the head, with MARGIN to spare
            room = max((r["drop"] for r in rows if r["body out %"] == 0.0), default=0.0)     # the most before the body meets the cabin's own floor or wall
            best = next(r for r in rows if r["drop"] == (need if need is not None and need <= room else room))
            best = dict(best, fits=bool(need is not None and need <= room))
            out[st["key"]] = {"pos": st["pos"], "forward": st["forward"], "up": st["up"], "needs, m": need, "room, m": room, "best": best, "at 0": rows[0], "steps": rows}
            print(f"[study] {X} {st['key']}: now {rows[0]['head out %']} % out by the head ({rows[0]['head through, cm']} cm through, {rows[0]['head clear, cm']} cm clear); clear with margin at a drop of {need}; "
                  f"the body stays inside down to {room}; best {best['drop']}: {'FITS' if best['fits'] else 'does not fit'}, {best['head out %']} % out, {best['head through, cm']} cm through, {best['head clear, cm']} cm clear; "
                  f"sees ahead {rows[0]['sees ahead, deg']} -> {best['sees ahead, deg']}", flush=True)
            # the sections for the drawing: along the body through this seat, and across it
            p0 = Vector(st["pos"])
            for tag, axis in (("side", 1), ("front", 0)):
                if abs(u.x) > 0.5 and tag == "front":
                    axis = 2                                       # a couch: its "across" is a level cut
                arrays[f"{X}_{st['key']}_{tag}_walls"] = section(Vn, Tn, axis, float(p0[axis]))
                arrays[f"{X}_{st['key']}_{tag}_kit"] = section(In, Jn, axis, float(p0[axis])) if len(Jn) else np.zeros((0, 2, 3), dtype=np.float32)
        report[X] = {"name": c["name"], "title": c.get("title", ""), "diameter": c["diameter"], "length": c["length"], "seats": out}
        for o in obs:
            bpy.data.objects.remove(o, do_unlink=True)
    with open(os.path.join(OUT, "seat_study.json"), "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
    np.savez_compressed(os.path.join(OUT, "seat_study.npz"), **arrays)
    print("[study] written", os.path.join(OUT, "seat_study.json"), flush=True)


def scene_file(path, letters):
    """--blend: see the header."""
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for c_ in list(bpy.data.collections):
        bpy.data.collections.remove(c_)
    sc = bpy.context.scene
    coats, eye, k_fwd, k_up = kittens()
    k_left = k_up.cross(k_fwd)
    from_kitten = Matrix((k_fwd, k_left, k_up)).transposed().to_4x4().inverted()
    y, last = 0.0, None
    names = {}
    for X in letters:
        obs, c = put(X)
        D = c["diameter"]
        if last is not None:
            y += 0.5 * last + 0.5 * D + 1.4
        last = D
        coll = bpy.data.collections.new(f"{c['name']}")
        sc.collection.children.link(coll)
        for o in obs:
            for u in list(o.users_collection):
                u.objects.unlink(o)
            coll.objects.link(o)
            o.matrix_world = Matrix.Translation((0.0, y, 0.0)) @ o.matrix_world
            o.name = f"{c['name']} {o.name.split(' ', 1)[1]}"
        cats = bpy.data.collections.new(f"{c['name']} kittens")
        coll.children.link(cats)
        for n, st in enumerate(c.get("seats", [])):
            f, u = Vector(st["forward"]).normalized(), Vector(st["up"]).normalized()
            to_seat = Matrix((f, u.cross(f), u)).transposed().to_4x4()
            k = bpy.data.objects.new(f"{c['name']} kitten {st['key']}", coats[n % len(coats)])
            cats.objects.link(k)
            k.matrix_world = Matrix.Translation(Vector((0.0, y, 0.0)) + Vector(st["pos"]) - u * SEAT_DROP) @ to_seat @ from_kitten
        names[X] = (c["name"], round(y, 2))
    # the glass a little darker than the pictures' (it must read as glass in the viewport), and see-through there
    g = glass()
    g.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.10, 0.14, 0.18, 1.0)
    g.node_tree.nodes["Principled BSDF"].inputs["Alpha"].default_value = 0.30
    g.diffuse_color = (0.06, 0.09, 0.12, 0.42)
    try:
        g.surface_render_method = "BLENDED"
    except Exception:
        pass
    world = bpy.data.worlds.new("cockpits")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.62, 0.72, 1.0)
    sc.world = world
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 3.0
    sun.rotation_euler = (math.radians(48), 0.0, math.radians(125))
    sc.collection.objects.link(sun)
    for screen in bpy.data.screens:
        for area in screen.areas:
            for space in area.spaces:
                if space.type != "VIEW_3D":
                    continue
                try:
                    space.shading.type = "SOLID"
                    space.shading.color_type = "TEXTURE"
                    space.shading.light = "STUDIO"
                    space.shading.show_backface_culling = False
                    space.overlay.show_floor = False
                    space.overlay.show_axis_x = space.overlay.show_axis_y = False
                    r3d = space.region_3d
                    r3d.view_perspective = "PERSP"
                    r3d.view_location = Vector((2.4, 0.0, 0.2))
                    r3d.view_rotation = (Vector((0.80, 0.55, 0.30))).to_track_quat("Z", "Y")
                    r3d.view_distance = 7.5
                except Exception as e:
                    print("[kittens] view not set:", e, flush=True)
    # Solid view shows a material's ACTIVE image node, and the last one made is the roughness map: every part came up
    # yellow. The colour map is made the active node.
    for m in bpy.data.materials:
        if not m.use_nodes or not m.node_tree:
            continue
        b = next((x for x in m.node_tree.nodes if x.type == "BSDF_PRINCIPLED"), None)
        if not b or not b.inputs["Base Color"].links:
            continue
        src = b.inputs["Base Color"].links[0].from_node
        while src.type != "TEX_IMAGE" and any(i.links for i in src.inputs):
            src = next(i.links[0].from_node for i in src.inputs if i.links)
        if src.type == "TEX_IMAGE":
            m.node_tree.nodes.active = src
    sc["cockpits"] = json.dumps(names)
    # the textures INTO the file: the staged ones are written over by the next export, under an open Blender
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(path))
    for im in list(bpy.data.images):                    # one by one: the kitten's import leaves images whose files do not exist
        if im.users == 0 or not im.filepath or not os.path.exists(bpy.path.abspath(im.filepath)):
            continue
        try:
            im.pack()
        except RuntimeError as e:
            print("[kittens] not packed:", im.name, e, flush=True)
    bpy.ops.wm.save_mainfile()
    print("[kittens] scene saved", path, names, flush=True)


def main():
    if "--blend" in argv:
        return scene_file(argv[argv.index("--blend") + 1], [a for a in argv if len(a) == 1] or list("ABCDEGFIJ"))
    if "--study" in argv:
        return study([a for a in argv if len(a) == 1] or list("ABCDEGFIJHMN"))
    os.makedirs(OUT, exist_ok=True)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 64
    sc.cycles.use_denoising = True
    sc.cycles.transparent_max_bounces = 16
    if "--gentle" in argv:
        sc.render.threads_mode = "FIXED"
        sc.render.threads = max(2, (os.cpu_count() or 8) // 2)
        try:
            import ctypes
            ctypes.windll.kernel32.SetPriorityClass(ctypes.windll.kernel32.GetCurrentProcess(), 0x4000)      # below normal
        except Exception as e:
            print("[kittens] priority not lowered:", e, flush=True)
        print(f"[kittens] gentle: {sc.render.threads} threads, below-normal priority", flush=True)
    lowered = json.load(open(argv[argv.index("--lowered") + 1], encoding="utf-8")) if "--lowered" in argv else {}
    sc.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("kittens")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.62, 0.72, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.2
    sc.world = world
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy, sun.data.angle = 3.2, math.radians(4)
    sc.collection.objects.link(sun)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.clip_start = 0.05
    sc.collection.objects.link(cam)
    sc.camera = cam
    gm = bpy.data.meshes.new("ground")
    gm.from_pydata([(-60, -60, 0), (60, -60, 0), (60, 60, 0), (-60, 60, 0)], [], [(0, 1, 2, 3)])
    ground = bpy.data.objects.new("ground", gm)
    g = bpy.data.materials.new("ground")
    g.use_nodes = True
    g.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.22, 0.23, 0.24, 1.0)
    g.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    gm.materials.append(g)
    sc.collection.objects.link(ground)

    def look(frm, at, lens):
        cam.location = frm
        cam.rotation_euler = (Vector(at) - Vector(frm)).to_track_quat("-Z", "Y").to_euler()
        cam.data.lens = lens

    def shot(name, res=(1600, 1000)):
        sc.render.resolution_x, sc.render.resolution_y = res
        sc.render.filepath = os.path.join(OUT, name)
        bpy.ops.render.render(write_still=True)

    coats, eye, k_fwd, k_up = kittens()
    k_left = k_up.cross(k_fwd)
    from_kitten = Matrix((k_fwd, k_left, k_up)).transposed().to_4x4().inverted()      # the kitten's own axes -> forward, left, up
    print(f"[kittens] the seated kitten: eyes at {tuple(round(v, 3) for v in eye)}, facing {tuple(round(v, 2) for v in k_fwd)}, {len(coats[0].polygons)} faces", flush=True)

    def seat_kitten(seat, base, n, drop=0.0):
        f, u = Vector(seat["forward"]).normalized(), Vector(seat["up"]).normalized()
        to_seat = Matrix((f, u.cross(f), u)).transposed().to_4x4()
        ob = bpy.data.objects.new(f"kitten {seat['key']}", coats[n % len(coats)])
        sc.collection.objects.link(ob)
        ob.matrix_world = Matrix.Translation(base + Vector(seat["pos"]) - u * (SEAT_DROP + drop)) @ to_seat @ from_kitten
        return ob

    if "--only-kitten" in argv:
        ground.location.z = -SEAT_DROP
        obs = [seat_kitten({"key": "check", "pos": (0, 0, 0), "forward": (1, 0, 0), "up": (0, 0, 1)}, Vector(), i) for i in range(1)]
        sun.rotation_euler = (math.radians(50), 0.0, math.radians(110))
        look(Vector((2.2, 1.2, 0.5)), Vector((0, 0, -0.1)), 60)
        shot("kitten_front.png", (900, 900))
        look(Vector((0.0, 2.6, 0.2)), Vector((0, 0, -0.1)), 60)
        shot("kitten_side.png", (900, 900))
        e = obs[0].matrix_world @ eye
        print(f"[kittens] eyes {e.z:+.3f} m above the seat point (the game: +0.125), {e.x:+.3f} ahead of it", flush=True)
        return

    letters = [a for a in argv if len(a) == 1] or list("ABCDEGFIJ")
    report = {}
    for X in letters:
        obs, c = put(X, opened="--open" in argv)
        D = c["diameter"]
        lift = 0.5 * D + 0.9
        for o in obs:
            o.matrix_world = Matrix.Translation((0, 0, lift)) @ o.matrix_world
        seats = c.get("seats", [])
        # DOES THE KITTEN FIT? From its eyes (inside the cabin by the seat's own rule) a straight line is drawn to every
        # point of the kitten; a point that lies beyond a wall, the roof or the glass on that line is outside the cockpit.
        from mathutils.bvhtree import BVHTree
        verts, tris = [], []
        for o in obs:
            if o.name.endswith(" Interior"):               # the kit: a kitten sits IN its seat
                continue
            me = o.data
            me.calc_loop_triangles()
            at = len(verts)
            verts.extend(o.matrix_world @ v.co for v in me.vertices)
            tris.extend(tuple(at + i for i in lt.vertices) for lt in me.loop_triangles)
        walls = BVHTree.FromPolygons(verts, tris)
        fits = {}
        for n, s in enumerate(seats):
            k = seat_kitten(s, Vector((0, 0, lift)), n, lowered.get(X, {}).get("seats", {}).get(s["key"], {}).get("best", {}).get("drop", 0.0))
            obs.append(k)
            eye_w = k.matrix_world @ eye
            out_n, worst = 0, 0.0
            for v in k.data.vertices:
                w = k.matrix_world @ v.co
                dv = w - eye_w
                L = dv.length
                if L < 1e-6:
                    continue
                h = walls.ray_cast(eye_w, dv / L, L)
                if h[0] is not None and L - h[3] > 0.005:
                    out_n += 1
                    worst = max(worst, L - h[3])
            fits[s["key"]] = {"outside %": round(100.0 * out_n / len(k.data.vertices), 1), "furthest through, cm": round(100.0 * worst, 1)}
        report[X] = fits
        print(f"[kittens] {X} fit: {fits}", flush=True)
        mid = sum((Vector(s["pos"]) for s in seats), Vector()) / max(1, len(seats)) + Vector((0, 0, lift + 0.1))
        front = max(s["pos"][0] for s in seats) if seats else c["length"]
        # from ahead and to the left, a little above: through the windscreen and the side glass onto the faces
        far = 1.6 + 2.2 * D + 0.55 * c["length"]
        way = Vector((0.80, 0.52, 0.30)).normalized()
        sun.rotation_euler = (math.radians(48), math.radians(0), math.radians(125))        # from ahead and the left, onto the faces
        aim = mid + Vector((0.10 * c["length"], 0.0, -0.05 * D))
        look(aim + way * far, aim, 50)
        shot(f"{X}.png")
        look(mid + Vector((0.10, 0.97, 0.20)).normalized() * (1.2 + 1.6 * D + 0.75 * c["length"]), Vector((0.5 * c["length"], 0.0, lift + 0.05 * D)), 50)
        shot(f"{X}_side.png")
        print(f"[kittens] {X} {c['name']}: {len(seats)} kittens", flush=True)
        for o in obs:
            bpy.data.objects.remove(o, do_unlink=True)
    with open(os.path.join(OUT, "fit.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, indent=1)


if __name__ == "__main__":          # cockpit_cage.py imports this file for kittens()
    main()
