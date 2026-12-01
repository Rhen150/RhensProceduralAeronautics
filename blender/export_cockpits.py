"""
Exports the baked cockpits as the game takes them. Run in a background Blender on the baked file:

    blender -b Cockpits_game_baked.blend --python export_cockpits.py -- [--install]

Writes to blender/out/cockpits/ (a staging folder: nothing in the mod changes), and with --install
copies the meshes and textures into src/ProcAeroParts.Ksa/ as well:

    Meshes/ProcAeroParts_Cockpit_<X>.glb             one mesh for each piece, in the cockpit's frame, Z up
    Meshes/ProcAeroParts_Cockpit_<X>_Collision.glb   the collider hull, "_ColMesh_ProcAeroParts_Cockpit_<X>_1"
    Textures/ProcAeroParts_Cockpit_<X>_<sheet>_{albedo,normal,orm,emissive}.png
    cockpits.json                                    everything tools/gen_cockpit_xml.py needs

What KSA needs of a mesh file, as the rest of the mod found out the hard way (docs/parts/19_ksa_mod.md)
and as its code says (decompiled 2026-11-26, KSA 2026.11): a mesh is found by its glTF MESH name, not
its node's; vertices are taken as they stand (export_yup off, or every piece lies on its side); no
animation, bones or shape keys, so a piece that moves is its own mesh. The canopy or hatch is written
about its hinge: its mesh's origin is the hinge's first point, so code turns the sub-part about its
own origin and nothing else has to be known.

Frame: +X forward, +Z up, +Y left, metres; the joining face is the circle at x = 0.
"""
import json
import math
import os
import shutil
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bake_cockpits as B                               # the layout stamp  # noqa: E402
import cockpit_specs as S                               # noqa: E402

import cockpit_set as CS                                # noqa: E402

STAGE = os.path.join(HERE, *CS.STAGE)
MOD = os.path.normpath(os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa"))
BAKED = os.path.join(HERE, CS.BAKE_DIR)


def slug(piece):
    return piece.replace("_in", "In")


def export_glb(pairs, path):
    """pairs: (name, mesh). One object each, at the origin and unturned, into one file. The mesh's name is what KSA reads."""
    coll = bpy.data.collections.new("export")
    bpy.context.scene.collection.children.link(coll)
    bpy.ops.object.select_all(action="DESELECT")
    obs = []
    for name, me in pairs:
        me.name = name
        ob = bpy.data.objects.new(name, me)
        coll.objects.link(ob)
        obs.append(ob)
    for ob in obs:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = obs[0]
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=False, export_texcoords=True,
                              export_normals=True, export_tangents=False, export_materials="NONE", export_animations=False, export_apply=False)
    for ob in obs:
        me = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.meshes.remove(me)
    bpy.data.collections.remove(coll)


def game_mesh(ob, offset):
    """A copy of a piece's mesh as the game takes it: triangles, the bake UVs as its only map, no materials, moved by -offset."""
    me = ob.data.copy()
    for uv in [u for u in me.uv_layers if u.name != "Bake"]:
        me.uv_layers.remove(uv)
    me.uv_layers["Bake"].name = "UVMap"
    me.materials.clear()
    # Triangles only, and none without area. The builder's tidy-up can leave a quad or a sliver among
    # thousands of triangles; the exporter then cuts the one and drops the other by rules of its own,
    # and the file no longer holds what cockpits.json says (tools/check_cockpits.py found a handful).
    # A quad is cut here the way Blender cuts it for the bake, so the baked shading still fits.
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3], quad_method="FIXED", ngon_method="EAR_CLIP")
    def sliver(f):
        longest = max(e.calc_length() for e in f.edges)
        return longest < 1e-6 or f.calc_area() / longest < 1e-4      # under a tenth of a millimetre across: the exporter drops some of these
    thin = [f for f in bm.faces if sliver(f)]
    if thin:
        bmesh.ops.delete(bm, geom=thin, context="FACES_ONLY")
    bm.to_mesh(me)
    bm.free()
    if offset.length > 0:
        me.transform(Matrix.Translation(-offset))
    return me


