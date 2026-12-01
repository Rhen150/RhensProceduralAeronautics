"""
Flat window patterns for the cockpits, each drawn after a real aircraft's flight-deck glazing.

A pattern is a drawing on a flat sheet, made to be wrapped round a nose later. It is NOT a row of
equal panes fanned round the body, which is what the first windscreens were (build_cockpits.band) and
what the owner turned down. What his own drawing ("ExampleWindow" in blender/Cockpits_review.blend)
does differently, and what every pattern here keeps to:

  * the pattern has an outline of its own. One long edge is a line shared by every pane (the head, or
    the sill); the opposite edge is a shaped contour that steps and slants, so the panes differ in
    height, in width and in kind: a rectangle next to a quad with one slanted side next to a long
    tapering one;
  * a slant on one pane is picked up by its neighbour, so the outline reads as one sweep, not as
    separate holes;
  * the posts between panes are one constant width (55 mm in the example) wherever two panes meet,
    whatever the panes' shapes;
  * every corner is rounded to about the same radius, tighter where the corner is sharp;
  * the windscreen is not the only glass: real flight decks carry eyebrow panes above it, chin panes
    below, round ports, a second tier.

How a pattern is written. Coordinates are (u, w) in metres on the flat sheet: u across the nose
(0 on the centre line, positive to the left), w up (toward the roof, which on a nose is also aft).
A pattern is a list of CELLS. Neighbouring cells share their edge exactly, like tiles; each cell is
then moved in by half the post width on every side, which leaves a post of the full width between
any two and makes the gaps equal without anyone measuring them. A cell is a list of points; in place
of a point there may be ("c", control, end): a curve (quadratic Bezier) from the point before to
`end`. {"circle": (centre, radius)} is a round port of that visible radius. A cell is mirrored to
the right side unless it says "centre": True (a pane astride the centre line, given whole). "roof":
True marks a pane that lies on the roof behind the windscreen and apart from it: on the aircraft it
is laid along the roof, not wrapped with the visor (window_wrap.py).

In Blender a pattern lies flat as the example does: Y = u, X = -w, so the head is toward -X and the
sill toward +X, the way it would lie on top of a cockpit whose nose points along +X.

    exec(compile(open(p).read(), p, "exec"), {"__name__": "window_patterns_live"})    # in the open Blender: builds all twelve
    python tools/window_pattern_sheet.py                                               # one labelled picture of them

The drawings are from memory of the aircraft, set down as flat sheets by eye. They are after the
aircraft, not surveys of them.
"""
import math

GAP = 0.055          # post width between two panes, as in the owner's example
RADIUS = 0.05        # corner radius, as in the owner's example

# The owner's example, as its five visible panes' corners (u, w), read off his mesh. For the picture only.
EXAMPLE = [
    [(-0.1447, 0.2156), (0.1447, 0.2156), (0.1447, -0.1054), (-0.1447, -0.1054)],
    [(0.1995, 0.2156), (0.4180, 0.2156), (0.4180, -0.3160), (0.1995, -0.1205)],
    [(0.4729, 0.2156), (0.9726, 0.2156), (0.9726, -0.1865), (0.4729, -0.3497)],
]


def C(control, end):
    return ("c", control, end)


