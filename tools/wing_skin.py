"""
Paints the procedural wing's texture sheet: albedo, normal and AoRoughMetal, plus the two maps a
paint scheme is recoloured from (which paint each texel wears, and its shading).

    python tools/wing_skin.py [--out <folder>] [--scheme <name>] [--all] [--schemes] [--size 2048]

--schemes is what the game's files need besides the plain sheet: every other scheme's albedo, and an ORM map of
its own for a scheme whose leading edge is painted where the plain wing's is bare metal (harrier, albatross). Run
tools/gen_wing_assets.py after it: that script lists a scheme only when its sheet is there.

A wing is rebuilt by the game at whatever size the player asks for, so its sheet is laid out in
shares, not metres (src/ProcAeroParts/Geometry/WingSkin.cs: keep the numbers below in step; a test
holds them there). Across: span share, root at the left. Down: round the section, unfolded about
the leading edge: upper trailing edge at the top of a chart, leading edge in the middle, lower
trailing edge at the bottom. The panel has one chart, its moving surface another, and a dark strip
at the foot takes the end faces and the cove.

Because panels are joined end to end to make a longer wing, nothing here belongs to a root or a
tip: no walkway, no tip band. What runs along the span (the leading-edge skin, the stripe behind
it, the spar lines) carries on from one panel into the next.

Everything is drawn in texels, and wide enough to survive: a line under about 2.5 texels bakes or
filters to dashes (docs/parts/13_bake_detail.md).
"""
import argparse
import os

import numpy as np
from PIL import Image, ImageFilter

U0, U1 = 0.005, 0.995
PANEL = (0.005, 0.685)
SURFACE = (0.705, 0.955)
EDGE = (0.965, 0.995)

# Which paint a texel wears. A scheme gives each a colour; the shading map does the rest.
ID_EDGE, ID_PAINT, ID_BELLY, ID_STRIPE, ID_LEAD, ID_SURF, ID_SURF_BELLY = 0, 1, 2, 3, 4, 5, 6

LE_SHARE = 0.045            # the leading-edge skin, share of chord, both surfaces
STRIPE = (0.052, 0.078)     # the stripe behind it, upper surface
BARE = (0.56, 0.57, 0.59)

# name: paint, belly, stripe or None, leading edge (colour, roughness, metal), edge strip
SCHEMES = {
    "plain":     ((0.70, 0.70, 0.68), (0.55, 0.56, 0.56), None, (BARE, 0.38, 1.0)),
    "kestrel":   ((0.36, 0.39, 0.42), (0.50, 0.53, 0.56), None, (BARE, 0.38, 1.0)),
    "harrier":   ((0.105, 0.115, 0.125), (0.17, 0.18, 0.19), (0.62, 0.50, 0.04), ((0.05, 0.05, 0.055), 0.60, 0.0)),
    "albatross": ((0.66, 0.67, 0.66), (0.035, 0.035, 0.04), None, ((0.085, 0.085, 0.09), 0.60, 0.0)),
    "heron":     ((0.70, 0.70, 0.68), (0.55, 0.56, 0.56), (0.70, 0.17, 0.02), (BARE, 0.38, 1.0)),
    "pelican":   ((0.20, 0.25, 0.30), (0.48, 0.51, 0.53), (0.72, 0.56, 0.05), (BARE, 0.38, 1.0)),
    "kite":      ((0.27, 0.31, 0.35), (0.46, 0.50, 0.53), None, (BARE, 0.38, 1.0)),
}
EDGE_COLOUR = (0.06, 0.065, 0.07)


def srgb(lin):
    lin = np.clip(lin, 0.0, 1.0)
    return np.where(lin <= 0.0031308, lin * 12.92, 1.055 * np.power(lin, 1 / 2.4) - 0.055)


