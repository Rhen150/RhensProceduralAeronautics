"""
One labelled picture of the crew cabin trials that blender/crew_cabins.py rendered:

    python tools/crew_cabins_sheet.py [pictures folder] [out.png]

A row a trial: shut (frame with a crew half and a gear half in place), open (the halves drawn out,
the spare fuel half behind, doors open, gear down), the same from below, the gear half alone with
its gear folded away, and the cross section with the room a kitten needs and the folded wheels drawn
in it to scale. Each row carries the trial's code (H1, H2, H4: the same codes that lie beside the
trials in Blender) and the numbers from cabins_report.json.
"""
import json
import math
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, ".."))
args = sys.argv[1:]
PICS = args[0] if len(args) > 0 else os.path.join(REPO, "blender", "renders", "crew_cabins_v8")
OUT = args[1] if len(args) > 1 else os.path.join(REPO, "blender", "CrewCabins_v8.png")
VIEWS = (("standing", "standing on its gear"), ("stance", "from the front: the stance"), ("doors", "the left gear's doors, open"),
         ("belly", "from below, gear up, doors shut"), ("stowed", "gear half alone, from below: doors open, gear folded away"))
ONE = (("shut", "shut"), ("open", "door open"), ("under", "the same from below"))
rep = json.load(open(os.path.join(PICS, "cabins_report.json"), encoding="utf-8"))
BEAM, WALL = 0.10, {1.0: 0.035, 2.0: 0.05, 3.0: 0.06}


