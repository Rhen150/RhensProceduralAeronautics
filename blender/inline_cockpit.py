"""
An inline cockpit: a body with a joining face at BOTH ends, so parts stack in front of it and behind
it, and the canopy on top. The owner asked for it on 2026-11-26: "one with a front node and a back
node so the canopy is on top", then "su-7, 2m, 3m". The Sukhoi Su-7 has its air intake in the nose,
so its cockpit sits inline behind the nose with the canopy standing on top of a round fuselage.

This file is the LOOK ONLY, in the same style as window_wrap.py: the plain outer body with the
glazing drawn on it as thin dark patches 3 mm off the skin. Nothing is cut, there is no cabin, no
unwrap, no bake.

    blender -b --factory-startup --python blender/inline_cockpit.py -- <out dir>      # pictures and numbers, headless
    exec(compile(open(p).read(), p, "exec"), {"__name__": "inline_cockpit_live"})     # into the open Blender

Codes for talking about them: F1 is the 2 m body, F2 the 3 m body ("2m, 3m" was read as body
diameters, which is how every cockpit here is sized: A and B are 1 m, C and D 2 m, E 3 m), F3 the
1 m body.

THREE CHANGES, 2026-11-27, relayed from the owner by another session: "can you make a 1m cockpit?
also for the 2m and 3m cockpit can you make it only the top half of the cylidner to work with the
other modular bays im working on (the one that can fit either a gear, fuel or crew into 2m and 3m
sections)? also for this message i'm specifically only refering to the cylinder pieces not any of
the forward cockpits."

- F3 is new: 1 m across, a whole cylinder with its two joining faces, the canopy at 0.9 of its size
  (the largest whose hump is not wider than the body, and the smallest a pilot's head goes under).
- F1 and F2 are now the TOP HALF only: the half of blender/crew_cabins.py's frame (a ring at each
  end, a beam along each side, the halves slotted in between, split level). So each is as long as
  that frame's halves (the 2 m cabin is 2.5 m long, the 3 m one 3.3 m), stops at the beam, and has
  no joining faces of its own: the frame has them. The canopy is drawn shorter to fit between the
  rings (HALVES below); what it keeps is its height and width over the pilot.
- A trial of a half is shown standing in the frame over a plain lower half (which would be a gear,
  fuel or crew half), and alone.

WHETHER A PILOT SITS UP IN IT is worked out (pilot_fit) and printed: the seat on the half's deck
(or, in the whole 1 m body, on a floor as low as cockpit A's), the kitten's head under the hump. The
rule is cockpit A's own, which is known to work in the game: the inside of the canopy at least
0.35 m over the seat point 0.10 m either side of the middle, and 0.10 m over it at 0.225 m (the
headrest's corners).

THE BODY. A plain cylinder of diameter D from x = 0 (back face) to x = L (front face), both faces
whole circles. On top is a hump (cockpit_geo's "bh"/"bw" bump, the same thing A and B's canopies
are): a long fairing rising from the back, a short level run over the pilot, and a raked windscreen
falling to the body at the front. The hump is the same design on both bodies, 1.3 times larger on
the 3 m one (CANOPY_SCALE), so everything below is written in canopy units and scaled.

THE GLAZING, after the Su-7: a windscreen of three panes (a narrow flat centre panel between two
posts, and a three-cornered quarter pane each side) and behind its bow one long canopy pane that
goes over the top from sill to sill. Its back edge leans forward as it rises, the bow leans back.

HOW THE PANES ARE LAID. Not with window_wrap's visor: that is for a windscreen on the front of a
nose. A canopy on top is bounded by planes, so each pane's outline is made of three kinds of line:

    sill    a level plane, z = constant                  (level with the ground: the owner's wrap rule)
    frame   a plane seen edge-on from the side: a line in the side view (x, z), crossing over the top
    post    a plane seen edge-on from above: a line in the top view (x, y)

The lines are drawn on a chart of the body's top, (x, s): the station and the true length round the
section from the top centre line (s > 0 on the left). A pane is a loop of such lines; each is cut
where it crosses its neighbours and the corners are rounded. Lengths on the chart are true round
the body and along it, so a post is as wide on the skin as it is drawn.
"""
import functools
import importlib
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(sys._getframe().f_code.co_filename)) if "__file__" not in globals() else os.path.dirname(os.path.abspath(__file__))
if not os.path.isdir(HERE) or not os.path.exists(os.path.join(HERE, "window_wrap.py")):
    HERE = os.path.join(os.environ.get("PROCAERO_REPO", os.getcwd()), "blender")
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cockpit_geo as G                                   # noqa: E402
import cockpit_specs as S                                 # noqa: E402
import window_wrap as WW                                  # noqa: E402

