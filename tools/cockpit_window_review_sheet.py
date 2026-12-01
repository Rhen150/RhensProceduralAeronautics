"""
One sheet a cockpit of blender/cockpit_window_review.py's pictures, and one of all of them from the side.

    python tools/cockpit_window_review_sheet.py <pictures dir> [<label>]

Writes <dir>/sheet_<X>.png (side and quarter over front, top and rear quarter) and <dir>/sheet_sides.png.
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

src = sys.argv[1]
label = sys.argv[2] if len(sys.argv) > 2 else ""
NAMES = {"A": "Kestrel", "B": "Harrier", "C": "Albatross", "D": "Heron", "E": "Pelican", "G": "Kite", "F": "Inline 1 m", "I": "Inline 2 m", "J": "Inline 3 m"}
try:
    font = ImageFont.truetype("segoeui.ttf", 34)
except OSError:
    font = ImageFont.load_default()
have = [X for X in "ABCDEGFIJ" if os.path.exists(os.path.join(src, f"{X}_side.png"))]
W, H = 1500, 800
for X in have:
    sheet = Image.new("RGB", (2 * W, 2 * H + 50), (16, 16, 18))
    d = ImageDraw.Draw(sheet)
    d.text((16, 4), f"{NAMES[X]}   {label}", fill=(240, 222, 160), font=font)
    for i, tag in enumerate(("side", "quarter", "top", "rear_quarter")):
        p = os.path.join(src, f"{X}_{tag}.png")
        if os.path.exists(p):
            sheet.paste(Image.open(p).convert("RGB"), ((i % 2) * W, 50 + (i // 2) * H))
    f = os.path.join(src, f"{X}_front.png")
    if os.path.exists(f):
        im = Image.open(f).convert("RGB").resize((W // 3, H // 3))
        sheet.paste(im, (W - W // 3 - 8, 50 + H - H // 3 - 8))
    sheet.save(os.path.join(src, f"sheet_{X}.png"))
cols = 2
rows = (len(have) + cols - 1) // cols
sides = Image.new("RGB", (cols * W, rows * (H + 50)), (16, 16, 18))
d = ImageDraw.Draw(sides)
for i, X in enumerate(have):
    x, y = (i % cols) * W, (i // cols) * (H + 50)
    d.text((x + 16, y + 4), f"{NAMES[X]}   {label}", fill=(240, 222, 160), font=font)
    sides.paste(Image.open(os.path.join(src, f"{X}_side.png")).convert("RGB"), (x, y + 50))
sides.save(os.path.join(src, "sheet_sides.png"))
print(src, have)
