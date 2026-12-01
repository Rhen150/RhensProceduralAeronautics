"""Exports the baked gear and pod game meshes for the KSA mod (docs/parts/19_ksa_mod.md).

For every gear in the catalogue (asm_<gear>) and its pod (pod_asm_<gear>): opens the bake file
(blender/bake/<part>.blend, made by bake_part.py), takes the game pieces ("<Piece>_low"), and writes

- src/ProcAeroParts.Ksa/Meshes/ProcAeroParts_<gear>.glb: every piece as its own mesh, named
  "ProcAeroParts_<gear>_<Piece>" (KSA binds meshes by glTF mesh name, one global namespace), with no
  node transform (KSA never walks the node graph: the geometry is the piece in its own frame; the mod
  poses the pieces), the bake atlas UV as TEXCOORD_0;
- src/ProcAeroParts.Ksa/Textures/<part>_{albedo,normal,orm}.png copied from blender/bake/;
- src/ProcAeroParts.Ksa/parts.json: per gear, its pieces (which atlas, rest position and rotation in
  the gear's frame) for ProcAeroPartsAssets.xml and the mod.

Axes: the generator's frame is X forward, Y left, Z up, in metres; KSA part assembly axes are the same
(Airships' gear reads +X as ahead and +Z as the leg). KSA takes the glb's vertex axes as the
piece's own axes, with no up-axis conversion: exported Y-up (2026-11-22, first look in the game),
every piece stood rolled a quarter turn about its own X. So the export writes the vertices as they
are (export_yup=False), although glTF calls for Y-up.

    blender -b --factory-startup --python tools/export_ksa.py
"""
import json
import os
import shutil
import sys

import bpy
import bmesh
from mathutils import Vector

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BAKE = os.path.join(HERE, "blender", "bake")
MOD = os.path.join(HERE, "src", "ProcAeroParts.Ksa")
os.makedirs(os.path.join(MOD, "Meshes"), exist_ok=True)
os.makedirs(os.path.join(MOD, "Textures"), exist_ok=True)
GEARS = ["nose", "nose_l", "twist", "trail", "bogie", "bogie6", "c5_main", "c5_nose"]


def pieces_of(part):
    path = os.path.join(BAKE, f"{part}.blend")
    if not os.path.exists(path):
        return []
    with bpy.data.libraries.load(path) as (src, dst):
        dst.objects = [n for n in src.objects if n.endswith("_low")]
    out = []
    for o in dst.objects:
        if o is None or o.type != "MESH":
            continue
        out.append(o)
    return out


