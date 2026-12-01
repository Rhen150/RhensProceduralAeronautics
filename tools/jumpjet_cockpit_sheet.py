"""
One labelled picture of the jump jet cockpit trials that blender/jumpjet_cockpit.py rendered:

    python tools/jumpjet_cockpit_sheet.py [pictures folder] [out.png]

A row a trial: three-quarter view, side, front, and from below. Each row carries the trial's code
(G1, G2, G3: the same codes that lie beside the trials in Blender) and the view angles from
jumpjet_report.json. The ground windows are the amber panes.
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, ".."))
args = sys.argv[1:]
PICS = args[0] if len(args) > 0 else os.path.join(REPO, "blender", "renders", "jumpjet_cockpit")
OUT = args[1] if len(args) > 1 else os.path.join(REPO, "blender", "JumpJetCockpit_v1.png")
VIEWS = (("quarter", "from the front"), ("side", "side, front to the left"), ("front", "front"), ("under", "from below"))
rep = json.load(open(os.path.join(PICS, "jumpjet_report.json"), encoding="utf-8"))


def font(size):
    for name in ("segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


codes = list(rep)
w, h = Image.open(os.path.join(PICS, f"{codes[0]}_quarter.png")).size
bar, head = 150, 110
sheet = Image.new("RGB", (4 * w, head + len(codes) * (h + bar)), (18, 20, 24))
d = ImageDraw.Draw(sheet)
d.text((34, 26), "Jump jet cockpit: one pilot, 1 m base. Low canopy rail for the view over the side; ground windows in amber. "
       "Plain body with the glazing drawn on it, nothing cut.", font=font(40), fill=(240, 242, 246))
for r, code in enumerate(codes):
    s = rep[code]["summary"]
    v = s["view"]
    y = head + r * (h + bar)
    d.rectangle((0, y, 330, y + bar), fill=(236, 178, 46))
    d.text((165, y + bar // 2), code, font=font(124), fill=(18, 20, 24), anchor="mm")
    d.text((372, y + 18), f'{rep[code]["pattern"]}   ({s["body"]})', font=font(54), fill=(240, 242, 246))
    parts = [f'view down over the side {v["over the side, deg down"]} deg, over the nose {v["over the nose, deg down"]} deg']
    for kind in ("low side pane", "underside pane"):
        if kind in v:
            parts.append(f'through the {kind}s {v[kind]["deg down"][0]} to {v[kind]["deg down"][1]} deg down, '
                         f'{v[kind]["deg round from ahead"][0]} to {v[kind]["deg round from ahead"][1]} deg round from ahead')
    d.text((372, y + 96), "      ".join(parts) + "      (geometry only: no cabin yet)", font=font(30), fill=(236, 178, 46))
    for c, (vn, note) in enumerate(VIEWS):
        sheet.paste(Image.open(os.path.join(PICS, f"{code}_{vn}.png")), (c * w, y + bar))
        d.text((c * w + 34, y + bar + 20), code, font=font(150), fill=(24, 28, 34))
        d.text((c * w + 34, y + bar + h - 56), note, font=font(30), fill=(40, 46, 54))
sheet.save(OUT)
print(OUT, sheet.size)