importlib.reload(WW)

COLLECTION = "Inline cockpit trials (canopy on top, plain body)"
CANOPY_SCALE = {1.0: 0.9, 2.0: 1.0, 3.0: 1.3}
HALVES = {2.0: 2.5, 3.0: 3.3}       # a top half's whole length, rings and all: crew_cabins.py's frames of the same sizes
TRIALS = [
    {"code": "F1", "D": 2.0, "half": True, "pattern": "Su-7 canopy, 2 m, top half only"},
    {"code": "F2", "D": 3.0, "half": True, "pattern": "Su-7 canopy, 3 m, top half only"},
    {"code": "F3", "D": 1.0, "half": False, "pattern": "Su-7 canopy, 1 m body"},
]
RING, BEAM = 0.14, 0.10              # crew_cabins.py's frame: a ring's length, a beam's depth (the same numbers; that file imports this one)
WALLS = {1.0: 0.035, 2.0: 0.05, 3.0: 0.06}

# The canopy, in canopy units (multiply by CANOPY_SCALE). x from the back face; heights above the body's top.
LENGTH = 3.40                # the whole part
FAIRING = (0.10, 1.45)       # the hump rises from the back over this run
BOW_X = 2.20                 # level from the fairing's end to here, then the windscreen falls
BASE_X = 3.05                # where the windscreen meets the body
HUMP_H = 0.42                # the hump's height
HUMP_W = (0.16, 0.36)        # its half width: the first, plus the second times the root of its height fraction
SILL = 0.01                  # the sill plane, above the body's top
GAP = 0.075                  # the width of a frame or post
RADIUS = 0.05                # corner radius of a pane
REAR = ((0.85, -0.05), (1.15, 0.80))          # the canopy's back edge, side view: leans forward going up
BOW = ((2.04, -0.05), (1.90, 0.80))           # the canopy's front edge: leans back going up
FRONT_X = 2.92                                # the centre panel's front edge
POST = ((1.90, 0.135), (3.00, 0.105))         # the centre panel's edge, top view: narrows a little toward the front


def log(*a):
    print("[inline]", *a)
    sys.stdout.flush()


def spec_f(D, half=False):
    """
    The plain body: a cylinder with the hump on top. The same keys the cockpit specs use, as far as a loft needs them.

    k scales the canopy's heights and widths, kx its lengths, x0 is where its own x = 0 lies on the body.
    A whole body has k = kx (the canopy as drawn, scaled). A top half is as long as the frame it goes
    in, so its canopy is drawn out or in to lie between the rings (kx), and is no bigger across than
    1.15 times that, so that it does not come out squat.
    """
    R = 0.5 * D
    if half:
        L = HALVES[D]
        kx = (L - 2 * RING - 0.06) / (BASE_X - FAIRING[0])
        k = min(CANOPY_SCALE[D], 1.15 * kx)
        x0 = RING + 0.03 - kx * FAIRING[0]
    else:
        k = kx = CANOPY_SCALE[D]
        L, x0 = round(LENGTH * k, 2), 0.0

    def shape(x):
        u = (x - x0) / kx
        f = S.ramp(u, *FAIRING)
        if u > BOW_X:
            f *= max(0.0, 1.0 - min(1.0, (u - BOW_X) / (BASE_X - BOW_X)) ** 1.5)      # a rounded brow, then a straight raked run
        return {"w": R, "zt": R, "zb": -R, "zc": 0.0, "nt": 2.0, "nb": 2.0,
                "bh": k * HUMP_H * f, "bw": k * (HUMP_W[0] + HUMP_W[1] * math.sqrt(f))}

    return {"name": "F", "title": "inline cockpit, canopy on top", "D": D, "L": L, "k": k, "kx": kx, "x0": x0, "half": half, "shape": shape}


