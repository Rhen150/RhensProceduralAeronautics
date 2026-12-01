"""
Exports the jet engines and intakes to the mod. Run in a background Blender on the baked file:

    blender --background JetEngine_game_baked.blend --python export_jet_engine.py

(JetEngine_game_uv.blend does as well: only the meshes, their UVs and the rig are read.) Writes, under
src/ProcAeroParts.Ksa/:

    Meshes/ProcAeroParts_Jet_<kind>.glb     one mesh for each different piece, in its own frame, Z up
                                             (export_yup off: a Y-up file rolled every gear piece 90 degrees)
    Textures/ProcAeroParts_Jet_<sheet>_{albedo,normal,orm}.png    copied from blender/bake_jet/
    jets.json                                how each engine is put together and how it moves

KSA's mesh files hold no animation, no bones and no shape keys: its own engines are rigid meshes moved
by code. So every piece that moves is its own mesh here, and jets.json carries the rig as a tree for
the mod's code (JetParts.cs) to work each frame. A node is one object of the game engine, mesh or not:

    key      its name, unique within the engine ("nozzle petal 07")
    parent   the key of the node it rides on, or null for the engine itself
    pos      where it sits in its parent's frame, metres (x, y, z)
    rot      how it is turned in its parent's frame, a quaternion (x, y, z, w)
    mesh     the mesh it draws, or null (hinges, swivels, the ends struts aim at)
    sub      for a node that draws: its sub-part's key in the part file
    drive    {channel, control, a, b, c}: this node also turns about its own Y ("ry", radians) or slides
             along its parent's X ("tx", metres) by a + b u + c u u, where u is the named control, 0 to 1:
             "open" (the nozzle, for afterburner), "supersonic" (the large engine's ejector), "rocket"
             (the combined engine's shutters). pos and rot are given with that turn or slide at nothing.
    swivel   "yaw" (turns about its own Z) or "pitch" (about its own Y): the nozzle's gimbal
    aim      {target, slide, rest}: a strut. It stands on its own pos and points its +Y at the node
             `target`. A barrel only points. A rod (slide true) also rides on the target: it is moved
             along its length by how much longer than `rest` the strut is just then.

Everything is in the engine's frame: +X forward, +Z up, the casing's front face at x = 0, metres. A
large engine is modelled at half size under a scale of 2; here that scale is in the meshes and the
positions, and nothing in jets.json is scaled.
"""
import json
import math
import os
import re
import shutil
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import uv_jet_engine as U                      # which parts go on which sheet  # noqa: E402

