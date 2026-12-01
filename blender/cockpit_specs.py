"""
The cockpits, as numbers (docs/parts/22_cockpits.md has the reasons). Each spec is a function
that returns a dict, so nothing is shared between builds by accident.

    A  1 pilot              high speed   1 m   round fighter nose, bubble canopy
    B  pilot + operator     high speed   1 m   chined tandem nose, one long canopy
    C  2 pilots, 2 operators high speed  2 m   flat-bellied spaceplane nose, flush faceted windows
    D  2 pilots, 1 operator utility      2 m   short glazed nose with chin windows
    E  2 pilots, 4 operators utility     3 m   transport flight deck, many flat panes
    G  1 pilot              utility      1 m   jump jet nose: low canopy rail, a ground window each side

Frame: +X forward, +Z up, +Y left, metres. x = 0 is the joining face, a circle of diameter D.
Angles round the body ("theta") are measured from straight up, toward the left side.

Kitten sizes, measured from the stock capsule (CoreIVASpaceA, CoreIVAPropA): the game's seat point is
the kitten's eye point. The stock chair is 0.57 long, 0.67 wide and 0.60 tall, its middle 0.44 below
the eye point; the headrest stands 0.30 behind the eye point and is 0.45 wide and 0.42 tall. So a
seat here is given by that point ("eye" below). It was laid out for about 0.35 of clear room above
the point; the game's seated kitten, measured 2026-11-28 (blender/cockpit_kittens.py -- --study), stands
0.43 above it to its ear tips and is 0.70 across the ears, so most seats here are too high or their
canopies too narrow: docs/parts/22_cockpits.md, "the kittens seated in the cockpits". Not yet changed.

What the point is, exactly (KSA's code, IVASeat and KittenLocomotionTuning, 2026.11): the kitten's
model stands 0.63 below the seat point along the seat's up, and its eyes are 0.755 above the model's
origin, so the eyes are 0.125 ABOVE the seat point and the hips 0.63 below it. The cushion's top is
0.615 below the point here, so a kitten sits on it. A, B and C's pilots were first set as if the
point were the eyes and had their ears in the canopy; they were lowered 4 to 6 cm.
"""
import math

from mathutils import Vector


def nose(tau, q, p):
    """A nose taper: 1 at tau = 0, 0 at tau = 1. Bigger q keeps it full for longer; p under 1 rounds the tip."""
    t = min(max(tau, 0.0), 1.0)
    return max(0.0, 1.0 - t ** q) ** p


def ramp(x, a, b):
    """0 before a, 1 after b, smooth between."""
    if b == a:
        return 1.0 if x >= a else 0.0
    t = min(max((x - a) / (b - a), 0.0), 1.0)
    return t * t * (3.0 - 2.0 * t)


def mix(a, b, t):
    return a + (b - a) * t


#          colour (linear RGB)       rough  metal  extras
PALETTE = {
    "paint":    ((0.42, 0.44, 0.46), 0.48),
    "paint2":   ((0.55, 0.57, 0.59), 0.50),
    "dark":     ((0.030, 0.030, 0.034), 0.80),
    "radome":   ((0.085, 0.085, 0.090), 0.60),
    "stripe":   ((0.55, 0.10, 0.03), 0.45),
    "frame":    ((0.13, 0.14, 0.15), 0.50),
    "jamb":     ((0.30, 0.34, 0.30), 0.60),
    "bare":     ((0.56, 0.57, 0.59), 0.38, 1.0),
    "seam":     ((0.035, 0.035, 0.038), 0.85),
    "fastener": ((0.48, 0.49, 0.51), 0.40, 1.0),
    "tile":     ((0.022, 0.022, 0.025), 0.88),
    "glass":    ((0.035, 0.055, 0.065), 0.04, 0.0, {"alpha": 0.32, "vary": 0.0}),
    # inside
    "liner":    ((0.36, 0.40, 0.38), 0.72),
    "liner2":   ((0.24, 0.27, 0.26), 0.74),
    "floor":    ((0.075, 0.078, 0.082), 0.66),
    "bulkhead": ((0.30, 0.33, 0.32), 0.70),
    "rib":      ((0.31, 0.35, 0.33), 0.66),
    "seatframe": ((0.11, 0.115, 0.12), 0.50),
    "cushion":  ((0.115, 0.135, 0.095), 0.92),
    "belt":     ((0.42, 0.34, 0.13), 0.85),
    "buckle":   ((0.60, 0.60, 0.62), 0.32, 1.0),
    "panel":    ((0.022, 0.023, 0.026), 0.62),
    "console":  ((0.17, 0.18, 0.19), 0.58),
    "screen":   ((0.03, 0.42, 0.26), 0.12, 0.0, {"emit": 1.6, "vary": 0.0}),
    "screen2":  ((0.50, 0.30, 0.04), 0.12, 0.0, {"emit": 1.6, "vary": 0.0}),
    "screen3":  ((0.05, 0.22, 0.50), 0.12, 0.0, {"emit": 1.6, "vary": 0.0}),
    "gauge":    ((0.012, 0.012, 0.014), 0.18),
    "needle":   ((0.80, 0.80, 0.76), 0.50, 0.0, {"emit": 0.5, "vary": 0.0}),
    "bezel":    ((0.26, 0.27, 0.29), 0.40, 1.0),
    "knob":     ((0.030, 0.030, 0.034), 0.45),
    "switch":   ((0.62, 0.63, 0.65), 0.30, 1.0),
    "grip":     ((0.028, 0.028, 0.030), 0.88),
    "stick":    ((0.22, 0.23, 0.25), 0.42, 1.0),
    "red":      ((0.55, 0.035, 0.03), 0.50),
    "yellow":   ((0.70, 0.52, 0.03), 0.50),
    "white":    ((0.74, 0.74, 0.72), 0.55),
    "lamp":     ((0.90, 0.80, 0.55), 0.30, 0.0, {"emit": 2.5, "vary": 0.0}),
}


