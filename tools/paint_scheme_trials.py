"""
Paint scheme trials, drawn flat: one generic craft per scheme (side view, wing from above and below).

    python scheme_trials.py <out.png>

The six schemes are the palettes the six finished cockpits already wear (blender/cockpit_specs.py),
carried onto the other part families by one rule each. Nothing here is baked; it is the cheapest
picture that shows whether a whole craft reads as one aircraft.
"""
import sys

from PIL import Image, ImageDraw, ImageFont

SS = 2                                  # supersample


def srgb(lin):
    return tuple(int(round(255 * (c ** (1 / 2.2)))) for c in lin)


# name, cockpit it comes from, paint, paint2 (belly), stripe, dark (anti-glare / walkway), note
SCHEMES = [
    ("S1", "Kestrel grey", "cockpit A", (0.36, 0.39, 0.42), (0.50, 0.53, 0.56), None, (0.030, 0.030, 0.034), "two greys, no stripe"),
    ("S2", "Harrier night", "cockpit B", (0.105, 0.115, 0.125), (0.17, 0.18, 0.19), (0.62, 0.50, 0.04), (0.05, 0.05, 0.055), "near black, yellow stripe"),
    ("S3", "Albatross orbiter", "cockpit C", (0.66, 0.67, 0.66), (0.035, 0.035, 0.04), None, (0.035, 0.035, 0.04), "white over a black belly"),
    ("S4", "Heron rescue", "cockpit D", (0.70, 0.70, 0.68), (0.55, 0.56, 0.56), (0.70, 0.17, 0.02), (0.030, 0.030, 0.034), "white, grey belly, orange stripe"),
    ("S5", "Pelican transport", "cockpit E", (0.20, 0.25, 0.30), (0.48, 0.51, 0.53), (0.72, 0.56, 0.05), (0.045, 0.045, 0.05), "blue grey, pale belly, yellow stripe"),
    ("S6", "Kite slate", "cockpit G", (0.27, 0.31, 0.35), (0.46, 0.50, 0.53), None, (0.030, 0.030, 0.034), "slate over grey, no stripe"),
]
BARE = srgb((0.56, 0.57, 0.59))
HOT = srgb((0.20, 0.15, 0.11))
GLASS = (26, 30, 36)
RUBBER = (24, 24, 26)
LINE = (20, 22, 26)
BG = (196, 202, 210)
BAR = (18, 20, 26)
AMBER = (240, 176, 40)


