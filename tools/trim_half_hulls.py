"""
The gear halves' collision shapes cut back to the body (modules Q, 2 m, and R, 3 m; owner, 2026-12-01: "when folded
the plane doesn't fall down lower it behaves like the gear collision is the same").

The cockpits' builder writes one convex hull per part round everything in it (blender/export_cockpits.py), and the
gear halves are written gear down (blender/module_gear.py), so the hull reached down to the tyres' bottoms: the craft
stood on it with the gear down (holding the craft before the springs pressed) and with it folded alike. The wheels'
springs now carry the craft (src/ProcAeroParts.Ksa/Ksa/ModuleGear.cs); the hull should be the body's alone.

Here every point of the hull lower than the body's bottom (z below minus half the diameter, the part's frame: +Z up,
the axis at z = 0) is lifted to it. A hull's points are its corners, so the hull becomes the body's lower half with
the gear's bulge flattened at the body's bottom. Run on the installed (or staged) Meshes folder by
tools/deploy_cockpits_ksa.sh; it is safe to run twice.

    python tools/trim_half_hulls.py <Meshes dir>
"""
import json
import os
import struct
import sys

HALVES = {"Q": 2.0, "R": 3.0}


def trim(path, radius):
    data = bytearray(open(path, "rb").read())
    jlen = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20 + jlen])
    bin_start = 20 + jlen + 8                       # the BIN chunk's data, after its length and type
    moved = 0
    for mesh in doc["meshes"]:
        for prim in mesh["primitives"]:
            acc = doc["accessors"][prim["attributes"]["POSITION"]]
            view = doc["bufferViews"][acc["bufferView"]]
            base = bin_start + view.get("byteOffset", 0) + acc.get("byteOffset", 0)
            stride = view.get("byteStride", 12)
            lo = [1e9] * 3
            hi = [-1e9] * 3
            for i in range(acc["count"]):
                off = base + i * stride
                x, y, z = struct.unpack_from("<fff", data, off)
                if z < -radius:
                    z = -radius
                    struct.pack_into("<fff", data, off, x, y, z)
                    moved += 1
                for k, c in enumerate((x, y, z)):
                    lo[k] = min(lo[k], c)
                    hi[k] = max(hi[k], c)
            acc["min"], acc["max"] = lo, hi
    text = json.dumps(doc, separators=(",", ":")).encode()
    text += b" " * ((4 - len(text) % 4) % 4)
    if len(text) != jlen:
        # the JSON chunk changed length: rebuild the file round it
        rest = data[20 + jlen:]
        out = bytearray(data[:12]) + struct.pack("<I", len(text)) + data[16:20] + text + rest
        struct.pack_into("<I", out, 8, len(out))
        data = out
    else:
        data[20:20 + jlen] = text
    open(path, "wb").write(data)
    return moved


def main():
    meshes = sys.argv[1]
    for letter, diameter in HALVES.items():
        path = os.path.join(meshes, f"ProcAeroParts_Module_{letter}_Collision.glb")
        if not os.path.exists(path):
            continue
        n = trim(path, 0.5 * diameter)
        print(f"gear half {letter}: {n} hull points lifted to the body's bottom, z = {-0.5 * diameter:g}")


if __name__ == "__main__":
    main()
