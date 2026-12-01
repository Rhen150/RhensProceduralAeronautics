"""
One labelled picture of the inline cockpit trials that blender/inline_cockpit.py rendered:

    python tools/inline_cockpit_sheet.py [pictures folder] [out.png]

A row a trial: three-quarter view from the front, side, three-quarter view from the back, top, and
the piece by itself from a little below. Each row carries the trial's code in large letters (F1, F2,
F3: the same codes that lie beside the trials in Blender) and the numbers from inline_report.json.
Orange discs are a whole body's two joining faces; a top half has none, it stands in a frame (dark)
over a plain lower half (tan).
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, ".."))
args = sys.argv[1:]
PICS = args[0] if len(args) > 0 else os.path.join(REPO, "blender", "renders", "inline_cockpit_v2")
OUT = args[1] if len(args) > 1 else os.path.join(REPO, "blender", "InlineCockpit_v2.png")
VIEWS = (("quarter", "from the front"), ("side", "side, front to the left"), ("rear", "from the back"), ("top", "top, front downward"),
         ("alone", "the piece by itself, from below"))
rep = json.load(open(os.path.join(PICS, "inline_report.json"), encoding="utf-8"))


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
sheet = Image.new("RGB", (5 * w, head + len(codes) * (h + bar)), (18, 20, 24))
d = ImageDraw.Draw(sheet)
d.text((34, 26), "Inline cockpits, canopy on top after the Su-7. 2 m and 3 m: the top half only, standing in the modular frame over a plain lower half. "
       "1 m: a whole body. Glazing drawn on, nothing cut.", font=font(40), fill=(240, 242, 246))
for r, code in enumerate(codes):
    s = rep[code]["summary"]
    y = head + r * (h + bar)
    d.rectangle((0, y, 330, y + bar), fill=(236, 178, 46))
    d.text((165, y + bar // 2), code, font=font(124), fill=(18, 20, 24), anchor="mm")
    d.text((372, y + 18), f'{rep[code]["pattern"]}   ({s["body"]})', font=font(54), fill=(240, 242, 246))
    pl = s["pilot"]
    d.text((372, y + 96), f'{s["panes"]} panes      glass {s["glass length, m"]} m long, {s["glass width, m"]} m wide      '
           f'canopy stands {s["canopy top above the body, m"]} m above the body      '
           + (f'a pilot sits up in it, {pl["to spare, m"]} m to spare under the canopy' if pl["sits up"] else f'a pilot does NOT sit up in it: {-pl["to spare, m"]} m short'),
           font=font(30), fill=(190, 196, 204))
    for c, (v, note) in enumerate(VIEWS):
        sheet.paste(Image.open(os.path.join(PICS, f"{code}_{v}.png")), (c * w, y + bar))
        d.text((c * w + 34, y + bar + 20), code, font=font(150), fill=(24, 28, 34))
        d.text((c * w + 34, y + bar + h - 56), note, font=font(30), fill=(40, 46, 54))
sheet.save(OUT)
print(OUT, sheet.size)
