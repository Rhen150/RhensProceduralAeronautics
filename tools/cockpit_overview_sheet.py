"""
One labelled sheet of the cockpits from the pictures blender/cockpit_overview.py renders:

    python tools/cockpit_overview_sheet.py [pictures folder] [out.png]

Top: all of them in a row. Then a row a cockpit: outside, the other side, the canopy or door turned
open about its hinge, the cabin with the shell taken away, and the view from the first pilot's eyes. Each row is labelled from cockpits.json.
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, ".."))
sys.path.insert(0, os.path.join(REPO, "blender"))
import cockpit_set as CS                                # noqa: E402

PICS = sys.argv[1] if len(sys.argv) > 1 else os.path.join(REPO, "blender", "renders", CS.STAGE[1])
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(REPO, "blender", "Cockpits_overview.png")
data = json.load(open(os.path.join(REPO, "blender", *CS.STAGE, CS.MERGED), encoding="utf-8"))
KIND = {"A": "high speed", "B": "high speed", "C": "high speed", "D": "utility", "E": "utility", "G": "utility, jump jet"}


def font(size):
    for name in ("segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


W, H, LABEL = 700, 445, 54
cols = ("outside", "outside2", "open", "cabin", "seat")
line = Image.open(os.path.join(PICS, "lineup.png")).convert("RGB")
lh = int(len(cols) * W * line.height / line.width)
sheet = Image.new("RGB", (len(cols) * W, lh + len(data) * (H + LABEL)), (18, 20, 24))
sheet.paste(line.resize((len(cols) * W, lh), Image.LANCZOS), (0, 0))
d = ImageDraw.Draw(sheet)
d.text((16, 10), "ProcAeroParts cockpits, as exported (game meshes with their baked textures)", fill=(255, 255, 255), font=font(26))
y = lh
for X in sorted(data):
    c = data[X]
    sheets = ", ".join(f"{k.split('_', 1)[1]} {v['size']}" for k, v in c["sheets"].items())
    text = (f"{X}  {c['name']}: {c['title']}   |   {KIND[X]}   |   {c['pilots']} pilot{'s' if c['pilots'] > 1 else ''}"
            + (f", {c['operators']} operator{'s' if c['operators'] > 1 else ''}" if c["operators"] else "")
            + f"   |   {c['diameter']:g} m base, {c['length']:.1f} m long   |   {c['triangles']:,} triangles   |   sheets: {sheets}")
    d.text((16, y + 12), text, fill=(235, 235, 200), font=font(22))
    for i, v in enumerate(cols):
        path = os.path.join(PICS, f"{X}_{v}.png")
        if os.path.exists(path):
            sheet.paste(Image.open(path).convert("RGB").resize((W, H), Image.LANCZOS), (i * W, y + LABEL))
    y += H + LABEL
sheet.save(OUT)
print(OUT, sheet.size)
