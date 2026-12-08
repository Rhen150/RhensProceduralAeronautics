"""Refreshes the meshes of an open review file from blender/out/catalog.json, but only the ones the
owner has not edited, so hand edits survive a generator change.

A mesh counts as edited when its vertex count differs from what it was built with (recorded on the
mesh as "built_vertices"; older files fall back to: any modifier, or a vertex count no catalogue
version could give), or when it carries the custom property "owner_edited". Edited meshes are left
alone; the report lists them.

Inside Blender over the MCP:

    g = {"__name__": "update"}; exec(open(r"<repo>/tools/update_unedited.py").read(), g)
    g["update"](clear_custom_normals_on_edited=True)
"""
import json
import os

import bpy

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__))) if "__file__" in globals() else os.getcwd()


def _builder():
    ns = {"__name__": "builder"}
    p = os.path.join(REPO, "blender", "build_models.py")
    exec(compile(open(p, encoding="utf-8").read(), p, "exec"), ns)
    return ns


def update(clear_custom_normals_on_edited=False):
    with open(os.path.join(REPO, "blender", "out", "catalog.json"), encoding="utf-8") as f:
        catalog = json.load(f)
    pieces = {}
    for part in catalog["parts"]:
        for pc in part["pieces"]:
            pieces[f"{part['id']} (animated) / {pc['name']}"] = (part["id"], pc)
    b = _builder()
    pal = bpy.data.materials.get("ProcAeroParts_Palette")
    refreshed, kept = [], []
    for name, (pid, pc) in pieces.items():
        o = bpy.data.objects.get(name)
        if o is None or o.type != "MESH":
            continue
        me = o.data
        built = me.get("built_vertices")
        edited = bool(o.get("owner_edited")) or (built is not None and len(me.vertices) != built) \
            or (built is None and (len(o.modifiers) > 0))
        if edited:
            kept.append(name)
            if clear_custom_normals_on_edited and me.has_custom_normals:
                # Leftover custom normals override Rhen's smoothing (Smooth by Angle); the
                # geometry is untouched.
                with bpy.context.temp_override(object=o, active_object=o, selected_objects=[o], selected_editable_objects=[o]):
                    bpy.ops.mesh.customdata_custom_splitnormals_clear()
            continue
        new = b["piece_mesh"](pid, pc, pal)
        new["built_vertices"] = len(new.vertices)
        old = o.data
        old_name = old.name
        o.data = new
        if old.users == 0:
            bpy.data.meshes.remove(old)
            new.name = old_name
        refreshed.append(name)
    return {"refreshed": refreshed, "kept_owner_edits": kept}
