"""
The inside of a cockpit: seats, instrument panels, sticks and yokes, pedestals, operator consoles,
and the detail laid on the cabin walls and floor. A basic interior, sized for kittens.

Everything is placed from the seats' eye points (the game's seat point is the kitten's eye point,
see cockpit_specs.py), so moving a seat moves its controls with it.

Two levels, like the shell. "game": plain boxes with one chamfer where the outline would otherwise
look cut from card. "bake": the same boxes rounded, plus what only the textures carry: screens,
gauges, switches, belts, buckles, bolts. That detail stands at most 14 mm off its surface, inside the
bake's reach.

Faces are tagged {"kind": "kit", "mat": <palette name>}.
"""
import math
import random

import bmesh
from mathutils import Matrix, Vector

import cockpit_geo as G

_sec = {}


def inner_outline(spec, x):
    """The cabin's inside outline at station x, left half, as (y, z) points from the top down."""
    key = (spec["name"], round(x, 2))
    if key not in _sec:
        pts = G.section(spec["shape"], round(x, 2), 240, inset=spec["wall"])
        _sec[key] = pts[:121]
    return _sec[key]


def half_width(spec, x, z):
    """How far the cabin reaches sideways at station x and height z (0 if z is outside the cabin)."""
    pts = inner_outline(spec, x)
    best = 0.0
    for (y0, z0), (y1, z1) in zip(pts, pts[1:]):
        if (z0 - z) * (z1 - z) <= 0 and z0 != z1:
            t = (z0 - z) / (z0 - z1)
            best = max(best, y0 + (y1 - y0) * t)
    return best


def ceiling(spec, x, y):
    """The cabin's inside height at station x, y off the centre line."""
    pts = inner_outline(spec, x)
    top = max(p[1] for p in pts)
    for (y0, z0), (y1, z1) in zip(pts, pts[1:]):
        if z0 < top - 2.0:
            break
        if (y0 - abs(y)) * (y1 - abs(y)) <= 0 and y0 != y1 and z1 >= 0.5 * (top + min(p[1] for p in pts)) - 0.2:
            t = (y0 - abs(y)) / (y0 - y1)
            return z0 + (z1 - z0) * t
    return top


def floor_at(spec, x):
    """The floor's height at station x: the floor plane, or the cabin's own bottom where the nose has risen above it."""
    z = max(spec["floor"], min(p[1] for p in inner_outline(spec, x)))
    # Not in the very bottom of a round cabin, where it is no wider than a pencil: the pedals and the stick's foot
    # stood 7 to 10 cm through the belly of the lowered fighters there (owner_reshape.py, 2026-11-28). The floor is where
    # the cabin is 0.20 m wide, if that is less than 15 cm up.
    for _ in range(30):
        if half_width(spec, x, z) >= 0.10:
            break
        z += 0.005
    return z