PATTERNS = [
    {"key": "01_B737", "aircraft": "Boeing 737 (the 707 nose)",
     "note": "Sills step down from windscreen to side window; the third pane runs out to a point; two eyebrow slits ride on the side panes' heads.",
     "cells": [
         [(0, 0.00), (0.58, -0.10), (0.66, 0.34), (0, 0.28)],
         [(0.558, -0.22), (1.02, -0.20), (1.00, 0.30), (0.66, 0.34)],
         [(1.02, -0.20), (1.40, 0.04), (1.30, 0.26), (1.00, 0.30)],
         [(0.66, 0.34), (1.00, 0.30), (1.00, 0.50), (0.72, 0.53)],
         [(1.00, 0.30), (1.30, 0.26), (1.24, 0.45), (1.00, 0.50)],
     ]},
    {"key": "02_A320", "aircraft": "Airbus A320",
     "note": "The windscreen's lower outer corner is cut off on a slant, the mark of the type; the side panes sit deeper than it.",
     "cells": [
         [(0, 0.00), (0.44, -0.03), (0.64, 0.09), (0.67, 0.40), (0, 0.36)],
         [(0.622, -0.10), (1.10, -0.12), (1.07, 0.36), (0.67, 0.40)],
         [(1.10, -0.12), (1.50, -0.02), (1.36, 0.31), (1.07, 0.36)],
     ]},
    {"key": "03_B787", "aircraft": "Boeing 787", "r": 0.085,
     "note": "Four panes only. The side pane's sill curves up to meet a straight head in one swept tip.",
     "cells": [
         [(0, 0.00), (0.74, -0.07), (0.82, 0.47), (0, 0.40)],
         [(0.74, -0.07), (1.18, -0.07), C((1.60, -0.07), (1.66, 0.28)), (0.82, 0.47)],
     ]},
    {"key": "04_CRJ", "aircraft": "Bombardier CRJ / Challenger", "r": 0.07,
     "note": "Two wide windscreens that wrap the corner, then one five-sided side pane ending in a point.",
     "cells": [
         [(0, 0.02), (0.80, -0.12), (0.92, 0.36), (0, 0.34)],
         [(0.80, -0.12), (1.16, -0.10), (1.52, 0.16), (1.16, 0.33), (0.92, 0.36)],
     ]},
    {"key": "05_Concorde", "aircraft": "Concorde",
     "note": "Tall narrow panes at the front, then a long low slit along the side that tapers to nothing.",
     "cells": [
         [(0, 0.00), (0.34, -0.04), (0.40, 0.46), (0, 0.42)],
         [(0.34, -0.04), (0.66, -0.07), (0.74, 0.38), (0.40, 0.46)],
         [(0.676, 0.02), (1.12, 0.05), (1.12, 0.27), (0.726, 0.30)],
         [(1.12, 0.05), (1.52, 0.13), (1.12, 0.27)],
     ]},
    {"key": "06_Shuttle", "aircraft": "Space Shuttle orbiter",
     "note": "Six forward panes whose sill dips at the corners, and two overhead panes standing apart behind them.",
     "cells": [
         [(0, 0.00), (0.40, -0.06), (0.48, 0.40), (0, 0.44)],
         [(0.40, -0.06), (0.86, -0.16), (0.92, 0.30), (0.48, 0.40)],
         [(0.86, -0.16), (1.34, -0.10), (1.22, 0.22), (0.92, 0.30)],
         {"roof": True, "pts": [(0.05, 0.60), (0.52, 0.58), (0.48, 1.00), (0.05, 1.00)]},
     ]},
    {"key": "07_B1B", "aircraft": "Rockwell B-1B",
     "note": "Windscreens whose heads fall away steeply to the side, a low side pane, and a roof pane lying on the windscreen's slanted head.",
     "cells": [
         [(0, 0.00), (0.70, -0.14), (0.86, 0.24), (0, 0.44)],
         [(0.70, -0.14), (1.18, -0.16), (1.34, 0.10), (0.86, 0.24)],
         [(0.20, 0.3935), (0.80, 0.2539), (0.84, 0.50), (0.30, 0.60)],
     ]},
    {"key": "08_Vulcan", "aircraft": "Avro Vulcan",
     "note": "A low three-pane slit in a solid hood, and a round port each side: most of the hood is metal.",
     "cells": [
         {"centre": True, "pts": [(-0.26, 0.00), (0.26, 0.00), (0.24, 0.24), (-0.24, 0.24)]},
         [(0.26, 0.00), (0.78, -0.06), (0.70, 0.16), (0.24, 0.24)],
         {"circle": ((1.10, 0.15), 0.15)},
     ]},
    {"key": "09_C130", "aircraft": "Lockheed C-130 Hercules",
     "note": "Three tiers: a windscreen row with a centre pane, a row of downward-looking panes under it, and roof panes above.",
     "cells": [
         {"centre": True, "pts": [(-0.20, 0.00), (0.20, 0.00), (0.20, 0.36), (-0.20, 0.36)]},
         [(0.20, 0.00), (0.64, 0.00), (0.64, 0.36), (0.20, 0.36)],
         [(0.64, 0.00), (1.04, -0.02), (1.00, 0.34), (0.64, 0.36)],
         [(1.04, -0.02), (1.40, 0.04), (1.30, 0.30), (1.00, 0.34)],
         [(0.26, -0.26), (0.64, -0.32), (0.64, 0.00), (0.20, 0.00)],
         [(0.64, -0.32), (1.00, -0.28), (1.04, -0.02), (0.64, 0.00)],
         [(1.00, -0.28), (1.26, -0.16), (1.40, 0.04), (1.04, -0.02)],
         [(0.22, 0.36), (0.64, 0.36), (0.66, 0.56), (0.28, 0.54)],
         [(0.64, 0.36), (1.00, 0.34), (0.96, 0.54), (0.66, 0.56)],
     ]},
    {"key": "10_Il76", "aircraft": "Ilyushin Il-76",
     "note": "A flight-deck row above, and under a band of solid skin the navigator's glazing: a fan of panes narrowing downward.",
     "cells": [
         [(0, 0.30), (0.50, 0.26), (0.54, 0.62), (0, 0.60)],
         [(0.50, 0.26), (0.92, 0.24), (0.92, 0.58), (0.54, 0.62)],
         [(0.92, 0.24), (1.28, 0.30), (1.22, 0.52), (0.92, 0.58)],
         {"centre": True, "pts": [(-0.18, -0.34), (0.18, -0.34), (0.24, 0.06), (-0.24, 0.06)]},
         [(0.18, -0.34), (0.50, -0.26), (0.62, 0.04), (0.24, 0.06)],
         [(0.50, -0.26), (0.80, -0.10), (0.96, 0.02), (0.62, 0.04)],
     ]},
    {"key": "11_UH60", "aircraft": "Sikorsky UH-60 Black Hawk",
     "note": "A narrow centre pane between two big windscreens, a door window raked to match, roof panes above, and chin panes set apart below.",
     "cells": [
         {"centre": True, "pts": [(-0.14, 0.02), (0.14, 0.02), (0.18, 0.50), (-0.18, 0.50)]},
         [(0.14, 0.02), (0.84, -0.08), (0.72, 0.46), (0.18, 0.50)],
         [(0.84, -0.08), (1.36, -0.10), (1.32, 0.36), (0.72, 0.46)],
         [(0.18, 0.50), (0.72, 0.46), (0.66, 0.80), (0.22, 0.82)],
         [(0.18, -0.48), (0.58, -0.44), (0.70, -0.16), (0.22, -0.09)],
     ]},
    {"key": "12_Mi8", "aircraft": "Mil Mi-8",
     "note": "A glazed nose: two tiers of panes across the whole front, the lower tier drawing in toward the chin.",
     "cells": [
         {"centre": True, "pts": [(-0.26, 0.06), (0.26, 0.06), (0.26, 0.58), (-0.26, 0.58)]},
         {"centre": True, "pts": [(-0.20, -0.36), (0.20, -0.36), (0.26, 0.06), (-0.26, 0.06)]},
         [(0.26, 0.06), (0.72, 0.02), (0.72, 0.56), (0.26, 0.58)],
         [(0.20, -0.36), (0.60, -0.26), (0.72, 0.02), (0.26, 0.06)],
         [(0.72, 0.02), (1.22, 0.06), (1.16, 0.50), (0.72, 0.56)],
         [(0.60, -0.26), (0.96, -0.12), (1.00, 0.0424), (0.72, 0.02)],
     ]},
]