def paint(spec, t, c, normal):
    """Which material a face wears: from what it is (its tag), and for skin from where it is."""
    k = t["kind"]
    if k in ("skin", "facet"):
        return t.get("mat", "paint")
    if k == "edge":
        return "jamb" if t.get("cutter") == "mover" else "frame"
    if k == "cap":
        return "frame"
    if k == "rear":
        return "bare"
    if k == "glass":
        return "glass"
    if k in ("liner", "facet_in"):
        return "liner2" if c.z < spec["floor"] + spec.get("dado", 0.42) else "liner"
    if k == "floor":
        return "floor"
    if k == "bulkhead":
        return "bulkhead"
    if k in ("kit", "detail"):
        return t.get("mat", "console")
    return "paint"


# THE DOORS. Every crewed part's way out takes a ball of 0.76 m, the kitten's helmet (blender/egress_test.py; the owner,
# 2026-11-27: "also make sure the doors are big enough for the kittens to get out"). Four of the six cockpits did not
# and were changed on 2026-11-28, each by the least that passes with some margin:
#   A  0.59 -> 0.84  the canopy's cut line is 14 cm lower on the side (the opening was 0.69 m wide at the old sill) and it opens 85 degrees (was 50):
#                    at 60 the raised canopy still roofed the way out over (0.66), at 75 it only just let a helmet by (0.77)
#   C  0.60 -> 0.80  the door is 0.90 m wide (was 0.70), opens 110 degrees (was 100)
#   D  0.74 -> see egress.json  the door is 0.885 m wide (was 0.80: 0.845 gave only 0.77, the jambs and round corners take 7 cm) and opens 120
#                    degrees (was 100; the angle is not what limits it); the small aft window is 4.5 cm narrower to make room
#   E  0.48 -> 0.84  the roof hatch is 0.92 m square (was 0.60 by 0.68), opens 95 degrees (was 80)
# B (0.81) and G (1.07) passed as they were. The figures are the EXPORTED parts' (blender/out/cockpits/egress.json). The test's --design mode
# reads the design file for a first look in two minutes, but it flattered A by 0.4 m: an angle is tried properly by changing "open_deg" in the
# staged cockpits.json and running the test on that; a size needs the part exported.

# SIDE SEAMS. Every cockpit's side seam leaves its joining face at 90 degrees from the top: half way up, where a module
# frame behind it has its beam and the split between its two halves. They were at 104 (D), 100 (E) and 75 (C) degrees
# and B had none, so the line of the modules' split ran into the back of the cockpit and stopped. The owner,
# 2026-11-27: "for all cockpits they have seems that don't meet at the half way point so they don't merge seemlessly
# with cylinder modules behind them". A new cockpit keeps this.

# ---------------------------------------------------------------------------------------- A