def noise(n, rng, blur):
    """Soft noise in -1..1, the same statistics whatever the blur."""
    a = rng.random((n, n)).astype(np.float32)
    im = Image.fromarray((a * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(blur))
    b = np.asarray(im).astype(np.float32)
    b = (b - b.mean()) / max(b.std(), 1e-6)
    return np.clip(b / 2.5, -1, 1)


class Sheet:
    def __init__(self, n, seed=7):
        self.n = n
        self.rng = np.random.default_rng(seed)
        y, x = np.mgrid[0:n, 0:n].astype(np.float32)
        self.px, self.py = x, y
        self.u, self.v = (x + 0.5) / n, (y + 0.5) / n
        self.ids = np.full((n, n), 255, np.uint8)
        self.height = np.zeros((n, n), np.float32)      # in "depths": 1 is a full panel groove
        self.shade = np.ones((n, n), np.float32)        # multiplies the paint
        self.ao = np.ones((n, n), np.float32)
        self.rough_add = np.zeros((n, n), np.float32)
        self.share = np.clip((self.u - U0) / (U1 - U0), 0, 1)
        self.across = (U1 - U0) * n                      # texels across the span

    def chart(self, band):
        """For a chart's rows: the mask, the chord share (0 leading edge), the upper side, texels per chord."""
        v0, v1 = band
        m = (self.v >= v0) & (self.v < v1) & (self.u >= U0) & (self.u < U1)
        w = 2.0 * (self.v - v0) / (v1 - v0)
        return m, np.abs(1.0 - w), w < 1.0, (v1 - v0) * self.n / 2.0

    def groove(self, mask, dist, width=1.35, depth=1.0, dark=0.30, soft=5.0):
        """A panel line where dist (texels) is 0: cut into the height, darkened, with grime either side."""
        g = np.exp(-(dist / width) ** 2) * mask
        self.height -= depth * g
        self.shade *= 1.0 - dark * np.exp(-(dist / (width * 0.8)) ** 2) * mask
        self.shade *= 1.0 - 0.07 * np.exp(-(dist / soft) ** 2) * mask
        self.ao *= 1.0 - 0.35 * g
        self.rough_add += 0.10 * np.exp(-(dist / soft) ** 2) * mask

    def fasteners(self, mask, across, along, pitch=24.0, radius=2.6, phase=0.5):
        """A row of flush fasteners: where `across` (texels from the row) is 0, every `pitch` texels of `along`."""
        a = np.mod(along + phase * pitch, pitch) - pitch / 2.0
        r2 = (across ** 2 + a ** 2) / radius ** 2
        dot = np.clip(1.0 - r2, 0, 1) * mask
        self.height -= 0.45 * dot
        self.shade *= 1.0 - 0.16 * (dot > 0.15)
        self.ao *= 1.0 - 0.2 * dot


def paint(n=2048):
    s = Sheet(n)
    # ------------------------------------------------------------------ the panel
    m, chord, upper, vpx = s.chart(PANEL)
    span_px = s.share * s.across
    chord_px = chord * vpx
    lower = ~upper
    s.ids[m & upper] = ID_PAINT
    s.ids[m & lower] = ID_BELLY
    s.ids[m & (chord < LE_SHARE)] = ID_LEAD
    s.ids[m & upper & (chord >= STRIPE[0]) & (chord < STRIPE[1])] = ID_STRIPE

    # Spars: lines at a chord share. The first is the leading-edge skin's own edge, on both surfaces.
    s.groove(m, np.abs(chord - LE_SHARE) * vpx)
    s.fasteners(m & (chord > LE_SHARE), (chord - LE_SHARE) * vpx - 8.0, span_px)
    for share, side in ((0.25, upper), (0.62, upper), (0.30, lower), (0.70, lower)):
        d = (chord - share) * vpx
        s.groove(m & side, np.abs(d))
        s.fasteners(m & side, d - 8.0, span_px)
        s.fasteners(m & side, d + 8.0, span_px, phase=0.0)
    # Ribs: lines at a span share, from the leading-edge skin to the trailing edge. Eight bays above, six below.
    for count, side in ((8, upper), (6, lower)):
        for k in range(1, count):
            d = (s.share - k / count) * s.across
            body = m & side & (chord > LE_SHARE)
            s.groove(body, np.abs(d))
            s.fasteners(body, d - 8.0, chord_px)
            s.fasteners(body, d + 8.0, chord_px, phase=0.0)
    # The leading-edge skin is in lengths: a butt joint every fourth of the span, no fasteners.
    for k in range(1, 4):
        s.groove(m & (chord < LE_SHARE), np.abs(s.share - k / 4) * s.across, width=1.2, depth=0.6, dark=0.2)
    # Access panels underneath: one in each of four bays, between the spars.
    for k in range(4):
        cx, cy = (0.14 + 0.24 * k) * s.across, 0.50 * vpx
        hx, hy, rad = 0.035 * s.across, 0.085 * vpx, 14.0
        qx, qy = np.abs(span_px - cx) - (hx - rad), np.abs(chord_px - cy) - (hy - rad)
        sd = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - rad
        body = m & lower
        s.groove(body, np.abs(sd), width=1.3, depth=0.8, dark=0.28, soft=3.5)
        # Fasteners round it, 7 texels inside the cut: along the straight sides, and one in each corner.
        ix, iy = hx - 7.0, hy - 7.0
        pts = [(sx * (ix - 4.0), sy * (iy - 4.0)) for sx in (-1, 1) for sy in (-1, 1)]
        for t in np.arange(-(ix - rad), ix - rad + 1e-3, max((ix - rad) * 2 / max(round((ix - rad) * 2 / 20.0), 1), 1.0)):
            pts += [(t, -iy), (t, iy)]
        for t in np.arange(-(iy - rad), iy - rad + 1e-3, max((iy - rad) * 2 / max(round((iy - rad) * 2 / 20.0), 1), 1.0)):
            pts += [(-ix, t), (ix, t)]
        for dx, dy in pts:
            r2 = ((span_px - cx - dx) ** 2 + (chord_px - cy - dy) ** 2) / 2.4 ** 2
            dot = np.clip(1.0 - r2, 0, 1) * body
            s.height -= 0.45 * dot
            s.shade *= 1.0 - 0.16 * (dot > 0.15)
    # The trailing edge: a narrow strip that reads as the closing member.
    s.groove(m, np.abs(chord - 0.975) * vpx, width=1.2, depth=0.5, dark=0.18, soft=3.0)

    # ------------------------------------------------------------------ the moving surface
    ms, schord, supper, svpx = s.chart(SURFACE)
    s.ids[ms & supper] = ID_SURF
    s.ids[ms & ~supper] = ID_SURF_BELLY
    schord_px = schord * svpx
    for k in (1, 2):
        d = (s.share - k / 3) * s.across
        body = ms & (schord > 0.14)
        s.groove(body, np.abs(d))
        s.fasteners(body, d - 8.0, schord_px)
        s.fasteners(body, d + 8.0, schord_px, phase=0.0)
    d = (schord - 0.14) * svpx                         # the nose skin's edge, just behind the round nose
    s.groove(ms, np.abs(d))
    s.fasteners(ms & (schord > 0.14), d - 8.0, span_px)
    d = (schord - 0.56) * svpx
    s.groove(ms, np.abs(d))
    s.fasteners(ms, d - 8.0, span_px)
    s.fasteners(ms, d + 8.0, span_px, phase=0.0)
    # A trim tab let into the trailing edge.
    tab = ms & (schord > 0.72)
    for edge in (0.40, 0.60):
        s.groove(tab, np.abs(s.share - edge) * s.across, width=1.6, depth=1.2, dark=0.4, soft=3.0)
    s.groove(ms & (s.share > 0.40) & (s.share < 0.60), np.abs(schord - 0.72) * svpx, width=1.6, depth=1.2, dark=0.4, soft=3.0)
    # The round nose sits in the cove's shade.
    s.shade *= np.where(ms, 1.0 - 0.22 * np.clip(1.0 - schord / 0.10, 0, 1), 1.0)

    # ------------------------------------------------------------------ the edge strip
    me = (s.v >= EDGE[0]) & (s.v < EDGE[1]) & (s.u >= U0) & (s.u < U1)
    s.ids[me] = ID_EDGE

    # ------------------------------------------------------------------ wear
    rng = s.rng
    broad = noise(n, rng, 60.0)
    mid = noise(n, rng, 9.0)
    fine = noise(n, rng, 1.2)
    # Streaks run back along the chord: noise that changes fast along the span and slowly along the chord.
    col = rng.random(n).astype(np.float32)
    col = np.convolve(col, np.ones(9) / 9, mode="same") + 0.6 * np.convolve(rng.random(n).astype(np.float32), np.ones(41) / 41, mode="same")
    streak = np.tile(col[None, :], (n, 1))
    streak = np.asarray(Image.fromarray((np.clip(streak / streak.max(), 0, 1) * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(2.5))).astype(np.float32) / 255.0
    streak = (streak - streak.mean()) / max(streak.std(), 1e-6)
    painted = m | ms
    aft = np.where(m, np.clip((chord - 0.2) / 0.8, 0, 1), np.where(ms, np.clip(schord, 0, 1), 0.0))
    under = np.where(m, lower, np.where(ms, ~supper, False))
    amount = np.where(under, 0.055, 0.035)
    s.shade *= np.where(painted, 1.0 + 0.035 * broad + 0.018 * mid + 0.010 * fine, 1.0)
    s.shade *= np.where(painted, 1.0 - amount * aft * np.clip(0.55 + 0.6 * streak + 0.35 * mid, 0, 1.6), 1.0)
    s.rough_add += np.where(painted, 0.05 * broad + 0.03 * fine + 0.06 * aft * np.clip(streak, 0, 1), 0.0)
    # The leading-edge skin is rubbed bright along the span.
    lead = m & (chord < LE_SHARE)
    row = rng.random(n).astype(np.float32)
    rub = np.tile(np.convolve(row, np.ones(2) / 2, mode="same")[:, None], (1, n))
    s.shade *= np.where(lead, 0.93 + 0.10 * rub + 0.03 * fine, 1.0)
    s.rough_add += np.where(lead, 0.10 * (rub - 0.5), 0.0)
    return s


def pad(a, filled):
    """Carries each chart's edge rows and columns out into the gaps, so filtering never pulls in a blank."""
    a = a.copy()
    n = a.shape[0]
    rows = np.where(filled.any(axis=1))[0]
    cols = np.where(filled.any(axis=0))[0]
    c0, c1 = cols[0], cols[-1]
    a[:, :c0] = a[:, c0:c0 + 1]
    a[:, c1 + 1:] = a[:, c1:c1 + 1]
    has = np.zeros(n, bool); has[rows] = True
    nearest = np.zeros(n, int)
    last = rows[0]
    for y in range(n):
        if has[y]: last = y
        nearest[y] = last
    nxt = rows[-1]
    for y in range(n - 1, -1, -1):
        if has[y]: nxt = y
        if not has[y] and abs(nxt - y) < abs(y - nearest[y]): nearest[y] = nxt
    return a[nearest]


def normal_map(height, strength=1.5):
    hx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) / 2.0
    hy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) / 2.0   # down the image
    # Green is up the image, as Blender bakes it and as every baked part of the mod has it.
    nx, ny, nz = -hx * strength, hy * strength, np.ones_like(height)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    return np.stack([nx / ln, ny / ln, nz / ln], axis=-1)


