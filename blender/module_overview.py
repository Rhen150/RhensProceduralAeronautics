"""
Every module, put together and standing beside a finished cockpit of its diameter, from the EXPORTED
files (blender/out/modules and blender/out/cockpits: the meshes and maps the game is given).

    blender -b --factory-startup --python blender/module_overview.py -- <out dir> [--scheme stealth] [--rows 2m,3m,1m]
    python tools/module_overview_sheet.py <out dir> blender/Modules_overview_v1.png

What stands in the scene, nose toward +X, each row on its own wheels where it has them:

    2 m   cockpit D  |  frame K: crew half M over gear half Q  |  frame K: fuel half O over fuel half S
          and behind the row, a gap away, a frame K with the inline cockpit I over a fuel half S
    3 m   cockpit E  |  frame L: crew half N over gear half R  |  frame L: fuel half P over fuel half T
          and behind the row, a gap away, a frame L with the inline cockpit J over a fuel half T
    1 m   cockpit A  |  crew cabin H        and behind them, a gap away, the inline cockpit F

A half is put in its frame as module_specs.py says: HALF_X0 along the frame and nothing else.

Pictures: <row>_shut.png (doors shut, gear down), <row>_open.png (every door, hatch, canopy and
gear leaf at its own angle, gear down), <row>_under.png (from below and behind, open), and for the
rows with gear <row>_stowed.png (gear folded away, leaves shut, from below), lineup.png.

--scheme <name>: the outside sheets in that paint scheme, where blender/paint_schemes holds one
(tools/paint_cockpits.py writes them); a sheet with none keeps its own paint. The gear keeps the
mod's own gear sheet in every scheme.
"""
import bpy
import json
import math
import os
import sys

import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
# abspath: Blender given a relative render path with no file open writes to the drive's root (C:\blender\renders\...)
OUT = os.path.abspath(argv[0]) if argv and not argv[0].startswith("--") else os.path.join(HERE, "renders", "modules_overview")
SCHEME = argv[argv.index("--scheme") + 1] if "--scheme" in argv else None
# --blend <file>: no pictures; every row standing shut, side by side, a collection a row, saved as a .blend to look round in
BLEND = os.path.abspath(argv[argv.index("--blend") + 1]) if "--blend" in argv else None
STAGES = {"cockpits": os.path.join(HERE, "out", "cockpits"), "modules": os.path.join(HERE, "out", "modules")}
SCHEMES = os.path.join(HERE, "paint_schemes")
MOD_TEX = os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa", "Textures")
UNTURN = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, -1, 0, 0), (0, 0, 0, 1)))
RING, GAP = 0.14, 0.004
HALF_X0 = RING + GAP
DATA = {k: json.load(open(os.path.join(v, k + ".json"), encoding="utf-8")) for k, v in STAGES.items()}
_MATS, _MESH = {}, {}


def pbr(name, albedo, normal, orm, emissive=None):
    if name in _MATS:
        return _MATS[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]

    def tex(path, colour):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = bpy.data.images.load(os.path.abspath(path), check_existing=True)
        t.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
        return t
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
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(tex(normal, False).outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])
    if emissive:
        nt.links.new(tex(emissive, True).outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 2.0
    _MATS[name] = mat
    return mat


def glass():
    if "glass" not in _MATS:
        g = bpy.data.materials.new("glass")
        g.use_nodes = True
        b = g.node_tree.nodes["Principled BSDF"]
        b.inputs["Base Color"].default_value = (0.03, 0.05, 0.06, 1.0)
        b.inputs["Roughness"].default_value = 0.03
        b.inputs["Alpha"].default_value = 0.28
        _MATS["glass"] = g
    return _MATS["glass"]


def sheet_material(c, kind, sheet, maps):
    stage, idp = STAGES[kind], c["id"].rsplit("_", 1)[0]
    base = os.path.join(stage, "Textures", f"{idp}_{sheet}_")
    albedo = base + "albedo.png"
    tag = ""
    if SCHEME and sheet.endswith("outside"):
        # A scheme with no sheet of its own for this part is served by another sheet (tools/paint_cockpits.py, "very
        # close"): the report names it. Taking the part's own paint instead showed a Pelican-blue half in the Heron row.
        use = SCHEME
        rep = os.path.join(SCHEMES, "cockpits_report.json")
        if not os.path.exists(os.path.join(SCHEMES, f"{idp}_{sheet}_{use}_albedo.png")) and os.path.exists(rep):
            said = json.load(open(rep, encoding="utf-8")).get(f"{idp}_{sheet}"[len("ProcAeroParts_"):], {}).get(SCHEME, "")
            if said.startswith("served by '"):
                use = said.split("'")[1]
        other = os.path.join(SCHEMES, f"{idp}_{sheet}_{use}_albedo.png")
        if use != "as baked" and os.path.exists(other):
            albedo, tag = other, " " + use
    return pbr(f"{idp}_{sheet}{tag}", albedo, base + "normal.png", base + "orm.png", base + "emissive.png" if "emissive" in maps else None)


def meshes_of(c, kind):
    """A part's meshes, read from its file once: {mesh name: mesh}."""
    if c["id"] not in _MESH:
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=os.path.join(STAGES[kind], "Meshes", c["atlas"] + ".glb"))
        got = {}
        for o in [o for o in bpy.data.objects if o not in before]:
            if o.type == "MESH":
                me = o.data
                me.transform(UNTURN)
                got[me.name] = me
                me.use_fake_user = True
            bpy.data.objects.remove(o, do_unlink=True)
        _MESH[c["id"]] = got
    return _MESH[c["id"]]