def spec_a():
    L, R, x0 = 4.4, 0.5, 1.5

    def shape(x):
        tau = (x - x0) / (L - x0)
        s = nose(tau, 1.85, 0.80)
        droop = -0.20 * max(tau, 0.0) ** 2
        xi = min(max((x - 0.70) / 2.40, 0.0), 1.0)
        f = math.sin(math.pi * xi ** 1.45) ** 1.1 if 0.0 < xi < 1.0 else 0.0
        # nb: the belly a little squarer than a circle, but NOT at the joining face. It was 2.25 all the way aft, and
        # the back end stood 19.6 mm outside the 1 m circle at 135 degrees: a step against whatever was joined behind
        # (the owner, 2026-11-27: "A Shell doesn't have a proper circular connection so there is a seem there").
        return {"w": R * s, "zt": droop + R * s, "zb": droop - R * s, "zc": droop, "nt": 2.0, "nb": mix(2.0, 2.25, ramp(x, 0.02, 0.40)),
                "bh": 0.37 * f, "bw": 0.19 + 0.20 * math.sqrt(f)}

    def scheme(x, th):
        if x > 3.78:
            return "radome"
        if 2.90 < x < 3.74 and th < 22.5:
            return "dark"
        if th > 112.5:
            return "paint2"
        return "paint"

    return {
        "name": "A", "title": "single-seat fighter nose", "id": "Kestrel", "D": 1.0, "L": L, "wall": 0.035,
        "n_game": 40, "n_bake": 144, "m_game": 34, "m_bake": 120, "shape": shape, "scheme": scheme,
        "axis_z": lambda x: -0.20 * max((x - x0) / (L - x0), 0.0) ** 2,
        "cabin": (1.14, 2.98), "floor": -0.36, "skin_breaks": [2.2], "bands": [3.78, 2.90, 3.74],
        "windows": [
            {"name": "canopy", "view": "both", "moving": True, "r": 0.07,
             "pts": [(1.32, 0.42), (2.19, 0.35), (2.19, 1.7), (1.32, 1.7)]},
            {"name": "windscreen", "view": "both", "r": 0.06,
             "pts": [(2.29, 0.345), (2.86, 0.325), (2.86, 1.7), (2.29, 1.7)]},
        ],
        "mover": {"name": "Canopy", "view": "both", "pts": [(1.24, 0.22), (2.24, 0.15), (2.24, 1.8), (1.24, 1.8)],
                  "hinge": ((1.24, -0.2, 0.628), (1.24, 0.2, 0.628)), "open_deg": 85.0},
        # The hinge is at the TOP of the canopy's rear edge (it was at the foot of it, z 0.37 / 0.38). Turned open about
        # the foot, the rear frame swung back into the spine behind it: 116 (A) and 152 (B) triangles of the open
        # canopy cut the shell, up to 0.37 m from the hinge (cockpit_overview.py's test, 2026-11-27). About the top
        # nothing touches. A mover turns LEFT-handed about hinge a -> b by open_deg.
        "seats": [{"eye": (1.95, 0.0, 0.44), "role": "pilot"}],
        "lights": [{"at": (2.3, 0.0, 0.30)}],
        "rings": [0.40, 1.02, 3.30, 3.78], "strakes": [(90, 0.0, 3.30), (180, 0.0, 3.78), (0, 0.0, 1.02)],      # every strake ends on a ring (or runs into a window first): none stops in the middle of the skin
        "panels": [{"pts": [(0.50, -0.26), (0.92, -0.26), (0.92, 0.04), (0.50, 0.04)]},
                   {"pts": [(2.95, -0.24), (3.22, -0.24), (3.22, -0.02), (2.95, -0.02)]}],
        "palette": {"paint": ((0.36, 0.39, 0.42), 0.46), "paint2": ((0.50, 0.53, 0.56), 0.48)},
        "kit": {"panel_x": 2.62, "style": "fighter"},
    }


# ---------------------------------------------------------------------------------------- B