MOD = os.path.normpath(os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa"))
BAKED = os.path.join(HERE, "bake_jet")
KINDS = {"turbojet": "Game turbojet: ", "turbofan": "Game turbofan: ", "combined": "Game combined: ", "bigjet": "Game large: ",
         "combined_small": "Game combined small: ", "combined_large": "Game combined large: ", "hybrid": "Game hybrid: ",
         "hybrid_small": "Game hybrid small: ", "hybrid_large": "Game hybrid large: ",
         "hybrid_huge": "Game hybrid huge: ", "combined_huge": "Game combined huge: ", "bigjet_huge": "Game large 3m: "}
SHEETS = {"turbojet": ("turbojet",), "turbofan": ("turbofan",), "combined": ("combined",), "bigjet": ("bigjet_outside", "bigjet_inside"),
          "combined_small": ("combined_small",), "combined_large": ("combined_large_outside", "combined_large_inside"), "hybrid": ("hybrid",),
          "hybrid_small": ("hybrid",), "hybrid_large": ("hybrid",), "hybrid_huge": ("hybrid",),
          "combined_huge": ("combined_huge_outside", "combined_huge_inside"), "bigjet_huge": ("bigjet_outside", "bigjet_inside")}      # the scaled hybrids wear the 1 m one's sheet (uv_jet_engine.SHARE)
# Every engine at every size (owner, 2026-11-25: "all engines and air intakes should be available at all
# sizes"): 0.5, 1, 2 and 3 m. The sizes a family did not have are made here, from the game meshes of the
# size it did: the same pieces, joints and connectors, every length times the factor. Nothing is built
# for them in Blender, nothing unwrapped and nothing baked: they wear their family's sheets. (The
# hybrid's sizes and the 3 m large turbojet were made the long way, as engines of their own in the
# scene, before this; --check-sized proves the two ways give the same engine.)
#   new kind: (the kind it is made from, the factor)
SIZED = {"turbojet_small": ("turbojet", 0.5), "turbojet_large": ("turbojet", 2.0), "turbojet_huge": ("turbojet", 3.0),
         "turbofan_small": ("turbofan", 0.5), "turbofan_large": ("turbofan", 2.0), "turbofan_huge": ("turbofan", 3.0),
         "bigjet_small": ("bigjet", 0.25), "bigjet_mid": ("bigjet", 0.5)}
for _kind, (_from, _) in SIZED.items():
    SHEETS[_kind] = SHEETS[_from]
INTAKES = ("pitot", "cone", "ramp", "chin")
INTAKE_SIZES = (0.5, 1.0, 2.0, 3.0)            # outlet diameters, m; the game mesh is the 1 m one


def slug(text):
    return "".join(w[:1].upper() + w[1:] for w in re.split(r"[^A-Za-z0-9]+", text) if w)


def rigid(m):
    """A matrix without its scale: where a thing is and how it is turned."""
    loc, rot, _ = m.decompose()
    return Matrix.Translation(loc) @ rot.to_matrix().to_4x4()


def coefficients(fcurve):
    """a, b, c of a driver written by build_jet_engine.py's drive(): 'a + b * x + c * x * x'."""
    nums = re.findall(r"[-+]?\d+\.\d+(?:e[-+]?\d+)?", fcurve.driver.expression)
    if len(nums) != 3:
        raise RuntimeError("a driver this script cannot read: " + fcurve.driver.expression)
    return [float(n) for n in nums]


def game_mesh(ob, name, scale):
    """A copy of a piece's mesh as the game takes it: its true size, triangles, the bake UVs as its only map, no materials."""
    me = ob.data.copy()
    me.name = name
    for uv in [u for u in me.uv_layers if u.name != "Bake"]:
        me.uv_layers.remove(uv)
    if "Bake" in me.uv_layers:
        me.uv_layers["Bake"].name = "UVMap"
    me.materials.clear()
    if abs(scale - 1.0) > 1e-9:
        me.transform(Matrix.Scale(scale, 4))
    return me


def export_glb(pairs, path):
    """pairs: (name, mesh). One object each, at the origin and unturned, into one file."""
    coll = bpy.data.collections.new("export")
    bpy.context.scene.collection.children.link(coll)
    bpy.ops.object.select_all(action="DESELECT")
    obs = []
    for name, me in pairs:
        ob = bpy.data.objects.new(name, me)
        coll.objects.link(ob)
        ob.hide_render = False
        obs.append(ob)
    for ob in obs:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = obs[0]
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=False, export_texcoords=True,
                              export_normals=True, export_tangents=True, export_materials="NONE", export_animations=False, export_apply=False)
    for ob in obs:
        bpy.data.objects.remove(ob, do_unlink=True)
    bpy.data.collections.remove(coll)