class Kit:
    def __init__(self, spec, lod):
        self.spec, self.lod, self.bm = spec, lod, bmesh.new()
        self.bake = lod == "bake"
        self.rng = random.Random(hash(spec["name"]) & 0xFFFF)
        self.M = Matrix.Identity(4)
        self.low_cut = None          # while a seat is made: the floor's height in its frame; nothing of it goes under that

    def t(self, mat):
        return G.tag("kit", mat=mat)

    def box(self, size, loc, mat, rot=(0, 0, 0), r=0.0, soft=False):
        """
        A box at loc (in the current frame). r: how round its edges are in the bake source. soft: keep
        one chamfer in the game mesh as well (cushions, shrouds); otherwise the game mesh is a plain box.
        """
        if self.low_cut is not None and loc[2] - 0.5 * size[2] < self.low_cut + 0.002:
            # A seat put low for a kitten's head (owner_reshape.py) stands on a floor that is higher than its frame is
            # deep: whatever of it would go under the floor is cut off there.
            top = loc[2] + 0.5 * size[2]
            bot = self.low_cut + 0.002
            if top - bot < 0.015:
                return None             # no room under it at all: the kitten sits on the floor's liner there (the Kite, the Harrier)
            size = (size[0], size[1], top - bot)
            loc = (loc[0], loc[1], 0.5 * (top + bot))
        # Nothing through the round of the belly. With the floor put low for lowered seats (owner_reshape.py) a console
        # or a desk standing on it reached 0.19 m through the Albatross's hull where the hull turns in under it. An
        # upright box whose foot is wider than the cabin there is cut off where the cabin is wide enough for it.
        if rot == (0, 0, 0) and abs(self.M[2][2] - 1.0) < 1e-6 and size[2] > 0.03:
            cs_ = [self.M @ Vector((loc[0] + sx * 0.5 * size[0], loc[1] + sy * 0.5 * size[1], loc[2])) for sx in (-1, 0, 1) for sy in (-1, 1)]
            zb = self.M[2][3] + loc[2] - 0.5 * size[2]
            top = self.M[2][3] + loc[2] + 0.5 * size[2]
            up = 0.0
            while zb + up < top - 0.02 and any(abs(c.y) > half_width(self.spec, c.x, zb + up) + 0.002 for c in cs_ if half_width(self.spec, c.x, top - 0.01) > 0.0):
                up += 0.01
            if up > 0.0:
                if any(abs(c.y) > half_width(self.spec, c.x, zb + up) + 0.002 for c in cs_ if half_width(self.spec, c.x, top - 0.01) > 0.0):
                    pass                                # too wide even at its top: left as it is, for poke_report to name
                else:
                    size = (size[0], size[1], size[2] - up)
                    loc = (loc[0], loc[1], loc[2] + 0.5 * up)
        r = min(r, 0.45 * min(size))
        if self.bake:
            bev, seg = r, 3
        else:
            bev, seg = (r if soft else 0.0), 1
        return G.box(self.bm, size, self.M @ G.place(loc, rot), self.t(mat), bevel=bev, segments=seg)

    def cyl(self, r0, r1, depth, loc, mat, rot=(0, 0, 0), sides=None):
        sides = sides or (20 if self.bake else 10)
        return G.cylinder(self.bm, r0, r1, depth, self.M @ G.place(loc, rot), self.t(mat), sides=sides)

    def detail(self):
        return self.bake

    # ------------------------------------------------------------------ seats

    def seat(self, s, style):
        """
        A seat, given by its eye point. A fighter's is narrower and stops at the shoulders: behind and
        above that the cabin is the inside of a canopy that is closing in, and a full-size seat back
        stood 11 cm through it.
        """
        spec = self.spec
        eye = Vector(s["eye"])
        if s.get("lying"):
            # A couch: the same cushions laid on their back, the kitten facing up with its head aft. For a cabin too
            # low to sit up in (the 1 m cabin, the 2 m crew half). The seat's own +X (the way it faces) is turned
            # to point up and its up to point aft; the back rest then lies 0.36 m under the seat point, on a low frame.
            self.M = G.place(eye, (0, -90.0, s.get("yaw", 0.0)))
            w = 0.50
            self.box((0.46, w, 0.09), (-0.02, 0, -0.660), "cushion", r=0.030, soft=True)
            self.box((0.09, w - 0.02, 0.56), (-0.275, 0, -0.340), "cushion", r=0.030, soft=True)
            self.box((0.10, 0.34, 0.26), (-0.275, 0, 0.000), "cushion", r=0.035, soft=True)
            self.box((0.035, w + 0.04, 1.10), (-0.340, 0, -0.230), "seatframe", r=0.010)
            for sg in (1, -1):
                self.box((0.13, 0.030, 0.36), (-0.21, sg * (0.5 * w + 0.012), -0.560), "seatframe", r=0.012)
            if self.detail():
                for sg in (1, -1):
                    self.box((0.010, 0.050, 0.52), (-0.222, sg * 0.095, -0.330), "belt", r=0.002)
                self.box((0.060, 0.070, 0.014), (-0.215, 0, -0.560), "buckle", r=0.004)
            return
        self.M = G.place(eye, (0, 0, s.get("yaw", 0.0)))
        floor = floor_at(spec, eye.x) - eye.z
        fighter = style == "fighter"
        w = 0.44 if fighter else 0.50
        # A seat put low for a kitten's head (owner_reshape.py) sits in the round bottom of the cabin, where the cabin is
        # narrower than the seat: its pan corners stood 0.25 m through the wall (A, B, G, 2026-11-28). The seat stops
        # where the cabin is wide enough for it, and in a cabin too narrow even under the cushion's top it is narrower.
        if floor > -0.752 or min(half_width(spec, eye.x + dx, eye.z - 0.705) for dx in (-0.25, 0.0, 0.21)) < 0.5 * w + 0.01:
            narrow = lambda z: min(half_width(spec, eye.x + dx, z) for dx in (-0.30, -0.12, 0.0, 0.21))
            b = max(eye.z - 0.705, floor + eye.z)
            top = eye.z - 0.615 - 0.02
            while b < top and narrow(b) < 0.5 * w + 0.01:
                b += 0.005
            if narrow(b) < 0.5 * w + 0.01:
                w = max(0.14, 2.0 * narrow(b) - 0.03)
            floor = max(floor, b - eye.z)
            self.low_cut = floor
        else:
            self.low_cut = None
        self.box((0.46, w, 0.09), (-0.02, 0, -0.660), "cushion", r=0.030, soft=True)
        self.box((0.09, w - 0.02, 0.56), (-0.275, 0, -0.340), "cushion", rot=(0, -10, 0), r=0.030, soft=True)
        head = (0.10, 0.28, 0.22) if fighter else (0.10, 0.34, 0.26)
        self.box(head, (-0.300, 0, 0.000), "cushion", rot=(0, -4, 0), r=0.035, soft=True)
        self.box((0.52, w + 0.05, min(0.045, max(0.012, -0.705 - floor))), (-0.03, 0, 0.5 * (-0.705 + max(-0.750, floor))), "seatframe", r=0.005)
        if fighter:
            self.box((0.035, w, 0.60), (-0.335, 0, -0.370), "seatframe", rot=(0, -10, 0), r=0.010)
        else:
            self.box((0.035, w + 0.04, 0.74), (-0.340, 0, -0.300), "seatframe", rot=(0, -10, 0), r=0.010)
        for sg in (1, -1):
            self.box((0.40, 0.030, 0.13), (-0.05, sg * (0.5 * w + 0.012), -0.640), "seatframe", r=0.012)
        # The frame under the cushion, 0.75 under the seat point, or as far as the floor lets it go: a seat put lower for a
        # kitten's head (owner_reshape.py) stands its frame on the floor 0.71 under the seat point.
        base = max(-0.750, floor)
        if fighter:
            for sg in (1, -1):
                self.box((0.040, 0.040, 0.66), (-0.385, sg * 0.13, -0.40), "stick", rot=(0, -10, 0), r=0.006)
            if base - floor > 0.01:
                self.box((0.36, 0.40, base - floor), (-0.10, 0, 0.5 * (base + floor)), "seatframe", r=0.012)
            self.box((0.030, 0.11, 0.035), (0.205, 0, -0.615), "yellow", r=0.010)
        else:
            if base - floor - 0.03 > 0.01:
                self.box((0.20, 0.24, base - floor - 0.03), (-0.06, 0, 0.5 * (base + floor) + 0.015), "stick", r=0.010)
                self.box((0.44, 0.48, 0.03), (-0.06, 0, floor + 0.015), "seatframe", r=0.008)
            for sg in (1, -1):
                self.box((0.30, 0.045, 0.035), (-0.10, sg * 0.292, -0.47), "seatframe", r=0.012, soft=False)
                self.box((0.035, 0.035, 0.14), (-0.22, sg * 0.292, -0.55), "seatframe", r=0.008)
        if self.detail():
            for sg in (1, -1):
                self.box((0.010, 0.050, 0.52), (-0.222, sg * 0.095, -0.330), "belt", rot=(0, -10, 0), r=0.002)
            self.box((0.30, 0.050, 0.010), (-0.04, 0.15, -0.611), "belt", rot=(0, 0, 18), r=0.002)
            self.box((0.30, 0.050, 0.010), (-0.04, -0.15, -0.611), "belt", rot=(0, 0, -18), r=0.002)
            self.box((0.060, 0.070, 0.014), (0.10, 0, -0.609), "buckle", r=0.004)
            for z in (-0.56, -0.24):
                for sg in (1, -1):
                    self.cyl(0.010, 0.010, 0.006, (-0.316, sg * (0.5 * w - 0.03), z), "buckle", rot=(0, 80, 0), sides=8)
        self.low_cut = None

    # ------------------------------------------------------------------ controls

    def stick(self, eye, yaw=0.0, side=0.0):
        self.M = G.place(eye, (0, 0, yaw))
        floor = floor_at(self.spec, eye[0] + 0.4) - eye[2]
        z0 = max(floor, -0.86)
        top = -0.36
        self.cyl(0.055, 0.035, 0.07, (0.40, side, z0 + 0.035), "grip", sides=10 if not self.bake else 20)
        self.cyl(0.013, 0.013, top - z0 - 0.07, (0.40, side, 0.5 * (top + z0 + 0.07)), "stick", sides=8 if not self.bake else 14)
        self.cyl(0.024, 0.020, 0.13, (0.395, side, top + 0.045), "grip", rot=(0, -8, 0), sides=8 if not self.bake else 16)
        if self.detail():
            self.box((0.022, 0.018, 0.012), (0.375, side, top + 0.105), "red", r=0.003)
            self.cyl(0.007, 0.007, 0.010, (0.372, side + 0.012, top + 0.075), "switch", rot=(0, -98, 0), sides=8)

    def yoke(self, eye, yaw=0.0):
        self.M = G.place(eye, (0, 0, yaw))
        floor = floor_at(self.spec, eye[0] + 0.5) - eye[2]
        self.box((0.05, 0.06, -0.42 - floor), (0.52, 0, 0.5 * (-0.42 + floor)), "stick", rot=(0, 0, 0), r=0.010)
        self.box((0.14, 0.05, 0.05), (0.46, 0, -0.42), "stick", r=0.012)
        self.box((0.035, 0.30, 0.035), (0.40, 0, -0.42), "grip", r=0.012)
        for sg in (1, -1):
            self.box((0.035, 0.035, 0.13), (0.40, sg * 0.15, -0.37), "grip", r=0.012)
        if self.detail():
            self.box((0.012, 0.07, 0.05), (0.380, 0, -0.42), "panel", r=0.004)
            self.box((0.016, 0.014, 0.014), (0.385, 0.15, -0.31), "red", r=0.003)

    def pedals(self, eye, yaw=0.0):
        self.M = G.place(eye, (0, 0, yaw))
        floor = floor_at(self.spec, eye[0] + 0.85) - eye[2]
        for sg in (1, -1):
            self.box((0.02, 0.09, 0.13), (0.74, sg * 0.12, floor + 0.13), "stick", rot=(0, 25, 0), r=0.006)
            self.box((0.16, 0.025, 0.025), (0.80, sg * 0.12, floor + 0.07), "seatframe", rot=(0, -20, 0), r=0.005)

    def throttle(self, loc, levers=1, mat="console"):
        """A quadrant: a low box with levers, at loc in the world frame."""
        self.M = G.place(loc)
        self.box((0.20, 0.03 + 0.045 * levers, 0.05), (0, 0, 0.025), mat, r=0.008)
        for i in range(levers):
            y = (i - 0.5 * (levers - 1)) * 0.045
            self.box((0.012, 0.012, 0.11), (0.02, y, 0.095), "stick", rot=(0, 18, 0), r=0.003)
            self.box((0.035, 0.032, 0.030), (0.038, y, 0.150), "grip", rot=(0, 18, 0), r=0.008)
        if self.detail():
            self.box((0.16, 0.004 + 0.045 * levers, 0.003), (0, 0, 0.0505), "panel", r=0.0)

    # ------------------------------------------------------------------ panels

    def face(self, w, h, style):
        """
        The instruments on a panel face, in the current frame: the face is the plane x = 0, w wide
        along y and h tall along z, seen from -x. Bake source only.
        """
        if not self.detail():
            return
        rng = self.rng
        screens = ["screen", "screen3", "screen2"]

        def screen(y, z, sw, sh, mat):
            self.box((0.006, sw + 0.024, sh + 0.024), (-0.003, y, z), "bezel", r=0.003)
            self.box((0.008, sw, sh), (-0.004, y, z), mat, r=0.0)
            for k in range(5):
                self.box((0.010, 0.012, 0.008), (-0.005, y - 0.4 * sw + k * 0.2 * sw, z - 0.5 * sh - 0.022), "knob", r=0.002)

        def gauge(y, z, r):
            self.cyl(r + 0.006, r + 0.004, 0.008, (-0.004, y, z), "bezel", rot=(0, -90, 0), sides=20)
            self.cyl(r, r, 0.009, (-0.0045, y, z), "gauge", rot=(0, -90, 0), sides=20)
            a = rng.uniform(0, 360)
            self.box((0.011, 0.004, r * 0.85), (-0.0055, y - 0.42 * r * math.sin(math.radians(a)), z + 0.42 * r * math.cos(math.radians(a))), "needle", rot=(a, 0, 0))

        def switches(y, z, n, step=0.024, vertical=False):
            for k in range(n):
                d = (k - 0.5 * (n - 1)) * step
                yy, zz = (y, z + d) if vertical else (y + d, z)
                kind = rng.random()
                if kind < 0.55:
                    self.box((0.016, 0.007, 0.007), (-0.008, yy, zz), "switch", rot=(0, rng.choice((-20, 20)), 0), r=0.002)
                elif kind < 0.85:
                    self.cyl(0.008, 0.007, 0.012, (-0.006, yy, zz), "knob", rot=(0, -90, 0), sides=10)
                else:
                    self.box((0.008, 0.012, 0.012), (-0.004, yy, zz), rng.choice(("red", "yellow", "lamp")), r=0.002)

        def plate(y, z, pw, ph):
            self.box((0.003, pw, ph), (-0.0015, y, z), "console", r=0.0)
            for sy in (-1, 1):
                for sz in (-1, 1):
                    self.cyl(0.004, 0.004, 0.005, (-0.0025, y + sy * (0.5 * pw - 0.010), z + sz * (0.5 * ph - 0.010)), "switch", rot=(0, -90, 0), sides=6)

        if style == "fighter":
            sw = min(0.20, 0.42 * w)
            sh = min(0.17, 0.55 * h)
            screen(0.0, 0.10 * h, sw, sh, "screen")
            if w > 0.50:
                for sg in (1, -1):
                    gauge(sg * (0.5 * sw + 0.075), 0.22 * h, 0.034)
                    gauge(sg * (0.5 * sw + 0.075), -0.08 * h, 0.028)
            switches(0.0, -0.40 * h, max(3, int((w - 0.08) / 0.03)), 0.026)
            for sg in (1, -1):
                self.box((0.008, 0.030, 0.016), (-0.004, sg * (0.5 * w - 0.035), 0.38 * h), "red" if sg > 0 else "yellow", r=0.002)
        elif style == "wso":
            sw = min(0.26, 0.40 * w)
            sh = min(0.20, 0.60 * h)
            for sg in (1, -1):
                screen(sg * (0.5 * sw + 0.022), 0.08 * h, sw, sh, "screen3" if sg > 0 else "screen")
            switches(0.0, -0.42 * h, max(4, int((w - 0.08) / 0.03)), 0.026)
        elif style == "desk":
            sw = 0.5 * w - 0.05
            sh = min(0.24, h - 0.12)
            for sg, m in ((1, "screen"), (-1, "screen3")):
                screen(sg * (0.25 * w), 0.5 * h - 0.5 * sh - 0.035, sw, sh, m)
            switches(0.0, -0.5 * h + 0.035, max(4, int((w - 0.06) / 0.028)), 0.026)
        else:                                   # a wide two-pilot panel
            n = 4 if w > 1.5 else (3 if w > 1.0 else 2)
            sw = min(0.24, (w - 0.20) / n - 0.05)
            sh = min(0.20, 0.52 * h)
            pitch = sw + 0.05
            for k in range(n):
                y = (k - 0.5 * (n - 1)) * pitch * (1.0 if n < 4 else 1.0)
                if n == 4 and abs(k - 1.5) < 1:
                    y += math.copysign(0.03, k - 1.5)
                screen(y, 0.14 * h, sw, sh, screens[k % 3] if k not in (0, n - 1) else "screen")
            edge = 0.5 * n * pitch + 0.03
            room = 0.5 * w - edge
            if room > 0.10:
                for sg in (1, -1):
                    gauge(sg * (edge + 0.05), 0.22 * h, 0.034)
                    gauge(sg * (edge + 0.05), 0.00 * h, 0.030)
                    if room > 0.20:
                        gauge(sg * (edge + 0.135), 0.22 * h, 0.030)
                        plate(sg * (edge + 0.135), -0.02 * h, 0.07, 0.09)
            cols = max(6, int((w - 0.10) / 0.032))
            switches(0.0, -0.36 * h, cols, min(0.03, (w - 0.10) / cols))
            switches(0.0, -0.44 * h, cols // 2, 0.03)

    def panel(self, x, z0, z1, mat="panel", style="fighter", margin=0.012, shroud=0.13, tilt=14.0, width=None):
        """An instrument panel across the cabin at station x, from height z0 to z1, leaning back at the top."""
        spec = self.spec
        zm = 0.5 * (z0 + z1)
        lean = math.tan(math.radians(tilt)) * 0.5 * (z1 - z0)
        hw = min(half_width(spec, x + dx, z) for dx in (-lean, 0.0, lean + 0.06) for z in (z0 + 0.01, zm, z1, z1 + 0.03)) - margin
        if width:
            hw = min(hw, 0.5 * width)
        if hw < 0.10:
            return
        h = (z1 - z0) / math.cos(math.radians(tilt))
        self.M = G.place((x, 0, zm), (0, tilt, 0))
        self.box((0.05, 2 * hw, h), (0.025, 0, 0), mat, r=0.008)
        self.face(2 * hw - 0.03, h - 0.03, style)
        if shroud > 0:
            sw = min(min(half_width(spec, x + dx, z1 + 0.03) for dx in (-shroud, 0.0, 0.08)) - margin, hw + 0.02)
            self.M = G.place((x, 0, z1), (0, 0, 0))
            self.box((shroud + 0.07, 2 * max(sw, 0.1), 0.025), (-0.5 * shroud + 0.035 + 0.5 * math.tan(math.radians(tilt)) * (z1 - z0), 0, 0.012), "panel", r=0.010, soft=True)

    def side_console(self, x0, x1, top, sg, depth=0.15):
        """A console along one wall from station x0 to x1, its top at height `top`. sg: +1 left, -1 right."""
        spec = self.spec
        low = max(max(floor_at(spec, x) for x in (x0, x1)), top - 0.30)
        hw = min(half_width(spec, x, z) for x in (x0, 0.5 * (x0 + x1), x1) for z in (top + 0.02, low + 0.01))
        # In a cabin much wider than a fighter's (an inline cockpit in a 2 m or 3 m half) a console on the wall is out
        # of the pilot's reach, and its throttle stood through the 2 m half's wall: "console_reach" is how far out it may stand.
        hw = min(hw, spec["kit"].get("console_reach", hw))
        if top - low < 0.06:
            return None
        if hw < depth + 0.12:
            return None
        y = sg * (hw - 0.5 * depth - 0.014)
        self.M = Matrix.Identity(4)
        self.box((x1 - x0, depth, top - low), (0.5 * (x0 + x1), y, 0.5 * (top + low)), "console", r=0.010)
        if self.detail():
            n = max(2, int((x1 - x0) / 0.16))
            for k in range(n):
                cx = x0 + (k + 0.5) * (x1 - x0) / n
                self.box(((x1 - x0) / n - 0.012, depth - 0.02, 0.003), (cx, y, top + 0.0015), "panel", r=0.0)
                rows = self.rng.choice((1, 2))
                for r_ in range(rows):
                    for j in range(4):
                        px = cx + (j - 1.5) * 0.028
                        py = y + (r_ - 0.5 * (rows - 1)) * 0.04
                        if self.rng.random() < 0.6:
                            self.box((0.007, 0.007, 0.014), (px, py, top + 0.008), "switch", rot=(0, self.rng.choice((-20, 20)), 0), r=0.002)
                        else:
                            self.cyl(0.008, 0.007, 0.012, (px, py, top + 0.007), "knob", sides=10)
        return y

    def pedestal(self, x0, x1, top, width=0.26, levers=2):
        spec = self.spec
        self.M = Matrix.Identity(4)
        low = max(floor_at(spec, x0), floor_at(spec, x1))
        self.box((x1 - x0, width, top - low), (0.5 * (x0 + x1), 0, 0.5 * (top + low)), "console", r=0.012)
        self.throttle((x1 - 0.20, 0, top), levers=levers, mat="panel")
        if self.detail():
            self.M = Matrix.Identity(4)
            n = max(1, int((x1 - x0 - 0.36) / 0.13))
            for k in range(n):
                cx = x0 + 0.04 + (k + 0.5) * (x1 - x0 - 0.38) / n
                self.box(((x1 - x0 - 0.38) / n - 0.012, width - 0.03, 0.003), (cx, 0, top + 0.0015), "panel", r=0.0)
                for j in range(5):
                    py = (j - 2) * 0.04
                    if self.rng.random() < 0.5:
                        self.cyl(0.010, 0.008, 0.014, (cx, py, top + 0.008), "knob", sides=10)
                    else:
                        self.box((0.016, 0.022, 0.006), (cx, py, top + 0.004), self.rng.choice(("switch", "lamp", "yellow")), r=0.002)

    def overhead(self, x, length, width):
        spec = self.spec
        z = min(ceiling(spec, x + sx, sy) for sx in (-0.5 * length, 0.5 * length) for sy in (0.0, 0.5 * width)) - 0.008
        self.M = Matrix.Identity(4)
        self.box((length, width, 0.05), (x, 0, z - 0.025), "panel", r=0.008)
        if self.detail():
            nx, ny = max(2, int(length / 0.11)), max(2, int(width / 0.11))
            for i in range(nx):
                for j in range(ny):
                    cx = x + (i - 0.5 * (nx - 1)) * (length - 0.04) / nx
                    cy = (j - 0.5 * (ny - 1)) * (width - 0.04) / ny
                    self.box((length / nx - 0.02, width / ny - 0.02, 0.003), (cx, cy, z - 0.0515), "console", r=0.0)
                    for k in range(3):
                        if self.rng.random() < 0.6:
                            self.box((0.007, 0.007, 0.014), (cx + (k - 1) * 0.026, cy, z - 0.058), "switch", rot=(0, self.rng.choice((-20, 20)), 0), r=0.002)
                        else:
                            self.cyl(0.007, 0.008, 0.010, (cx + (k - 1) * 0.026, cy, z - 0.057), self.rng.choice(("knob", "knob", "lamp")), sides=8)
        return z

    def desk(self, s, width=0.70):
        """An operator's station, ahead of the seat the way it faces: a cabinet, a keyboard shelf and a screen housing."""
        spec = self.spec
        eye = Vector(s["eye"])
        self.M = G.place(eye, (0, 0, s.get("yaw", 0.0)))
        floor = floor_at(spec, eye.x) - eye.z
        top = -0.44
        self.box((0.30, width, top - floor), (0.70, 0, 0.5 * (top + floor)), "console", r=0.012)
        self.box((0.24, width - 0.10, 0.03), (0.47, 0, top - 0.015), "console", r=0.008)
        self.box((0.13, width, 0.40), (0.745, 0, top + 0.20), "console", rot=(0, 12, 0), r=0.014)
        hold = self.M.copy()
        self.M = hold @ G.place((0.68, 0, top + 0.215), (0, 12, 0))
        self.face(width - 0.04, 0.37, "desk")
        self.M = hold
        if self.detail():
            self.box((0.13, width - 0.26, 0.012), (0.46, 0.05, top + 0.006), "panel", r=0.003)
            for i in range(4):
                for j in range(11):
                    self.box((0.020, 0.026, 0.006), (0.415 + i * 0.03, 0.05 + (j - 5) * 0.036, top + 0.015), "knob", r=0.002)
            self.cyl(0.022, 0.022, 0.012, (0.46, -0.5 * width + 0.13, top + 0.006), "knob", sides=14)
            self.cyl(0.017, 0.014, 0.014, (0.46, -0.5 * width + 0.13, top + 0.017), "red", sides=14)


def build(spec, lod):
    k = Kit(spec, lod)
    style = spec["kit"]["style"]
    seats = spec["seats"]
    pilots = [s for s in seats if s["role"] == "pilot"]
    ops = [s for s in seats if s["role"] == "operator"]
    for s in seats:
        k.seat(s, style)
    if style == "cabin":
        # A crew cabin: the seats, and against the back wall a pair of lockers with a bottle between them.
        x0, x1 = spec["cabin"]
        floor = spec["floor"]
        k.M = Matrix.Identity(4)
        hw = half_width(spec, x0 + 0.14, floor + 0.36)
        w = min(0.42, 0.5 * hw)
        if w > 0.16 and spec["kit"].get("lockers", True):
            for sg in (1, -1):
                y = sg * min(hw - 0.5 * w - 0.03, 0.5 * w + 0.07)
                k.box((0.22, w, 0.34), (x0 + 0.13, y, floor + 0.18), "console", r=0.012)
                if k.detail():
                    k.box((0.004, w - 0.05, 0.27), (x0 + 0.242, y, floor + 0.18), "panel", r=0.0)
                    k.cyl(0.008, 0.008, 0.012, (x0 + 0.250, y - sg * (0.5 * w - 0.06), floor + 0.18), "switch", rot=(0, 90, 0), sides=10)
            k.cyl(0.045, 0.045, 0.26, (x0 + 0.09, 0.0, floor + 0.15), "red", sides=12)
            k.cyl(0.018, 0.012, 0.05, (x0 + 0.09, 0.0, floor + 0.305), "bezel", sides=8)
    elif style == "fighter":
        for s, px, pstyle in [(pilots[0], spec["kit"]["panel_x"], "fighter")] + [(o, spec["kit"]["panel2_x"], "wso") for o in ops]:
            eye = Vector(s["eye"])
            k.panel(px, max(eye.z - 0.60, floor_at(spec, px) + 0.05), eye.z - 0.17, style=pstyle, shroud=0.12)
            if pstyle == "fighter":
                k.stick(eye)
                k.pedals(eye)
            else:
                k.stick(eye, side=-0.0)
            top = eye.z - 0.47
            # "console_to": where the side consoles end, if not at the panel. The jump jet's stop beside the seat:
            # ahead of there the wall under the rail is a ground window, and a console would stand in it.
            cx1 = spec["kit"].get("console_to", px - 0.02) if pstyle == "fighter" else px - 0.02
            for sg in (1, -1):
                y = k.side_console(eye.x - 0.42, cx1, top, sg, depth=0.13)
                if y is not None and sg > 0 and pstyle == "fighter":
                    k.throttle((min(eye.x + 0.20, cx1 - 0.09), y, top), levers=1, mat="panel")
    else:
        eye = Vector(pilots[0]["eye"])
        px = spec["kit"]["panel_x"]
        drop = spec["kit"].get("panel_drop", 0.16)
        k.panel(px, eye.z - drop - 0.46, eye.z - drop, style="wide", shroud=0.16, tilt=12.0)
        k.pedestal(eye.x - 0.18, px + 0.02, eye.z - 0.50, width=min(0.30, 2 * abs(eye.y) - 0.60 + 0.02), levers=2 if style == "utility" else 4)
        k.overhead(eye.x + 0.10, 0.62, min(0.46, 1.2 * abs(eye.y)))
        for s in pilots:
            e = Vector(s["eye"])
            if spec["kit"].get("sidestick"):
                sg = 1 if e.y > 0 else -1
                y = k.side_console(e.x - 0.30, px - 0.05, e.z - 0.46, sg, depth=0.14)
                if y is not None:
                    k.M = Matrix.Identity(4)
                    k.cyl(0.020, 0.016, 0.12, (e.x + 0.22, y, e.z - 0.40), "grip", rot=(0, -6, 0))
            else:
                k.yoke(e)
            k.pedals(e)
        for o in ops:
            k.desk(o, width=spec["kit"].get("desk_w", 0.70))
    return k.bm


def poke_report(spec, bm):
    """How many kit points stand outside the cabin (through a wall or the floor), and the worst of them in metres."""
    worst, count = 0.0, 0
    for v in bm.verts:
        x, y, z = v.co
        over = max(abs(y) - half_width(spec, x, z), spec["floor"] - z)
        if half_width(spec, x, z) == 0.0:
            over = max(over, 0.02)
        if over > 0.002:
            count += 1
            worst = max(worst, over)
    return count, round(worst, 3)


def lay_inside(spec, pieces):
    """Frames and stringers on the cabin wall, plates and screws on the floor, a door on the back wall. Bake source only."""
    obs = [ob for name, ob in pieces.items() if name.endswith("_in")]
    if not obs:
        return None
    joined = G.join(obs, "liner all")
    wall = G.Surface(joined, kinds={"liner", "facet_in"})
    flr = G.Surface(joined, kinds={"floor"})
    back = G.Surface(joined, kinds={"bulkhead"})
    bm = bmesh.new()
    rib_t, seam_t, bolt_t, plate_t = G.tag("detail", mat="rib"), G.tag("detail", mat="seam"), G.tag("detail", mat="fastener"), G.tag("detail", mat="liner2")
    scale = spec["D"]
    rw, rh = 0.016 + 0.006 * scale, 0.008 + 0.004 * scale
    rib = [(-rw, 0.0008), (-0.45 * rw, rh), (0.45 * rw, rh), (rw, 0.0008)]
    stringer = [(-0.6 * rw, 0.0008), (-0.25 * rw, 0.6 * rh), (0.25 * rw, 0.6 * rh), (0.6 * rw, 0.0008)]
    groove = [(-0.005, 0.0014), (-0.0018, 0.0003), (0.0018, 0.0003), (0.005, 0.0014)]
    x0, x1 = spec["cabin"]
    floor = spec["floor"]
    step = 0.42 if scale < 1.5 else 0.55
    n = max(2, int((x1 - x0 - 0.3) / step))

    def mid(x):
        pts = inner_outline(spec, x)
        return 0.5 * (max(p[1] for p in pts) + floor)

    # A hatch or door is one clean piece inside as well: no frame or stringer runs across it. (A canopy keeps
    # its bows: they are what its glass sits in.)
    om = spec.get("_on_mover") if spec.get("mover", {}).get("view") != "both" else None

    def off_hatch(hits):
        return [None if (h is None or (om and om(h[0]))) else h for h in hits]

    for i in range(n + 1):
        x = x0 + 0.15 + i * (x1 - x0 - 0.30) / n
        hits = off_hatch([wall.radial(x, 2 * math.pi * j / 240.0, mid(x), inward=False) for j in range(241)])
        for run in G.runs(hits):
            run = G.resample(run, 0.03)
            if len(run) > 3:
                G.sweep(bm, run, rib, rib_t)
                for p, nr in G.resample(run, 0.11)[1:-1]:
                    G.dome(bm, p + nr * (rh - 0.0004), nr, 0.004 + 0.001 * scale, 0.0012, 0.0006, bolt_t, sides=6)
    for deg in spec.get("stringers", (38.0, 72.0, 100.0)):
        for sg in (1, -1):
            hits = []
            m = int((x1 - x0) / 0.03)
            for i in range(m + 1):
                x = x0 + 0.02 + (x1 - x0 - 0.04) * i / m
                hits.append(wall.radial(x, math.radians(deg) * sg, mid(x), inward=False))
            for run in G.runs(off_hatch(hits)):
                if len(run) > 3:
                    G.sweep(bm, G.resample(run, 0.03), stringer, rib_t)
    # the floor: plates with a seam between them and a screw at each corner
    hwmax = max(half_width(spec, x, floor + 0.01) for x in (x0 + 0.2, 0.5 * (x0 + x1), x1 - 0.2))
    lanes = [0.0] + [sg * v for v in (0.32, 0.64, 0.96, 1.28) if v < hwmax - 0.08 for sg in (1, -1)]
    for y in lanes:
        m = int((x1 - x0) / 0.03)
        hits = [flr.cast((x0 + (x1 - x0) * i / m, y, floor + 0.5), (0, 0, -1)) for i in range(m + 1)]
        for run in G.runs(hits):
            G.sweep(bm, run, groove, seam_t)
    nx = max(2, int((x1 - x0) / 0.60))
    for i in range(1, nx):
        x = x0 + (x1 - x0) * i / nx
        m = int(2 * hwmax / 0.03) + 2
        hits = [flr.cast((x, -hwmax + 2 * hwmax * j / m, floor + 0.5), (0, 0, -1)) for j in range(m + 1)]
        for run in G.runs(hits):
            G.sweep(bm, run, groove, seam_t)
        for y in lanes:
            for dx in (-0.03, 0.03):
                for dy in (-0.03, 0.03):
                    h = flr.cast((x + dx, y + dy, floor + 0.5), (0, 0, -1))
                    if h:
                        G.dome(bm, h[0], h[1], 0.006, 0.001, 0.0005, bolt_t, sides=6)
    # the back wall: a door to the rest of the craft
    pts_all = inner_outline(spec, x0 + 0.01)
    topz = max(p[1] for p in pts_all)
    dw = min(0.36, 0.55 * half_width(spec, x0 + 0.01, 0.5 * (topz + floor)))
    dz0, dz1 = floor + 0.06, min(topz - 0.12, floor + 1.25)
    outline = G.rounded([(-dw, dz0), (dw, dz0), (dw, dz1), (-dw, dz1)], 0.10, 8)
    dense = []
    for i in range(len(outline)):
        a, b = Vector(outline[i]), Vector(outline[(i + 1) % len(outline)])
        kk = max(1, int((b - a).length / 0.02))
        dense += [a.lerp(b, j / kk) for j in range(kk)]
    hits = [back.cast((x0 + 0.4, p.x, p.y), (-1, 0, 0)) for p in dense]
    hits = [h for h in hits if h and abs(h[0].x - x0) < 0.02]
    if len(hits) > 8:
        frame = [(-0.022, 0.0008), (-0.012, 0.009), (0.012, 0.009), (0.022, 0.0008)]
        G.sweep(bm, [(h[0], h[1]) for h in hits], frame, rib_t, shut=True)
        for p, nr in G.resample([(h[0], h[1]) for h in hits] + [(hits[0][0], hits[0][1])], 0.09)[:-1]:
            G.dome(bm, p + nr * 0.0086, nr, 0.005, 0.0012, 0.0006, bolt_t, sides=6)
        c = Vector((x0, 0.0, 0.5 * (dz0 + dz1)))
        G.cylinder(bm, 0.075, 0.075, 0.012, G.place(c + Vector((0.007, 0, 0)), (0, 90, 0)), bolt_t, sides=20)
        G.cylinder(bm, 0.050, 0.050, 0.014, G.place(c + Vector((0.008, 0, 0)), (0, 90, 0)), plate_t, sides=20)
        G.box(bm, (0.012, 0.15, 0.022), G.place(c + Vector((0.013, 0, 0)), (20, 0, 0)), bolt_t, bevel=0.004)
    wall.free()
    flr.free()
    back.free()
    G.drop(joined)
    return bm