def spec_b():
    L, R, x0 = 5.6, 0.5, 2.2

    def shape(x):
        tau = (x - x0) / (L - x0)
        sw = nose(tau, 2.5, 0.90)
        sh = nose(tau, 1.5, 0.85)
        droop = -0.12 * max(tau, 0.0) ** 2
        chine = ramp(x, 1.0, 2.4)
        xi = min(max((x - 0.75) / 3.30, 0.0), 1.0)
        f = math.sin(math.pi * xi ** 1.2) ** 0.55 if 0.0 < xi < 1.0 else 0.0
        # The fairing eases in at both ends. A power under 1 leaves the sine with an upright start: the canopy fairing
        # began as a step 15 to 25 mm high at x = 0.75 and ended as one at 4.05, in the bake source only. The game mesh's
        # sections (0.2 m apart back there) stepped over it, so its faces stood up to 25 mm off the skin they were
        # baked from: smeared dark marks on the spine and on the nose (found by bake_coverage.py, 2026-11-28). Between
        # x = 1.08 and 3.885 nothing changes, so the windows, the canopy's cut and the way out are as they were. The
        # "stations" below put game sections on the two eases.
        f *= ramp(xi, 0.0, 0.10) * (1.0 - ramp(xi, 0.95, 1.0))
        return {"w": R * sw * (1.0 + 0.10 * chine * nose(tau, 3.0, 1.0)), "zt": droop + R * sh, "zb": droop - R * sh * mix(1.0, 0.86, chine), "zc": droop - 0.04 * chine * min(1.0, sh / 0.25),     # fading out at the tip, or the chine passes under the belly there
               
                "nt": mix(2.0, 1.45, chine), "nb": mix(2.0, 1.60, chine), "bh": 0.40 * f, "bw": 0.20 + 0.19 * math.sqrt(f)}

    def scheme(x, th):
        if x > 4.95:
            return "radome"
        if 3.90 < x < 4.80 and th < 22.5:
            return "dark"
        if 0.30 < x < 0.42:
            return "stripe"
        return "paint2" if th > 112.5 else "paint"

    return {
        "name": "B", "title": "tandem two-seat chined nose", "id": "Harrier", "D": 1.0, "L": L, "wall": 0.035,
        "n_game": 40, "n_bake": 144, "m_game": 40, "m_bake": 140, "shape": shape, "scheme": scheme,
        "axis_z": lambda x: -0.12 * max((x - x0) / (L - x0), 0.0) ** 2,
        "cabin": (1.10, 3.90), "floor": -0.30, "skin_breaks": [1.9, 3.6], "sharp": 30.0, "bands": [4.95, 3.90, 4.80, 0.30, 0.42],
        "stations": [0.75, 0.83, 0.91, 0.99, 1.08, 3.885, 3.94, 3.995, 4.05],      # sections of both meshes on the fairing's two eases (see shape)
        "windows": [
            {"name": "rear", "view": "both", "moving": True, "r": 0.07, "pts": [(1.40, 0.43), (2.32, 0.41), (2.32, 1.8), (1.40, 1.8)]},
            {"name": "front", "view": "both", "moving": True, "r": 0.07, "pts": [(2.42, 0.405), (3.28, 0.355), (3.28, 1.8), (2.42, 1.8)]},
            {"name": "windscreen", "view": "both", "r": 0.06, "pts": [(3.38, 0.345), (3.84, 0.315), (3.84, 1.8), (3.38, 1.8)]},
        ],
        "mover": {"name": "Canopy", "view": "both", "pts": [(1.32, 0.37), (3.33, 0.295), (3.33, 1.9), (1.32, 1.9)],
                  "hinge": ((1.32, -0.2, 0.742), (1.32, 0.2, 0.742)), "open_deg": 42.0},      # at the top of the rear edge, as A's and for A's reason
        "seats": [{"eye": (3.00, 0.0, 0.47), "role": "pilot"}, {"eye": (1.78, 0.0, 0.47), "role": "operator"}],
        "lights": [{"at": (3.3, 0.0, 0.30)}, {"at": (2.1, 0.0, 0.32)}],
        "rings": [0.36, 1.06, 4.30, 4.95], "strakes": [(180, 0.0, 4.95), (0, 0.0, 1.06), (90, 0.0, 1.06)],      # the side seam: see SIDE SEAMS below
        "panels": [{"pts": [(0.50, -0.26), (0.95, -0.26), (0.95, 0.02), (0.50, 0.02)]},
                   {"pts": [(4.00, -0.20), (4.40, -0.20), (4.40, -0.04), (4.00, -0.04)]}],
        "palette": {"paint": ((0.105, 0.115, 0.125), 0.42), "paint2": ((0.17, 0.18, 0.19), 0.44), "stripe": ((0.62, 0.50, 0.04), 0.45),
                    "radome": ((0.05, 0.05, 0.055), 0.6), "frame": ((0.07, 0.075, 0.08), 0.5)},
        "kit": {"panel_x": 3.62, "panel2_x": 2.42, "style": "fighter"},
    }


# ---------------------------------------------------------------------------------------- C

