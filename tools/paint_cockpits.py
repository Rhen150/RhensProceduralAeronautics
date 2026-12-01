"""
The cockpits and the modules in a paint scheme (docs/parts/24_paint_schemes.md, docs/parts/23_modules.md).

    python tools/paint_cockpits.py --scheme stealth                 every baked outside sheet, cockpits and modules
    python tools/paint_cockpits.py                                  every scheme in tools/paint_schemes.py
    python tools/paint_cockpits.py --scheme stealth --only Module_K_outside,Cockpit_D_outside

Reads the bake folders (blender/bake_cockpits, blender/bake_modules), writes
blender/paint_schemes/<sheet's id>_<scheme>_albedo.png and blender/paint_schemes/cockpits_report.json.
Nothing in the bake folders, the staged parts or the mod is changed.

HOW. These sheets were baked with two maps beside the albedo (blender/bake_cockpits.py): `_paint`,
which palette entry each texel wears, as a flat id colour (paint_ids.json in the bake folder), and
`_shade`, how much lighter or darker than its entry's colour the albedo is there (0.5 = exactly
it). So a scheme is no guess: where the id is "paint" the texel becomes the scheme's paint times
2 x shade, where it is "paint2" its belly colour, where it is "stripe" its stripe (a scheme with no
stripe paints the band in its paint). Every other texel (glass frames, bare metal, anti-glare
black, the radome, seams, fasteners, a tank's straps and cap) is the baked albedo, untouched.
Inside sheets carry no outside paint and are not repainted.

ONE MATERIAL FOR TWO SCHEMES THAT COME OUT ALIKE. The owner, 2026-11-27: "for some of them the
colors might be very close, don't worry about making extra materials for those." A scheme's sheet
is written only if it differs from every sheet already kept for that part (the baked default
first, then the schemes in the order asked for): if each of its painted regions (paint, belly,
stripe) is within NEAR of one of those on average, no file is written and the report says which
one serves instead. Each region alone, so a stripe is never averaged away by the paint round it.
"""
import argparse
import glob
import json
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import paint_schemes as P                               # noqa: E402  (the scheme table, and the colour conversions)

ROOT = os.path.join(HERE, "..", "blender")
OUT = os.path.join(ROOT, "paint_schemes")
FOLDERS = ("bake_cockpits", "bake_modules")
NEAR = 6.0                                                 # mean difference over the painted texels, in 8-bit steps, under which two sheets are one


def sheets(only=None):
    for folder in FOLDERS:
        ids_file = os.path.join(ROOT, folder, "paint_ids.json")
        if not os.path.exists(ids_file):
            continue
        ids = json.load(open(ids_file, encoding="utf-8"))
        for paint in sorted(glob.glob(os.path.join(ROOT, folder, "ProcAeroParts_*_outside_paint.png"))):
            stem = os.path.basename(paint)[len("ProcAeroParts_"):-len("_paint.png")]
            if only and stem not in only:
                continue
            base = paint[:-len("_paint.png")]
            if os.path.exists(base + "_shade.png") and os.path.exists(base + "_albedo.png"):
                yield stem, base, ids


def repaint(base, ids, scheme):
    """-> (the sheet in the scheme, sRGB 8-bit; the mask of texels a scheme paints)."""
    paint_c, belly, stripe = P.SCHEMES[scheme]
    idm = np.asarray(Image.open(base + "_paint.png").convert("RGB"))
    shade = np.asarray(Image.open(base + "_shade.png").convert("RGB"), np.float32)[..., 0] / 255.0
    alb = np.asarray(Image.open(base + "_albedo.png").convert("RGB"))
    if idm.shape != alb.shape:
        raise RuntimeError(f"{base}: the paint map is not the albedo's size")
    out = alb.copy()
    regions = []
    for key, colour in (("paint", paint_c), ("paint2", belly), ("stripe", stripe or paint_c)):
        m = (idm == np.array(ids[key], np.uint8)).all(axis=2)
        if m.any():
            lin = np.array(colour, np.float32)[None, :] * (2.0 * shade[m])[:, None]
            out[m] = P.to_srgb8(np.clip(lin, 0.0, 1.0))
            regions.append(m)
    return out, regions


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--scheme", default=None, help="one scheme, or several with commas; default: all")
    ap.add_argument("--only", default=None)
    a = ap.parse_args()
    names = a.scheme.split(",") if a.scheme else list(P.SCHEMES)
    only = set(a.only.split(",")) if a.only else None
    os.makedirs(OUT, exist_ok=True)
    report = {}
    for stem, base, ids in sheets(only):
        kept = {"as baked": np.asarray(Image.open(base + "_albedo.png").convert("RGB"), np.int16)}
        row = {}
        for scheme in names:
            rgb, regions = repaint(base, ids, scheme)
            share = float(sum(m.mean() for m in regions))
            if share == 0.0:
                row[scheme] = "nothing on this sheet is scheme paint"
                continue
            # The worst REGION, not the whole sheet's mean: a thin stripe is a few texels in a hundred, and over the
            # whole sheet a scheme with an orange stripe and one with none came out "alike" (the modules' stripes at
            # a third of their first width, 2026-11-27: Heron on a 3 m half was served by Albatross and lost its stripe).
            near = {k: max(float(np.abs(rgb[m].astype(np.int16) - v[m]).mean()) for m in regions) for k, v in kept.items()}
            twin = min(near, key=near.get)
            path = os.path.join(OUT, f"ProcAeroParts_{stem}_{scheme}_albedo.png")
            if near[twin] < NEAR:
                row[scheme] = f"served by '{twin}' ({near[twin]:.1f} steps apart): no sheet written"
                if os.path.exists(path):
                    os.remove(path)
                continue
            Image.fromarray(rgb).save(path)
            kept[scheme] = rgb.astype(np.int16)
            row[scheme] = f"written, {100 * share:.0f} % of the sheet repainted"
        report[stem] = row
        print(f"{stem:<28} " + "; ".join(f"{k}: {v.split(',')[0]}" for k, v in row.items()))
    old = {}
    rep = os.path.join(OUT, "cockpits_report.json")
    if os.path.exists(rep):
        old = json.load(open(rep, encoding="utf-8"))
    for stem, row in report.items():
        old.setdefault(stem, {}).update(row)
    with open(rep, "w", encoding="utf-8") as f:
        json.dump(old, f, indent=1)


if __name__ == "__main__":
    main()
