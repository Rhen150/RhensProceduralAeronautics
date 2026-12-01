"""Tiles blender/renders/cat_<Type>_<part>__<pose>.png into one sheet per part type, rows = parts,
columns = poses, with captions. Run with any Python that has Pillow.

    python tools/contact_sheet.py [blender/renders]
"""
import os
import re
import sys
from collections import defaultdict

from PIL import Image, ImageDraw

folder = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "blender", "renders")
pat = re.compile(r"(cat|cut)_(\w+?)_(.+)__(\w+)\.png$")
groups = defaultdict(lambda: defaultdict(dict))
for name in sorted(os.listdir(folder)):
    m = pat.match(name)
    if m:
        kind, t, part, pose = m.groups()
        groups[t + ("_cutaway" if kind == "cut" else "")][part][pose] = os.path.join(folder, name)

for t, parts in groups.items():
    order = ["rest", "down", "deployed", "compressed", "quarter", "half", "three_quarter", "stowed", "up"]
    poses = []
    for d in parts.values():
        for p in d:
            if p not in poses:
                poses.append(p)
    poses.sort(key=lambda p: order.index(p) if p in order else len(order))
    w, h, cap = 640, 480, 26
    sheet = Image.new("RGB", (w * len(poses), (h + cap) * len(parts)), (40, 40, 44))
    draw = ImageDraw.Draw(sheet)
    for r, (part, d) in enumerate(parts.items()):
        for c, pose in enumerate(poses):
            if pose in d:
                sheet.paste(Image.open(d[pose]).convert("RGB").resize((w, h)), (c * w, r * (h + cap) + cap))
            draw.text((c * w + 8, r * (h + cap) + 6), f"{part}  [{pose}]", fill=(235, 235, 235))
    out = os.path.join(folder, f"sheet_{t}.png")
    sheet.save(out)
    print(out)