def put(X, at, opened=False, folded=False, over=False):
    """One part in the scene. opened: its movers at their angles. folded: a gear half's gear folded away. -> its objects."""
    kind = "cockpits" if X in DATA["cockpits"] else "modules"
    c = DATA[kind][X]
    got = meshes_of(c, kind)
    base = Matrix.Translation(at) @ (Matrix.Rotation(math.pi, 4, "X") if over else Matrix.Identity(4))
    movers = {m["name"]: m for m in c.get("movers", [])}
    poses = None
    if c.get("gear"):
        poses = json.load(open(os.path.join(STAGES[kind], c["gear"]["poses"]), encoding="utf-8"))["pieces"]
    obs = []
    for p in c["pieces"]:
        ob = bpy.data.objects.new(f"{X} {p['piece']}", got[p["mesh"]])
        bpy.context.scene.collection.objects.link(ob)
        m = Matrix.Translation(p["pos"])
        h = movers.get(p.get("mover")) or (c["mover"] if p["moves"] and c.get("mover") else None)
        if opened and h:
            a, b = Vector(h["hinge_a"]), Vector(h["hinge_b"])
            m = m @ Matrix.Rotation(-math.radians(h["open_deg"]), 4, (b - a).normalized())
        if poses and p["piece"] in poses and folded:
            m = Matrix(np.array(poses[p["piece"]][-1]).reshape(4, 4).tolist()) @ m
        ob.matrix_world = base @ m
        if p["glass"]:
            mat = glass()
        elif p.get("material"):
            stem = p["material"].replace("_Material", "")
            mat = pbr(stem, os.path.join(MOD_TEX, stem + "_albedo.png"), os.path.join(MOD_TEX, stem + "_normal.png"), os.path.join(MOD_TEX, stem + "_orm.png"))
        else:
            mat = sheet_material(c, kind, p["sheet"], c["sheets"][p["sheet"]]["maps"])
        if not ob.data.materials:                          # a piece's mesh always wears the same material: set once
            ob.data.materials.append(mat)
        obs.append(ob)
    return obs


def bay(frame, upper, lower, at, **state):
    """A frame with a half in each bay (either may be None)."""
    obs = put(frame, at)
    for half in (upper, lower):
        if half:
            obs += put(half, Vector(at) + Vector((HALF_X0, 0.0, 0.0)), **state)
    return obs


ROWS = {
    # name: (the gear half whose ground the row stands on or None, the builder, the row's span along x, the body's diameter)
    # The part that stands "beside" a row stands behind it in line, a gap away: beside it, it hid the row from the camera.
    "2m": ("Q", lambda z, st: put("D", (5.0, 0.0, z), opened=st.get("opened", False)) + bay("K", "M", "Q", (2.5, 0.0, z), **st) + bay("K", "O", "S", (0.0, 0.0, z), **st)
           + bay("K", "I", "S", (-3.4, 0.0, z), **st), (-3.4, 8.5), 2.0),
    "3m": ("R", lambda z, st: put("E", (6.6, 0.0, z), opened=st.get("opened", False)) + bay("L", "N", "R", (3.3, 0.0, z), **st) + bay("L", "P", "T", (0.0, 0.0, z), **st)
           + bay("L", "J", "T", (-4.3, 0.0, z), **st), (-4.3, 11.8), 3.0),
    "1m": (None, lambda z, st: put("A", (2.4, 0.0, z), opened=st.get("opened", False)) + put("H", (0.0, 0.0, z), **{k: v for k, v in st.items() if k == "opened"})
           + put("F", (-3.9, 0.0, z), **{k: v for k, v in st.items() if k == "opened"}), (-3.9, 6.8), 1.0),
}


