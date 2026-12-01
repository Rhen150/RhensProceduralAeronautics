"""
The pictures of blender/module_overview.py on one sheet, labelled.

    python tools/module_overview_sheet.py <the pictures' folder> <the sheet, .png>

A row a body diameter (2 m, 3 m, 1 m); columns: doors shut, everything open, from below with the
leaves open, and (rows with gear) the gear folded away with the leaves shut.
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

SRC, OUT = sys.argv[1], sys.argv[2]
ROWS = {
    "2m": "2 m: cockpit D Heron | frame K: crew half M over gear half Q | frame K: fuel halves O over S.   Behind, apart: frame K, inline cockpit I over fuel half S",
    "3m": "3 m: cockpit E Pelican | frame L: crew half N over gear half R | frame L: fuel halves P over T.   Behind, apart: frame L, inline cockpit J over fuel half T",
    "1m": "1 m: cockpit A Kestrel | crew cabin H.   Behind, apart: inline cockpit F",
}
COLS = [("shut", "shut, gear down"), ("open", "every door, hatch, canopy and leaf open"), ("under", "from below, open"), ("stowed", "gear folded away, leaves shut")]
W, H, PAD, HEAD = 1200, 608, 10, 34


def font(size):
    for name in ("segoeui.ttf", "arial.ttf", "DejaVuSans.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


meta = json.load(open(os.path.join(SRC, "rows.json"), encoding="utf-8")) if os.path.exists(os.path.join(SRC, "rows.json")) else {}
rows = [r for r in ROWS if os.path.exists(os.path.join(SRC, f"{r}_shut.png"))]
sheet = Image.new("RGB", (PAD + len(COLS) * (W + PAD), 60 + len(rows) * (HEAD + 26 + H + PAD)), (24, 26, 30))
d = ImageDraw.Draw(sheet)
scheme = meta.get("scheme")
d.text((PAD, 12), "ProcAeroParts modules, from the exported files" + (f", paint scheme: {scheme}" if scheme else ", paint as baked"), fill=(235, 235, 235), font=font(30))
y = 60
for r in rows:
    d.text((PAD, y + 2), ROWS[r], fill=(250, 220, 120), font=font(22))
    y += HEAD
    for i, (key, label) in enumerate(COLS):
        x = PAD + i * (W + PAD)
        path = os.path.join(SRC, f"{r}_{key}.png")
        if os.path.exists(path):
            d.text((x, y), label, fill=(200, 205, 210), font=font(18))
            sheet.paste(Image.open(path).convert("RGB").resize((W, H), Image.LANCZOS), (x, y + 26))
    y += 26 + H + PAD
os.makedirs(os.path.dirname(os.path.abspath(OUT)), exist_ok=True)
sheet.save(OUT)
print(OUT, sheet.size)