# Landing windows (2026-11-26). The owner: "the cockpits should have a ground view window for vtols", then for D
# "jump window on D would be cool but nothing extreme". A landing window is glass the pilot can see the ground
# through while coming straight down: below the windscreen, past the floor and the instrument panel. These are
# the two picked patterns (12_Mi8 on D, 01_B737 on E) with such panes added. An added cell is marked "new": it
# shares its top edge with the pane above it, so it joins the pattern with the same post, and its other sides
# carry on the slants of its neighbours. They are kept out of PATTERNS: that list is the twelve flat drawings.
def _with(key, *cells):
    base = next(p for p in PATTERNS if p["key"] == key)
    return list(base["cells"]) + [{"new": True, "pts": c} for c in cells]


_FEET = [(0.24, -0.66), (0.56, -0.56), (0.60, -0.26), (0.20, -0.36)]          # Mi-8: under the lower inner pane, by the pilot's feet
_KNEE = [(0.66, -0.56), (1.06, -0.40), (0.96, -0.12), (0.60, -0.26)]          # Mi-8: under the lower outer pane, by the pilot's knee
_LOW_A = [(0.60, -0.50), (1.04, -0.48), (1.02, -0.20), (0.558, -0.22)]        # 737: under the first side window
_LOW_B = [(1.04, -0.48), (1.38, -0.26), (1.40, 0.04), (1.02, -0.20)]          # 737: under the second, running out with it
_LOW_F = [(0.22, -0.40), (0.60, -0.50), (0.558, -0.22), (0.58, -0.10), (0.22, -0.038)]   # 737: under the windscreen's outer half