def engine(kind, prefix, factor=1.0, write=True):
    """factor: the engine is written this many times the size it stands at in the scene (SIZED)."""
    game = bpy.data.collections["Jet engine game"]
    obs = [o for o in game.objects if o.name.startswith(prefix)]
    key = {o.name: o.name.split(": ", 1)[1] for o in obs}
    core = bpy.data.objects[prefix + "core"]
    # every position is taken through this, and rigid() drops the scale: so places grow by the factor and turns do not
    base = Matrix.Scale(factor, 4) @ Matrix.Translation(core.matrix_world.translation).inverted()
    k = abs(core.matrix_world.to_scale()[0]) * factor      # 2 for the large engine

    def unconstrained(o):
        """Where an object stands before its constraints: a strut as built, not as aimed."""
        if o.constraints:
            return (o.parent.matrix_world @ o.matrix_parent_inverse @ o.matrix_basis) if o.parent else o.matrix_basis.copy()
        return o.matrix_world.copy()

    world = {o.name: rigid(base @ unconstrained(o)) for o in obs}
    meshes, nodes, connectors = {}, [], []
    for o in obs:
        name = key[o.name]
        if name.startswith("connector "):
            p = world[o.name].translation
            ckey = name[len("connector "):]
            if factor != 1.0 and ckey.startswith("stack "):          # "stack front 1W": the width in its name goes with the size
                ckey = re.sub(r"([\d.]+)W$", lambda mm: f"{float(mm.group(1)) * factor:g}W", ckey)
            connectors.append({"key": ckey, "pos": [round(c, 5) for c in p]})
            continue
        if name == "controls":
            continue
        local = (world[o.parent.name].inverted() @ world[o.name]) if o.parent else world[o.name]
        node = {"key": name, "parent": key[o.parent.name] if o.parent else None, "mesh": None}
        if o.animation_data and o.animation_data.drivers:
            d = o.animation_data.drivers[0]
            a, b, c = coefficients(d)
            control = re.search(r'\["(\w+)"\]', d.driver.variables[0].targets[0].data_path).group(1)
            if d.data_path == "rotation_euler" and d.array_index == 1:
                local = local @ Matrix.Rotation(-a, 4, "Y")            # frame 1 stands at u = 0, where the turn is a
                node["drive"] = {"channel": "ry", "control": control, "a": a, "b": b, "c": c}
            elif d.data_path == "location" and d.array_index == 0:
                up = (abs(o.parent.matrix_world.to_scale()[0]) if o.parent else 1.0) * factor     # a slide is in its parent's units
                local = Matrix.Translation((-a * up, 0.0, 0.0)) @ local
                node["drive"] = {"channel": "tx", "control": control, "a": a * up, "b": b * up, "c": c * up}
            else:
                raise RuntimeError(f"{o.name}: a driver on {d.data_path}[{d.array_index}], which the game code has no rule for")
        if o.type == "EMPTY" and name.endswith(" yaw"):
            node["swivel"] = "yaw"
        if o.type == "EMPTY" and name.endswith(" pitch"):
            node["swivel"] = "pitch"
        for c in o.constraints:
            target = world[c.target.name].translation
            node["aim"] = {"target": key[c.target.name], "slide": c.type == "STRETCH_TO",
                           "rest": round((target - world[o.name].translation).length, 6)}
        q = local.to_quaternion()
        node["pos"] = [round(c, 6) for c in local.translation]
        node["rot"] = [round(q.x, 7), round(q.y, 7), round(q.z, 7), round(q.w, 7)]
        if o.type == "MESH" and len(o.data.polygons):
            if o.data.name not in meshes:
                piece = re.sub(r" \d+$", "", name) if sum(1 for p in obs if p.type == "MESH" and p.data is o.data) > 1 else name
                mesh_id = f"ProcAeroParts_Jet_{kind}_{slug(piece)}"
                if mesh_id in {m["id"] for m in meshes.values()}:
                    mesh_id += f"_{len(meshes)}"
                sheet = SHEETS[kind][0] if len(SHEETS[kind]) == 1 else next(s for s in SHEETS[kind] if s.endswith("_inside" if U.inside(o.name) else "_outside"))
                me = game_mesh(o, mesh_id, abs(o.matrix_world.to_scale()[0]) * factor)
                lo = [min(v.co[i] for v in me.vertices) for i in range(3)]
                hi = [max(v.co[i] for v in me.vertices) for i in range(3)]
                meshes[o.data.name] = {"id": mesh_id, "sheet": sheet, "mesh": me, "triangles": sum(len(p.vertices) - 2 for p in me.polygons),
                                       "lo": [round(c, 4) for c in lo], "hi": [round(c, 4) for c in hi]}
            node["mesh"] = meshes[o.data.name]["id"]
            node["sub"] = slug(name) + "_1"             # its sub-part's key in the part file, which the game code finds it by
        nodes.append(node)
    # parents before children, so the game code can work down the list once
    order, placed = [], set()
    while len(order) < len(nodes):
        for n in nodes:
            if n["key"] not in placed and (n["parent"] is None or n["parent"] in placed):
                order.append(n)
                placed.add(n["key"])
    path = os.path.join(MOD, "Meshes", f"ProcAeroParts_Jet_{kind}.glb")
    if write:
        export_glb([(m["id"], m["mesh"]) for m in meshes.values()], path)
    xs = [world[o.name].translation.x for o in obs if key[o.name].startswith("connector stack")]
    return {"atlas": f"ProcAeroParts_Jet_{kind}", "scale": k, "sheets": list(SHEETS[kind]),
            "meshes": [{kk: v for kk, v in m.items() if kk != "mesh"} for m in meshes.values()],
            "connectors": connectors, "nodes": order, "length": round(max(xs) - min(xs), 4) if xs else 0.0,
            "triangles drawn": sum(next(m["triangles"] for m in meshes.values() if m["id"] == n["mesh"]) for n in order if n["mesh"])}