def spec_c():
    L, R, x0 = 6.0, 1.0, 2.6

    def shape(x):
        tau = (x - x0) / (L - x0)
        s = nose(tau, 2.0, 0.62)
        st = nose(tau, 1.35, 0.75)
        droop = -0.25 * max(tau, 0.0) ** 2
        flat = ramp(x, 0.5, 1.9)
        # The top droops by all of `droop` and the belly by 0.4 of it, which keeps the belly flat. Left like
        # that to the end, the top line comes down through the belly line 85 mm short of the tip and the
        # last sections are inside out: a pinched crease on the nose. Over the last fifth both go to 0.7,
        # so top, widest point and belly meet at one point.
        b = ramp(tau, 0.80, 1.0)
        dt, db = droop * mix(1.0, 0.7, b), droop * mix(0.4, 0.7, b)
        return {"w": R * s, "zt": dt + R * st, "zb": db - R * mix(1.0, 0.80, flat) * nose(tau, 2.6, 0.55),
                "zc": db - 0.30 * flat * nose(tau, 2.6, 0.55), "nt": mix(2.0, 2.15, flat), "nb": mix(2.0, 3.6, flat)}

    def scheme(x, th):
        if x > 5.55:
            return "radome"
        if th > 90.0 or x > 5.15:
            return "tile"
        if 3.42 < x < 5.15 and th < 78.75:        # the anti-glare panel: from 3.42 (it was 3.70) so the B-1B side panes' aft tips are inside it
            return "dark"
        return "paint"

    return {
        "name": "C", "title": "four-seat spaceplane nose", "id": "Albatross", "D": 2.0, "L": L, "wall": 0.05,
        "n_game": 48, "n_bake": 160, "m_game": 40, "m_bake": 140, "shape": shape, "scheme": scheme, "nose_cluster": 1.9,
        "cabin": (0.90, 4.80), "floor": -0.50, "skin_breaks": [1.7, 3.4, 4.8], "bands": [5.55, 5.15, 3.42],
        "windows": [
            # the windscreen: the B-1B pattern wrapped like a visor (build_cockpits.pattern), the owner's pick C2 of
            # 2026-11-26: steep-headed windscreens, a low side pane, a roof pane lying on the windscreen's head
            {"name": "ws", "pattern": "07_B1B", "r": 0.0, "scale": 1.10, "centre": (3.60, 0.30), "tilt": 0.0,
             "anchor": (4.74, 0.00), "phi_ref": 35.0, "w_ref": 0.10},
            {"name": "port", "view": "left1", "moving": True, "r": 0.11, "from": 0.2, "pts": [(1.66, 0.02), (1.96, 0.02), (1.96, 0.32), (1.66, 0.32)]},
        ],
        "mover": {"name": "Hatch", "view": "left", "from": 0.2, "r": 0.12, "pts": [(1.34, -0.42), (2.24, -0.42), (2.24, 0.50), (1.34, 0.50)],
                  "hinge": ((2.24, 1.02, -0.42), (2.24, 1.02, 0.50)), "open_deg": 110.0},     # 20 mm outside the skin (it was 30 mm inside it, and the open hatch cut its own frame)
        "seats": [{"eye": (3.65, 0.42, 0.34), "role": "pilot"}, {"eye": (3.65, -0.42, 0.34), "role": "pilot"},
                  {"eye": (2.50, 0.42, 0.42), "role": "operator"}, {"eye": (2.50, -0.42, 0.42), "role": "operator"}],
        "lights": [{"at": (3.3, 0.0, 0.70)}, {"at": (1.8, 0.0, 0.75)}],
        "rings": [0.45, 1.30, 3.20, 5.55], "strakes": [(0, 0.0, 5.55), (90, 0.0, 5.55)],        # both run into the windscreen's panes long before the ring
        "panels": [{"pts": [(0.55, 0.15), (1.10, 0.15), (1.10, 0.55), (0.55, 0.55)]},
                   # 2.60 to 3.05 (it was 3.05 to 3.50): clear of the ring at 3.20 and of the anti-glare panel's edge at 3.42
                   {"pts": [(2.60, -0.05), (3.05, -0.05), (3.05, 0.30), (2.60, 0.30)]}],
        "palette": {"paint": ((0.66, 0.67, 0.66), 0.42), "frame": ((0.10, 0.10, 0.11), 0.5), "dark": ((0.035, 0.035, 0.04), 0.7)},
        "kit": {"panel_x": 4.30, "style": "airliner", "sidestick": True, "desk_w": 0.62},
    }


# ---------------------------------------------------------------------------------------- D