def pilot_fit(spec):
    """Does a kitten sit upright in it: where the seat point comes, and how much the canopy's inside clears the rule (see the header)."""
    R, wall = 0.5 * spec["D"], WALLS[spec["D"]]
    floor = 0.5 * BEAM + 0.02 if spec["half"] else -0.36 * (R / 0.5)      # the half's own deck; in a whole body, as low as cockpit A's
    seat = floor + 0.06 + 0.74                              # the chair's underside 6 cm over the floor, the seat point 0.74 over that
    x = spec["x0"] + spec["kx"] * 0.5 * (FAIRING[1] + BOW_X)     # under the level run of the hump
    q = spec["shape"](x)
    inside = lambda y: R + q["bh"] * (1.0 - min(abs(y) / q["bw"], 1.0) ** 2) ** 2 - wall if abs(y) < q["bw"] else math.sqrt(max((R - wall) ** 2 - y * y, 0.0))
    spare = min(inside(0.10) - (seat + 0.35), inside(0.225) - (seat + 0.10))
    return {"sits up": bool(spare >= 0.0), "to spare, m": round(spare, 2), "seat point at z": round(seat, 2), "floor at z": round(floor, 2),
            "canopy's inside over the middle, z": round(inside(0.0), 2)}


# ---------------------------------------------------------------------------------------- the chart of the body's top

class Top:
    """
    The body's skin as a chart (x, s): station, and true length round the section from the top centre
    line (s > 0 on the left, down to the belly centre line). First made for a canopy on top, hence
    the name; it covers the whole left and right sides, so windows low on the body use it too
    (jumpjet_cockpit.py).
    """
    N = 601
    MID = 300                       # the index of the widest point: the top quarter is [0, MID], the lower quarter [MID, N - 1]

    def __init__(self, spec):
        self.spec, self.shape, self.L = spec, spec["shape"], spec["L"]
        self._th = np.linspace(0.0, math.pi, self.N)
        self.half = functools.lru_cache(maxsize=200000)(self._half)

    def _half(self, x):
        """The section's left half at station x: y, z and length from the top, top first (the formula of cockpit_geo.section)."""
        s = self.shape(min(max(x, 0.0), self.L))
        zc = s.get("zc", 0.5 * (s["zt"] + s["zb"]))
        et, eb = 2.0 / s.get("nt", 2.0), 2.0 / s.get("nb", 2.0)
        c, sn = np.cos(self._th), np.clip(np.sin(self._th), 0.0, 1.0)
        up = c >= 0
        y = s["w"] * np.where(up, sn ** et, sn ** eb)
        z = zc + np.where(up, (s["zt"] - zc) * np.abs(c) ** et, -(zc - s["zb"]) * np.abs(c) ** eb)
        if s.get("bh", 0.0) > 0.0:
            q = np.clip(y / max(s["bw"], 1e-6), 0.0, 1.0)
            z = z + np.where(up, s["bh"] * (1.0 - q * q) ** 2, 0.0)
        arc = np.concatenate([[0.0], np.cumsum(np.hypot(np.diff(y), np.diff(z)))])
        return y, z, arc

    def top(self, x):
        return float(self.half(x)[1][0])

    def s_of_z(self, x, z):
        """How far round from the top the skin is at height z (0 if z is above the body there)."""
        y_, z_, a = self.half(x)
        return float(np.interp(z, z_[::-1], a[::-1]))

    def s_of_y(self, x, y, lower=False):
        """How far round from the top the skin is at half width y: on the top quarter, or on the lower one."""
        y_, z_, a = self.half(x)
        if lower:
            return float(np.interp(abs(y), y_[:self.MID - 1:-1], a[:self.MID - 1:-1]))
        return float(np.interp(abs(y), y_[:self.MID + 1], a[:self.MID + 1]))

    def point(self, x, s):
        y_, z_, a = self.half(x)
        t = abs(s)
        return Vector((x, math.copysign(float(np.interp(t, a, y_)), s), float(np.interp(t, a, z_))))

    def at(self, x, s):
        """The skin point of chart point (x, s), and the outward normal there."""
        d = 0.004
        p = self.point(x, s)
        n = (self.point(x, s + d) - self.point(x, s - d)).cross(self.point(x + d, s) - self.point(x - d, s))
        y_, z_, a = self.half(x)
        out = Vector((0.0, p.y, p.z - 0.5 * float(z_[self.MID] + z_[-1] if abs(s) > a[self.MID] else z_[0] + z_[self.MID])))
        if n.length < 1e-12:
            n = out.copy()
        n.normalize()
        return p, (n if n.dot(out) > 0 else -n)

    # the three kinds of line, each a list of chart points

    def sill(self, z, x0, x1, side=1, step=0.008):
        """A level plane at height z, from station x0 to x1, on the left (side = 1) or the right (-1). Only where the body rises above it."""
        n = max(2, int(abs(x1 - x0) / step))
        out = []
        for i in range(n + 1):
            x = x0 + (x1 - x0) * i / n
            if self.top(x) > z + 1e-4:
                out.append((x, side * self.s_of_z(x, z)))
        return out

    def frame(self, p0, p1, n=160):
        """
        A plane seen edge-on from the side, through the side-view points p0 (low) and p1 (above the
        body). The line it draws on the skin: up the left side from p0, over the top, down the right.
        """
        f = lambda t: (p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t)
        over = lambda t: f(t)[1] - self.top(f(t)[0])
        if over(0.0) >= 0.0 or over(1.0) <= 0.0:
            raise RuntimeError(f"a frame line must start inside the body and end above it: {p0} {p1}")
        a, b = 0.0, 1.0
        for _ in range(60):                                  # where the line leaves the body: the top centre line
            m = 0.5 * (a + b)
            a, b = (m, b) if over(m) < 0.0 else (a, m)
        left = []
        for i in range(n):
            x, z = f(a * i / n)
            left.append((x, self.s_of_z(x, z)))
        xt = f(a)[0]
        return left + [(xt, 0.0)] + [(x, -s) for x, s in reversed(left)]

    def post(self, q0, q1, side=1, step=0.008, lower=False):
        """A plane seen edge-on from above, through the top-view points q0 and q1 (x, y), on the left or the right; lower: on the underside."""
        n = max(2, int(max(abs(q1[0] - q0[0]), abs(q1[1] - q0[1])) / step))
        out = []
        for i in range(n + 1):
            t = i / n
            x, y = q0[0] + (q1[0] - q0[0]) * t, q0[1] + (q1[1] - q0[1]) * t
            out.append((x, side * self.s_of_y(x, y, lower)))
        return out

    def line(self, p0, p1, side=1, step=0.008):
        """
        A plane seen edge-on from the side, as frame(), but only the stretch between the side-view
        points p0 and p1 and only on one side: a canopy rail that slopes with the nose, or an edge
        of a window low on the side. Points where the line is off the body are left out.
        """
        n = max(2, int(max(abs(p1[0] - p0[0]), abs(p1[1] - p0[1])) / step))
        out = []
        for i in range(n + 1):
            t = i / n
            x, z = p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t
            y_, z_, a = self.half(x)
            if z_[-1] + 1e-4 < z < z_[0] - 1e-4:
                out.append((x, side * self.s_of_z(x, z)))
        return out


