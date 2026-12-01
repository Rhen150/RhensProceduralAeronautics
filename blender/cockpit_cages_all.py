"""
All the cockpits' cages in one file, side by side: blender/Cockpits_cages_v1.blend (the owner, 2026-11-28: "can you
open blender with all of these in one file?").

    blender -b --factory-startup <the Kestrel's file> --python blender/cockpit_cages_all.py -- [--out <file>] [--force]

Run ON the Kestrel's cage file, which is the owner's hand work: the scene is his as he left it (his cage, his copy of
it, where he put the kitten, his view), and the other eight cockpits' cage files (blender/<Name>_cage_v1.blend, from
cockpit_cage.py) are brought in beside it, each in a collection of its own, 0 to 30 m along +Y. His Kestrel stays at
the origin and his copy of it on its -Y side.

A cage's MESH is not moved: only its object is, so a point's own coordinates are still the part's (x forward from the
joining face, z up), which is what reading a cage back into the builder will go by. The kittens share two meshes.
An existing file is not written over without --force: it holds his work.
"""
import os
import sys

import bpy
from mathutils import Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(argv[argv.index("--out") + 1]) if "--out" in argv else os.path.join(HERE, "Cockpits_cages_v1.blend")
#        file stem   letter  body diameter
REST = [("Harrier", "B", 1.0), ("Kite", "G", 1.0), ("Inline1", "F", 1.0), ("Inline2", "I", 2.0), ("Albatross", "C", 2.0),
        ("Heron", "D", 2.0), ("Inline3", "J", 3.0), ("Pelican", "E", 3.0)]


def main():
    if os.path.exists(OUT) and "--force" not in argv:
        raise SystemExit(f"{OUT} exists and is left alone (it may hold the owner's work). --force to write over it.")
    scene = bpy.context.scene
    print("[all] base:", bpy.data.filepath, [o.name for o in bpy.data.objects if "cage" in o.name], flush=True)
    shared = {}                                           # a kitten's mesh by its colour: one for all of them
    for o in bpy.data.objects:
        if o.name.startswith("Kitten") and o.data.materials:
            shared.setdefault(o.data.materials[0].name.split(".")[0], o.data)
    y = 0.0
    last_d = 1.0
    for stem, X, D in REST:
        path = os.path.join(HERE, f"{stem}_cage_v1.blend")
        if not os.path.exists(path):
            print("[all] missing", path, flush=True)
            continue
        y += 0.5 * last_d + 0.5 * D + 1.6                 # clear of the last one's width, with room to walk round
        last_d = D
        with bpy.data.libraries.load(path, link=False) as (src, dst):
            dst.objects = list(src.objects)
        top = bpy.data.collections.new(stem)
        scene.collection.children.link(top)
        ref = bpy.data.collections.new(f"{stem} as built (reference, not selectable)")
        cats = bpy.data.collections.new(f"{stem} kittens")
        top.children.link(ref)
        top.children.link(cats)
        ref.hide_render = True
        got = [o for o in dst.objects if o is not None]
        for o in got:
            if o.type != "MESH":
                bpy.data.objects.remove(o, do_unlink=True)
                continue
            where = top if "cage" in o.name else cats if o.name.startswith("Kitten") else ref
            where.objects.link(o)
            # matrix_basis, NOT matrix_world: an object just brought in has not been evaluated, its matrix_world is still
            # the identity, and writing to it threw away where the object stood. Every kitten of the eight ended up at
            # its part's joining face (the owner, 2026-11-28: "can you position the kittens correctly?").
            o.matrix_basis = Matrix.Translation((0.0, y, 0.0)) @ o.matrix_basis
            if where is cats:
                key = o.data.materials[0].name.split(".")[0] if o.data.materials else "?"
                if key in shared and shared[key] is not o.data:
                    old = o.data
                    o.data = shared[key]
                    if old.users == 0:
                        bpy.data.meshes.remove(old)
                else:
                    shared.setdefault(key, o.data)
                o.name = f"{stem} k{o.name[1:].split('.')[0]}"      # "Harrier kitten Seat1, seat down 22 cm": without the ".001" a name already in the file earned it
                o.hide_select = False                   # the owner moves kittens to try seat heights
            elif where is ref:
                o.hide_select = True
        names = {o.name for o in cats.objects}
        for o in cats.objects:                            # the as-built kitten is hidden where it has a lowered twin
            seat = o.name.split(",")[0]
            if o.name.endswith("as built") and any(n.startswith(seat + ", seat down") for n in names):
                o.hide_set(True)
        print(f"[all] {stem} at y = {y:.2f}: {len(top.objects)} cage, {len(ref.objects)} as built, {len(cats.objects)} kittens", flush=True)
    bpy.data.orphans_purge(do_recursive=True)
    for o in bpy.data.objects:
        o.select_set(False)
    bpy.ops.wm.save_as_mainfile(filepath=OUT)
    print("[all] saved", OUT, "| meshes", len(bpy.data.meshes), "| objects", len(bpy.data.objects), flush=True)


main()