def shell_mass(obs):
    """
    Where the weight sits and how it is spread, taking the structure as a skin of even thickness:
    centre (x, y, z) and the moments about it per kilogram (m2), from the outside pieces' triangles.
    """
    cs, ws = [], []
    for ob in obs:
        me = ob.data
        me.calc_loop_triangles()
        v = np.array([p.co[:] for p in me.vertices])
        for t in me.loop_triangles:
            cs.append(v[list(t.vertices)].mean(axis=0))
            ws.append(t.area)
    c, w = np.array(cs), np.array(ws)
    com = (c * w[:, None]).sum(0) / w.sum()
    d = c - com
    ixx = float((w * (d[:, 1] ** 2 + d[:, 2] ** 2)).sum() / w.sum())
    iyy = float((w * (d[:, 0] ** 2 + d[:, 2] ** 2)).sum() / w.sum())
    izz = float((w * (d[:, 0] ** 2 + d[:, 1] ** 2)).sum() / w.sum())
    return [round(float(x), 4) for x in com], [round(ixx, 4), round(iyy, 4), round(izz, 4)], float(w.sum())


def cockpit(X):
    spec = S.SPECS[X]()
    root = bpy.data.objects[f"Cockpit {X}"]
    inv = root.matrix_world.inverted()
    game = sorted([o for o in bpy.data.objects if o.type == "MESH" and o.get("cockpit") == X and o.get("lod") == "game"], key=lambda o: o.name)
    if not game or not all(o.get("baked") for o in game):
        return None
    hinge = bpy.data.objects.get(f"Cockpit {X} hinge")
    ha = Vector(hinge.location) if hinge else Vector()
    hb = Vector(hinge["hinge_b"]) if hinge else Vector()
    mover = spec.get("mover", {}).get("name")
    # a part's own movers (a gear half's leaves): a hinge each, named for its piece; the longest name that fits a piece is its mover
    own = {h["mover"]: h for h in bpy.data.objects if h.name.startswith(f"Cockpit {X} hinge ") and h.get("mover")}
    pairs, pieces = [], []
    for ob in game:
        piece = ob.name.split(": ", 1)[1]
        mine = max((m for m in own if piece.startswith(m)), key=len, default=None)
        moves = (bool(mover) and piece.startswith(mover)) or mine is not None
        off = Vector(own[mine].location) if mine else (ha if moves else Vector())
        me = game_mesh(ob, off)
        mesh_id = f"{CS.IDP}_{X}_{slug(piece)}"
        lo = [min(v.co[i] for v in me.vertices) for i in range(3)]
        hi = [max(v.co[i] for v in me.vertices) for i in range(3)]
        pieces.append({"piece": slug(piece), "mesh": mesh_id, "sheet": None if ob.get("external") else ob["sheet"], "glass": piece.endswith("Glass"), "moves": moves,
                       "pos": [round(c, 5) for c in off], "triangles": len(me.polygons), "px_per_m": ob["px_per_m"],
                       "lo": [round(c, 4) for c in lo], "hi": [round(c, 4) for c in hi]})
        if mine:
            pieces[-1]["mover"] = mine
        if ob.get("external"):                              # a piece on a material the mod has already: nothing of it is baked or copied
            pieces[-1]["material"] = ob["external"]
        pairs.append((mesh_id, me))
    os.makedirs(os.path.join(STAGE, "Meshes"), exist_ok=True)
    os.makedirs(os.path.join(STAGE, "Textures"), exist_ok=True)
    path = os.path.join(STAGE, "Meshes", f"{CS.IDP}_{X}.glb")
    export_glb(pairs, path)
    # What the file holds is what counts: the exporter leaves out a few triangles too thin for it
    # (a handful in thousands, by a rule of its own), so the counts are read back from the file.
    import struct
    raw = open(path, "rb").read()
    js = json.loads(raw[20:20 + struct.unpack_from("<I", raw, 12)[0]])
    in_file = {m["name"]: sum(js["accessors"][pr["indices"]]["count"] // 3 for pr in m["primitives"]) for m in js["meshes"]}
    for p in pieces:
        if p["mesh"] not in in_file:
            raise RuntimeError(f"{p['mesh']} did not reach the file")
        p["triangles"] = in_file[p["mesh"]]
    col = bpy.data.objects[f"Cockpit {X} collider"]
    cm = col.data.copy()
    bm = bmesh.new()
    bm.from_mesh(cm)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(cm)
    bm.free()
    col_id = f"_ColMesh_{CS.IDP}_{X}_1"
    col_verts = len(cm.vertices)
    export_glb([(col_id, cm)], os.path.join(STAGE, "Meshes", f"{CS.IDP}_{X}_Collision.glb"))

    sheets, missing, stale = {}, [], []
    for sheet in sorted({p["sheet"] for p in pieces if p["sheet"]}):
        obs = [o for o in game if o["sheet"] == sheet]
        stamp_file = os.path.join(BAKED, f"{sheet}_layout.txt")
        if not os.path.exists(stamp_file) or open(stamp_file, encoding="utf-8").read().strip() != B.stamp(obs):
            stale.append(sheet)
        maps = []
        for what in ("albedo", "normal", "orm", "emissive"):
            name = f"{CS.IDP}_{sheet}_{what}.png"
            if os.path.exists(os.path.join(BAKED, name)):
                shutil.copy2(os.path.join(BAKED, name), os.path.join(STAGE, "Textures", name))
                maps.append(what)
            elif what != "emissive":
                missing.append(name)
        sheets[sheet] = {"size": int(obs[0]["sheet_res"]), "maps": maps}
    if stale:
        raise RuntimeError(f"cockpit {X}: sheets {stale} were baked on another layout than these meshes carry: rebake before exporting")

    seats = []
    for e in sorted([o for o in bpy.data.objects if o.name.startswith(f"Cockpit {X} seat")], key=lambda o: o.name):
        turn = e.rotation_euler.to_matrix()              # the seat's own +X is the way the kitten faces, its +Z the kitten's up
        fwd, up = turn @ Vector((1.0, 0.0, 0.0)), turn @ Vector((0.0, 0.0, 1.0))
        seats.append({"key": f"Seat{len(seats) + 1}", "role": e["role"], "pos": [round(c, 4) for c in e.location],
                      "forward": [round(c, 5) + 0.0 for c in fwd], "up": [round(c, 5) + 0.0 for c in up]})
    lights = [{"pos": [round(c, 4) for c in e.location], "range": e["range"], "intensity": e["intensity"]}
              for e in sorted([o for o in bpy.data.objects if o.name.startswith(f"Cockpit {X} light")], key=lambda o: o.name)]
    # (a design file built before the modules has one connector, with a diameter and nothing else: the back face's)
    joins = [{"key": e.get("key", "_stack_back"), "pos": [round(c, 4) for c in e.location], "rot": [round(float(c), 5) for c in e.get("rot", (0.0, 0.0, math.pi))], "diameter": float(e["diameter"]),
              "fluid": bool(e.get("fluid", False))}
             for e in sorted([o for o in bpy.data.objects if o.name.startswith(f"Cockpit {X} connector")], key=lambda o: o.name)]
    outside = [o for o in game if o["sheet"].endswith("outside") and not o.name.endswith("Glass")]
    com, inertia, area = shell_mass(outside)
    lo = [min(p["lo"][i] + p["pos"][i] for p in pieces) for i in range(3)]
    hi = [max(p["hi"][i] + p["pos"][i] for p in pieces) for i in range(3)]
    crew = len(seats)
    mass = round(spec.get("mass", 260.0 * crew + 55.0 * area + spec.get("mass_add", 0.0)), -1)      # a seat, its kitten's share of systems, and 55 kg a square metre of structure
    more = spec["export_extra"](spec, STAGE, CS.JSON) if "export_extra" in spec else {}
    more["movers"] = [{"name": m, "hinge_a": [round(c, 4) for c in h.location], "hinge_b": [round(c, 4) for c in h["hinge_b"]], "open_deg": h["open_deg"],
                       "pieces": [p["piece"] for p in pieces if p.get("mover") == m]} for m, h in sorted(own.items())]
    return {
        **more,
        "id": f"{CS.IDP}_{X}", "letter": X, "name": spec["id"], "title": spec["title"], "diameter": spec["D"], "length": round(hi[0], 3),
        "lo": [round(c, 3) for c in lo], "hi": [round(c, 3) for c in hi], "crew": crew,
        "pilots": sum(1 for s in seats if s["role"] == "pilot"), "operators": sum(1 for s in seats if s["role"] == "operator"),
        "atlas": f"{CS.IDP}_{X}", "collision": {"atlas": f"{CS.IDP}_{X}_Collision", "mesh": col_id, "points": col_verts},
        "sheets": sheets, "pieces": pieces, "seats": seats, "lights": lights,
        "mover": ({"name": mover, "hinge_a": [round(c, 4) for c in ha], "hinge_b": [round(c, 4) for c in hb], "open_deg": hinge["open_deg"],
                   "pieces": [p["piece"] for p in pieces if p["moves"]]} if hinge else None),
        "connector": joins[0], "connectors": joins,
        "wants": {"pilot": spec.get("wants_pilot", True), "mover": bool(spec.get("mover")) or spec.get("wants_mover", True), "faces_out": "solid" not in spec},
        "editor_tag": spec.get("tag", "Capsules"), "display": spec.get("display"), "blurb": spec.get("blurb"), "tank": spec.get("tank"),
        "mass_kg": mass, "centre_of_mass": com, "inertia_per_kg": inertia, "skin_area_m2": round(area, 2),
        "cabin": {"x0": spec["cabin"][0], "x1": spec["cabin"][1], "floor": spec["floor"]} if spec.get("cabin") and not spec.get("bay") else None,
        "triangles": sum(p["triangles"] for p in pieces), "textures missing": missing,
    }


def main(args):
    bpy.context.scene.frame_set(1)
    out = {}
    for X in CS.LETTERS:
        c = cockpit(X)
        if c:
            out[X] = c
    with open(os.path.join(STAGE, CS.JSON), "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1)
    if CS.ONE:                                              # a module is exported alone: the set's file is every module's, put together
        every = {}
        for name in sorted(os.listdir(STAGE)):
            if name.startswith("module_") and name.endswith(".json"):
                every.update(json.load(open(os.path.join(STAGE, name), encoding="utf-8")))
        with open(os.path.join(STAGE, CS.MERGED), "w", encoding="utf-8") as f:
            json.dump({k: every[k] for k in CS.MODULES if k in every}, f, indent=1)
    if "--install" in args and not CS.SET:
        for sub in ("Meshes", "Textures"):
            os.makedirs(os.path.join(MOD, sub), exist_ok=True)
            for name in os.listdir(os.path.join(STAGE, sub)):
                shutil.copy2(os.path.join(STAGE, sub, name), os.path.join(MOD, sub, name))
        shutil.copy2(os.path.join(STAGE, "cockpits.json"), os.path.join(MOD, "cockpits.json"))
    return {X: {"pieces": len(c["pieces"]), "triangles": c["triangles"], "sheets": {k: v["size"] for k, v in c["sheets"].items()}, "crew": c["crew"],
                "mass": c["mass_kg"], "collider points": c["collision"]["points"], "missing": c["textures missing"]} for X, c in out.items()}


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    RESULT = main(argv)
    print("export:", json.dumps(RESULT))
