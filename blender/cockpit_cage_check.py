"""
Does every kitten fit inside the owner's reshaped cages? A check of the combined cage file as it stands in his window.

    1. in the open Blender (over the MCP, read only): dump every cage (its points, and its SUBDIVIDED surface) and
       every kitten's placement to %TEMP%/cages_live.json   (the snippet is in docs/parts/22_cockpits.md)
    2. blender -b --factory-startup blender/Kestrel_cage_v2.blend --python blender/cockpit_cage_check.py

(Run on any file that holds a kitten mesh: the frozen game kitten is taken from it.) Writes
blender/renders/cockpits_kittens/cage_check.json and prints a line a kitten.

For each cage: was it reshaped (its points against the cage as made, blender/<Name>_cage_v1.blend)? For each kitten
that is shown: from its eyes a straight line to every point of it; a point beyond the cage's subdivided surface on that
line is outside. And the least distance from its head to that surface.

THE SURFACE IS THE OUTER SKIN. The cabin's liner is the spec's "wall" inside it (35 mm on a 1 m body, 50 on 2 m, 60 on
3 m) and a kitten wants 40 mm of air beyond that (the seat study's margin), so a head passes with wall + 40 mm of air
to the outer skin, is TIGHT with less, and is THROUGH when any of it is outside.
"""
import json
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
WALL = {"Kestrel": 0.035, "Harrier": 0.035, "Kite": 0.035, "Inline1": 0.035, "Inline2": 0.05, "Albatross": 0.05, "Heron": 0.05, "Inline3": 0.06, "Pelican": 0.06}
MARGIN = 0.04
EYE = Vector((0.0, -0.14, 0.755))                       # in the kitten model's own coordinates (cockpit_kittens.py prints it)
HEAD = 0.45

d = json.load(open(os.path.join(os.environ["TEMP"], "cages_live.json")))
kit = next(m for m in bpy.data.meshes if m.name.startswith("kitten "))
kv = [v.co.copy() for v in kit.vertices]

report = {}
for name, c in sorted(d["cages"].items()):
    if name.split(".")[0] != name:                       # a linked copy shares its mesh: the same cage
        continue
    stem = name.replace(" cage", "")
    co = np.array(c["co"])
    # reshaped? against the cage as made
    made = None
    path = os.path.join(HERE, f"{stem}_cage_v1.blend")
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        dst.meshes = [m for m in src.meshes if m == f"{stem} cage"]
    if dst.meshes and dst.meshes[0] is not None:
        made = np.array([tuple(v.co) for v in dst.meshes[0].vertices])
    if made is None:
        change = "no cage as made to compare with"
        moved = None
    elif made.shape != co.shape:
        change = f"points removed or added ({len(made)} as made, {len(co)} now)"
        moved = True
    else:
        far = np.linalg.norm(co - made, axis=1)
        moved = bool(far.max() > 0.0005)
        change = f"{int((far > 0.0005).sum())} of {len(co)} points moved, the furthest {1000 * far.max():.0f} mm" if moved else "as made, not reshaped"
    W = Matrix(c["world"])
    sub = [W @ Vector(p) for p in c["sub_co"]]
    tree = BVHTree.FromPolygons(sub, [tuple(f) for f in c["sub_faces"]])
    cc = co.copy()
    # left and right
    mir = cc * np.array([1.0, -1.0, 1.0])
    lop = max(float(np.min(np.linalg.norm(cc - p, axis=1))) for p in mir)
    rec = {"reshaped": moved, "change": change, "least mirrored point off by mm": round(1000 * lop, 1), "wall mm": 1000 * WALL[stem], "kittens": {}}
    for kname, k in sorted(d["kittens"].items()):
        mine = kname.startswith(stem + " ") or (stem == "Kestrel" and kname.startswith("Kitten "))
        if not mine or not k["visible"]:
            continue
        M = Matrix(k["world"])
        e = M @ EYE
        out_n, far_, clear, where = 0, 0.0, 9.0, None
        for v in kv:
            w = M @ v
            dv = w - e
            L = dv.length
            if L < 1e-6:
                continue
            h = tree.ray_cast(e, dv / L, L)
            if h[0] is not None and L - h[3] > 0.003:
                out_n += 1
                if L - h[3] > far_:
                    far_, where = L - h[3], w
            elif v.z > HEAD:
                clear = min(clear, tree.find_nearest(w)[3])
        need = WALL[stem] + MARGIN
        verdict = "THROUGH" if out_n else ("fits" if clear >= need else "TIGHT")
        rec["kittens"][kname] = {"verdict": verdict, "outside %": round(100.0 * out_n / len(kv), 2), "furthest through cm": round(100 * far_, 1),
                                 "air to the outer skin cm": round(100 * clear, 1) if not out_n else 0.0, "wanted cm": round(100 * need, 1),
                                 "origin z": round(M.translation.z, 3), "worst point (in the part)": [round(x, 3) for x in (W.inverted() @ where)] if where else None}
    report[stem] = rec
    print(f"[check] {stem}: {change}; mirror off by {1000 * lop:.1f} mm", flush=True)
    for kname, r in rec["kittens"].items():
        print(f"[check]    {kname}: {r['verdict']}  outside {r['outside %']} %, {r['furthest through cm']} cm through; air to the outer skin {r['air to the outer skin cm']} cm (wants {r['wanted cm']}); worst at {r['worst point (in the part)']}", flush=True)
out = os.path.join(HERE, "renders", "cockpits_kittens", "cage_check.json")
json.dump(report, open(out, "w", encoding="utf-8"), indent=1)
print("[check] written", out, flush=True)
