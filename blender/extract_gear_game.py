"""
The mod's own game-level twist gear, written out as plain numbers, for the gear halves
(blender/module_gear.py; docs/parts/23_modules.md).

    blender -b --factory-startup --python blender/extract_gear_game.py

Reads src/ProcAeroParts.Ksa/Meshes/ProcAeroParts_twist.glb (reads only: nothing under src/ is
written) and writes blender/out/asm_twist_game.npz:

    names        the gear's 22 pieces, in asm_twist_poses.npz's order
    verts_<i>    piece i's points in its own frame, +Z up (the file's are +Y up; turned here)
    tris_<i>     its triangles
    uv_<i>       its texture coordinates, a pair for each corner of each triangle: the mod's baked
                 gear sheet (ProcAeroParts_asm_twist_albedo / _normal / _orm), V as Blender has it

Each piece's own frame is the same one extract_gear_poses.py wrote the review file's pieces in
(checked piece by piece, box against box, 2026-11-27), so asm_twist_poses.npz's poses place these
meshes too. The pod's shell and doors in the same file are not taken.
"""
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa", "Meshes", "ProcAeroParts_twist.glb")
POSES = os.path.join(HERE, "out", "asm_twist_poses.npz")
OUT = os.path.join(HERE, "out", "asm_twist_game.npz")
UNTURN = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, -1, 0, 0), (0, 0, 0, 1)))

for o in list(bpy.data.objects):
    bpy.data.objects.remove(o, do_unlink=True)
names = [str(n) for n in np.load(POSES)["names"]]
ref = np.load(POSES)
bpy.ops.import_scene.gltf(filepath=SRC)
got = {o.data.name.replace("ProcAeroParts_twist_", ""): o for o in bpy.data.objects if o.type == "MESH"}
out = {"names": np.array(names)}
total = 0
for i, n in enumerate(names):
    me = got[n].data.copy()
    me.transform(UNTURN)
    me.calc_loop_triangles()
    v = np.array([p.co[:] for p in me.vertices], dtype=np.float32)
    # The game mesh has to lie inside the review piece's box (a game mesh leaves out what is never seen: the wheel
    # halves' inner discs), and reach it on four of its six sides at least: a piece in another frame does neither.
    r_lo, r_hi = ref[f"verts_{i}"].min(0), ref[f"verts_{i}"].max(0)
    outside = max(float((r_lo - v.min(0)).max()), float((v.max(0) - r_hi).max()))
    reached = int((np.abs(v.min(0) - r_lo) < 0.01).sum() + (np.abs(v.max(0) - r_hi) < 0.01).sum())
    if outside > 0.01 or reached < 4:
        raise RuntimeError(f"{n}: the game mesh is not in the review piece's frame ({outside:.3f} m outside its box, {reached} of 6 sides reached)")
    uvl = me.uv_layers[0].data
    tris = np.array([t.vertices[:] for t in me.loop_triangles], dtype=np.int32)
    uv = np.array([[uvl[l].uv[:] for l in t.loops] for t in me.loop_triangles], dtype=np.float32)
    out[f"verts_{i}"], out[f"tris_{i}"], out[f"uv_{i}"] = v, tris, uv
    total += len(tris)
np.savez_compressed(OUT, **out)
print(f"gear: {len(names)} pieces, {total} triangles -> {OUT}")