def font(px):
    for f in ("segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(f, px)
        except OSError:
            pass
    return ImageFont.load_default()


def craft(d, ox, oy, s, sc):
    """Side view. ox, oy: nose tip on the centre line. s: px per metre."""
    name, title, src, p1, p2, st, dk, note = sc
    P1, P2, ST, DK = srgb(p1), srgb(p2), srgb(st) if st else None, srgb(dk)
    R = 1.0 * s                                           # 2 m body
    nose_l, mod_l, eng_l = 3.5 * s, 2.5 * s, 3.4 * s
    x0 = ox
    # nose: ogive, top half paint, belly paint2
    n = 60
    top, bot = [], []
    for i in range(n + 1):
        t = i / n
        r = R * (1 - (1 - t) ** 2.2) ** 0.75
        top.append((x0 + t * nose_l, oy - r)); bot.append((x0 + t * nose_l, oy + r))
    split = 0.38                                           # belly line, share of radius below centre
    def band_poly(a, b):
        return [(x, oy + (y - oy) * a) for x, y in bot] + [(x, oy + (y - oy) * b) for x, y in reversed(bot)]
    d.polygon(top + list(reversed(bot)), fill=P1)
    d.polygon(band_poly(split, 1.0), fill=P2)
    # radome tip and anti-glare panel
    d.polygon([p for p in top[:9]] + [p for p in reversed(bot[:9])], fill=DK)
    def top_y(t):
        return oy - R * (1 - (1 - t) ** 2.2) ** 0.75
    a0, a1 = 0.40, 0.72
    edge = [(x0 + (a0 + (a1 - a0) * i / 12) * nose_l, top_y(a0 + (a1 - a0) * i / 12)) for i in range(13)]
    d.polygon(edge + [(x0 + a1 * nose_l, oy - R * 0.42), (x0 + a0 * nose_l, oy - R * 0.30)], fill=DK)
    w0, w1 = 0.46, 0.68
    wedge = [(x0 + (w0 + (w1 - w0) * i / 8) * nose_l, top_y(w0 + (w1 - w0) * i / 8) + 0.07 * R) for i in range(9)]
    d.polygon(wedge + [(x0 + w1 * nose_l, oy - R * 0.50), (x0 + w0 * nose_l, oy - R * 0.40)], fill=GLASS)
    x = x0 + nose_l
    # two modules: crew, then gear
    for k in range(2):
        d.rectangle([x, oy - R, x + mod_l, oy + R], fill=P1)
        d.rectangle([x, oy + R * split, x + mod_l, oy + R], fill=P2)
        if ST:
            d.rectangle([x + 0.06 * mod_l, oy - R, x + 0.06 * mod_l + 0.16 * s, oy + R], fill=ST)
        d.line([x, oy - R, x, oy + R], fill=LINE, width=SS)
        d.line([x, oy, x + mod_l, oy], fill=LINE, width=SS)   # the split between the halves
        if k == 0:
            for w in range(3):
                wx = x + (0.30 + 0.2 * w) * mod_l
                d.rounded_rectangle([wx, oy - R * 0.62, wx + 0.26 * s, oy - R * 0.30], radius=4 * SS, fill=GLASS)
        else:
            # gear doors and a leg
            d.rectangle([x + 0.2 * mod_l, oy + R * 0.86, x + 0.8 * mod_l, oy + R], outline=LINE, width=SS)
            d.line([x + 0.5 * mod_l, oy + R, x + 0.42 * mod_l, oy + R + 0.7 * s], fill=BARE, width=5 * SS)
            d.ellipse([x + 0.42 * mod_l - 0.31 * s, oy + R + 0.45 * s, x + 0.42 * mod_l + 0.31 * s, oy + R + 1.07 * s], fill=RUBBER)
            d.ellipse([x + 0.42 * mod_l - 0.12 * s, oy + R + 0.64 * s, x + 0.42 * mod_l + 0.12 * s, oy + R + 0.88 * s], fill=BARE)
        x += mod_l
    # engine casing and nozzle
    d.rectangle([x, oy - R, x + eng_l * 0.72, oy + R], fill=P1)
    d.rectangle([x, oy + R * split, x + eng_l * 0.72, oy + R], fill=P2)
    if ST:
        d.rectangle([x + 0.44 * eng_l, oy - R, x + 0.44 * eng_l + 0.12 * s, oy + R], fill=ST)
    d.line([x, oy - R, x, oy + R], fill=LINE, width=SS)
    d.polygon([(x + 0.72 * eng_l, oy - R), (x + eng_l, oy - R * 0.72), (x + eng_l, oy + R * 0.72), (x + 0.72 * eng_l, oy + R)], fill=HOT)
    d.rectangle([x + 0.72 * eng_l, oy - R, x + 0.76 * eng_l, oy + R], fill=BARE)
    # wing root stub seen from the side, and a gear fairing under the body
    fx = x0 + nose_l + 1.35 * mod_l
    d.ellipse([fx - 1.2 * s, oy + R * 0.80, fx + 1.5 * s, oy + R * 1.45], fill=P2, outline=LINE, width=SS)
    if ST:
        d.line([fx - 0.9 * s, oy + R * 1.12, fx + 1.2 * s, oy + R * 1.12], fill=ST, width=3 * SS)
    return x + eng_l


def wing(d, ox, oy, s, sc, upper):
    """A half wing in plan. ox, oy: the root's leading edge."""
    name, title, src, p1, p2, st, dk, note = sc
    P1, P2, ST, DK = srgb(p1), srgb(p2), srgb(st) if st else None, srgb(dk)
    span, root, tip, sweep = 5.2 * s, 2.4 * s, 1.1 * s, 1.3 * s
    def pt(eta, xc):
        c = root + (tip - root) * eta
        return (ox + eta * span, oy + eta * sweep + xc * c)
    def quad(e0, e1, c0, c1, fill):
        d.polygon([pt(e0, c0), pt(e1, c0), pt(e1, c1), pt(e0, c1)], fill=fill)
    base = P1 if upper else P2
    quad(0, 1, 0, 1, base)
    quad(0, 1, 0, 0.055, BARE)                              # leading edge strip
    if ST:
        quad(0.90, 0.955, 0.055, 1, ST)                     # tip band
    if upper:
        quad(0.02, 0.16, 0.22, 0.60, DK)                    # walkway
    # control surface, a shade apart
    surf = tuple(int(c * 0.90) for c in base)
    quad(0.30, 0.86, 0.74, 1.0, surf)
    for e in (0.30, 0.86):
        d.line([pt(e, 0.74), pt(e, 1.0)], fill=LINE, width=SS)
    d.line([pt(0.30, 0.74), pt(0.86, 0.74)], fill=LINE, width=SS)
    for c in (0.18, 0.42):
        d.line([pt(0, c), pt(1, c)], fill=tuple(int(v * 0.8) for v in base), width=SS)
    for e in (0.2, 0.4, 0.6, 0.8):
        d.line([pt(e, 0.055), pt(e, 0.74)], fill=tuple(int(v * 0.8) for v in base), width=SS)
    d.polygon([pt(0, 0), pt(1, 0), pt(1, 1), pt(0, 1)], outline=LINE, width=SS)


def main(out):
    W, rowh, bar = 2800 * SS, 380 * SS, 62 * SS
    H = 70 * SS + len(SCHEMES) * (rowh + bar)
    im = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(im)
    d.rectangle([0, 0, W, 70 * SS], fill=BAR)
    d.text((16 * SS, 16 * SS), "Paint scheme trials: one craft a scheme. Cockpit, crew module, gear module, engine, gear fairing; the wing from above and from below. Flat drawings, nothing baked.", font=font(26 * SS), fill=(235, 238, 242))
    y = 70 * SS
    s = 78 * SS
    for sc in SCHEMES:
        d.rectangle([0, y, W, y + bar], fill=BAR)
        d.rectangle([0, y, 150 * SS, y + bar], fill=AMBER)
        d.text((38 * SS, y + 6 * SS), sc[0], font=font(40 * SS), fill=BAR)
        d.text((176 * SS, y + 4 * SS), f"{sc[1]}   (from {sc[2]})", font=font(30 * SS), fill=(240, 242, 245))
        d.text((176 * SS, y + 38 * SS), sc[7], font=font(17 * SS), fill=(190, 196, 204))
        y += bar
        cy = y + int(rowh * 0.44)
        craft(d, 60 * SS, cy, s, sc)
        wing(d, 1250 * SS + 60 * SS, y + 40 * SS, int(s * 1.25), sc, True)
        wing(d, 2050 * SS, y + 40 * SS, int(s * 1.25), sc, False)
        d.text((1310 * SS, y + rowh - 34 * SS), "wing, from above", font=font(18 * SS), fill=(40, 44, 50))
        d.text((2050 * SS, y + rowh - 34 * SS), "wing, from below", font=font(18 * SS), fill=(40, 44, 50))
        d.text((60 * SS, y + rowh - 34 * SS), "side view", font=font(18 * SS), fill=(40, 44, 50))
        y += rowh
    im = im.resize((W // SS, H // SS), Image.LANCZOS)
    im.save(out)
    print(out, im.size)


if __name__ == "__main__":
    main(sys.argv[1])
