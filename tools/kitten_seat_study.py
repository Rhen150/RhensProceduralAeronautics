"""
The seat study, drawn: python tools/kitten_seat_study.py [<renders dir>] [<out.png>]

Reads what `blender/cockpit_kittens.py -- --study` measured (seat_study.json, seat_study.npz) and draws, for every seat
whose kitten does not fit, two cuts through the cabin at the seat: along the body (left panel) and across it (right).

    dark line     the cabin's walls, liner, canopy and glass, cut at the seat
    grey line     the kit (seat, floor, consoles), cut at the seat
    red shape     the kitten where the seat is now
    green shape   the kitten lowered, where that makes it FIT: nothing through, and 4 cm of air round the head
    amber shape   the kitten lowered as far as the cabin's floor lets it go and STILL NOT fitting
                  (green was first used for both, and the owner read amber cases as passed: 2026-11-28)

A drawing, not the measurement: the walls are cut on one plane and the kitten is shown whole, so an ear that clears
the wall in the drawing can still touch a canopy that narrows ahead of or behind the cut. The numbers over each pair
come from the study's test in three dimensions. Nothing is rendered; a few seconds on one core.
"""
import json
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
BL = os.path.normpath(os.path.join(HERE, "..", "blender"))
src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(BL, "renders", "cockpits_kittens")
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(BL, "Cockpits_seat_study_v2.png")
rep = json.load(open(os.path.join(src, "seat_study.json"), encoding="utf-8"))
arr = np.load(os.path.join(src, "seat_study.npz"))
KV, KT = arr["kitten_v"].astype(float), arr["kitten_t"]
SEAT_DROP = 0.63
P, PX = 640, 300.0                    # a panel's side in pixels, pixels a metre
HEAD_H = 96


def font(size):
    try:
        return ImageFont.truetype("segoeui.ttf", size)
    except OSError:
        return ImageFont.load_default()


F1, F2 = font(30), font(24)
AXES = {1: (0, 2), 0: (1, 2), 2: (1, 0)}       # the cut's axis -> what runs across and up the panel


def kitten_at(seat, drop):
    f, u = np.array(seat["forward"], float), np.array(seat["up"], float)
    left = np.cross(u, f)
    return np.array(seat["pos"], float) - u * (SEAT_DROP + drop) + KV[:, :1] * f + KV[:, 1:2] * left + KV[:, 2:3] * u


def panel(X, key, seat, tag, drop, fits):
    up = np.array(seat["up"], float)
    axis = 1 if tag == "side" else (2 if abs(up[0]) > 0.5 else 0)
    a, b = AXES[axis]
    mid = np.array(seat["pos"], float) - 0.25 * up

    def px(pts):
        return np.stack((P / 2 + (pts[..., a] - mid[a]) * PX, P / 2 - (pts[..., b] - mid[b]) * PX), axis=-1)

    img = Image.new("RGB", (P, P), (236, 238, 242))
    for d, colour in ((0.0, (214, 60, 50)), (drop, (40, 150, 80) if fits else (225, 150, 20))):
        if d == 0.0 and drop == 0.0:
            continue
        mask = Image.new("L", (P, P), 0)
        md = ImageDraw.Draw(mask)
        q = px(kitten_at(seat, d))
        for t in KT:
            md.polygon([tuple(q[i]) for i in t], fill=120)
        img.paste(Image.new("RGB", (P, P), colour), (0, 0), mask)
    dr = ImageDraw.Draw(img)
    for name, colour, width in ((f"{X}_{key}_{tag}_kit", (150, 152, 160), 1), (f"{X}_{key}_{tag}_walls", (24, 30, 60), 3)):
        for s in px(arr[name].astype(float)):
            dr.line([tuple(s[0]), tuple(s[1])], fill=colour, width=width)
    e = px((np.array(seat["pos"], float) + 0.125 * up)[None])[0]      # the eyes now
    dr.line([(e[0] - 9, e[1]), (e[0] + 9, e[1])], fill=(0, 0, 0), width=2)
    dr.line([(e[0], e[1] - 9), (e[0], e[1] + 9)], fill=(0, 0, 0), width=2)
    dr.text((12, P - 36), "along the body" if tag == "side" else "across the body", fill=(70, 70, 80), font=F2)
    return img


cells = []
for X, part in rep.items():
    if X == "kitten":
        continue
    done = set()
    for key, s in part["seats"].items():
        if s["at 0"]["head out %"] == 0.0:
            continue
        twin = (round(s["pos"][0], 2), round(abs(s["pos"][1]), 2), round(s["pos"][2], 2))
        if twin in done:                                  # the seat across the aisle is the same
            continue
        done.add(twin)
        cells.append((X, part, key, s))

cols = 2
rows = (len(cells) + cols - 1) // cols
sheet = Image.new("RGB", (cols * (2 * P + 30), rows * (P + HEAD_H)), (18, 18, 20))
d = ImageDraw.Draw(sheet)
for i, (X, part, key, s) in enumerate(cells):
    x, y = (i % cols) * (2 * P + 30), (i // cols) * (P + HEAD_H)
    best, now = s["best"], s["at 0"]
    left = best["head out %"] + best["body out %"]
    fits = best["fits"]
    d.text((x + 14, y + 8), f"{part['name']}  {key}  ({part['diameter']:g} m)   seat down {100 * best['drop']:.0f} cm", fill=(240, 222, 160), font=F1)
    verdict = (f"FITS, {best['head clear, cm']:.0f} cm of air" if fits else f"NOT FIXED, still {best['head through, cm']:.0f} cm through" if left > 0.0
               else f"NOT FIXED, only {best['head clear, cm']:.0f} cm of air")
    d.text((x + 14, y + 50), f"now {now['head out %']:.1f} % out, {now['head through, cm']:.0f} cm through  ->  {verdict}", fill=(150, 225, 160) if fits else (245, 180, 60), font=F2)
    sheet.paste(panel(X, key, s, "side", best["drop"], fits), (x, y + HEAD_H))
    sheet.paste(panel(X, key, s, "front", best["drop"], fits), (x + P + 6, y + HEAD_H))
sheet.save(out)
print(out, sheet.size, [(c[0], c[2]) for c in cells])
