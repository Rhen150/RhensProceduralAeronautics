"""
One animated gear of the review file, written out as plain numbers: every piece's triangles, and
where each piece stands at a run of frames from gear down to gear folded away. For scripts that
want the mod's own gear in another scene without that file's animation, shells or name clashes
(blender/crew_cabins.py puts two of the twist gear in a cabin's landing gear half).

    blender -b --factory-startup blender/parts/asm2_recovered_2026-11-21.blend --python blender/extract_gear_poses.py -- asm_twist [out.npz]

Reads only. Writes blender/out/<gear>_poses.npz:

    names        the pieces, in order
    frames       the frames taken, the first with the gear down, the last with it folded away
    verts_<i>    piece i's points, in its own frame
    tris_<i>     its triangles
    poses_<i>    a 4x4 for each frame: piece i's place then, in the gear's frame
    uv_<i>       its texture coordinates, a pair for each corner of each triangle (the palette's)

and the gear's pod as it was made and baked (the "<gear> bake: ..." objects: the fixed shell, the two
doors, their hardware), each with its "Bake" texture coordinates and its place with the doors shut and
with them open:

    pod_names, pod_verts_<i>, pod_tris_<i>, pod_uv_<i>, pod_shut_<i>, pod_open_<i>
    pod_frames   the two frames taken: doors shut with the gear folded away, doors open with the gear down

The gear's frame: +X forward, +Z up, the ground under the wheel at z = 0, the leg's root at y = 0
(the review file lines its gears up along Y; that offset is taken out).

Which frames are "down" and "folded" is found, not assumed: the tyre's lowest point is followed
through the whole timeline; down is the last frame of the longest stretch at its lowest, folded the
first frame after that at which it has stopped rising.
"""
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
GEAR = argv[0] if argv else "asm_twist"
OUT = argv[1] if len(argv) > 1 else os.path.join(HERE, "out", f"{GEAR}_poses.npz")
STEP = 2

sc = bpy.context.scene
root = bpy.data.objects[f"{GEAR} (animated)"]
pieces = sorted((o for o in root.children_recursive if o.type == "MESH"), key=lambda o: o.name)
tyre = next(o for o in pieces if o.name.endswith("Tyre"))


place = {}
for f in range(sc.frame_start, sc.frame_end + 1):
    sc.frame_set(f)
    place[f] = np.array(tyre.matrix_world)
still = lambda a, b: np.allclose(place[a], place[b], atol=1e-6)
runs, start = [], sc.frame_start                           # the stretches over which the wheel does not move
for f in range(sc.frame_start + 1, sc.frame_end + 2):
    if f > sc.frame_end or not still(f, f - 1):
        runs.append((start, f - 1))
        start = f
rest = [r for r in runs if r[1] > r[0]]
z_of = lambda r: place[r[0]][2, 3]
ground = min(rest, key=z_of)                               # the stretch with the wheel lowest: gear down (a bounding box dips lower in mid turn; a hub does not)
down = ground[1]
folded = next(f for f in range(down + 1, sc.frame_end + 1) if still(f, sc.frame_end))
frames = list(range(down, folded, STEP)) + [folded]
sc.frame_set(down)
floor = min((tyre.matrix_world @ v.co).z for v in tyre.data.vertices)

out = {"names": np.array([o.name.split(" / ")[-1] for o in pieces]), "frames": np.array(frames)}
shift = Matrix.Translation((0.0, -root.matrix_world.translation.y, -floor))
for i, o in enumerate(pieces):
    bm = bmesh.new()
    bm.from_object(o, bpy.context.evaluated_depsgraph_get())
    bmesh.ops.triangulate(bm, faces=bm.faces)
    out[f"verts_{i}"] = np.array([v.co[:] for v in bm.verts], dtype=np.float32)
    out[f"tris_{i}"] = np.array([[v.index for v in f.verts] for f in bm.faces], dtype=np.int32)
    lay = bm.loops.layers.uv.active
    out[f"uv_{i}"] = np.array([[l[lay].uv[:] for l in f.loops] for f in bm.faces], dtype=np.float32) if lay else np.zeros((len(bm.faces), 3, 2), np.float32)
    bm.free()
poses = {i: [] for i in range(len(pieces))}
for f in frames:
    sc.frame_set(f)
    bpy.context.view_layer.update()
    for i, o in enumerate(pieces):
        poses[i].append(np.array(shift @ o.matrix_world, dtype=np.float64))
for i in poses:
    out[f"poses_{i}"] = np.array(poses[i])
# ---- the pod: doors shut is the timeline's first frame (gear folded away); doors open is the frame the gear stands down at
pod = sorted((o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith(f"{GEAR} bake:")), key=lambda o: o.name)
out["pod_names"] = np.array([o.name.split("bake: ")[-1] for o in pod])
out["pod_frames"] = np.array([sc.frame_start, down])
for i, o in enumerate(pod):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    out[f"pod_verts_{i}"] = np.array([v.co[:] for v in bm.verts], dtype=np.float32)
    out[f"pod_tris_{i}"] = np.array([[v.index for v in f.verts] for f in bm.faces], dtype=np.int32)
    lay = bm.loops.layers.uv.get("Bake") or bm.loops.layers.uv.active
    out[f"pod_uv_{i}"] = np.array([[l[lay].uv[:] for l in f.loops] for f in bm.faces], dtype=np.float32)
    bm.free()
for key, f in (("shut", sc.frame_start), ("open", down)):
    sc.frame_set(f)
    bpy.context.view_layer.update()
    for i, o in enumerate(pod):
        out[f"pod_{key}_{i}"] = np.array(shift @ o.matrix_world, dtype=np.float64)
os.makedirs(os.path.dirname(OUT), exist_ok=True)
np.savez_compressed(OUT, **out)
print("pod:", [str(n) for n in out["pod_names"]], [int(len(out[f"pod_tris_{i}"])) for i in range(len(pod))])
print("poses:", GEAR, len(pieces), "pieces", sum(len(out[f"tris_{i}"]) for i in range(len(pieces))), "triangles", len(frames), "frames", (down, folded), "->", OUT)