def check_sized():
    """
    The proof that an engine made by a factor is the engine made at that size in Blender: the 2 m large
    turbojet times 1.5 against the 3 m one, and the 1 m hybrid times 0.5, 2 and 3 against its three
    sizes. Every joint, connector, drive and mesh bound is compared. Returns what differs: nothing.
    """
    def same(a, b, tol, where, bad):
        if isinstance(a, dict) and isinstance(b, dict):
            for kk in sorted(set(a) | set(b)):
                if kk in ("id", "mesh", "atlas"):
                    continue
                if kk not in a or kk not in b:
                    bad.append(f"{where}.{kk}: in one only")
                else:
                    same(a[kk], b[kk], tol, f"{where}.{kk}", bad)
        elif isinstance(a, list) and isinstance(b, list):
            if len(a) != len(b):
                bad.append(f"{where}: {len(a)} against {len(b)}")
            for i, (x, y) in enumerate(zip(a, b)):
                same(x, y, tol, f"{where}[{i}]", bad)
        elif isinstance(a, (int, float)) and isinstance(b, (int, float)) and not isinstance(a, bool):
            if abs(a - b) > tol:
                bad.append(f"{where}: {a} against {b}")
        elif a != b:
            bad.append(f"{where}: {a!r} against {b!r}")

    out = {}
    for made, source, factor in (("bigjet_huge", "bigjet", 1.5), ("hybrid_small", "hybrid", 0.5), ("hybrid_large", "hybrid", 2.0), ("hybrid_huge", "hybrid", 3.0)):
        real = engine(made, KINDS[made], write=False)
        SHEETS["_check"] = SHEETS[made]
        sized = engine("_check", KINDS[source], factor, write=False)
        bad = []
        same(real, sized, 2e-4, made, bad)
        out[made] = bad[:12]
    return out