def main():
    os.makedirs(OUT, exist_ok=True)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 40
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
    cam.data.clip_start = 0.05
    sc.collection.objects.link(cam)
    sc.camera = cam
    gm = bpy.data.meshes.new("ground")
    gm.from_pydata([(-60, -60, 0), (60, -60, 0), (60, 60, 0), (-60, 60, 0)], [], [(0, 1, 2, 3)])
    ground = bpy.data.objects.new("ground", gm)
    g = bpy.data.materials.new("ground")
    g.use_nodes = True
    g.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.20, 0.21, 0.22, 1.0)
    g.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    gm.materials.append(g)
    sc.collection.objects.link(ground)

    def look(frm, at, lens):
        cam.location = frm
        cam.rotation_euler = (Vector(at) - Vector(frm)).to_track_quat("-Z", "Y").to_euler()
        cam.data.lens = lens

    def shot(name, res=(1500, 760)):
        sc.render.resolution_x, sc.render.resolution_y = res
        sc.render.filepath = os.path.join(OUT, name)
        bpy.ops.render.render(write_still=True)

    def clear(obs):
        for o in obs:
            bpy.data.objects.remove(o, do_unlink=True)

    have = lambda *xs: all((x in DATA["modules"] or x in DATA["cockpits"]) for x in xs)
    need = {"2m": "DKMQOSI", "3m": "ELNRPTJ", "1m": "AHF"}
    done = {}
    only = argv[argv.index("--rows") + 1].split(",") if "--rows" in argv else list(ROWS)
    if BLEND and "--parts" in argv:
        # --parts ABDK...: each part alone, in a line across, axis at z = 0, a collection a part (for close looks at a bake)
        for i, X in enumerate(argv[argv.index("--parts") + 1]):
            if not have(X):
                continue
            col = bpy.data.collections.new(X)
            sc.collection.children.link(col)
            for o in put(X, (0.0, 7.0 * i, 0.0)):
                sc.collection.objects.unlink(o)
                col.objects.link(o)
        bpy.ops.wm.save_as_mainfile(filepath=BLEND)
        print("[overview] saved", BLEND, flush=True)
        return
    if BLEND:
        aside = {"2m": 0.0, "3m": 6.5, "1m": -4.5}          # the rows' places across, so that none hides another
        for row, (gear, build, (xa, xb), D) in ROWS.items():
            if row not in only or not have(*need[row]):
                continue
            z = -DATA["modules"][gear]["gear"]["ground, z"] if gear else 0.5 * D + 0.35
            col = bpy.data.collections.new(f"{row} row" + (f" ({SCHEME})" if SCHEME else ""))
            sc.collection.children.link(col)
            for o in build(z, {}):
                o.matrix_world = Matrix.Translation((0.0, aside[row], 0.0)) @ o.matrix_world
                sc.collection.objects.unlink(o)
                col.objects.link(o)
        look(Vector((16.0, 22.0, 9.0)), Vector((3.0, 1.0, 1.0)), 40)
        for screen in bpy.data.screens:                     # open on the textures, not on grey solids
            for area in screen.areas:
                for space in area.spaces:
                    if space.type == "VIEW_3D":
                        space.shading.type = "MATERIAL"
        bpy.ops.wm.save_as_mainfile(filepath=BLEND)
        print("[overview] saved", BLEND, flush=True)
        return
    for row, (gear, build, (xa, xb), D) in ROWS.items():
        if row not in only:
            continue
        if not have(*need[row]):
            print(f"[overview] row {row}: not every part is exported yet ({[x for x in need[row] if not have(x)]} missing), left out", flush=True)
            continue
        z = -DATA["modules"][gear]["gear"]["ground, z"] if gear else 0.5 * D + 0.35
        mid = Vector((0.5 * (xa + xb), 0.0, z + 0.1 * D))
        far = 1.12 * (xb - xa) + 1.0 * D
        views = [("shut", {}, (0.55, 0.78, 0.22), False), ("open", {"opened": True}, (0.55, 0.78, 0.22), False), ("under", {"opened": True}, (-0.50, 0.62, -0.20), True)]
        if gear:
            views.append(("stowed", {"folded": True}, (-0.50, 0.62, -0.20), True))
        for name, st, way, below in views:
            obs = build(z, st)
            ground.hide_render = below
            look(mid + Vector(way).normalized() * far, mid, 46)
            shot(f"{row}_{name}.png")
            clear(obs)
        done[row] = z
    with open(os.path.join(OUT, "rows.json"), "w", encoding="utf-8") as f:
        json.dump({"rows": done, "scheme": SCHEME}, f)
    print("[overview] done:", sorted(done), flush=True)


main()
