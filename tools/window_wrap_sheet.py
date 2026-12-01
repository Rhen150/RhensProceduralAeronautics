"""
One labelled picture of the window pattern trials that blender/window_wrap.py rendered:

    python tools/window_wrap_sheet.py [pictures folder] [out.png] [C D E]

A row a trial: three-quarter view, side, front, top. Each row carries the trial's short code in
large letters (the cockpit's letter and its number in order: C1, C2 ...; the same codes
window_wrap.py puts beside the trials in Blender), and its label the numbers from wrap_report.json: how the wrap changed drawn lengths across and up, and how far the rows are from level.
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, ".."))
args = sys.argv[1:]
PICS = args[0] if len(args) > 0 else os.path.join(REPO, "blender", "renders", "window_wrap")
OUT = args[1] if len(args) > 1 else os.path.join(REPO, "blender", "WindowWrap_v1.png")
WHICH = "".join(a for a in args[2:] if len(a) == 1) or "CDE"
VIEWS = ("quarter", "side", "front", "top")       # a report may name its own (rep[key]["views"])
rep = json.load(open(os.path.join(PICS, "wrap_report.json"), encoding="utf-8"))


def font(size):
    for name in ("segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


keys = [k for k in rep if k[0] in WHICH]
w, h = Image.open(os.path.join(PICS, keys[0].replace(" ", "_", 1) + "_quarter.png")).size
bar = 150
sheet = Image.new("RGB", (4 * w, len(keys) * (h + bar)), (18, 20, 24))
d = ImageDraw.Draw(sheet)
count = {}
for k in rep:                                        # the codes run over every trial in the report, whichever are drawn
    count[k[0]] = count.get(k[0], 0) + 1
    rep[k].setdefault("code", f"{k[0]}{count[k[0]]}")     # a report of only some trials carries their codes itself
for r, k in enumerate(keys):
    X, pat = k.split(" ", 1)
    s = rep[k]["summary"]
    code = rep[k]["code"]
    y = r * (h + bar)
    d.rectangle((0, y, 330, y + bar), fill=(236, 178, 46))
    d.text((165, y + bar // 2), code, font=font(124), fill=(18, 20, 24), anchor="mm")
    d.text((372, y + 18), f'{pat.replace("_", "  ")}   on cockpit {X}', font=font(54), fill=(240, 242, 246))
    d.text((372, y + 96), f'{s["panes"]} panes      drawn lengths became  across x{s["across"][0]} to x{s["across"][1]},  '
           f'up x{s["up"][0]} to x{s["up"][1]}      rows off level: {s["off level, mean"]} deg on average, {s["off level, worst"]} at worst      '
           f'off square at worst: {s["off square, worst"]} deg', font=font(30), fill=(190, 196, 204))
    sv = s.get("pilot's view")
    if sv:                                           # a landing-window trial: what the pilot sees through the new (amber) panes
        line = (f'new panes in amber: {s["new panes"]}, {sv["share of the new glass in sight %"]}% of their glass in the pilot\'s sight'
                + (f',  looking {sv["looking down, deg"][0]} to {sv["looking down, deg"][1]} deg down,  '
                   f'{sv["round from ahead, deg"][0]} to {sv["round from ahead, deg"][1]} deg round from straight ahead' if "looking down, deg" in sv else ""))
        d.rectangle((372, y + 92, 4 * w, y + bar), fill=(18, 20, 24))
        d.text((372, y + 96), line, font=font(30), fill=(236, 178, 46))
    for c, v in enumerate(rep[k].get("views", VIEWS)):
        sheet.paste(Image.open(os.path.join(PICS, f"{X}_{pat}_{v}.png")), (c * w, y + bar))
        d.text((c * w + 34, y + bar + 20), code, font=font(150), fill=(24, 28, 34))
sheet.save(OUT)
print(OUT, sheet.size)