def spec_d():
    L, R, x0 = 3.5, 1.0, 1.15

    def shape(x):
        tau = (x - x0) / (L - x0)
        s = nose(tau, 2.3, 0.50)
        boxy = ramp(x, 0.2, 1.2)
        droop = -0.16 * max(tau, 0.0) ** 2
        cab = mix(1.0, 0.30, ramp(x, 2.20, 3.05))
        return {"w": R * s * (1.0 + 0.05 * boxy * nose(tau, 3, 1)), "zt": droop + R * s * (1.0 + 0.04 * boxy) * cab, "zb": droop - R * s,
                "zc": droop - 0.05 * boxy * min(1.0, s / 0.25),      # fading out at the tip: the widest point must close on it with the belly, not pass under it
                "nt": mix(2.0, 2.5, boxy), "nb": mix(2.0, 2.7, boxy)}

    def scheme(x, th):
        if 0.30 < x < 0.62:
            return "stripe"
        if th > 123.75:
            return "paint2"
        return "paint"

    return {
        "name": "D", "title": "three-seat glazed utility nose", "id": "Heron", "D": 2.0, "L": L, "wall": 0.05,
        "n_game": 48, "n_bake": 160, "m_game": 32, "m_bake": 110, "shape": shape, "scheme": scheme, "nose_cluster": 2.1,
        # The cabin runs forward to 3.28 (it was 3.12) so that the lower tier of the glazed nose has cabin behind it.
        "cabin": (0.50, 3.28), "floor": -0.55, "skin_breaks": [1.3, 2.4], "bands": [0.30, 0.62],
        "windows": [
            # the glazed nose: the Mi-8 pattern wrapped like a visor (build_cockpits.pattern), the owner's pick D2
            # of 2026-11-26: two tiers of panes across the whole front, the lower drawing in toward the chin.
            # The wrap's settings are not the trial's as picked: that one stretched its lower panes to 1.85
            # times their drawn width. These keep every pane within 0.81 to 1.19 (window_wrap.TRIALS).
            # It takes the place of the windscreen, the chin windows and the brow windows.
            {"name": "ws", "pattern": "12_Mi8_feet", "r": 0.0, "scale": 1.15, "centre": (1.60, 0.40), "tilt": 0.0,
             "anchor": (2.65, 0.06), "phi_ref": 30.0, "w_ref": 0.0},
            # The side panes of the glazed nose reach back to x = 1.92, where the hatch used to have its last
            # 0.3 m. So the hatch stands 0.40 further aft than it did, its window with it; the fixed window
            # opposite mirrors the hatch's, and the small aft windows moved aft of the hatch.
            {"name": "doorL", "view": "left1", "moving": True, "r": 0.08, "from": 0.2, "pts": [(1.12, 0.02), (1.70, 0.02), (1.48, 0.62), (1.12, 0.62)]},
            {"name": "sideR", "view": "right1", "r": 0.08, "from": 0.2, "pts": [(1.12, 0.02), (1.70, 0.02), (1.48, 0.62), (1.12, 0.62)]},
            {"name": "aft", "view": "left", "r": 0.08, "from": 0.2, "pts": [(0.64, 0.08), (0.875, 0.08), (0.825, 0.58), (0.70, 0.58)]},      # 4.5 cm narrower: the door's aft edge moved aft (see THE DOORS)
        ],
        "mover": {"name": "Hatch", "view": "left", "from": 0.2, "r": 0.10, "pts": [(0.955, -0.66), (1.84, -0.66), (1.84, 0.74), (0.955, 0.74)],
                  "hinge": ((1.84, 1.02, -0.66), (1.84, 1.02, 0.74)), "open_deg": 120.0},
        "seats": [{"eye": (2.08, 0.45, 0.42), "role": "pilot"}, {"eye": (2.08, -0.45, 0.42), "role": "pilot"},
                  {"eye": (1.02, 0.10, 0.42), "role": "operator", "yaw": -90.0}],
        "lights": [{"at": (1.9, 0.0, 0.80)}, {"at": (1.0, 0.0, 0.80)}],
        "rings": [0.62, 1.32, 2.50], "strakes": [(180, 0.0, 2.50), (90, 0.0, 1.32)],
        "panels": [{"pts": [(0.12, -0.62), (0.52, -0.62), (0.52, -0.30), (0.12, -0.30)]}],
        "palette": {"paint": ((0.70, 0.70, 0.68), 0.44), "paint2": ((0.55, 0.56, 0.56), 0.5), "stripe": ((0.70, 0.17, 0.02), 0.45),
                    "frame": ((0.11, 0.12, 0.13), 0.5)},
        "kit": {"panel_x": 2.66, "style": "utility", "panel_drop": 0.22},
    }


# ---------------------------------------------------------------------------------------- E