# ---------------------------------------------------------------------------------------- a pane from its lines

def _cross(A, B):
    """Where polyline A first crosses polyline B: (place along A, place along B, the point). A place is index + fraction."""
    for i in range(len(A) - 1):
        (x1, y1), (x2, y2) = A[i], A[i + 1]
        for j in range(len(B) - 1):
            (x3, y3), (x4, y4) = B[j], B[j + 1]
            den = (x2 - x1) * (y4 - y3) - (y2 - y1) * (x4 - x3)
            if abs(den) < 1e-14:
                continue
            t = ((x3 - x1) * (y4 - y3) - (y3 - y1) * (x4 - x3)) / den
            u = ((x3 - x1) * (y2 - y1) - (y3 - y1) * (x2 - x1)) / den
            if -1e-9 <= t <= 1.0 + 1e-9 and -1e-9 <= u <= 1.0 + 1e-9:
                return i + t, j + u, (x1 + (x2 - x1) * t, y1 + (y2 - y1) * t)
    return None


def _between(A, a, b):
    """Polyline A from place a to place b, in that order."""
    def pt(p):
        i = min(int(p), len(A) - 2)
        t = p - i
        return (A[i][0] + (A[i + 1][0] - A[i][0]) * t, A[i][1] + (A[i + 1][1] - A[i][1]) * t)
    if a <= b:
        mid = [A[i] for i in range(int(math.floor(a)) + 1, int(math.ceil(b)))]
        return [pt(a)] + mid + [pt(b)]
    return list(reversed(_between(A, b, a)))