LANDING = [
    {"key": "12_Mi8_feet", "aircraft": "Mil Mi-8, with a pane by the feet", "note": "One more pane each side under the lower tier, ahead of the pedals.",
     "cells": _with("12_Mi8", _FEET)},
    {"key": "12_Mi8_knee", "aircraft": "Mil Mi-8, with a pane by the knee", "note": "One more pane each side under the lower tier's outer pane, low on the side.",
     "cells": _with("12_Mi8", _KNEE)},
    {"key": "01_B737_low1", "aircraft": "Boeing 737, with one lower pane", "note": "A pane under the first side window, as on a C-130.",
     "cells": _with("01_B737", _LOW_A)},
    {"key": "01_B737_low2", "aircraft": "Boeing 737, with two lower panes", "note": "A row of two under the side windows.",
     "cells": _with("01_B737", _LOW_A, _LOW_B)},
    {"key": "01_B737_low3", "aircraft": "Boeing 737, with three lower panes", "note": "A full lower tier: under the windscreen's outer half and both side windows.",
     "cells": _with("01_B737", _LOW_F, _LOW_A, _LOW_B)},
]


def find(key):
    """A pattern by its key: one of the twelve, or a landing-window variant of one."""
    return next(p for p in PATTERNS + LANDING if p["key"] == key)


# ---------------------------------------------------------------------------------------- geometry (no Blender needed)

def _area2(pts):
    return 0.5 * sum(pts[i - 1][0] * pts[i][1] - pts[i][0] * pts[i - 1][1] for i in range(len(pts)))


def expand(cell, curve_steps=14):
    """A cell as written -> (points, smooth flags), counter-clockwise. A smooth point is one inside a curve: it is not a corner."""
    if isinstance(cell, dict) and "circle" in cell:
        (cu, cw), r = cell["circle"]
        n = 40
        pts = [(cu + r * math.cos(2 * math.pi * i / n), cw + r * math.sin(2 * math.pi * i / n)) for i in range(n)]
        return pts, [True] * n
    items = cell["pts"] if isinstance(cell, dict) else cell
    pts, smooth = [], []
    for it in items:
        if it[0] == "c":
            p0, ctrl, end = pts[-1], it[1], it[2]
            for k in range(1, curve_steps + 1):
                t = k / curve_steps
                pts.append(((1 - t) ** 2 * p0[0] + 2 * t * (1 - t) * ctrl[0] + t * t * end[0],
                            (1 - t) ** 2 * p0[1] + 2 * t * (1 - t) * ctrl[1] + t * t * end[1]))
                smooth.append(k < curve_steps)
        else:
            pts.append((float(it[0]), float(it[1])))
            smooth.append(False)
    if _area2(pts) < 0:
        pts.reverse()
        smooth.reverse()
    return pts, smooth