def spec_e():
    L, R, x0 = 5.2, 1.5, 1.6

    def shape(x):
        tau = (x - x0) / (L - x0)
        s = nose(tau, 2.3, 0.52)
        droop = -0.45 * max(tau, 0.0) ** 2
        boxy = ramp(x, 0.3, 1.5) * nose(tau, 3, 1)
        cab = mix(1.0, 0.52, ramp(x, 3.25, 4.30))
        return {"w": R * s, "zt": droop + R * s * cab, "zb": droop - R * s, "zc": droop, "nt": mix(2.0, 2.25, boxy), "nb": mix(2.0, 2.5, boxy)}

    def scheme(x, th):
        if x > 4.62:
            return "radome"
        if 0.36 < x < 0.52:
            return "stripe"
        if th > 101.25:
            return "paint2"
        return "paint"

    return {
        "name": "E", "title": "six-seat transport flight deck", "id": "Pelican", "D": 3.0, "L": L, "wall": 0.06,
        "n_game": 56, "n_bake": 192, "m_game": 36, "m_bake": 130, "shape": shape, "scheme": scheme, "nose_cluster": 2.0,
        "axis_z": lambda x: -0.45 * max((x - x0) / (L - x0), 0.0) ** 2,
        "cabin": (0.55, 4.38), "floor": -0.35, "skin_breaks": [1.3, 2.6, 3.9], "dado": 0.55, "bands": [4.62, 0.36, 0.52],
        "windows": [
            # the windscreen: the 737 pattern wrapped like a visor (build_cockpits.pattern), the owner's pick E3 of
            # 2026-11-26: sills stepping down from windscreen to side window, a third pane running out to a point,
            # two eyebrow slits on the side panes' heads. The eyebrows take the place of the brow windows; the
            # chin windows are gone, as the picked pattern has none.
            {"name": "ws", "pattern": "01_B737_low1", "r": 0.0, "scale": 1.45, "centre": (2.90, 0.60), "tilt": 0.0,
             "anchor": (4.16, 0.00), "phi_ref": 35.0, "w_ref": 0.12},
            {"name": "obs", "view": "left", "r": 0.19, "from": 0.4, "pts": [(1.02, 0.50), (1.40, 0.50), (1.40, 0.88), (1.02, 0.88)]},
            {"name": "obs2", "view": "left", "r": 0.19, "from": 0.4, "pts": [(2.02, 0.50), (2.40, 0.50), (2.40, 0.88), (2.02, 0.88)]},
        ],
        "mover": {"name": "Hatch", "view": "top", "from": 0.5, "r": 0.10, "pts": [(2.20, -0.46), (3.12, -0.46), (3.12, 0.46), (2.20, 0.46)],
                  "hinge": ((2.20, -0.46, 1.47), (2.20, 0.46, 1.47)), "open_deg": 95.0},
        # The pilots sit 0.18 lower than they did (0.44, was 0.62). The 737 windscreen is shallower than the one it
        # replaced and its head came out below their eyes: level ahead they looked at the wall. From here they see
        # from about 13 degrees down to 30 up. The panel and pedestal follow the pilot's eye height (cockpit_kit).
        "seats": [{"eye": (3.38, 0.56, 0.44), "role": "pilot"}, {"eye": (3.38, -0.56, 0.44), "role": "pilot"},
                  {"eye": (2.20, 0.45, 0.62), "role": "operator", "yaw": 90.0}, {"eye": (2.20, -0.45, 0.62), "role": "operator", "yaw": -90.0},
                  {"eye": (1.20, 0.45, 0.62), "role": "operator", "yaw": 90.0}, {"eye": (1.20, -0.45, 0.62), "role": "operator", "yaw": -90.0}],
        "lights": [{"at": (3.0, 0.0, 1.20)}, {"at": (1.7, 0.0, 1.25)}],
        "rings": [0.36, 1.62, 2.90, 4.62], "strakes": [(180, 0.0, 4.62), (90, 0.0, 2.90), (0, 0.0, 2.90)],
        "panels": [{"pts": [(0.75, -0.95), (1.55, -0.95), (1.55, -0.45), (0.75, -0.45)]},
                   {"pts": [(3.30, -0.80), (3.90, -0.80), (3.90, -0.50), (3.30, -0.50)]}],
        "palette": {"paint": ((0.20, 0.25, 0.30), 0.46), "paint2": ((0.48, 0.51, 0.53), 0.5), "stripe": ((0.72, 0.56, 0.05), 0.45),
                    "radome": ((0.045, 0.045, 0.05), 0.6)},
        "kit": {"panel_x": 3.90, "style": "airliner", "panel_drop": 0.22},
    }


# ---------------------------------------------------------------------------------------- G