def _length(P):
    return sum(math.dist(P[i], P[i + 1]) for i in range(len(P) - 1))


def _along(P, d):
    """The point a distance d along polyline P, and the polyline from there on."""
    for i in range(len(P) - 1):
        l = math.dist(P[i], P[i + 1])
        if d <= l and l > 0:
            t = d / l
            p = (P[i][0] + (P[i + 1][0] - P[i][0]) * t, P[i][1] + (P[i + 1][1] - P[i][1]) * t)
            return p, [p] + P[i + 1:]
        d -= l
    return P[-1], [P[-1]]


def pane(lines, r, names="?"):
    """
    A pane's outline on the chart from the lines round it, in order. Each line is kept between where
    it crosses the one before and the one after; each corner is rounded to about radius r (tighter
    where the corner is sharp, as window_patterns.rounded does).
    """
    n = len(lines)
    parts = []
    for i in range(n):
        a, b = _cross(lines[i], lines[i - 1]), _cross(lines[i], lines[(i + 1) % n])
        if a is None or b is None:
            raise RuntimeError(f"pane {names}: line {i} does not cross its {'last' if a is None else 'next'} neighbour")
        parts.append(_between(lines[i], a[0], b[0]))
    cuts = []                                                # how much each corner takes off the two lines that meet there
    for i in range(n):
        A, B = parts[i], parts[(i + 1) % n]
        P = A[-1]
        pa, pb = _along(list(reversed(A)), min(r, 0.4 * _length(A)))[0], _along(B, min(r, 0.4 * _length(B)))[0]
        va, vb = (pa[0] - P[0], pa[1] - P[1]), (pb[0] - P[0], pb[1] - P[1])
        ang = math.acos(max(-1.0, min(1.0, (va[0] * vb[0] + va[1] * vb[1]) / max(math.hypot(*va) * math.hypot(*vb), 1e-12))))
        rr = r * min(1.0, ang / (0.5 * math.pi))
        cuts.append(min(rr / max(math.tan(0.5 * ang), 1e-6), 0.4 * _length(A), 0.4 * _length(B)))
    out = []
    for i in range(n):
        A = parts[i]
        P = A[-1]
        _, A = _along(A, cuts[i - 1])                        # off the start, for the corner before
        e, A = _along(list(reversed(A)), cuts[i])            # off the end, for the corner after
        A.reverse()
        out += A
        b0 = _along(parts[(i + 1) % n], cuts[i])[0]
        for j in range(1, 8):                                # the corner: a curve from one cut to the other, pulled toward the corner
            t = j / 8
            out.append(((1 - t) ** 2 * e[0] + 2 * t * (1 - t) * P[0] + t * t * b0[0], (1 - t) ** 2 * e[1] + 2 * t * (1 - t) * P[1] + t * t * b0[1]))
    clean = [out[0]]
    for p in out[1:]:
        if math.dist(p, clean[-1]) > 2e-4:
            clean.append(p)
    if math.dist(clean[0], clean[-1]) <= 2e-4:
        clean.pop()
    area = sum(clean[i - 1][0] * clean[i][1] - clean[i][0] * clean[i - 1][1] for i in range(len(clean)))
    return clean if area > 0 else list(reversed(clean))


def glazing(spec):
    """The Su-7 canopy's panes on this body: (name, outline on the chart) each."""
    k, kx, x0, R = spec["k"], spec["kx"], spec["x0"], 0.5 * spec["D"]
    top = Top(spec)
    zs = R + k * SILL
    side = lambda line, dx=0.0: tuple((x0 + kx * (x + dx), R + k * z) for x, z in line)
    plan = lambda line, dy=0.0, s=1: tuple((x0 + kx * x, k * (y + dy)) for x, y in line)
    sill_l = top.sill(zs, x0 + kx * (REAR[0][0] - 0.10), x0 + kx * (BASE_X - 0.002), 1)
    sill_r = [(x, -s) for x, s in sill_l]
    rear = top.frame(*side(REAR))
    bow_c = top.frame(*side(BOW))                              # the canopy's side of the bow
    bow_w = top.frame(*side(BOW, GAP))                         # the windscreen's side
    front = top.frame((x0 + kx * FRONT_X, zs - 0.05 * k), (x0 + kx * FRONT_X, R + k))
    post_in_l = top.post(*plan(POST), 1)
    post_in_r = top.post(*plan(POST), -1)
    post_out_l = top.post(*plan(POST, GAP * 0.9), 1)
    post_out_r = top.post(*plan(POST, GAP * 0.9), -1)
    r = min(k, kx) * RADIUS
    panes = [
        ("canopy", pane([bow_c, sill_l, rear, sill_r], r, "canopy")),
        ("windscreen centre", pane([bow_w, post_in_l, front, post_in_r], r, "centre")),
        ("windscreen quarter, left", pane([bow_w, sill_l, post_out_l], r, "quarter L")),
        ("windscreen quarter, right", pane([bow_w, post_out_r, sill_r], r, "quarter R")),
    ]
    return top, panes