def colours(s, scheme):
    paint_c, belly, stripe, (lead_c, lead_r, lead_m) = SCHEMES[scheme]
    n = s.n
    col = np.zeros((n, n, 3), np.float32)
    rough = np.full((n, n), 0.46, np.float32)
    metal = np.zeros((n, n), np.float32)
    table = {
        ID_EDGE: (EDGE_COLOUR, 0.62, 0.0),
        ID_PAINT: (paint_c, 0.46, 0.0),
        ID_BELLY: (belly, 0.50, 0.0),
        ID_STRIPE: (stripe if stripe else paint_c, 0.45, 0.0),
        ID_LEAD: (lead_c, lead_r, lead_m),
        ID_SURF: (tuple(c * 0.88 for c in paint_c), 0.47, 0.0),
        ID_SURF_BELLY: (tuple(c * 0.88 for c in belly), 0.50, 0.0),
    }
    for i, (c, r, mt) in table.items():
        k = s.ids == i
        col[k] = c
        rough[k] = r
        metal[k] = mt
    return col, rough, metal


def write(s, scheme, out, stem="ProcAeroParts_wing", data_maps=True, orm_too=False):
    filled = s.ids != 255
    col, rough, metal = colours(s, scheme)
    shade = pad(s.shade, filled)
    alb = pad(col, filled) * shade[..., None]
    Image.fromarray((srgb(alb) * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, f"{stem}_albedo.png"))
    if not data_maps and not orm_too:
        return
    orm = np.stack([pad(s.ao, filled), np.clip(pad(rough + s.rough_add, filled), 0.05, 1.0), pad(metal, filled)], axis=-1)
    Image.fromarray((np.clip(orm, 0, 1) * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, f"{stem}_orm.png"))
    if not data_maps:
        return
    nrm = normal_map(pad(s.height, filled))
    Image.fromarray(((nrm * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, f"{stem}_normal.png"))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=None)
    ap.add_argument("--scheme", default="plain")
    ap.add_argument("--all", action="store_true", help="also every scheme's albedo, and the id and shading maps")
    ap.add_argument("--schemes", action="store_true", help="every other scheme's albedo, and its ORM where that differs from plain's")
    ap.add_argument("--size", type=int, default=2048)
    a = ap.parse_args()
    here = os.path.dirname(os.path.abspath(__file__))
    out = a.out or os.path.normpath(os.path.join(here, "..", "src", "ProcAeroParts.Ksa", "Textures"))
    os.makedirs(out, exist_ok=True)
    s = paint(a.size)
    write(s, a.scheme, out)
    print(f"wing sheet, scheme {a.scheme}, {a.size} px -> {out}")
    if a.schemes:
        for name in SCHEMES:
            if name == a.scheme:
                continue
            # roughness and metal are the same in every scheme but on the leading edge (colours)
            own = SCHEMES[name][3][1:] != SCHEMES[a.scheme][3][1:]
            write(s, name, out, stem=f"ProcAeroParts_wing_{name}", data_maps=False, orm_too=own)
            print("  ", name, "with its own ORM" if own else "")
    if a.all:
        filled = s.ids != 255
        Image.fromarray(pad(s.ids, filled)).save(os.path.join(out, "ProcAeroParts_wing_paintid.png"))
        Image.fromarray((np.clip(pad(s.shade, filled), 0, 1) * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, "ProcAeroParts_wing_shade.png"))
        for name in SCHEMES:
            write(s, name, out, stem=f"ProcAeroParts_wing_{name}", data_maps=False)
            print("  ", name)


if __name__ == "__main__":
    main()
