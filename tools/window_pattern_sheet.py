"""
One labelled picture of the flat window patterns in blender/window_patterns.py, with the owner's
example at the top for comparison:

    python tools/window_pattern_sheet.py [out.png]

Drawn straight from the same outlines the Blender meshes are made of. The sill is toward the bottom
of each tile and the centre line runs up the middle, as a pilot standing in front of the nose sees it.
Prints each pattern's pane count, size, narrowest post and whether any panes overlap.
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, ".."))
sys.path.insert(0, os.path.join(REPO, "blender"))
import window_patterns as W                                # noqa: E402

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(REPO, "blender", "WindowPatterns_v1.png")
PX = 300                    # pixels a metre, before the picture is scaled down
TW, TH = 1040, 600          # a tile
COLS = 3
SS = 2                      # drawn at twice the size and scaled down, for smooth edges
BG, PANEL, GLASS, EDGE, TEXT, DIM = (228, 231, 235), (205, 210, 216), (38, 52, 66), (16, 22, 28), (20, 24, 28), (90, 98, 106)


def font(size):
    for name in ("segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


def wrap(draw, text, fnt, width):
    lines, cur = [], ""
    for word in text.split():
        trial = (cur + " " + word).strip()
        if draw.textlength(trial, font=fnt) > width and cur:
            lines.append(cur)
            cur = word
        else:
            cur = trial
    return lines + [cur]


def tile(draw, x0, y0, shapes, title, sub, note):
    draw.rounded_rectangle((x0 + 8 * SS, y0 + 8 * SS, x0 + (TW - 8) * SS, y0 + (TH - 8) * SS), 10 * SS, fill=PANEL)
    us = [u for s in shapes for u, _ in s]
    ws = [w for s in shapes for _, w in s]
    cx, cy = x0 + TW * SS / 2, y0 + (TH - 150) * SS / 2 + 16 * SS
    mu, mw = 0.5 * (max(us) + min(us)), 0.5 * (max(ws) + min(ws))
    k = PX * SS * min(1.0, (TW - 60) / (PX * (max(us) - min(us))), (TH - 190) / (PX * (max(ws) - min(ws))))
    for s in shapes:
        pts = [(cx - (u - mu) * k, cy - (w - mw) * k) for u, w in s]     # left of the aircraft is on the right, seen from in front
        draw.polygon(pts, fill=GLASS, outline=EDGE)
        draw.line(pts + [pts[0]], fill=EDGE, width=2 * SS, joint="curve")
    f1, f2, f3 = font(25 * SS), font(18 * SS), font(16 * SS)
    ty = y0 + (TH - 128) * SS
    draw.text((x0 + 26 * SS, ty), title, font=f1, fill=TEXT)
    draw.text((x0 + 26 * SS + draw.textlength(title + "   ", font=f1), ty + 7 * SS), sub, font=f2, fill=DIM)
    for i, line in enumerate(wrap(draw, note, f3, (TW - 52) * SS)[:3]):
        draw.text((x0 + 26 * SS, ty + (38 + 23 * i) * SS), line, font=f3, fill=DIM)


def main():
    rows = (len(W.PATTERNS) + COLS - 1) // COLS
    img = Image.new("RGB", (COLS * TW * SS, (rows + 1) * TH * SS + 70 * SS), BG)
    d = ImageDraw.Draw(img)
    d.text((26 * SS, 18 * SS), "Flat window patterns, each drawn after a real aircraft. Sill at the bottom, centre line up the middle. "
           "All to one scale unless a pattern is too wide for its tile.", font=font(21 * SS), fill=TEXT)
    ex = [W.rounded(p, [False] * len(p), W.RADIUS, 6) for p in W.EXAMPLE]
    ex = ex[:1] + [s for p in ex[1:] for s in (p, [(-u, w) for u, w in reversed(p)])]
    tile(d, TW * SS, 70 * SS, ex, "The owner's example", "five panes, 1.9 m across",
         "What it does that the first windscreens did not: one shared straight edge and one shaped edge, panes of three different "
         "widths and kinds, a slant that carries on from pane to pane, posts of one width, one corner radius.")
    for i, pat in enumerate(W.PATTERNS):
        rep = W.report(pat)
        print(pat["key"], rep)
        tile(d, (i % COLS) * TW * SS, (70 + TH * (1 + i // COLS)) * SS, W.panes(pat, seg=10),
             pat["key"].replace("_", "  "), f'{pat["aircraft"]}   |   {rep["panes"]} panes, {rep["span"]} m across', pat["note"])
    img = img.resize((img.width // SS, img.height // SS), Image.LANCZOS)
    img.save(OUT)
    print(OUT, img.size)


main()