def font(size):
    for name in ("segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


def section(code, w, h):
    """The cross section, seen from behind (left is left): wall, the frame's beams, the split, and the kittens' room in the crew half."""
    s = rep[code]["summary"]
    D = float(s["body"].split(" ")[0])
    R, split, crew = 0.5 * D, s["split"], s["crew"]
    im = Image.new("RGB", (w, h), (150, 163, 180))
    d = ImageDraw.Draw(im)
    k = 150.0                                       # pixels a metre, the same in every row so the sizes compare
    cx, cy = 270, h // 2
    P = lambda y, z: (cx - y * k, cy - z * k)
    ring = lambda r, **kw: d.ellipse((cx - r * k, cy - r * k, cx + r * k, cy + r * k), **kw)
    ring(R, fill=(120, 124, 130))
    ring(R - WALL[D], fill=(222, 226, 232))
    hb = 0.5 * BEAM
    if split == "level":
        d.rectangle((*P(R - 0.02, hb), *P(-(R - 0.02), -hb)), fill=(38, 43, 51))
    elif split == "upright":
        d.rectangle((*P(hb, R - 0.02), *P(-hb, -(R - 0.02))), fill=(38, 43, 51))
    col = (60, 150, 80) if crew["sitting up"] else (214, 140, 30)
    for (y0, z0, y1, z1) in crew["seats in the section"]:
        d.rectangle((*P(y1, z1), *P(y0, z0)), outline=col, width=5)
        if crew["sitting up"]:                      # the chair, and the eye point
            d.rectangle((*P(y1 - 0.02, z0 + 0.60), *P(y0 + 0.02, z0)), fill=col)
            ex, ey = P(0.5 * (y0 + y1), z0 + 0.74)
            d.ellipse((ex - 9, ey - 9, ex + 9, ey + 9), fill=(20, 22, 26))
        else:
            d.rectangle((*P(y1 - 0.02, z0 + 0.30), *P(y0 + 0.02, z0)), fill=col)
    gear = s.get("gear", {}).get("in the section")
    if gear:
        for w_ in gear["wheels"]:
            if len(w_) == 4 and not isinstance(w_[0], (list, tuple)):       # a level box: y0, z0, y1, z1
                y0, z0, y1, z1 = w_
                w_ = [(y0, z0), (y1, z0), (y1, z1), (y0, z1)]
            d.polygon([P(q[0], q[1]) for q in w_], fill=(34, 36, 40))
        for (y0, z0, y1, z1) in gear.get("pods", []):       # a pod under the body, as a box
            d.rounded_rectangle((*P(max(y0, y1), z1), *P(min(y0, y1), z0)), radius=18, outline=(34, 36, 40), width=5)
        for (y0, z0, y1, z1) in gear.get("legs", []):
            d.rectangle((*P(y1, z1), *P(y0, z0)), fill=(150, 152, 158))
        for sg in (1, -1):                                  # where each opening's edges are, on the skin
            for y in gear["openings"]:
                z = -math.sqrt(R * R - y * y)
                d.line((*P(sg * y, z - 0.03), *P(sg * y, z + 0.07)), fill=(236, 178, 46), width=4)
    tx = 540
    own = crew.get("a half's own room, m")
    lines = [f'{crew["kittens"]} kitten{"s" if crew["kittens"] != 1 else ""} a crew half' if split != "none" else f'{crew["kittens"]} kittens',
             *crew["how"].split(", "), "tight: under 20 mm at the wall" if crew.get("tight") else "",
             f'room in a half {own} m' if split != "none" else f'room inside {2 * crew["inside radius, m"]:.2f} m',
             "a kitten sitting needs 1.09 m"]
    if gear:
        g = s["gear"]
        lines += ["", f'gear: 2 twist legs, wheels {g["wheel across, m"]} m', f'{g["track, m"]} m apart, belly {g["belly over the ground, m"]} m up',
                  (f'as made, in its pods, at {g["scale"]} of full size' if "pod, long wide high, m" in g else
                   f'unchanged, at {g["scale"]} of full size' if not g.get("leaning out, deg") and not g.get("leg made longer by, m") else
                   f'leaning out {g.get("leaning out, deg", 0):g} deg, leg +{g.get("leg made longer by, m", 0)} m'),
                  g["turning test"].replace(" of its own animation", "")]
    for i, t in enumerate(x for j, x in enumerate(lines) if x or j > 4):
        d.text((tx, 50 + 40 * i), t, font=font(28 if i else 38), fill=(24, 28, 34))
    d.rectangle((tx, h - 120, tx + 36, h - 96), outline=(60, 150, 80), width=5)
    d.text((tx + 50, h - 124), "sitting up", font=font(24), fill=(24, 28, 34))
    d.rectangle((tx, h - 84, tx + 36, h - 60), outline=(214, 140, 30), width=5)
    d.text((tx + 50, h - 88), "lying on its back", font=font(24), fill=(24, 28, 34))
    return im


codes = list(rep)
w, h = Image.open(os.path.join(PICS, f"{codes[0]}_shut.png")).size
bar, head = 150, 110
sheet = Image.new("RGB", (6 * w, head + len(codes) * (h + bar)), (18, 20, 24))
d = ImageDraw.Draw(sheet)
d.text((34, 26), "Crew cabins: a frame (dark) with two halves slotted in. Crew half light grey, gear half dark grey, fuel half tan. "
       "The gear half is a real hollow bay with two of the mod's twist gear in it; its doors are cut to the gear's own track through the skin.", font=font(40), fill=(240, 242, 246))
for r, code in enumerate(codes):
    s = rep[code]["summary"]
    y = head + r * (h + bar)
    d.rectangle((0, y, 330, y + bar), fill=(236, 178, 46))
    d.text((165, y + bar // 2), code, font=font(124), fill=(18, 20, 24), anchor="mm")
    d.text((372, y + 18), f'{rep[code]["pattern"]}   ({s["body"]})', font=font(54), fill=(240, 242, 246))
    parts = [f'crew door {s["door"]}'] + ([f'gear doors: {s["doors"]}'] if "doors" in s else [])
    if "gear" in s:
        parts.append(f'gear folds {s["gear"]["folds"]}')
    d.text((372, y + 96), "      ".join(parts), font=font(30), fill=(190, 196, 204))
    for c, (v, note) in enumerate(VIEWS if s["split"] != "none" else ONE):
        if not os.path.exists(os.path.join(PICS, f"{code}_{v}.png")):
            continue
        sheet.paste(Image.open(os.path.join(PICS, f"{code}_{v}.png")), (c * w, y + bar))
        d.text((c * w + 34, y + bar + 20), code, font=font(150), fill=(24, 28, 34))
        d.text((c * w + 34, y + bar + h - 56), note, font=font(30), fill=(40, 46, 54))
    sheet.paste(section(code, w, h), (5 * w, y + bar))
    d.text((5 * w + 34, y + bar + h - 56), "cross section, seen from behind, 1.5 m shown as 225 px in every row", font=font(26), fill=(40, 46, 54))
sheet.save(OUT)
print(OUT, sheet.size)