def inset(pts, d):
    """A counter-clockwise outline moved in by d on every side (each corner to where its two moved edges cross)."""
    n = len(pts)
    out = []
    for i in range(n):
        (x0, y0), (x1, y1), (x2, y2) = pts[i - 1], pts[i], pts[(i + 1) % n]
        l0, l1 = math.hypot(x1 - x0, y1 - y0), math.hypot(x2 - x1, y2 - y1)
        n0 = (-(y1 - y0) / l0, (x1 - x0) / l0)                    # inward, for a counter-clockwise outline
        n1 = (-(y2 - y1) / l1, (x2 - x1) / l1)
        k = d / max(1.0 + n0[0] * n1[0] + n0[1] * n1[1], 0.2)
        out.append((x1 + (n0[0] + n1[0]) * k, y1 + (n0[1] + n1[1]) * k))
    return out


def rounded(pts, smooth, r, seg):
    """Corners rounded to radius r: less at a sharp corner, and never more than its two sides allow. Smooth points are left alone."""
    n = len(pts)
    out = []
    for i in range(n):
        (x0, y0), (x1, y1), (x2, y2) = pts[i - 1], pts[i], pts[(i + 1) % n]
        ax, ay, bx, by = x0 - x1, y0 - y1, x2 - x1, y2 - y1
        la, lb = math.hypot(ax, ay), math.hypot(bx, by)
        ax, ay, bx, by = ax / la, ay / la, bx / lb, by / lb
        ang = math.acos(max(-1.0, min(1.0, ax * bx + ay * by)))    # the corner's inside angle
        if smooth[i] or ang > math.radians(168) or r <= 0:
            out.append((x1, y1))
            continue
        rr = r * min(1.0, ang / (0.5 * math.pi))                   # a sharp corner takes a tighter radius, as in the example
        t = min(rr / math.tan(ang / 2.0), 0.45 * la, 0.45 * lb)
        rr = t * math.tan(ang / 2.0)
        sx, sy, ex, ey = x1 + ax * t, y1 + ay * t, x1 + bx * t, y1 + by * t
        mx, my = ax + bx, ay + by
        ml = math.hypot(mx, my)
        cx, cy = x1 + mx / ml * rr / math.sin(ang / 2.0), y1 + my / ml * rr / math.sin(ang / 2.0)
        a0, a1 = math.atan2(sy - cy, sx - cx), math.atan2(ey - cy, ex - cx)
        da = (a1 - a0 + math.pi) % (2 * math.pi) - math.pi
        steps = max(2, int(round(seg * (math.pi - ang) / (0.5 * math.pi))))
        for k in range(steps + 1):
            a = a0 + da * k / steps
            out.append((cx + rr * math.cos(a), cy + rr * math.sin(a)))
    return out


def panes(pattern, seg=6, gap=None, r=None):
    """A pattern -> its visible panes, each a closed outline of (u, w) points, both sides of the centre line."""
    return [p for p, _ in pane_cells(pattern, seg, gap, r)]


def pane_cells(pattern, seg=6, gap=None, r=None):
    """As panes(), each pane with the cell it was drawn from (a dict; {} for a plain list of points)."""
    gap = pattern.get("gap", GAP) if gap is None else gap
    r = pattern.get("r", RADIUS) if r is None else r
    out = []
    for cell in pattern["cells"]:
        pts, smooth = expand(cell)
        if isinstance(cell, dict) and "circle" in cell:
            shape = pts                                             # a port is given at its visible size
        else:
            shape = rounded(inset(pts, 0.5 * gap), smooth, r, seg)
        info = cell if isinstance(cell, dict) else {}
        out.append((shape, info))
        if not info.get("centre"):
            out.append(([(-u, w) for u, w in reversed(shape)], info))
    return out