def intakes():
    """The four intakes, each at three sizes. One texture sheet serves all twelve; a size is the 1 m mesh scaled."""
    game = bpy.data.collections["Jet engine game"]
    pairs, out = [], []
    for kind in INTAKES:
        ob = game.objects[f"Game intake: {kind}"]
        made_at = 2.0 * 0.5                       # the game mesh's outlet diameter, m
        for size in INTAKE_SIZES:
            mesh_id = f"ProcAeroParts_Jet_Intake_{slug(kind)}_{str(size).replace('.', 'p')}m"
            me = game_mesh(ob, mesh_id, abs(ob.matrix_world.to_scale()[0]) * size / made_at)
            lo = [min(v.co[i] for v in me.vertices) for i in range(3)]
            hi = [max(v.co[i] for v in me.vertices) for i in range(3)]
            pairs.append((mesh_id, me))
            out.append({"id": mesh_id, "kind": kind, "outlet": size, "sheet": "intakes", "triangles": sum(len(p.vertices) - 2 for p in me.polygons),
                        "lo": [round(c, 4) for c in lo], "hi": [round(c, 4) for c in hi]})
    export_glb(pairs, os.path.join(MOD, "Meshes", "ProcAeroParts_Jet_intakes.glb"))
    # Each intake's back-end outline, where a duct takes over, at an outlet radius of 0.5: the points
    # the procedural duct (DuctBuilder) blends to. Worked out by the generator's own intake_outline, so
    # a hand-edited intake's outline is followed here as it is in Blender.
    src = open(os.path.join(HERE, "build_jet_engine.py"), encoding="utf-8").read().replace("RESULT = build()", "RESULT = None").replace('print("jet engine:", RESULT)', "")
    J = {"__name__": "jet"}
    exec(compile(src, "build_jet_engine.py", "exec"), J)
    outlines = {}
    for kind in INTAKES:
        shape = J["intake_outline"](kind, 0.5)
        pts = shape if isinstance(shape, list) else J["section"](*shape)
        outlines[kind] = [[round(y, 5), round(z, 5)] for y, z in pts]
    return {"atlas": "ProcAeroParts_Jet_intakes", "sheets": ["intakes"], "meshes": out, "outlines": outlines}


def main():
    bpy.context.scene.frame_set(1)
    os.makedirs(os.path.join(MOD, "Meshes"), exist_ok=True)
    os.makedirs(os.path.join(MOD, "Textures"), exist_ok=True)
    if "--check-sized" in sys.argv:
        return {"an engine made by a factor against the one made at that size, differences": check_sized()}
    out = {"engines": {kind: engine(kind, prefix) for kind, prefix in KINDS.items()}, "intakes": intakes()}
    for kind, (source, factor) in SIZED.items():
        out["engines"][kind] = engine(kind, KINDS[source], factor)
    copied, missing = 0, []
    for sheet in list(U.GROUPS):
        for what in ("albedo", "normal", "orm"):
            name = f"ProcAeroParts_Jet_{sheet}_{what}.png"
            if os.path.exists(os.path.join(BAKED, name)):
                shutil.copy2(os.path.join(BAKED, name), os.path.join(MOD, "Textures", name))
                copied += 1
            else:
                missing.append(name)
    # which layout the meshes just written carry, sheet by sheet, and which the textures were baked on
    game = bpy.data.collections["Jet engine game"]
    out["layouts"] = {}
    for sheet in U.GROUPS:
        stamp = os.path.join(BAKED, f"ProcAeroParts_Jet_{sheet}_layout.txt")
        out["layouts"][sheet] = {"meshes": U.layout_stamp(game, sheet), "textures": open(stamp, encoding="utf-8").read().strip() if os.path.exists(stamp) else None}
    with open(os.path.join(MOD, "jets.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1)
    return {"engines": {k: {"nodes": len(v["nodes"]), "meshes": len(v["meshes"]), "triangles drawn": v["triangles drawn"], "connectors": len(v["connectors"])}
                        for k, v in out["engines"].items()}, "intake meshes": len(out["intakes"]["meshes"]), "textures copied": copied, "textures missing": missing,
            "sheets whose textures were baked on another layout": [k for k, v in out["layouts"].items() if v["meshes"] != v["textures"]]}


if __name__ == "__main__":
    RESULT = main()
    print("export:", RESULT)