# ---------------------------------------------------------------------------------------- building a trial

def body(spec, m=240, n=384):
    """The plain body: a loft of its sections, with a station on each break in the hump's line. Both end faces carry material 1."""
    L = spec["L"]
    xs = sorted({round(L * i / m, 5) for i in range(m + 1)} | {round(spec["x0"] + spec["kx"] * v, 5) for v in (FAIRING[0], FAIRING[1], BOW_X, BASE_X)})
    bm = G.loft(spec["shape"], xs, n, rear_tag=1, front_tag=1)
    if spec["half"]:
        # The top half only: cut off level with the frame's beam, and at each end where the frame's ring begins.
        # What the three cuts leave open is closed again flat (material 2: the faces that lie against the frame).
        for co, no in (((0.0, 0.0, 0.5 * BEAM + 0.004), (0.0, 0.0, 1.0)), ((RING + 0.004, 0.0, 0.0), (1.0, 0.0, 0.0)), ((L - RING - 0.004, 0.0, 0.0), (-1.0, 0.0, 0.0))):
            bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=co, plane_no=no, clear_inner=True)
        before = set(bm.faces)
        bmesh.ops.holes_fill(bm, edges=[e for e in bm.edges if e.is_boundary], sides=0)
        for f in set(bm.faces) - before:
            f.material_index = 2
        if any(e.is_boundary for e in bm.edges):
            raise RuntimeError("the top half did not close")
    return bm


def build_trial(trial, coll, location, alone=False):
    """A trial: the cockpit with its glazing drawn on. A top half stands in its frame over a plain lower half, unless `alone`."""
    spec = spec_f(trial["D"], trial["half"])
    top, panes = glazing(spec)
    name = f'InlineTrial {trial["code"]}'
    bm = body(spec)
    me = bpy.data.meshes.new(name + " fuselage")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(WW.material("WrapTrial paint", (0.62, 0.64, 0.66), 0.45))
    me.materials.append(WW.material("InlineTrial joining face", (0.80, 0.42, 0.06), 0.55))
    me.materials.append(WW.material("CabinTrial deck", (0.24, 0.25, 0.27), 0.6))
    fus = bpy.data.objects.new(name + " fuselage", me)
    fus.location = location
    coll.objects.link(fus)

    gb = bmesh.new()
    missed = sum(WW.pane_mesh(gb, top.at, outline) for _, outline in panes)
    gm = bpy.data.meshes.new(name + " pattern")
    gb.to_mesh(gm)
    gb.free()
    gm.materials.append(WW.material("WrapTrial glass", (0.012, 0.018, 0.024), 0.08))
    gl = bpy.data.objects.new(name + " pattern", gm)
    gl.parent = fus
    coll.objects.link(gl)
    gl["D"], gl["code"], gl["after"] = trial["D"], trial["code"], "Sukhoi Su-7"

    if trial["half"] and not alone:                         # what it slots into: crew_cabins.py's frame, and a plain lower half in it
        import crew_cabins as CC
        t = {"D": trial["D"], "L": spec["L"], "split": "level"}
        mats = CC.materials()
        fr = CC.frame(t)
        low = bmesh.new()
        hs = CC.half_span(0.5 * trial["D"])
        CC.sector(low, RING + 0.004, spec["L"] - RING - 0.004, CC.BOTTOM - hs, CC.BOTTOM + hs, 0.5 * trial["D"], None, CC.mat("fuel"))
        for nm, b_ in (("frame", fr.bm), ("lower half (gear, fuel or crew)", low)):
            bmesh.ops.recalc_face_normals(b_, faces=b_.faces)
            m_ = bpy.data.meshes.new(f"{name} {nm}")
            b_.to_mesh(m_)
            b_.free()
            for q in mats:
                m_.materials.append(q)
            m_.set_sharp_from_angle(angle=math.radians(35))
            ob = bpy.data.objects.new(f"{name} {nm}", m_)
            ob.parent = fus
            coll.objects.link(ob)

    co = np.array([v.co for v in gm.vertices])
    R = 0.5 * spec["D"]
    rep = {"body": (f'{spec["D"]:g} m across, top half, {spec["L"]:g} m long with its frame' if trial["half"] else f'{spec["D"]:g} m across, {spec["L"]:g} m long'),
           "half": trial["half"], "panes": len(panes), "points that found no skin": missed,
           "glass length, m": round(float(np.ptp(co[:, 0])), 2), "glass width, m": round(float(np.ptp(co[:, 1])), 2),
           "canopy top above the body, m": round(max(top.top(spec["L"] * i / 400) for i in range(401)) - R, 2),
           "canopy drawn at": (round(spec["kx"], 2), round(spec["k"], 2)), "pilot": pilot_fit(spec)}
    return fus, gl, rep


