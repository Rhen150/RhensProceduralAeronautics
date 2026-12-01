"""
One sheet of blender/cockpit_kittens.py's pictures: python tools/cockpit_kittens_sheet.py [<renders dir>] [<out.png>]
Three across: each cockpit from ahead of its left side, its name over it.
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
BL = os.path.normpath(os.path.join(HERE, "..", "blender"))
src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(BL, "renders", "cockpits_kittens")
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(BL, "Cockpits_kittens_v1.png")
parts = json.load(open(os.path.join(BL, "out", "cockpits", "cockpits.json"), encoding="utf-8"))
parts.update(json.load(open(os.path.join(BL, "out", "modules", "modules.json"), encoding="utf-8")))
have = [X for X in "ABCDEGFIJHMN" if os.path.exists(os.path.join(src, X + ".png"))]
W, H, cols = 1600, 1000, 3
rows = (len(have) + cols - 1) // cols
sheet = Image.new("RGB", (cols * W, rows * (H + 70)), (18, 18, 20))
d = ImageDraw.Draw(sheet)
try:
    font = ImageFont.truetype("segoeui.ttf", 40)
except OSError:
    font = ImageFont.load_default()
for i, X in enumerate(have):
    c = parts[X]
    x, y = (i % cols) * W, (i // cols) * (H + 70)
    crew = len(c.get("seats", []))
    d.text((x + 24, y + 12), f"{c['name']}   {c['title']}   ({crew} kitten{'s' if crew != 1 else ''})", fill=(240, 222, 160), font=font)
    sheet.paste(Image.open(os.path.join(src, X + ".png")).convert("RGB").resize((W, H)), (x, y + 70))
sheet.save(out)
print(out, sheet.size, have)
