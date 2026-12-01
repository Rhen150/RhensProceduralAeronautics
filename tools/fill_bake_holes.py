"""
Fills the texels of a baked sheet that the bake never reached, from their neighbours.

    python tools/fill_bake_holes.py              the cockpits (PROCAERO_SET unset), every sheet of every part
    PROCAERO_SET=modules python tools/fill_bake_holes.py
    PROCAERO_SET=H python tools/fill_bake_holes.py

Run after the export step (tools/build_cockpits.sh does). Changes the staged textures and the copies in the
bake folder (the repaint tool reads those); nothing else.

WHY. The bake is high to low with a cage, and the cage is cut apart along the game mesh's sharp edges so
that it stands straight above each face (blender/bake_cockpits.py, `joined`). A ray from the very edge of
a face can then pass the bake source by: where the game mesh's opening is a hair smaller than the bake
source's, on a needle-thin post, at a corner. Such a texel keeps the sheet's fill colour (0.25 grey), and
on the part it is a dark speck in a frame. There are few: 446 texels of 2.9 million on the worst cockpit
(B, 2026-11-28), none on most. Baking them again cannot reach them; their neighbours' values are what
they should have had.

HOW. A texel is a hole if it lies inside one of the part's own triangles in the sheet's layout (read from
the staged .glb) and its albedo is the fill colour. Every map of the sheet (albedo, normal, orm, paint,
shade, emissive) gets, in each hole, the value of the nearest texel that is inside a triangle and is not
a hole, found by growing outward a texel at a time (at most GROW). What cannot be reached within that is
left and reported: a hole that big is a fault to look at, not to paper over.
"""
import json
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "blender"))
sys.path.insert(0, HERE)
import cockpit_set as CS                                # noqa: E402
import check_cockpits as C                              # noqa: E402  (its .glb reader)

STAGE = os.path.normpath(os.path.join(HERE, "..", "blender", *CS.STAGE))
BAKE = os.path.normpath(os.path.join(HERE, "..", "blender", "bake_modules" if CS.SET else "bake_cockpits"))
FILL = 64                                                  # the fill colour's byte in the albedo (0.25, as bake_cockpits.FILL has it)
GROW = 24
FAR = 96
MAPS = ("albedo", "normal", "orm", "paint", "shade", "emissive")


def grow(img, hole, ok):
    """img (H, W, C) with the holes filled from the nearest ok texel; -> (the image, holes left)."""
    img = img.copy()
    known = ok & ~hole
    todo = hole.copy()
    for _ in range(GROW):
        if not todo.any():
            break
        acc = np.zeros(img.shape, np.float32)
        cnt = np.zeros(img.shape[:2], np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            k = np.roll(known, (dy, dx), axis=(0, 1))
            acc += np.roll(img, (dy, dx), axis=(0, 1)).astype(np.float32) * k[..., None]
            cnt += k
        now = todo & (cnt > 0)
        img[now] = np.round(acc[now] / cnt[now][:, None]).astype(img.dtype)
        known = known | now
        todo = todo & ~now
    if todo.any():
        # A whole island no ray reached (a hatch's rim face that lies back to back with the shell's: module H's, 764
        # texels) has no baked neighbour of its own. It takes the nearest baked texel's value from across the gap
        # between islands, which is another face of the same edge: grown through the empty sheet, FAR texels at most.
        carry, have = img.copy(), known.copy()
        for _ in range(FAR):
            if (have | ~todo).all():
                break
            acc = np.zeros(img.shape, np.float32)
            cnt = np.zeros(img.shape[:2], np.float32)
            for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
                k = np.roll(have, (dy, dx), axis=(0, 1))
                acc += np.roll(carry, (dy, dx), axis=(0, 1)).astype(np.float32) * k[..., None]
                cnt += k
            now = ~have & (cnt > 0)
            carry[now] = np.round(acc[now] / cnt[now][:, None]).astype(img.dtype)
            have = have | now
        got = todo & have
        img[got] = carry[got]
        todo = todo & ~got
    return img, int(todo.sum())


def main():
    merged = os.path.join(STAGE, CS.MERGED)
    data = json.load(open(merged, encoding="utf-8"))
    which = [CS.SET] if CS.SET and len(CS.SET) == 1 else sorted(data)
    total = 0
    for X in which:
        c = data.get(X)
        if c is None:
            continue
        meshes = C.glb(os.path.join(STAGE, "Meshes", c["atlas"] + ".glb"))
        for sheet, s in c["sheets"].items():
            N = s["size"]
            mask = Image.new("L", (N, N), 0)
            dr = ImageDraw.Draw(mask)
            for p in c["pieces"]:
                g = meshes.get(p["mesh"])
                if p.get("sheet") != sheet or g is None or g["uv"] is None:
                    continue
                for t in g["tri"]:
                    dr.polygon([(float(g["uv"][i, 0]) * N, float(g["uv"][i, 1]) * N) for i in t], fill=255)
            inside = np.asarray(mask) > 0
            path = os.path.join(STAGE, "Textures", f"{CS.IDP}_{sheet}_albedo.png")
            if not os.path.exists(path):
                continue
            alb = np.asarray(Image.open(path).convert("RGB"))
            hole = inside & (np.abs(alb.astype(np.int16) - FILL).max(axis=2) <= 1)
            if not hole.any():
                continue
            left = 0
            for what in MAPS:
                for folder in (os.path.join(STAGE, "Textures"), BAKE):
                    f = os.path.join(folder, f"{CS.IDP}_{sheet}_{what}.png")
                    if not os.path.exists(f):
                        continue
                    im = Image.open(f)
                    mode = im.mode
                    a = np.asarray(im.convert("RGB"))
                    if a.shape[0] != N:
                        continue
                    out, left = grow(a, hole, inside)
                    Image.fromarray(out).convert(mode).save(f)
            total += int(hole.sum())
            print(f"{X} {sheet}: {int(hole.sum())} texels the bake never reached, filled from their neighbours" + (f"; {left} LEFT, too far from any baked texel" if left else ""))
    print(f"fill_bake_holes: {total} texels filled")


if __name__ == "__main__":
    main()