def collection():
    coll = bpy.data.collections.get(COLLECTION)
    if coll is None:
        coll = bpy.data.collections.new(COLLECTION)
        bpy.context.scene.collection.children.link(coll)
    for o in list(coll.objects):
        data = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if data is not None and data.users == 0:
            (bpy.data.meshes if isinstance(data, bpy.types.Mesh) else bpy.data.curves).remove(data)
    return coll


def build_all(origin=(18.0, 26.0, 0.0), step_x=8.0):
    """The trials in the open scene, in a row behind the E trials (which stand at y = 20). Replaces the last lot."""
    coll = collection()
    out = {}
    for j, t in enumerate(TRIALS):
        fus, gl, rep = build_trial(t, coll, (origin[0] + step_x * j, origin[1], origin[2]))
        WW.add_labels(coll, fus, t["code"], t)
        out[t["code"]] = rep
        log(t["code"], rep)
    return out


def rep_len(rep):
    """A trial's whole length, from its report's first line."""
    return float(rep["body"].split(" m long")[0].split(" ")[-1])


def render_all(out_dir):
    os.makedirs(out_dir, exist_ok=True)
    sc = bpy.context.scene
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 24
    sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = 1000, 640
    sc.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("inline")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.60, 0.65, 0.72, 1.0)
    bg.inputs[1].default_value = 0.9
    sc.world = world
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 2.6
    sun.rotation_euler = (math.radians(50), 0.0, math.radians(120))
    sc.collection.objects.link(sun)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.lens = 70
    sc.collection.objects.link(cam)
    sc.camera = cam
    coll = collection()
    result = {}
    for t in TRIALS:
        for o in list(coll.objects):
            o.hide_render = True
        fus, gl, rep = build_trial(t, coll, (0.0, 0.0, 0.0))
        result[t["code"]] = {"pattern": t["pattern"], "summary": rep}
        log(t["code"], rep)
        L, D = rep_len(rep), t["D"]
        tgt = (0.5 * L, 0.0, 0.10 * D)
        far = 4.9 * D + 4.0
        for vname, d in (("quarter", (1.0, 0.75, 0.50)), ("side", (0.0, 1.0, 0.05)), ("rear", (-1.0, 0.70, 0.45)), ("top", (0.12, 0.0, 1.0))):
            WW.look(cam, tgt, d, far)
            sc.render.filepath = os.path.join(out_dir, f'{t["code"]}_{vname}.png')
            bpy.ops.render.render(write_still=True)
        for o in list(coll.objects):                        # and the piece by itself, seen from a little below
            o.hide_render = True
        build_trial(t, coll, (0.0, 0.0, 0.0), alone=True)
        WW.look(cam, (0.5 * L, 0.0, 0.30 * D), (-0.8, 0.9, -0.25), far)
        sc.render.filepath = os.path.join(out_dir, f'{t["code"]}_alone.png')
        bpy.ops.render.render(write_still=True)
    with open(os.path.join(out_dir, "inline_report.json"), "w", encoding="utf-8") as f:
        json.dump(result, f, indent=1)
    return result


if __name__ == "inline_cockpit_live":
    RESULT = build_all()
elif __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    render_all(os.path.abspath(argv[0]) if argv else os.path.join(HERE, "renders", "inline_cockpit_v2"))