def spec_g():
    """
    The jump jet nose: one pilot, 1 m, short and drooped, with a low canopy rail and a low pane on
    each side under it for the view of the ground beside the aircraft. The owner asked for it on
    2026-11-26 ("we will need a jump jet cockpit with a window like you described") and picked trial
    G1 of blender/jumpjet_cockpit.py on 2026-11-27 ("for the jump jet g1 works best"). Its letter is
    the trial's. Size and crew were never confirmed in words: 1 m, 3.6 m long, one pilot, as shown.

    The trial drew its panes on the skin's chart; every edge of them is a plane seen edge-on from
    the side, so here they are ordinary side-view windows with the same corner points:

      canopy      over the rail, from the rear frame to the bow
      windscreen  ahead of the bow, down to the rail and to a base that climbs forward over the nose
      knee        the ground window, each side: under the rail, beside the pilot's knee and shin

    What differs from the trial: the knee panes sit 90 mm under the rail, not 65, so that the
    canopy's edge and both frames fit between them and the canopy glass. And the cabin is laid out
    for the view: the side consoles stop beside the seat (kit "console_to"), short of the knee
    panes, and the instrument panel stands ahead of them.

    The canopy opens sideways, hinged along its right rail, as a Hawk's does: hinged at the back
    it would swing its rear frame into the spine behind it.
    """
    L, R, x0 = 3.6, 0.5, 1.2
    hump = (0.45, 2.90, 0.40)

    def shape(x):
        tau = (x - x0) / (L - x0)
        s = nose(tau, 1.9, 0.85)
        droop = -0.30 * max(tau, 0.0) ** 2
        xi = min(max((x - hump[0]) / (hump[1] - hump[0]), 0.0), 1.0)
        f = math.sin(math.pi * xi ** 1.5) ** 1.1 if 0.0 < xi < 1.0 else 0.0
        # nb: round at the joining face, as A's (it was 2.2 all the way aft: 16 mm outside the circle at 135 degrees)
        return {"w": R * s, "zt": droop + R * s, "zb": droop - R * s, "zc": droop, "nt": 2.0, "nb": mix(2.0, 2.2, ramp(x, 0.02, 0.36)),
                "bh": hump[2] * f, "bw": 0.20 + 0.20 * math.sqrt(f)}

    def scheme(x, th):
        if x > 3.20:
            return "radome"
        if 3.04 < x < 3.20 and th < 30.0:
            return "dark"
        if th > 112.5:
            return "paint2"
        return "paint"

    def skin_y(x, z):
        """Half the body's width at station x and height z, on its upper half."""
        q = shape(x)
        lo, hi = 0.0, 0.5 * math.pi
        for _ in range(60):
            th = 0.5 * (lo + hi)
            y = q["w"] * math.sin(th)
            zz = q["zc"] + (q["zt"] - q["zc"]) * math.cos(th) + q["bh"] * (1.0 - min(y / q["bw"], 1.0) ** 2) ** 2
            lo, hi = (th, hi) if zz > z else (lo, th)
        return q["w"] * math.sin(0.5 * (lo + hi))

    rail = lambda x: 0.26 - 0.145 * (x - 1.10)             # the canopy rail in the side view: it falls toward the nose
    edge = lambda x: rail(x) - 0.045                       # the canopy's own lower edge, between the rail and the knee pane
    knee = lambda x, drop: rail(x) - 0.09 - drop
    ha, hb = 2.26, 1.12                                    # the hinge, front end first: the canopy turns left-handed about a -> b, as every mover does
    return {
        "name": "G", "title": "single-seat jump jet nose", "id": "Kite", "D": 1.0, "L": L, "wall": 0.035,
        "n_game": 40, "n_bake": 144, "m_game": 34, "m_bake": 120, "shape": shape, "scheme": scheme, "nose_cluster": 1.9,
        "axis_z": lambda x: -0.30 * max((x - x0) / (L - x0), 0.0) ** 2,
        "cabin": (1.05, 2.82), "floor": -0.38, "skin_breaks": [1.9], "bands": [3.20, 3.04],
        "windows": [
            {"name": "canopy", "view": "both", "moving": True, "r": 0.045,
             "pts": [(1.132, 0.255), (2.287, 0.088), (2.045, 1.7), (1.572, 1.7)]},
            {"name": "windscreen", "view": "both", "r": 0.045,
             "pts": [(2.353, 0.078), (2.563, 0.048), (3.20, 0.705), (3.20, 1.7), (2.110, 1.7)]},
            {"name": "knee", "view": "left", "r": 0.045, "from": 0.2,
             "pts": [(2.012, knee(2.012, 0.0)), (2.618, knee(2.618, 0.0)), (2.552, knee(2.552, 0.26)), (2.043, knee(2.043, 0.26))]},
        ],
        "mover": {"name": "Canopy", "view": "both", "pts": [(1.060, edge(1.060)), (2.327, edge(2.327)), (2.0625, 1.8), (1.543, 1.8)],
                  "hinge": ((ha, -skin_y(ha, edge(ha)) - 0.012, edge(ha)), (hb, -skin_y(hb, edge(hb)) - 0.012, edge(hb))), "open_deg": 65.0},
        "seats": [{"eye": (1.85, 0.0, 0.40), "role": "pilot"}],
        "lights": [{"at": (2.2, 0.0, 0.26)}],
        "rings": [0.36, 0.92, 3.20], "strakes": [(90, 0.0, 3.20), (180, 0.0, 3.20), (0, 0.0, 0.92)],     # the side one runs into the ground window
        "panels": [{"pts": [(0.46, -0.28), (0.84, -0.28), (0.84, 0.00), (0.46, 0.00)]},
                   {"pts": [(2.80, -0.33), (3.04, -0.33), (3.04, -0.16), (2.80, -0.16)]}],
        "palette": {"paint": ((0.27, 0.31, 0.35), 0.46), "paint2": ((0.46, 0.50, 0.53), 0.48)},
        "kit": {"panel_x": 2.66, "style": "fighter", "console_to": 1.98},
    }


LETTERS = "ABCDEG"          # every cockpit there is, in the order they stand in a file and on a sheet
SPECS = {"A": spec_a, "B": spec_b, "C": spec_c, "D": spec_d, "E": spec_e, "G": spec_g}

import module_specs as _modules                             # noqa: E402  (the modules: frames, halves, cabins; docs/parts/23_modules.md)

SPECS.update(_modules.SPECS)

# The owner's hand-made shapes, seat heights and the windows that go with them (2026-11-28; owner_reshape.py says what
# and why). Every reader of SPECS gets them: the build, unwrap, bake, export, checks and the kitten pictures alike.
import owner_reshape as _owner                              # noqa: E402

SPECS = {k_: _owner.wrap(k_, f_) for k_, f_ in SPECS.items()}