def material(part):
    mat = bpy.data.materials.new(f"ProcAeroParts_{part}")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    def img(kind, data):
        p = os.path.join(BAKE, f"{part}_{kind}.png")
        im = bpy.data.images.load(p)
        if data:
            im.colorspace_settings.name = "Non-Color"
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = im
        return t
    a = img("albedo", False)
    nt.links.new(a.outputs["Color"], bsdf.inputs["Base Color"])
    orm = img("orm", True)
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(orm.outputs["Color"], sep.inputs["Color"])
    nt.links.new(sep.outputs["Green"], bsdf.inputs["Roughness"])
    nt.links.new(sep.outputs["Blue"], bsdf.inputs["Metallic"])
    n = img("normal", True)
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(n.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def fairing(gear, col):
    """The owner's hand-made fairing for this gear, in place of the generated pod (owner, 2026-11-22:
    "see if you can get them into the game"). From blender/bake/shell_asm_<gear>.blend (the baked
    targets of tools/shell_bake.py --frames, in the review scene's world) and
    blender/out/fairing_doors.json (the gear root's place in that scene, each door's hinge line and
    opening angle, written from the open Blender file).

    The pieces keep the pod's names, which is what the mod poses by: "PodShell" for everything fixed,
    "PodDoor<i>" for door i (outside, inside, hinges and slot covers joined). A fairing baked into
    two sheets (--split) has two meshes a piece, the second "<piece>_in" on the inside sheet; the mod
    poses "PodDoor0_in" with "PodDoor0". Geometry is moved into the gear's own frame. Returns the
    entries and the door leaves for pods.json, or None if this gear has no baked fairing."""
    import numpy as np
    from mathutils import Matrix
    gid = f"asm_{gear}"
    path = os.path.join(BAKE, f"shell_{gid}.blend")
    doors_path = os.path.join(HERE, "blender", "out", "fairing_doors.json")
    if not (os.path.exists(path) and os.path.exists(doors_path)):
        return None
    info = json.load(open(doors_path, encoding="utf-8")).get(gid)
    if info is None:
        return None
    to_gear = Matrix(info["root"]).inverted()
    split = os.path.exists(os.path.join(BAKE, f"shell_{gid}_outside_color.png"))
    letters = [d["door"] for d in info["doors"]]
    with bpy.data.libraries.load(path) as (src, dst):
        dst.objects = [n for n in src.objects if n.startswith(gid + " bake: ")]
    groups = {}
    for o in dst.objects:
        if o is None or o.type != "MESH":
            continue
        rest = o.name[len(gid) + 7:]
        piece = "PodShell" if rest.startswith("fixed") else f"PodDoor{letters.index(rest.split(' ')[1].split('.')[0])}"
        inside = split and "(outside)" not in o.name
        atlas = f"shell_{gid}" + (("_inside" if inside else "_outside") if split else "")
        groups.setdefault((piece + ("_in" if inside else ""), atlas), []).append(o)
    entries = []
    for (piece, atlas), objs in sorted(groups.items()):
        bm = bmesh.new()
        for o in objs:
            me = o.data
            uv = me.uv_layers
            for u in [u for u in uv if u.name != "Bake"]:
                uv.remove(u)
            n0 = len(bm.verts)
            bm.from_mesh(me)
            bm.verts.ensure_lookup_table()
            M = to_gear @ o.matrix_world
            for v in bm.verts[n0:]:
                v.co = M @ v.co
        me = bpy.data.meshes.new(f"ProcAeroParts_{gear}_Pod_{piece}")
        bm.to_mesh(me)
        bm.free()
        if "Bake" in me.uv_layers:
            me.uv_layers["Bake"].name = "UVMap"
        for pl in me.polygons:
            pl.use_smooth = True
        co = np.empty(len(me.vertices) * 3, dtype=np.float32)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        ob = bpy.data.objects.new(me.name, me)
        col.objects.link(ob)
        entries.append({"id": me.name, "piece": piece, "pod": True, "atlas": atlas, "rest_p": [0.0, 0.0, 0.0], "rest_q": [1.0, 0.0, 0.0, 0.0],
                        "verts": len(me.vertices), "bounds": [co.min(axis=0).tolist(), co.max(axis=0).tolist()]})
        # the three maps the game's material takes, from the bake's five
        tag = atlas[len(f"shell_{gid}"):].lstrip("_")
        pre = os.path.join(BAKE, f"shell_{gid}_" + (tag + "_" if tag else ""))
        dst_ = os.path.join(MOD, "Textures", f"ProcAeroParts_{atlas}_")
        if not os.path.exists(dst_ + "orm.png") or os.path.getmtime(dst_ + "orm.png") < os.path.getmtime(pre + "rough.png"):
            shutil.copy2(pre + "color.png", dst_ + "albedo.png")
            shutil.copy2(pre + "normal.png", dst_ + "normal.png")
            ch = []
            for k in ("ao", "rough", "metal"):
                im = bpy.data.images.load(pre + k + ".png")
                im.colorspace_settings.name = "Non-Color"
                px = np.empty(im.size[0] * im.size[1] * 4, dtype=np.float32)
                im.pixels.foreach_get(px)
                ch.append(px.reshape(-1, 4)[:, 0].copy())
                size = tuple(im.size)
            orm = bpy.data.images.new("orm", size[0], size[1], alpha=False)
            orm.colorspace_settings.name = "Non-Color"
            out = np.ones((size[0] * size[1], 4), dtype=np.float32)
            out[:, 0], out[:, 1], out[:, 2] = ch            # R occlusion, G roughness, B metal (KSA's AoRoughMetal)
            orm.pixels.foreach_set(out.ravel())
            orm.filepath_raw = dst_ + "orm.png"
            orm.file_format = "PNG"
            orm.save()
    leaves = []
    R = to_gear.to_3x3()
    for i, d in enumerate(info["doors"]):
        a = to_gear @ Vector(d["origin"])
        ax = (R @ Vector(d["axis"])).normalized()
        leaves.append({"name": f"PodDoor{i}", "a": list(a), "b": list(a + ax), "open_deg": abs(d["angle_deg"]), "sign": 1 if d["angle_deg"] >= 0 else -1})
    return entries, leaves


manifest = {}
pods_out = {}
for gear in GEARS:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    col = bpy.data.collections.new("export")
    bpy.context.scene.collection.children.link(col)
    entries = []
    fair = fairing(gear, col)
    if fair is not None:
        entries += fair[0]
        pods_out[f"asm_{gear}"] = fair[1]
    for part in (f"asm_{gear}",) if fair is not None else (f"asm_{gear}", f"pod_asm_{gear}"):
        objs = pieces_of(part)
        if not objs:
            print(f"skip {part}: no bake file")
            continue
        mat = material(part)
        for o in objs:
            piece = o.name[:-len("_low")]
            rest_p = list(o.location)
            o.rotation_mode = "QUATERNION"
            rest_q = list(o.rotation_quaternion)
            me = o.data.copy()
            # The bake atlas as the only UV map.
            uvs = me.uv_layers
            for uv in [u for u in uvs if u.name != "Bake"]:
                uvs.remove(uv)
            if "Bake" in uvs:
                uvs["Bake"].name = "UVMap"
            me.materials.clear()
            me.materials.append(mat)
            name = f"ProcAeroParts_{gear}_{'Pod_' if part.startswith('pod_') else ''}{piece}"
            me.name = name
            ob = bpy.data.objects.new(name, me)
            col.objects.link(ob)
            entries.append({"id": name, "piece": piece, "pod": part.startswith("pod_"), "atlas": part,
                            "rest_p": rest_p, "rest_q": rest_q, "verts": len(me.vertices)})
        for kind in ("albedo", "normal", "orm"):
            src = os.path.join(BAKE, f"{part}_{kind}.png")
            if os.path.exists(src):
                shutil.copy2(src, os.path.join(MOD, "Textures", f"ProcAeroParts_{part}_{kind}.png"))
    if not entries:
        continue
    for o in col.objects:
        o.select_set(True)
    out = os.path.join(MOD, "Meshes", f"ProcAeroParts_{gear}.glb")
    bpy.ops.export_scene.gltf(filepath=out, export_format="GLB", use_selection=True, export_yup=False,
                              export_texcoords=True, export_normals=True, export_tangents=True,
                              export_materials="NONE", export_animations=False)
    manifest[gear] = entries
    print(f"{gear}: {len(entries)} pieces -> {out}")

# The door leaves the mod reads: the fairings' where a gear has one, the generated pods' otherwise.
pods = json.load(open(os.path.join(HERE, "blender", "out", "pods.json"), encoding="utf-8"))
pods.update(pods_out)
with open(os.path.join(MOD, "pods.json"), "w", encoding="utf-8") as f:
    json.dump(pods, f, indent=1)
with open(os.path.join(MOD, "parts.json"), "w", encoding="utf-8") as f:
    json.dump(manifest, f, indent=1)
print("wrote", os.path.join(MOD, "parts.json"))