def _seg_dist(p, a, b):
    vx, vy, wx, wy = b[0] - a[0], b[1] - a[1], p[0] - a[0], p[1] - a[1]
    t = max(0.0, min(1.0, (wx * vx + wy * vy) / max(vx * vx + vy * vy, 1e-12)))
    return math.hypot(wx - t * vx, wy - t * vy)


def _inside(p, poly):
    hit = False
    for i in range(len(poly)):
        (x0, y0), (x1, y1) = poly[i - 1], poly[i]
        if (y0 > p[1]) != (y1 > p[1]) and p[0] < (x1 - x0) * (p[1] - y0) / (y1 - y0) + x0:
            hit = not hit
    return hit


def report(pattern):
    """Pane count, overall size, the narrowest post, and whether any two panes overlap."""
    ps = panes(pattern)
    us = [u for p in ps for u, _ in p]
    ws = [w for p in ps for _, w in p]
    least, overlap = 9.0, False
    for i in range(len(ps)):
        for j in range(len(ps)):
            if i == j:
                continue
            for p in ps[i]:
                if _inside(p, ps[j]):
                    overlap = True
                least = min(least, min(_seg_dist(p, ps[j][k - 1], ps[j][k]) for k in range(len(ps[j]))))
    return {"panes": len(ps), "span": round(max(us) - min(us), 2), "height": round(max(ws) - min(ws), 2),
            "narrowest post": round(least, 3), "overlap": overlap,
            "glass m2": round(sum(abs(_area2(p)) for p in ps), 2)}


# ---------------------------------------------------------------------------------------- in Blender

COLLECTION = "Window patterns (flat, after real aircraft)"


def build_all(origin=(9.0, 21.5, 1.004), step=(1.9, 3.6), per_row=3, seg=6):
    """
    Every pattern as a flat mesh in the open scene, laid out in a grid beside the owner's example, with
    a label by each. Replaces what this function made before; touches nothing else.
    """
    import bmesh
    import bpy
    coll = bpy.data.collections.get(COLLECTION)
    if coll is None:
        coll = bpy.data.collections.new(COLLECTION)
        bpy.context.scene.collection.children.link(coll)
    for o in list(coll.objects):
        data = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if data is not None and data.users == 0:
            (bpy.data.meshes if isinstance(data, bpy.types.Mesh) else bpy.data.curves).remove(data)
    made = {}
    for i, pat in enumerate(PATTERNS):
        ps = panes(pat, seg=seg)
        ws = [w for p in ps for _, w in p]
        mid = 0.5 * (max(ws) + min(ws))
        bm = bmesh.new()
        for p in ps:
            bm.faces.new([bm.verts.new((-(w - mid), u, 0.0)) for u, w in p])     # Y = u, X = -w: the sill toward +X
        bm.normal_update()
        for f in bm.faces:
            if f.normal.z < 0:
                f.normal_flip()
        me = bpy.data.meshes.new("WindowPattern " + pat["key"])
        bm.to_mesh(me)
        bm.free()
        ob = bpy.data.objects.new("WindowPattern " + pat["key"], me)
        ob.location = (origin[0] + step[0] * (i // per_row), origin[1] - step[1] * (i % per_row), origin[2])
        ob["aircraft"] = pat["aircraft"]
        ob["note"] = pat["note"]
        ob["post_width_m"] = pat.get("gap", GAP)
        coll.objects.link(ob)
        cu = bpy.data.curves.new("WindowPattern label " + pat["key"], "FONT")
        cu.body = pat["key"].replace("_", " ") + "  " + pat["aircraft"]
        cu.size = 0.11
        cu.align_x = "CENTER"
        lab = bpy.data.objects.new("WindowPattern label " + pat["key"], cu)
        lab.location = (ob.location.x + 0.5 * (max(ws) - min(ws)) + 0.16, ob.location.y, ob.location.z)
        lab.rotation_euler = (0.0, 0.0, math.radians(-90.0))            # reads left to right when the sill is toward the viewer
        coll.objects.link(lab)
        made[ob.name] = report(pat)
    return made


if __name__ == "window_patterns_live":
    RESULT = build_all()
