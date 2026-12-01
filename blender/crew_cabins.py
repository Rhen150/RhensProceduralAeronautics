"""
Crew cabins: plain cylinders with a joining face at each end, 1 m, 2 m and 3 m across. The owner
asked for them on 2026-11-27: "we will also need a 1m, 2m and 3m crew cabines which are cylindrical.
i'm thinking for the 2m and 3m they can be split in half, so the halves can be crew, landing gear or
fuel. the halves will be modules that get slotted into an empty cylinder frame", and then: "lastly
can you add doors that open to all of these?"

This file is the LOOK ONLY, like window_wrap.py, inline_cockpit.py and jumpjet_cockpit.py: plain
solids with the glass, the seams and the doors drawn on them as thin patches 3 mm off the skin.
Nothing is cut, there is no cabin inside, no unwrap, no bake. What it is for: to settle which way
the cylinder is split, how the frame and its halves read, and where the doors go, before anything is
built for the game.

    blender -b --factory-startup --python blender/crew_cabins.py -- <out dir (absolute)>     # pictures and numbers, headless
    exec(compile(open(p).read(), p, "exec"), {"__name__": "crew_cabins_live"})               # into the open Blender

Three trials. The owner on 2026-11-27, after the first sheet (which had five: H3 and H5 were the 2 m
and 3 m frames split upright, into a left and a right half): "h2 h1 and h4 look good as concepts to
me. the landing gear should be larger though taking as much space as possible while being
physically realistic (no coliding or anything)."

    H1  1 m, one piece (too small to split)
    H2  2 m frame, split level: an upper and a lower half
    H4  3 m frame, split level

THE LANDING GEAR HALF is therefore not a plain solid like the others. It is a hollow bay with real
openings and doors and a gear that folds forward into it. First it was one leg on the centre line
with two wheels (0.77 m and 1.24 m across). Then, the same day: "for H2 and H4 can you give them
double gear instead of inline gear?" Read as: a leg each side, not one in the middle. So now there
are two legs, each with one wheel outboard of it, the wheels' middles half the body's diameter
apart, each under an opening of its own with a keel between the two (wheels 0.62 m and 0.99 m).
Then, with the gear review file open: "can you use asm_twist bake: fixed (outside) style landing
gear for the 2x landing gear on the 2m and 3m landing gear?" That object is the fixed shell of the
pod the mod's twist gear lives in. Read as: use that gear, the twist gear, for the two legs. The
pod itself cannot go into a cylinder (its doors hinge near its top and swing out sideways, so it
has to hang clear under whatever carries it), so the half's own bay stands in for the pod and the
gear inside it is the mod's, whole and unchanged: extract_gear_poses.py writes its pieces and its
animation out of the review file, and two of it stand in the bay, a left one and its mirror image,
scaled together to the largest size that folds away (gear_fit). Its wheel turns a quarter turn as
the leg swings aft and lies flat under the deck, which is why it suits a shallow bay. The leg is as long as gives the belly half the body's diameter over the ground,
or as long as the bay lets it fold, whichever is less. Then it is TESTED, not eyeballed (gear_test):
the gear is turned from down to folded in 2 degree steps and at every step its triangles are tried
against the bay's walls, deck and bulkheads and against the open doors; folded, against the shut
doors too. If anything touches, the wheels are made 10 mm smaller and it is all done again.

THE FRAME is a ring at each end (the joining faces), two beams along the skin where the split
meets it, and a spreader across each ring. A HALF is a D-shaped solid that fills one side of the
frame, its skin flush with the rings. Three kinds, told apart by colour here (the colours are for
the trial only): crew (light grey, windows, a door), landing gear (dark grey, bay doors, a leg),
fuel (tan, two straps and a filler cap).

Each trial is built three ways: SHUT (frame, a crew half and a gear half in place, doors shut, the
gear folded away inside), OPEN (the halves drawn out of the frame, the spare fuel half behind it,
every door turned open about its hinge, the gear down) and STOWED (the gear half alone, its doors
open and the gear folded away, to show how it fills the bay). A door is its own object whose origin is on its hinge line, with "hinge_axis"
and "open_deg" on it, the way the cockpits' movers are written for the game.

WHETHER KITTENS FIT is worked out here, not drawn in 3D (tools/crew_cabins_sheet.py draws the cross
sections). From cockpit_specs.py: the stock chair with a kitten in it needs 0.67 across, 1.09 up
(0.74 from the chair's underside to the eye point, 0.35 of room over it) and 0.57 along, rows 0.85
apart. Lying on its back it needs 0.67 across, 0.60 up and 1.09 along. A half's own room is what is
left inside the wall and over the beam.
"""
import importlib
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import convex_hull_2d

HERE = os.path.dirname(os.path.abspath(sys._getframe().f_code.co_filename)) if "__file__" not in globals() else os.path.dirname(os.path.abspath(__file__))
if not os.path.isdir(HERE) or not os.path.exists(os.path.join(HERE, "inline_cockpit.py")):
    HERE = os.path.join(os.environ.get("PROCAERO_REPO", os.getcwd()), "blender")
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import inline_cockpit as IC                               # noqa: E402

G, WW = IC.G, IC.WW

COLLECTION = "Crew cabin trials (plain body)"
TRIALS = [
    {"code": "H1", "D": 1.0, "L": 2.4, "split": None, "pattern": "1 m cabin, one piece"},
    {"code": "H2", "D": 2.0, "L": 2.5, "split": "level", "pattern": "2 m frame, upper and lower half"},
    # 3.3 m long, not 3.0 as first drawn: the gear's leg folds along the bay, so the bay's length is what caps the
    # belly's height over the ground. At 3.0 m that was 0.94 m whatever the gear's size; 3.3 m gives the 0.4 of a diameter wished for.
    {"code": "H4", "D": 3.0, "L": 3.3, "split": "level", "pattern": "3 m frame, upper and lower half"},
    # The owner, 2026-11-27, of H2 and H4 above: "are you not using the ASM_Twist landing gear that we already made?"
    # They carry its moving parts, but changed (leaning, a longer leg, a turned axle). Two trials with the gear in its
    # pods as made (H2P, H4P: pod_half, kept below, not built) were his answer to turn down: "i think you misunderstood,
    # i just wanted the gear not the fairings too, they still need to fit inside the half cylinder completly like they
    # did before." So beside H2 and H4 stand the same two cabins with the gear itself exactly as made, inside the half:
    # only scaled, standing upright, its leg and axle as they are.
    {"code": "H2A", "D": 2.0, "L": 2.5, "split": "level", "gear": "as made", "pattern": "2 m frame, the twist gear unchanged, inside the half"},
    {"code": "H4A", "D": 3.0, "L": 3.3, "split": "level", "gear": "as made", "pattern": "3 m frame, the twist gear unchanged, inside the half"},
]
RING, BEAM = 0.14, 0.10                     # an end ring's length, and the depth and width of the frame's members
WALL = {1.0: 0.035, 2.0: 0.05, 3.0: 0.06}   # as the cockpits of the same sizes
FIT = 0.02                                  # room kept between a seat's envelope and the wall
DECK, BULK, DOOR = 0.04, 0.06, 0.02         # the gear bay: its deck's thickness, its end walls', its doors'
TYRE_CLEAR = 0.03                           # room kept round a folded tyre
TRACK_WISH = 1.0                            # the wheels' middles this share of the body's diameter apart: as wide as the body
SPLAY_MOST = 30.0                           # and the legs lean out no more than this many degrees to get there
CLEAR_WISH = 0.4                            # the belly this share of the body's diameter over the ground, if the bay's length gives the leg for it
INNER_DOOR = 0.4                            # the share of an opening's width that its inner door covers
POSES = os.path.join(HERE, "out", "asm_twist_poses.npz")       # the mod's twist gear, written out by extract_gear_poses.py
SIT = {"across": 0.67, "up": 1.09, "along": 0.85}       # a kitten in the stock chair, and the pitch of the rows
LIE = {"across": 0.67, "up": 0.60, "along": 1.09}       # the same on its back
TOP, LEFT, BOTTOM, RIGHT = 0.0, 0.5 * math.pi, math.pi, 1.5 * math.pi          # where a slot's middle is, round from the top toward the left

MATS = {
    "paint": ("WrapTrial paint", (0.62, 0.64, 0.66), 0.45, 0.0),
    "glass": ("WrapTrial glass", (0.012, 0.018, 0.024), 0.08, 0.0),
    "frame": ("CabinTrial frame", (0.15, 0.17, 0.20), 0.45, 0.6),
    "gear": ("CabinTrial gear half", (0.40, 0.42, 0.45), 0.5, 0.0),
    "fuel": ("CabinTrial fuel half", (0.66, 0.55, 0.32), 0.5, 0.0),
    "deck": ("CabinTrial deck", (0.24, 0.25, 0.27), 0.6, 0.0),
    "open": ("CabinTrial opening", (0.015, 0.015, 0.018), 0.9, 0.0),
    "seam": ("CabinTrial seam", (0.07, 0.07, 0.08), 0.6, 0.0),
    "inner": ("CabinTrial door inside", (0.30, 0.31, 0.33), 0.6, 0.0),
    "tyre": ("CabinTrial tyre", (0.03, 0.03, 0.035), 0.8, 0.0),
    "leg": ("CabinTrial gear leg", (0.62, 0.63, 0.65), 0.35, 0.8),
}
ORDER = list(MATS)


def log(*a):
    print("[cabins]", *a)
    sys.stdout.flush()


def mat(key):
    return ORDER.index(key)


def pt(x, phi, r):
    return Vector((x, r * math.sin(phi), r * math.cos(phi)))


# ---------------------------------------------------------------------------------------- solids

def prism(bm, prof, x0, x1, m):
    """A closed solid: the outline prof (y, z) drawn out from x0 to x1."""
    a = [bm.verts.new((x0, y, z)) for y, z in prof]
    b = [bm.verts.new((x1, y, z)) for y, z in prof]
    n = len(prof)
    faces = [bm.faces.new((a[i], a[(i + 1) % n], b[(i + 1) % n], b[i])) for i in range(n)]
    faces += [bm.faces.new(a[::-1]), bm.faces.new(b)]
    for f in faces:
        f.material_index = m
        f.smooth = True
    return faces


def arc(a0, a1, r, seg):
    return [(r * math.sin(a0 + (a1 - a0) * i / seg), r * math.cos(a0 + (a1 - a0) * i / seg)) for i in range(seg + 1)]


def sector(bm, x0, x1, a0, a1, ro, ri, m, seg=64):
    """A piece of a tube between two angles; with ri None, the piece of the full disc that the chord closes (a D)."""
    prof = arc(a0, a1, ro, seg) + (arc(a1, a0, ri, seg) if ri else [])
    return prism(bm, prof, x0, x1, m)


def tube(bm, x0, x1, ro, ri, m, seg=96):
    """A full ring."""
    for k in range(seg):
        a, b = 2 * math.pi * k / seg, 2 * math.pi * (k + 1) / seg
        q = [[bm.verts.new(pt(x, t, r)) for t in (a, b)] for x in (x0, x1) for r in (ro, ri)]      # [x0 ro], [x0 ri], [x1 ro], [x1 ri]
        for quad in ((q[0][0], q[0][1], q[2][1], q[2][0]), (q[1][0], q[3][0], q[3][1], q[1][1]),
                     (q[0][0], q[1][0], q[1][1], q[0][1]), (q[2][0], q[2][1], q[3][1], q[3][0])):
            f = bm.faces.new(quad)
            f.material_index = m
            f.smooth = True
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)


def box(bm, lo, hi, m):
    return prism(bm, [(lo[1], lo[2]), (hi[1], lo[2]), (hi[1], hi[2]), (lo[1], hi[2])], lo[0], hi[0], m)


def wheel(bm, c, r, w, m, seg=36):
    """A wheel standing upright, its axle across the body."""
    ring = [[bm.verts.new((c[0] + r * math.cos(2 * math.pi * k / seg), c[1] + s * 0.5 * w, c[2] + r * math.sin(2 * math.pi * k / seg))) for k in range(seg)] for s in (-1, 1)]
    faces = [bm.faces.new((ring[0][k], ring[0][(k + 1) % seg], ring[1][(k + 1) % seg], ring[1][k])) for k in range(seg)]
    faces += [bm.faces.new(ring[0][::-1]), bm.faces.new(ring[1])]
    for f in faces:
        f.material_index = m
        f.smooth = True


def rod(bm, a, b, radius, m, seg=20):
    """A round bar from a to b."""
    a, b = Vector(a), Vector(b)
    ax = (b - a).normalized()
    u = ax.orthogonal().normalized()
    v = ax.cross(u)
    ring = [[bm.verts.new(q + (u * math.cos(2 * math.pi * k / seg) + v * math.sin(2 * math.pi * k / seg)) * radius) for k in range(seg)] for q in (a, b)]
    faces = [bm.faces.new((ring[0][k], ring[0][(k + 1) % seg], ring[1][(k + 1) % seg], ring[1][k])) for k in range(seg)]
    faces += [bm.faces.new(ring[0][::-1]), bm.faces.new(ring[1])]
    for f in faces:
        f.material_index = m
        f.smooth = True


def grid(bm, r, xa, xb, pa, pb, m):
    """A piece of a cylinder's skin of radius r, from station xa to xb and from angle pa to pb."""
    n = max(1, int(math.ceil(abs(pb - pa) / math.radians(3.0))))
    for k in range(n):
        a, b = pa + (pb - pa) * k / n, pa + (pb - pa) * (k + 1) / n
        f = bm.faces.new([bm.verts.new(pt(x, t, r)) for x, t in ((xa, a), (xb, a), (xb, b), (xa, b))])
        f.material_index = m
        f.smooth = True


def flat(bm, pts, m):
    f = bm.faces.new([bm.verts.new(q) for q in pts])
    f.material_index = m
    return f


# ---------------------------------------------------------------------------------------- things drawn on the skin

def chart(R, lift=0.0):
    """The cylinder's skin as (x, s): station, and length round from the top toward the left. -> point, normal."""
    def at(x, s):
        phi = s / R
        n = Vector((0.0, math.sin(phi), math.cos(phi)))
        return Vector((x, 0.0, 0.0)) + n * (R + lift), n
    return at


def rect(xc, sc, w, h, r):
    return G.rounded([(xc - 0.5 * w, sc - 0.5 * h), (xc + 0.5 * w, sc - 0.5 * h), (xc + 0.5 * w, sc + 0.5 * h), (xc - 0.5 * w, sc + 0.5 * h)], r, 6)


def patch(bm, R, outline, key, lift=0.0):
    missed = WW.pane_mesh(bm, chart(R, lift), [tuple(p) for p in outline], mat(key))
    if missed:
        raise RuntimeError(f"{missed} points of a patch found no skin")


class Part:
    """One object of a trial: a bmesh, where it goes when the halves are drawn out, and its hinge if it is a door."""

    def __init__(self, name, solid=False):
        self.name, self.bm, self.solid = name, bmesh.new(), solid
        self.out = Vector()                 # how far it moves when the trial is shown open
        self.hinge = None                   # (point on the hinge line, its direction, degrees)
        self.parent = None                  # the Part it belongs to (a door to its half)
        self.stow = None                    # (point, axis, degrees): how the gear is turned to fold it away
        self.group = ""                     # "gear" for everything of the gear half, which is also shown alone
        self.poses = None                   # {"down": (points, triangles, materials), "folded": ...} for a part that is not one turn about a line


def door(name, R, outline, a, axis, deg, key="paint", lifts=(0.004, -0.035)):
    """A door: the outside drawn 7 mm off the skin, an inside face 35 mm under it (or as `lifts` says). Turns about the line through a along axis."""
    p = Part(name)
    patch(p.bm, R, outline, key, lifts[0])
    patch(p.bm, R, outline, "inner", lifts[1])
    axis = Vector(axis).normalized()
    c = sum((v.co for v in p.bm.verts), Vector()) / len(p.bm.verts)
    away = lambda d: (a + Matrix.Rotation(math.radians(d), 3, axis) @ (c - a)).yz.length
    p.hinge = (Vector(a), axis, deg if away(deg) >= away(-deg) else -deg)      # the way that swings it away from the body
    return p


# ---------------------------------------------------------------------------------------- the frame and the halves

def half_span(R):
    """Half the angle a half's skin takes up: a quarter turn less the beam it stops at."""
    return 0.5 * math.pi - math.asin(0.5 * BEAM / R) - 0.004 / R


def frame(t):
    R, L = 0.5 * t["D"], t["L"]
    p = Part("frame", solid=True)
    m = mat("frame")
    for x0 in (0.0, L - RING):
        tube(p.bm, x0, x0 + RING, R, R - BEAM, m)
    d = math.asin(0.5 * BEAM / R)
    lines = (LEFT, RIGHT) if t["split"] == "level" else (TOP, BOTTOM)
    for c in lines:
        sector(p.bm, RING, L - RING, c - d, c + d, R, R - BEAM, m, seg=6)
    h, reach = 0.5 * BEAM, R - 0.5 * BEAM
    for x0 in (0.0, L - RING):              # a spreader across each ring, in the plane of the split
        if t["split"] == "level":
            box(p.bm, (x0, -reach, -h), (x0 + RING, reach, h), m)
        else:
            box(p.bm, (x0, -h, -reach), (x0 + RING, h, reach), m)
    return p


def half(t, kind, slot, name):
    """A half and what belongs to it: [Part, ...], the half itself first."""
    if kind == "gear":
        return pod_half(t, name) if t.get("gear") == "pod" else gear_half(t, name)
    R, L = 0.5 * t["D"], t["L"]
    x0, x1 = RING + 0.004, L - RING - 0.004
    xm, big = 0.5 * (x0 + x1), t["D"] > 2.5
    hs = half_span(R)
    body = Part(name, solid=True)
    faces = sector(body.bm, x0, x1, slot - hs, slot + hs, R, None, mat({"crew": "paint", "gear": "gear", "fuel": "fuel"}[kind]))
    faces[64].material_index = mat("deck")                 # the flat face (the chord closes the outline after 64 skin faces)
    marks = Part(name + " marks")
    marks.parent = body
    parts = [body, marks]
    side = -1 if abs(slot - RIGHT) < 1e-6 else 1
    if kind == "crew":
        w, h = (0.42, 0.36) if big else (0.36, 0.30)
        dw, dh = (0.62, 0.95) if big else (0.55, 0.76)
        if abs(slot - TOP) < 1e-6:          # an upper half: a row of windows each side, the door low on the left at the back
            phw, phd = math.radians(57 if big else 62), math.radians(60)
            sides = (1, -1)
        else:                               # a side half: its windows a little over the middle, the door under them at the back
            phw, phd = slot + side * math.radians(-10 if big else -12), slot + side * math.radians(7)
            sides = (side,)
        xd = x0 + 0.16 + 0.5 * dw
        pitch = 0.80 if big else 0.66
        n = int((x1 - x0 - 0.5) / pitch) + 1
        xs = [xm + pitch * (i - 0.5 * (n - 1)) for i in range(n)]
        for sg in sides:
            for x in xs:
                if sg == sides[0] and x - 0.5 * w < xd + 0.5 * dw + 0.12 and abs(slot - TOP) < 1e-6:
                    continue                # the door stands here
                if abs(slot - TOP) > 1e-6 and x - 0.5 * w < xd + 0.5 * dw + 0.12:
                    continue
                patch(marks.bm, R, rect(x, R * (phw if abs(slot - TOP) > 1e-6 else sg * phw), w, h, 0.09), "glass")
        sd = R * phd
        patch(marks.bm, R, rect(xd, sd, dw + 0.03, dh + 0.03, 0.115), "open", -0.001)
        dr = door(name + " door", R, rect(xd, sd, dw, dh, 0.10), pt(xd + 0.5 * dw, phd, R + 0.03),
                  (0.0, math.cos(phd), -math.sin(phd)), 100.0)
        patch(dr.bm, R, rect(xd, sd + side * 0.0 - 0.14 * (1 if abs(slot - TOP) < 1e-6 else side), 0.26, 0.22, 0.07), "glass", 0.0055)
        dr.parent = body
        parts.append(dr)
        body.note = {"door": f"{dw:g} m wide, {dh:g} m high, hinged at its front edge, opens 100 deg"}
    else:
        for x in (x0 + 0.22 * (x1 - x0), x1 - 0.22 * (x1 - x0)):
            patch(marks.bm, R, rect(x, R * slot, 0.07, 2 * R * (hs - 0.03), 0.0), "seam")
        patch(marks.bm, R, rect(xm, R * slot, 0.18, 0.18, 0.085), "seam")
        patch(marks.bm, R, rect(xm, R * slot, 0.12, 0.12, 0.058), "leg", 0.0015)
        body.note = {"fuel": "two straps and a filler cap; no door"}
    return parts


_TWIST = {}
LEG_RIDERS = ("Axle", "Tyre", "WheelHardware", "WheelInboard", "WheelOutboard")      # what is carried on the foot of the twist gear's leg


GAME = os.path.join(HERE, "out", "asm_twist_game.npz")      # the mod's game-level meshes of the same pieces, written by extract_gear_game.py


def twist(longer=0.0, upright=0.0, game=False):
    """
    The mod's own twist gear (asm_twist: a P-40 kind of main leg, whose wheel turns a quarter turn as
    the leg swings aft and lies flat when folded), as extract_gear_poses.py wrote it out of the
    review file: each piece's triangles and its place at every step from down to folded.

    longer: the leg made this much longer, in the gear's own metres. Everything that works the leg
    (the bearing, the gears that twist it, the brace's collar, the actuator) is at its head; below
    the collar there is only the tube, the axle and the wheel. So the tube is drawn out below the
    collar and the axle and wheel go down with its foot, at every step, along the leg's own line as
    it stands at that step. That is what the generator would do with a leg length to set
    (TwistKnuckle.Plan has none yet: the leg's length follows from the strut's diameter).

    upright: degrees. A gear that leans outward by this much (gear_fit's lean) would stand its
    wheel leaning too. So the axle and wheel are turned back by the same angle about the foot of
    the leg, about the fore-and-aft line as the gear stands down: the wheel stands upright on a
    leaning leg, on an axle that meets the leg at that angle, as on any gear with splayed legs.
    Folded, that same turn tips the flat wheel a little nose down or up.
    """
    key = (round(longer, 4), round(upright, 3), bool(game))
    if key in _TWIST:
        return _TWIST[key]
    if not os.path.exists(POSES):
        raise RuntimeError(f"{POSES} is not there: run blender/extract_gear_poses.py on the gear review file first (its header says how)")
    d = np.load(POSES)
    pieces = []
    for i, n in enumerate(d["names"]):
        P = d[f"poses_{i}"].astype(np.float64)
        pieces.append({"name": str(n), "v": d[f"verts_{i}"].astype(np.float64), "t": d[f"tris_{i}"], "uv": d[f"uv_{i}"], "poses": P,
                       "fixed": bool(np.allclose(P, P[0], atol=1e-6))})
    if game:
        # The same pieces as the game holds them (their own frames are the review pieces': extract_gear_game.py checks),
        # on the mod's baked gear sheet. The fit and its tests were made with the review meshes; this only changes what is drawn.
        if not os.path.exists(GAME):
            raise RuntimeError(f"{GAME} is not there: run blender/extract_gear_game.py first")
        gd = np.load(GAME)
        if [str(n_) for n_ in gd["names"]] != [q["name"] for q in pieces]:
            raise RuntimeError("the game meshes are not the review file's pieces")
        for i, q in enumerate(pieces):
            q["v"], q["t"], q["uv"] = gd[f"verts_{i}"].astype(np.float64), gd[f"tris_{i}"], gd[f"uv_{i}"]
    n = len(d["frames"])
    keep = [0] + [f for f in range(1, n) if any(not np.allclose(q["poses"][f], q["poses"][f - 1], atol=1e-6) for q in pieces)]
    if keep[-1] != n - 1:
        keep.append(n - 1)
    if not any(not q["fixed"] for q in pieces) or len(keep) < 10:
        raise RuntimeError("the gear's poses do not move: the extract is not of a retraction")
    by = {q["name"]: q for q in pieces}
    leg = by["KnuckleLeg"]
    inv = np.linalg.inv(leg["poses"])
    for nm in LEG_RIDERS:                                   # a check that they really are fixed to the leg, at every step
        rel = inv @ by[nm]["poses"]
        if not np.allclose(rel, rel[0], atol=1e-5):
            raise RuntimeError(f"{nm} does not ride on the leg: the leg cannot simply be made longer")
    if longer > 0.0 or upright != 0.0:
        M0 = leg["poses"][0]
        along = np.linalg.inv(M0[:3, :3]) @ np.array([0.0, 0.0, -longer])     # the lengthening, in the leg's own frame (the leg stands straight down at step 0)
        down = leg["v"] @ M0[:3, :3].T + M0[:3, 3]
        collar = by["BraceCollar"]
        cz = (collar["v"] @ collar["poses"][0][:3, :3].T + collar["poses"][0][:3, 3])[:, 2].min()
        foot = down[:, 2] < cz - 0.03                       # the leg's points below the collar
        if not foot.any() or foot.all():
            raise RuntimeError("no place on the leg to draw it out")
        axle = by["Axle"]["v"] @ by["Axle"]["poses"][0][:3, :3].T + by["Axle"]["poses"][0][:3, 3]
        low = down[down[:, 2] < down[:, 2].min() + 0.12]
        pivot = np.array([low[:, 0].mean(), low[:, 1].mean(), 0.5 * (axle[:, 2].min() + axle[:, 2].max())])     # where the axle leaves the leg
        c, sn = math.cos(math.radians(-upright)), math.sin(math.radians(-upright))
        turn = np.eye(4)
        turn[:3, :3] = np.array([[1.0, 0.0, 0.0], [0.0, c, -sn], [0.0, sn, c]])
        turn[:3, 3] = pivot - turn[:3, :3] @ pivot
        leg["v"] = leg["v"].copy()
        leg["v"][foot] += along
        shift = np.eye(4)
        shift[:3, 3] = along
        fix = shift @ np.linalg.inv(M0) @ turn @ M0         # in the leg's own frame: stand the wheel upright, then go down with the foot
        for nm in LEG_RIDERS:
            by[nm]["poses"] = leg["poses"] @ fix @ inv @ by[nm]["poses"]
        drop = np.array([0.0, 0.0, longer])                 # and the ground is that much lower: keep it near z = 0
        for q in pieces:
            q["poses"] = q["poses"].copy()
            q["poses"][:, :3, 3] += drop
    _TWIST[key] = {"pieces": pieces, "steps": keep, "longer": longer, "upright": upright}
    return _TWIST[key]


def at_step(piece, f):
    """A piece's points at a step, in the gear's own frame (ground at z = 0, the leg's root at y = 0, +X forward)."""
    M = piece["poses"][f]
    return piece["v"] @ M[:3, :3].T + M[:3, 3]


def lean(P, g):
    """Points of the left gear turned about the fore-and-aft line by g, so that the leg's foot stands further out than its head."""
    c, sn = math.cos(g), math.sin(g)
    return np.column_stack((P[:, 0], P[:, 1] * c - P[:, 2] * sn, P[:, 1] * sn + P[:, 2] * c))


_LEAN = {}
FOUND = os.path.join(HERE, "out", "crew_cabins_gear.json")    # what the search and the tests found, kept by the headless run


def stamp(t):
    """What a kept answer depends on: if any of it changes, the answer is worked out again."""
    return ["leaves", t.get("gear", "fitted"), CELL, t["D"], t["L"], TRACK_WISH, CLEAR_WISH, SPLAY_MOST, TYRE_CLEAR, DECK, BULK, DOOR, WALL[t["D"]],
            round(os.path.getmtime(POSES)) if os.path.exists(POSES) else 0]


def found(t):
    """
    The kept answer for a trial, or None. The search for the lean and the collision tests take
    minutes; run inside the owner's open Blender they hold his window for as long (they did, once).
    So the headless run (render_all) keeps what it found, and a build in the open scene only places it.
    """
    try:
        got = json.load(open(FOUND, encoding="utf-8")).get(t["code"])
    except (OSError, ValueError):
        return None
    return got if got and got["stamp"] == stamp(t) else None


def gear_fit(t, smaller=0.0):
    """
    The fit (gear_fit_at) at the lean that makes the stance as wide as wished: the least whole
    number of degrees at which the wheels' middles stand TRACK_WISH of the body's diameter apart,
    and no more than SPLAY_MOST. The least, because every degree of lean costs size (scan() prints
    the table). Fuselage-mounted main gear gets its stance the same way, by splayed legs.
    """
    key = (t["code"], round(smaller, 4))
    if key not in _LEAN and t.get("gear") == "as made":     # the gear as it is: upright, its own leg, only as big as fits
        _LEAN[key] = gear_fit_at(t, 0.0, smaller, clear_wish=0.0)
    kept = found(t)
    if key not in _LEAN and kept and abs(kept["smaller"] - smaller) < 1e-9:
        _LEAN[key] = gear_fit_at(t, kept["lean"], smaller)
    if key not in _LEAN:
        best = None
        for deg in range(0, int(SPLAY_MOST) + 1):
            try:
                f = gear_fit_at(t, float(deg), smaller)
            except RuntimeError:
                break
            best = f
            if f["track"] >= TRACK_WISH * t["D"]:
                break
        if best is None:
            raise RuntimeError("the twist gear does not fit this half at any lean")
        _LEAN[key] = best
    return _LEAN[key]


def gear_fit_at(t, splay, smaller=0.0, clear_wish=CLEAR_WISH):
    """
    Two of the twist gear in the lower half's bay, a left one and its mirror image, leaning out by
    `splay` degrees: how big, where, and how long in the leg. The owner's goal, 2026-11-27: "keep working on the
    gear until it is optimized, it needs a wider footprint with the gear being as large as it can
    be within that space. it also needs a decent ground clearance."

    What is free, and how each is settled:

    - LEAN. Each gear leans outward by `splay`, its foot further out than its head: that is what
      widens the stance beyond the bay it folds into. The wheel is stood upright again on the
      leaning leg (twist(upright)). Leaning costs size: the folded wheel no longer lies level
      under the deck. gear_fit picks the angle.
    - SIZE. The whole gear scaled, to the largest at which the folded gear is TYRE_CLEAR inside the
      bay's wall all round, under the deck at every step, and clear of the other gear.
    - PLACE. At that size, as far out and as low as it still fits (the stance counted in full, the
      height at half: the leg's length is what gives height).
    - LEG. Made longer (twist(longer)) until the belly is CLEAR_WISH of the body's diameter over
      the ground, or until the folded leg takes the whole length of the bay, whichever comes first.

    `smaller`: take this share off the scale that comes out (gear_half asks for it when the test finds a touch).
    """
    R, L, wall = 0.5 * t["D"], t["L"], WALL[t["D"]]
    rho = R - wall - TYRE_CLEAR
    zd = -(0.5 * BEAM + DECK)                               # the underside of the bay's deck
    x0, x1 = RING + 0.004, L - RING - 0.004
    bx0, bx1 = x0 + BULK, x1 - BULK
    room = (bx1 - bx0) - 2 * TYRE_CLEAR
    g = math.radians(splay)

    def clouds(tw):
        st = tw["steps"]
        whole = np.vstack([at_step(q, f) for q in tw["pieces"] for f in (st if not q["fixed"] else st[:1])])
        folded = np.vstack([at_step(q, st[-1]) for q in tw["pieces"]])
        tyre = next(q for q in tw["pieces"] if q["name"] == "Tyre")
        return lean(whole, g), lean(folded, g), lean(at_step(tyre, st[0]), g), lean(at_step(tyre, st[-1]), g)

    def seat(k, A, Fd, T):
        """The best place for the gear at scale k: (y, z) of its own origin, or None if it fits nowhere."""
        H = Fd[:, 1:][convex_hull_2d([tuple(q) for q in Fd[:, 1:]])]
        z_top = zd - TYRE_CLEAR - k * A[:, 2].max()         # no higher than this, or something meets the deck on the way
        y_in = 0.05 - k * A[:, 1].min()                     # no further in than this, or the two gears meet
        Y, Z = np.meshgrid(np.arange(y_in, y_in + 1.5, 0.005), np.arange(z_top, z_top - 1.5, -0.005))
        ok = np.ones_like(Y, bool)
        for hy, hz in H:
            ok &= (Y + k * hy) ** 2 + (Z + k * hz) ** 2 <= rho ** 2
        if not ok.any():
            return None
        J = Y - 0.5 * Z
        J[~ok] = -1e9
        at = np.unravel_index(J.argmax(), J.shape)
        return float(Y[at]), float(Z[at])

    tw = twist(0.0, splay)
    A, Fd, T, Tf = clouds(tw)
    lx = A[:, 0].max() - A[:, 0].min()
    k = min(room / lx, 4.0)
    while k > 0.2 and seat(k, A, Fd, T) is None:
        k -= 0.005
    if k <= 0.2:
        raise RuntimeError("the twist gear does not fit this half at any size")
    k = math.floor(k * (1.0 - smaller) * 1000) / 1000     # rounded down: rounded to the nearest it can come out a hair too big to seat
    while seat(k, A, Fd, T) is None:
        k = round(k - 0.001, 3)
    y, z = seat(k, A, Fd, T)
    clear0 = -(z + k * T[:, 2].min()) - R
    longer = max(0.0, min(max(0.0, clear_wish * t["D"] - clear0) / (k * math.cos(g)), room / k - lx))
    longer = math.floor(longer * 1000) / 1000
    if longer > 0.0:
        tw = twist(longer, splay)
        A, Fd, T, Tf = clouds(tw)
        spot = seat(k, A, Fd, T)
        if spot is None or k * (A[:, 0].max() - A[:, 0].min()) > room + 1e-6:
            raise RuntimeError("the longer leg does not fold into the bay after all")
        y, z = spot
    x_off = 0.5 * (bx0 + bx1) - 0.5 * k * (A[:, 0].max() + A[:, 0].min())

    def put(P, side=1):
        Q = lean(P, g)
        return np.column_stack((x_off + k * Q[:, 0], side * (y + k * Q[:, 1]), z + k * Q[:, 2]))

    a = np.column_stack((x_off + k * A[:, 0], y + k * A[:, 1], z + k * A[:, 2]))
    out = a[np.hypot(a[:, 1], a[:, 2]) > rho]
    if len(out) == 0:
        raise RuntimeError("at the size that fits, the gear does not reach out of the bay")
    beta = np.arctan2(out[:, 1], -out[:, 2])
    if math.degrees(beta.max()) + math.degrees(0.05 / R) > 80.0:
        raise RuntimeError(f"the wheel comes out {math.degrees(beta.max()):.0f} degrees round the side: there is no room for a door's hinge under the frame's beam")
    td = np.column_stack((y + k * T[:, 1], z + k * T[:, 2]))
    wheel_box = Tf[:, 1:][convex_hull_2d([tuple(q) for q in Tf[:, 1:]])]          # the folded wheel's outline, seen from behind
    return {"k": k, "put": put, "tw": tw, "zd": zd, "bx0": bx0, "bx1": bx1, "x0": x0, "x1": x1, "splay": splay, "longer": round(longer * k, 3),
            "xa": max(out[:, 0].min() - 0.05, bx0 + 0.01), "xb": min(out[:, 0].max() + 0.05, bx1 - 0.01),
            "ba": max(beta.min() - 0.05 / R, math.asin(0.05 / R)), "bb": beta.max() + 0.05 / R,
            "wheel": round(0.774 * k, 2), "tyre wide": round(0.295 * k, 2), "camber": round(float(math.degrees(math.atan2(np.ptp(T[:, 1]) - 0.295, 0.774))), 1),
            "track": round(float(td[:, 0].max() + td[:, 0].min()), 2), "clear": round(float(-td[:, 1].min() - R), 2), "ground": float(td[:, 1].min()),
            "leg": round(float(k * (1.2 + longer)), 2),
            "folded wheel": [(round(float(y + k * q[0]), 3), round(float(z + k * q[1]), 3)) for q in wheel_box]}


CELL = 0.015                                # the grid on the unrolled skin that the gear's crossings are stamped into, metres


def crossings(t, f):
    """
    Phase 1 of the original pods' doors (docs/parts/16_pod_doors.md), on this body: where the left
    gear crosses the skin at any step of its movement. Every triangle edge of a moving piece that
    has one end inside the skin's surface and one outside gives a point; the points are taken on
    the outside of the wall and on its inside. -> points (x, s): station, and length round the
    skin from the keel line, on the unrolled skin.
    """
    R, wall = 0.5 * t["D"], WALL[t["D"]]
    tw = f["tw"]
    out = []
    for q in tw["pieces"]:
        if q["fixed"]:
            continue
        if "e" not in q:
            e = np.vstack((q["t"][:, [0, 1]], q["t"][:, [1, 2]], q["t"][:, [2, 0]]))
            q["e"] = np.unique(np.sort(e, axis=1), axis=0)
        for f_ in tw["steps"]:
            P = f["put"](at_step(q, f_))
            rad = np.hypot(P[:, 1], P[:, 2])
            a, b = P[q["e"][:, 0]], P[q["e"][:, 1]]
            ra, rb = rad[q["e"][:, 0]], rad[q["e"][:, 1]]
            for r in (R, R - wall):
                hit = (ra - r) * (rb - r) < 0
                if hit.any():
                    w = ((r - ra[hit]) / (rb[hit] - ra[hit]))[:, None]
                    c = a[hit] + (b[hit] - a[hit]) * w
                    out.append(np.column_stack((c[:, 0], R * np.arctan2(c[:, 1], -c[:, 2]))))
    return np.vstack(out)


def twist_mesh(f, pose, fixed):
    """
    Both gears' fixed or moving pieces at a pose ("down" or "folded"): points, triangles, a material a
    triangle, and texture coordinates. The gear wears its own palette. The right gear is the left one's
    mirror image, its triangles turned over so they still face out.
    """
    tw = f["tw"]
    step = tw["steps"][0 if pose == "down" else -1]
    V, T, UV, n = [], [], [], 0
    for side in (1, -1):
        for q in tw["pieces"]:
            if q["fixed"] != fixed:
                continue
            pts = f["put"](at_step(q, step), side)
            V.append(pts)
            T.append((q["t"] if side > 0 else q["t"][:, ::-1]) + n)
            UV.append(q["uv"] if side > 0 else q["uv"][:, ::-1])
            n += len(pts)
    T = np.vstack(T)
    return np.vstack(V), T, np.full(len(T), PALETTE, dtype=np.int32), np.vstack(UV)


def gear_test(shell, mounts, doors, f, bigger=1.0):
    """
    The left gear taken through every step of its own animation, from down to folded, and at each
    step its moving pieces tried, triangle against triangle, against the bay and the mounts and the
    open doors; folded, against the shut doors too. (The right one is its mirror image in a bay
    that is its own mirror image.) -> {"steps", "touches"}: touches 0 is the pass.
    bigger: the gear this much larger about its own middle, for the control that must fail.
    """
    tw = f["tw"]
    fixed = bmesh.new()
    for src in (shell, mounts):
        vs = {v: fixed.verts.new(v.co) for v in src.verts}
        for face in src.faces:
            fixed.faces.new([vs[v] for v in face.verts])
    trees = [BVHTree.FromBMesh(fixed)]
    fixed.free()
    shut = []
    for d in doors:
        a, axis, deg = d.hinge
        o = d.bm.copy()
        shut.append(BVHTree.FromBMesh(o))
        o.transform(Matrix.Translation(a) @ Matrix.Rotation(math.radians(deg), 4, axis) @ Matrix.Translation(-a))
        trees.append(BVHTree.FromBMesh(o))
        o.free()
    moving = [q for q in tw["pieces"] if not q["fixed"]]
    mid = None
    touches = 0
    for f_ in tw["steps"]:
        V, T, n = [], [], 0
        for q in moving:
            pts = f["put"](at_step(q, f_))
            V.append(pts)
            T.append(q["t"] + n)
            n += len(pts)
        V = np.vstack(V)
        if bigger != 1.0:
            mid = V.mean(0) if mid is None else mid
            V = mid + (V - mid) * bigger
        tree = BVHTree.FromPolygons(V.tolist(), np.vstack(T).tolist())
        touches += sum(len(tree.overlap(tr)) for tr in trees)
        if f_ == tw["steps"][-1]:
            touches += sum(len(tree.overlap(tr)) for tr in shut)
    return {"steps": len(tw["steps"]), "touches": touches}


def gear_self(tw):
    """The wheel and axle against the rest of the same gear, at every step: how many triangle pairs touch."""
    riders = [q for q in tw["pieces"] if q["name"] in LEG_RIDERS]
    rest = [q for q in tw["pieces"] if q["name"] not in LEG_RIDERS and q["name"] != "KnuckleLeg"]
    n = 0
    for f_ in tw["steps"]:
        trees = []
        for group in (riders, rest):
            V, T, k = [], [], 0
            for q in group:
                pts = at_step(q, f_)
                V.append(pts)
                T.append(q["t"] + k)
                k += len(pts)
            trees.append(BVHTree.FromPolygons(np.vstack(V).tolist(), np.vstack(T).tolist()))
        n += len(trees[0].overlap(trees[1]))
    return n


def scan(angles=(0.0, 4.0, 8.0, 12.0, 16.0, 20.0, 24.0, 28.0)):
    """The fit at several leans, for both split trials: what a degree of lean buys and costs. No collision test, only the fit."""
    rows = []
    for t in TRIALS:
        if not t["split"]:
            continue
        for a in angles:
            try:
                f = gear_fit_at(t, a)
                rows.append((t["code"], a, float(f["k"]), float(f["wheel"]), f["track"], f["clear"], float(f["longer"]), round(math.degrees(f["bb"]))))
            except RuntimeError as e:
                rows.append((t["code"], a, str(e)))
    return rows


_GEAR = {}                                                  # what the search found for a trial, so the test runs once a trial and not once a picture


# ---------------------------------------------------------------------------------------- the gear doors, made the way the pods' are
#
# The owner, 2026-11-27: "can you work on making the doors more interesting? reference how our original
# gear was made. also use the gear that i instructed you to use before for the crew modules." The
# original is docs/parts/16_pod_doors.md (PodDoors.cs): the opening is where the gear crosses the skin,
# found from its own movement; the cut round it has edges along the body, round it and at 45 degrees,
# about twelve of them; a section of the cut opens as two leaves split along its middle and hinged along
# the body at their outer edges, at the least angle from 90 to 160 degrees that clears the gear; leaves
# have thickness, and hinges with knuckles and arms. The same here, on the cylinder's unrolled skin
# (x along the body, s round it from the keel line), for the twist gear as it stands in the bay.

def kpt(x, s, r, R, side=1):
    """A point at station x, s round the skin from the keel line (measured on the skin, radius R), at radius r."""
    b = side * s / R
    return Vector((x, r * math.sin(b), -r * math.cos(b)))


def keel(R, side=1, lift=0.0):
    """The lower skin as a chart for WW.pane_mesh: (x, s from the keel line) -> point, normal. lift 0 is on the skin."""
    def at(x, s):
        b = side * s / R
        n = Vector((0.0, math.sin(b), -math.cos(b)))
        return Vector((x, 0.0, 0.0)) + n * (R + lift - WW.LIFT), n
    return at


def grow(g, n):
    """A grid of cells grown by n cells all round (the grid has a margin wider than n)."""
    out = g.copy()
    for dx in range(-n, n + 1):
        for ds in range(-n, n + 1):
            if dx * dx + ds * ds <= n * n and (dx or ds):
                out |= np.roll(np.roll(g, dx, 0), ds, 1)
    return out


def door_cut(t, f):
    """
    Phases 1 and 2: the opening, and the cut round it.

    The crossings (crossings()) are stamped into cells CELL square, joined up across the gaps between
    one step of the movement and the next (grown and shrunk again by 6 cm), holes filled, and grown
    by 4.5 cm: the opening, with its clearance from the gear in it. Each side of the cut is then the
    tightest line outside the opening that runs only along the body or at 45 degrees: the opening's
    side is first held to a slope of 1 at most, its level stretches are flattened to their highest,
    and the 45 degree runs between them follow; then each end corner is cut off at 45 degrees as far
    as the opening lets it. The cut's two ends are square.

    -> the cut's upper and lower sides as corner points (x, s), the wheel's part and the leg's slot
    (if the opening has one), and the line the wheel's two leaves part on.
    """
    R = 0.5 * t["D"]
    P = crossings(t, f)
    pad = 12
    x0, s0 = P[:, 0].min() - pad * CELL, P[:, 1].min() - pad * CELL
    nx, ns = int(np.ptp(P[:, 0]) / CELL) + 2 * pad + 2, int(np.ptp(P[:, 1]) / CELL) + 2 * pad + 2
    g = np.zeros((nx, ns), bool)
    g[((P[:, 0] - x0) / CELL).astype(int), ((P[:, 1] - s0) / CELL).astype(int)] = True
    g = grow(g, 4)
    out = np.zeros_like(g)                                  # fill the holes: whatever empty cell the border cannot reach
    out[0, :] = out[-1, :] = out[:, 0] = out[:, -1] = True
    while True:
        more = grow(out, 1) & ~g
        if (more == out).all():
            break
        out = more
    g = ~out
    g = ~grow(~g, 4)
    g = grow(g, 3)
    cols = np.where(g.any(1))[0]
    if len(cols) != cols[-1] - cols[0] + 1:
        raise RuntimeError("the opening is in more than one piece along the body")
    xs = x0 + (cols + 0.5) * CELL
    lo = np.array([s0 + np.argmax(g[c]) * CELL for c in cols])
    hi = np.array([s0 + (ns - np.argmax(g[c][::-1])) * CELL for c in cols])

    def side_of(h, apart=0.03):
        """h: the opening's side to stay above. -> the cut's side: level runs and 45 degree runs only. Levels nearer than `apart` are one."""
        def held(e):
            e = e.copy()
            for k in range(1, len(e)):
                e[k] = max(e[k], e[k - 1] - CELL)
            for k in range(len(e) - 2, -1, -1):
                e[k] = max(e[k], e[k + 1] - CELL)
            return e
        e = held(h)
        ramp = np.abs(np.diff(e, append=e[-1])) > 0.97 * CELL
        k = 0
        while k < len(e):
            m = k
            while m < len(e) and ramp[m] == ramp[k]:
                m += 1
            if not ramp[k] or m - k < 3:                    # a level stretch (or a ramp too short to be one): flat at its highest
                e[k:m] = e[k:m].max()
            k = m
        e = held(e)
        levels = sorted(set(np.round(e[np.abs(np.diff(e, append=e[-1])) < 1e-9], 4)))
        for u, v in zip(levels, levels[1:]):                # two levels a hair apart are one
            if v - u < apart:
                e[np.abs(e - u) < 1e-4] = v
        # no pocket between two higher stretches: joining levels leaves the runs between them behind as notches
        e = np.maximum(e, np.minimum(np.maximum.accumulate(e), np.maximum.accumulate(e[::-1])[::-1]))
        e = held(e)
        for end in (0, -1):                                 # cut the end corner off at 45 degrees, as far as the opening lets it
            seq = e if end == 0 else e[::-1]
            hh = h if end == 0 else h[::-1]
            run = 1
            while run < len(seq) and abs(seq[run] - seq[0]) < 1e-9:
                run += 1
            best = 0
            for c in range(1, min(run, int(0.45 * (seq[0] - (lo if h is hi else -hi)[0 if end == 0 else -1]) / CELL))):
                if all(seq[0] - (c - k) * CELL >= hh[k] for k in range(c)):
                    best = c
                else:
                    break
            for k in range(best):
                seq[k] = seq[0 + best] - (best - k) * CELL if False else seq[best] - (best - k) * CELL
        return e

    up, dn = side_of(hi), -side_of(-lo)

    def corners(e):
        pts = [(float(xs[0] - 0.5 * CELL), float(e[0]))]
        for k in range(1, len(e) - 1):
            if abs((e[k] - e[k - 1]) - (e[k + 1] - e[k])) > 0.2 * CELL:
                pts.append((float(xs[k]), float(e[k])))
        pts.append((float(xs[-1] + 0.5 * CELL), float(e[-1])))
        out = [pts[0]]
        for k in range(1, len(pts) - 1):                    # a corner is where the run really turns
            (ax, ay), (bx, by), (cx, cy) = out[-1], pts[k], pts[k + 1]
            if abs((bx - ax) * (cy - by) - (by - ay) * (cx - bx)) > 1e-4 * math.hypot(bx - ax, by - ay) and math.hypot(bx - ax, by - ay) > 1.5 * CELL:
                out.append(pts[k])
        out.append(pts[-1])
        return out

    U, L = corners(up), corners(dn)
    if len(U) + len(L) > 14:                                # too many edges (the original's rule: "12 is a good target"): fewer, coarser levels
        up, dn = side_of(hi, 0.16), -side_of(-lo, 0.16)
        U, L = corners(up), corners(dn)
    width = up - dn
    wide = width > 0.35 * width.max()                       # a slot is a stretch under a third as wide as the wheel's part, and a quarter metre long at least
    slot = None
    narrow = np.where(~wide)[0]
    if len(narrow) * CELL > 0.25 and (narrow[-1] == len(xs) - 1 or narrow[0] == 0):
        fwd = narrow[-1] == len(xs) - 1                     # the slot runs forward from the wheel's part (the gear folds aft)
        most = lambda v: float(max(set(np.round(v, 4).tolist()), key=np.round(v, 4).tolist().count))
        s_hi, s_lo = most(up[narrow]), most(dn[narrow])     # the slot's two sides: the levels most of it lies at
        run = range(len(xs) - 1, -1, -1) if fwd else range(len(xs))
        k = None
        for m in run:                                       # back from the cut's end for as long as it is no wider than the slot
            if up[m] > s_hi + 1e-3 or dn[m] < s_lo - 1e-3:
                break
            k = m
        slot = {"from": float(xs[k]) if fwd else float(xs[0] - 0.5 * CELL), "to": float(xs[-1] + 0.5 * CELL) if fwd else float(xs[k]),
                "lo": s_lo, "hi": s_hi, "forward": bool(fwd)}
        if slot["to"] - slot["from"] < 0.25:
            slot = None
    blob = width > 0.5 * width.max()
    mid = 0.5 * (slot["lo"] + slot["hi"]) if slot else 0.5 * float(up[blob].max() + dn[blob].min())
    edges = len(U) - 1 + len(L) - 1 + 2
    return {"U": U, "L": L, "xa": U[0][0], "xb": U[-1][0], "slot": slot, "mid": mid, "edges": edges, "R": R,
            "area": float(width.sum() * CELL), "opening area": float(g.sum() * CELL * CELL),
            "top": float(up[blob].max()), "bottom": float(dn[blob].min())}


def side_at(chain, x):
    return float(np.interp(x, [q[0] for q in chain], [q[1] for q in chain]))


def region(cut, xa, xb, lo, hi):
    """
    The piece of the cut between stations xa and xb and between two lines round the body, each a
    number (a level) or "L" / "U" (the cut's own side): its outline (x, s), anticlockwise. None if empty.
    """
    f_lo = (lambda x: max(side_at(cut["L"], x), lo)) if not isinstance(lo, str) else (lambda x: side_at(cut["L"], x))
    f_hi = (lambda x: min(side_at(cut["U"], x), hi)) if not isinstance(hi, str) else (lambda x: side_at(cut["U"], x))
    xs = sorted({round(x, 6) for x in [xa, xb] + [q[0] for q in cut["U"] + cut["L"] if xa < q[0] < xb] + np.arange(xa, xb, 0.5 * CELL).tolist()})
    keep = [x for x in xs if f_hi(x) - f_lo(x) > 0.012]
    if len(keep) < 3:
        return None
    top = [(x, f_hi(x)) for x in keep]
    bot = [(x, f_lo(x)) for x in keep]
    poly = [poly_q for k, poly_q in enumerate(bot + top[::-1])]
    poly = [q for k, q in enumerate(poly) if math.hypot(q[0] - poly[k - 1][0], q[1] - poly[k - 1][1]) > 1e-5]      # no point twice
    out = []
    for k, q in enumerate(poly):                            # drop the points that lie on a straight run: keep where the line turns
        a_, b_ = poly[k - 1], poly[(k + 1) % len(poly)]
        u, v = (q[0] - a_[0], q[1] - a_[1]), (b_[0] - q[0], b_[1] - q[1])
        if abs(u[0] * v[1] - u[1] * v[0]) > 1e-3 * math.hypot(*u) * math.hypot(*v):
            out.append(q)
    return out if len(out) >= 3 else None


def leaf(name, t, outline, hinge_s, hinge_x, side, key="gear"):
    """
    Phase 4, a leaf: the outline (x, s) with its thickness, 4 mm clear of the cut all round; a frame
    round its inner face and a rib from each hinge across it; and its hinges, along the line at
    hinge_s from hinge_x[0] to hinge_x[1]: one every 0.6 m or so, 2 at least and 5 at most, each a
    knuckle on the leaf between two on the body, a strap from the knuckle onto the leaf's inner face.
    The Part's hinge is that line; its angle is set later (open_angle). The body's knuckles and
    their brackets come back as a second bmesh, to go on the bay.
    """
    R = 0.5 * t["D"]
    p = Part(name)
    bm = p.bm
    pts = G.offset_outline([tuple(q) for q in outline], -0.004)
    WW.pane_mesh(bm, keel(R, side, 0.0), pts, mat(key))
    WW.pane_mesh(bm, keel(R, side, -DOOR), pts, mat("inner"))
    dense = []
    for k in range(len(pts)):
        a_, b_ = Vector(pts[k]), Vector(pts[(k + 1) % len(pts)])
        n = max(1, int((b_ - a_).length / 0.03))
        dense += [a_.lerp(b_, m / n) for m in range(n)]
    for k in range(len(dense)):                             # the side walls
        a_, b_ = dense[k], dense[(k + 1) % len(dense)]
        flat(bm, [kpt(a_.x, a_.y, R, R, side), kpt(b_.x, b_.y, R, R, side), kpt(b_.x, b_.y, R - DOOR, R, side), kpt(a_.x, a_.y, R - DOOR, R, side)], mat("inner"))
    ring_a, ring_b = G.offset_outline(pts, -0.018), G.offset_outline(pts, -0.050)       # the frame round the inner face
    if len(ring_a) == len(ring_b):
        for k in range(len(ring_a)):
            a0, a1, b0, b1 = ring_a[k], ring_a[(k + 1) % len(ring_a)], ring_b[k], ring_b[(k + 1) % len(ring_b)]
            n = max(1, int((Vector(a1) - Vector(a0)).length / 0.04))
            for m in range(n):
                u0, u1 = m / n, (m + 1) / n
                qa0, qa1 = Vector(a0).lerp(Vector(a1), u0), Vector(a0).lerp(Vector(a1), u1)
                qb0, qb1 = Vector(b0).lerp(Vector(b1), u0), Vector(b0).lerp(Vector(b1), u1)
                rr = R - DOOR - 0.014
                flat(bm, [kpt(qa0.x, qa0.y, rr, R, side), kpt(qa1.x, qa1.y, rr, R, side), kpt(qb1.x, qb1.y, rr, R, side), kpt(qb0.x, qb0.y, rr, R, side)], mat("frame"))
                for (u, v) in ((qa0, qa1), (qb0, qb1)):
                    flat(bm, [kpt(u.x, u.y, rr, R, side), kpt(v.x, v.y, rr, R, side), kpt(v.x, v.y, R - DOOR, R, side), kpt(u.x, u.y, R - DOOR, R, side)], mat("frame"))
    s_lo, s_hi = min(q[1] for q in pts), max(q[1] for q in pts)
    away = -1.0 if abs(hinge_s - s_hi) < abs(hinge_s - s_lo) else 1.0      # from the hinge line, which way the leaf lies
    n = int(min(5, max(2, round((hinge_x[1] - hinge_x[0]) / 0.6))))
    body = bmesh.new()
    kr, rr = 0.013, R + 0.004
    stations = [hinge_x[0] + (hinge_x[1] - hinge_x[0]) * (k + 0.5) / n for k in range(n)]
    for x in stations:
        rod(bm, kpt(x - 0.035, hinge_s, rr, R, side), kpt(x + 0.035, hinge_s, rr, R, side), kr, mat("leg"), seg=12)
        for sg in (-1, 1):
            rod(body, kpt(x + sg * 0.037, hinge_s, rr, R, side), kpt(x + sg * 0.085, hinge_s, rr, R, side), kr, mat("leg"), seg=12)
            # the body's bracket: from its knuckle back onto the skin beside the cut
            q = [kpt(x + sg * 0.040, hinge_s - away * 0.004, R + 0.001, R, side), kpt(x + sg * 0.082, hinge_s - away * 0.004, R + 0.001, R, side),
                 kpt(x + sg * 0.082, hinge_s - away * 0.075, R + 0.001, R, side), kpt(x + sg * 0.040, hinge_s - away * 0.075, R + 0.001, R, side)]
            flat(body, q, mat("leg"))
        # the leaf's strap, outside and in: from the knuckle onto the leaf, and a rib on from it across the inner face
        q = [kpt(x - 0.03, hinge_s + away * 0.006, R + 0.001, R, side), kpt(x + 0.03, hinge_s + away * 0.006, R + 0.001, R, side),
             kpt(x + 0.022, hinge_s + away * 0.11, R + 0.001, R, side), kpt(x - 0.022, hinge_s + away * 0.11, R + 0.001, R, side)]
        flat(bm, q, mat("leg"))
        span = [q_[1] for q_ in pts if abs(q_[0] - x) < 1e9]
        lo_x = max((min(a_[1], b_[1]) for a_, b_ in zip(pts, pts[1:] + pts[:1]) if min(a_[0], b_[0]) <= x <= max(a_[0], b_[0])), default=s_lo)
        e0, e1 = hinge_s + away * 0.03, hinge_s + away * max(0.06, (s_hi - s_lo) - 0.05)
        rr2 = R - DOOR - 0.022
        m = max(1, int(abs(e1 - e0) / 0.05))
        for k in range(m):
            sa, sb = e0 + (e1 - e0) * k / m, e0 + (e1 - e0) * (k + 1) / m
            inside = lambda sv: any(True for _ in [0]) and WW.W._inside((x, sv), [tuple(q_) for q_ in ring_b]) if len(ring_b) > 2 else True
            if not (inside(sa) and inside(sb)):
                continue
            for dx0, dx1, r0, r1 in ((-0.02, 0.02, rr2, rr2), (-0.02, -0.02, R - DOOR, rr2), (0.02, 0.02, rr2, R - DOOR)):
                flat(bm, [kpt(x + dx0, sa, r0, R, side), kpt(x + dx1, sa, r1, R, side), kpt(x + dx1, sb, r1, R, side), kpt(x + dx0, sb, r0, R, side)], mat("frame"))
    p.hinge = (kpt(hinge_x[0], hinge_s, R + 0.004, R, side), Vector((1.0, 0.0, 0.0)), 0.0)
    p.hinges = n
    return p, body


def step_trees(f, bigger=1.0):
    """The left gear's moving pieces as one tree of triangles a step of its movement."""
    tw = f["tw"]
    moving = [q for q in tw["pieces"] if not q["fixed"]]
    out, mid = [], None
    for f_ in tw["steps"]:
        V, T, n = [], [], 0
        for q in moving:
            pts = f["put"](at_step(q, f_))
            V.append(pts)
            T.append(q["t"] + n)
            n += len(pts)
        V = np.vstack(V)
        if bigger != 1.0:
            mid = V.mean(0) if mid is None else mid
            V = mid + (V - mid) * bigger
        out.append(BVHTree.FromPolygons(V.tolist(), np.vstack(T).tolist()))
    return out


def turned(part, deg):
    """A leaf's bmesh turned open by deg about its hinge line (a copy), and the same for its triangles away from the hinge."""
    a, axis, _ = part.hinge
    o = part.bm.copy()
    o.transform(Matrix.Translation(a) @ Matrix.Rotation(math.radians(deg), 4, axis) @ Matrix.Translation(-a))
    return o


def open_angle(part, trees, shell, ground, side=1):
    """
    Phase 3's angle for a leaf: the least from 90 to 160 degrees, in steps of 5, at which the open
    leaf touches the gear at no step of its movement, does not come back into the body (its
    triangles more than 7 cm from the hinge line are tried against the bay), stays 10 cm off the
    ground and stays on its own side of the centre line. The sense is the one that swings its
    middle out of the body. -> (degrees with their sign, touches left at that angle).
    """
    a, axis, _ = part.hinge
    c = sum((v.co for v in part.bm.verts), Vector()) / len(part.bm.verts)
    out = lambda d: (a + Matrix.Rotation(math.radians(d), 3, axis) @ (c - a)).yz.length
    sense = 1.0 if out(60.0) >= out(-60.0) else -1.0
    best = None
    for deg in range(90, 165, 5):
        o = turned(part, sense * deg)
        zs, ys = [v.co.z for v in o.verts], [side * v.co.y for v in o.verts]
        tr = BVHTree.FromBMesh(o)
        far = bmesh.new()
        vs = {}
        for face in o.faces:
            if min((v.co - a).cross(axis).length for v in face.verts) > 0.07:
                far.faces.new([vs.setdefault(v, far.verts.new(v.co)) for v in face.verts])
        n = sum(len(tr.overlap(g)) for g in trees) + (len(BVHTree.FromBMesh(far).overlap(shell)) if len(far.faces) else 0)
        n += 1000 * (min(zs) < ground + 0.10) + 1000 * (min(ys) < 0.02)
        far.free()
        o.free()
        if best is None or n < best[1]:
            best = (sense * deg, n)
        if n == 0:
            break
    return best


def gear_half(t, name):
    """
    The landing gear half: a hollow bay, and each side an opening cut to the shape the gear makes
    crossing the skin (door_cut), shut by three leaves made the way the pods' doors are (leaf): two
    over the wheel, parting along the middle, and one over the leg's slot. The gears' mounts hang
    from the deck. [Part, ...], the bay first.
    """
    R, wall = 0.5 * t["D"], WALL[t["D"]]
    hs = half_span(R)
    known = _GEAR.get(t["code"])
    if not known and found(t):
        kept = found(t)
        known = _GEAR[t["code"]] = {k_: kept[k_] for k_ in ("tries", "angles", "test", "control", "self")}
    for tries in ([known["tries"]] if known else range(14)):
        f = gear_fit(t, 0.02 * tries)
        cut = door_cut(t, f)
        r_in = R - wall
        ph = math.acos(f["zd"] / r_in)                      # where the inside of the wall meets the deck's underside
        s_out, s_in = R * hs, R * (math.pi - ph)            # how far round from the keel the outer skin and the inner wall go
        if cut["xa"] < f["bx0"] + 0.02 or cut["xb"] > f["bx1"] - 0.02 or cut["top"] > s_in - 0.04 or cut["bottom"] < 0.05:
            raise RuntimeError(f"{name}: the cut does not lie on the bay's wall (x {cut['xa']:.2f} to {cut['xb']:.2f}, s {cut['bottom']:.2f} to {cut['top']:.2f})")
        bay = Part(name)
        bay.sharp = True
        bm, mp, mi = bay.bm, mat("gear"), mat("inner")

        def band(r, xa_, xb_, la, ha, lb, hb, m, side):
            w = max(ha - la, hb - lb)
            if w < 1e-6:
                return
            n = max(1, int(math.ceil(w / (R * math.radians(3.0)))))
            for k in range(n):
                u0, u1 = k / n, (k + 1) / n
                flat(bm, [kpt(xa_, la + (ha - la) * u0, r, R, side), kpt(xb_, lb + (hb - lb) * u0, r, R, side),
                          kpt(xb_, lb + (hb - lb) * u1, r, R, side), kpt(xa_, la + (ha - la) * u1, r, R, side)], m)

        for r, X0, X1, S, m in ((R, f["x0"], f["x1"], s_out, mp), (r_in, f["bx0"], f["bx1"], s_in, mi)):
            xs = sorted({X0, X1} | {q[0] for q in cut["U"] + cut["L"]})
            for xa_, xb_ in zip(xs, xs[1:]):
                for side in (1, -1):
                    if xb_ <= cut["xa"] + 1e-9 or xa_ >= cut["xb"] - 1e-9:
                        band(r, xa_, xb_, 0.0, S, 0.0, S, m, side)
                    else:                                   # the skin each side of the opening
                        band(r, xa_, xb_, 0.0, side_at(cut["L"], xa_), 0.0, side_at(cut["L"], xb_), m, side)
                        band(r, xa_, xb_, side_at(cut["U"], xa_), S, side_at(cut["U"], xb_), S, m, side)
        for side in (1, -1):                                # the opening's walls, through the thickness of the bay's wall
            for chain in (cut["U"], cut["L"]):
                for (xa_, sa), (xb_, sb) in zip(chain, chain[1:]):
                    flat(bm, [kpt(xa_, sa, R, R, side), kpt(xb_, sb, R, R, side), kpt(xb_, sb, r_in, R, side), kpt(xa_, sa, r_in, R, side)], mi)
            for x in (cut["xa"], cut["xb"]):
                la, ha = side_at(cut["L"], x), side_at(cut["U"], x)
                n = max(1, int((ha - la) / 0.05))
                for k in range(n):
                    sa, sb = la + (ha - la) * k / n, la + (ha - la) * (k + 1) / n
                    flat(bm, [kpt(x, sa, R, R, side), kpt(x, sb, R, R, side), kpt(x, sb, r_in, R, side), kpt(x, sa, r_in, R, side)], mi)
        yt, zt = R * math.sin(hs), -R * math.cos(hs)         # the flat face that lies against the frame's beams
        flat(bm, [(f["x0"], -yt, zt), (f["x1"], -yt, zt), (f["x1"], yt, zt), (f["x0"], yt, zt)], mat("deck"))
        yu = math.sqrt(r_in ** 2 - f["zd"] ** 2)
        flat(bm, [(f["bx0"], -yu, f["zd"]), (f["bx1"], -yu, f["zd"]), (f["bx1"], yu, f["zd"]), (f["bx0"], yu, f["zd"])], mi)
        lo, hi = math.pi - hs, math.pi + hs
        for x, r, ends, m in ((f["x0"], R, (lo, hi), mp), (f["x1"], R, (lo, hi), mp), (f["bx0"], r_in, (ph, 2 * math.pi - ph), mi), (f["bx1"], r_in, (ph, 2 * math.pi - ph), mi)):
            flat(bm, [(x, y, z) for y, z in arc(ends[0], ends[1], r, 48)], m)
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
        for face in bm.faces:
            face.smooth = True

        # What the gear's fixed pieces hang from: plates from the deck down to the leg's bearing, to the brace's
        # fitting and to the actuator's anchor. Given in the gear's own frame, each side of the piece it carries.
        mounts = Part(name + " mounts", solid=True)
        up = f["tw"]["longer"]                              # the gear's own frame has its ground at z = 0: a longer leg lifts everything else in it
        for sg in (1, -1):
            for (xa_, ya_, za_), (xb_, yb_) in (((-0.07, 0.213, 1.20), (0.07, 0.243)), ((-0.07, -0.243, 1.20), (0.07, -0.213)),
                                                ((-0.312, -0.045, 1.326), (-0.252, 0.045)),
                                                ((0.372, 0.030, 0.850), (0.458, 0.050)), ((0.372, -0.050, 0.850), (0.458, -0.030))):
                foot = f["put"](np.array([[xa_, ya_, za_ + up], [xb_, ya_, za_ + up], [xb_, yb_, za_ + up], [xa_, yb_, za_ + up]]), sg)
                lo4 = [mounts.bm.verts.new(q) for q in foot]
                hi4 = [mounts.bm.verts.new((q[0], q[1], f["zd"])) for q in foot]
                for quad in (lo4[::-1], hi4, *[(lo4[i_], lo4[(i_ + 1) % 4], hi4[(i_ + 1) % 4], hi4[i_]) for i_ in range(4)]):
                    mounts.bm.faces.new(quad).material_index = mat("frame")

        # ---- the leaves: two over the wheel, parting on the middle line, and one over the leg's slot
        slot = cut["slot"]
        wa, wb = (cut["xa"], slot["from"]) if slot and slot["forward"] else ((slot["to"], cut["xb"]) if slot else (cut["xa"], cut["xb"]))
        plan = [("outer", region(cut, wa, wb, cut["mid"], "U"), cut["top"]), ("inner", region(cut, wa, wb, "L", cut["mid"]), cut["bottom"])]
        if slot:
            plan.append(("leg", region(cut, slot["from"], slot["to"], "L", "U"), slot["hi"]))
        ground = f["ground"]
        trees = None
        leaves, fittings, angles = [], [], {}
        for which, outline, hinge_s in plan:
            if outline is None:
                continue
            # A leaf hinges on an edge of its own that runs along the body: first choice the longest such edge on
            # its outer side (the inner leaf's is its keel side), then, as the original does when a leaf will not
            # open clear, the longest on its other side. Kept: the first that opens clear at some angle; failing
            # that, the one left touching least. (Which edges there are depends on the cut, and that on the gear's lean.)
            mid_s = 0.5 * (min(q[1] for q in outline) + max(q[1] for q in outline))
            runs = [(abs(b_[0] - a_[0]), a_[1], min(a_[0], b_[0]), max(a_[0], b_[0])) for a_, b_ in zip(outline, outline[1:] + outline[:1])
                    if abs(a_[1] - b_[1]) < 1e-4 and abs(b_[0] - a_[0]) > 0.15]
            first = [r_ for r_ in runs if ((r_[1] < mid_s) if which == "inner" else (r_[1] > mid_s))]
            other = [r_ for r_ in runs if r_ not in first]
            tries_ = ([max(first)] if first else []) + ([max(other)] if other else [])
            if not tries_:
                raise RuntimeError(f"{name}: the {which} leaf has no edge along the body to hinge on")
            if known:
                tries_ = [tuple(known["angles"][which][2:])]
            best = None
            for run in tries_:
                _, hs_, h0, h1 = run
                pad = min(0.05, 0.2 * (h1 - h0))
                pair, fits = [], []
                for sg in (1, -1):
                    lf, fit = leaf(f"{name} {which} door {'L' if sg > 0 else 'R'}", t, outline, hs_, (h0 + pad, h1 - pad), sg)
                    pair.append(lf)
                    fits.append(fit)
                if known:
                    deg, left = known["angles"][which][:2]
                else:
                    if trees is None:
                        trees = step_trees(f)
                        shell_tree = BVHTree.FromBMesh(bay.bm)
                    deg, left = open_angle(pair[0], trees, shell_tree, ground)
                if best is None or left < best[1]:
                    for q in (best[3] + best[4] if best else []):
                        (q.bm if isinstance(q, Part) else q).free()
                    best = (deg, left, run, pair, fits)
                else:
                    for q in pair + fits:
                        (q.bm if isinstance(q, Part) else q).free()
                if left == 0:
                    break
            deg, left, run, pair, fits = best
            fittings += fits
            angles[which] = (deg, left, *run)
            pair[0].hinge = (pair[0].hinge[0], pair[0].hinge[1], deg)
            pair[1].hinge = (pair[1].hinge[0], pair[1].hinge[1], -deg)
            leaves += pair
        for fit in fittings:                                # the body's knuckles and brackets belong to the bay
            vs = {v: bay.bm.verts.new(v.co) for v in fit.verts}
            for face in fit.faces:
                bay.bm.faces.new([vs[v] for v in face.verts]).material_index = face.material_index
            fit.free()
        test = known["test"] if known else gear_test(bay.bm, mounts.bm, [q for q in leaves if q.name.endswith(" L")], f)
        if test["touches"] == 0:
            break
        log(t["code"], f"scale {f['k']}: {test['touches']} touches with the leaves at { {k_: v_[:2] for k_, v_ in angles.items()} }, trying smaller")
        for q in [bay, mounts] + leaves:
            q.bm.free()
    else:
        raise RuntimeError(f"{name}: no size of the twist gear was found that folds away without touching")
    if not known:
        # The test must be able to fail: the same gear 8 % bigger about its own middle has to touch something.
        control = gear_test(bay.bm, mounts.bm, [q for q in leaves if q.name.endswith(" L")], f, bigger=1.08)
        if control["touches"] == 0:
            raise RuntimeError(f"{name}: the test sees nothing (a gear 8 % too big passed it)")
        _GEAR[t["code"]] = known = {"tries": tries, "angles": {k_: [float(x_) for x_ in v_] for k_, v_ in angles.items()}, "test": test, "control": control,
                                    "self": (gear_self(f["tw"]), gear_self(twist(0.0, 0.0)))}
    fixed, gear = Part(name + " gear mounts and bearings"), Part(name + " gear")
    fixed.poses = {q: twist_mesh(f, q, True) for q in ("down", "folded")}
    gear.poses = {q: twist_mesh(f, q, False) for q in ("down", "folded")}
    for q in [mounts, fixed, gear] + leaves:
        q.parent = bay
    parts = [bay, mounts, fixed] + leaves + [gear]
    for q in parts:
        q.group = "gear"
    hang = min(float((d.hinge[0] + Matrix.Rotation(math.radians(d.hinge[2]), 3, d.hinge[1]) @ (v.co - d.hinge[0])).z) for d in leaves for v in d.bm.verts)
    said = {"outer": "the wheel's outer leaf", "inner": "the wheel's inner leaf", "leg": "the leg's leaf"}
    bay.note = {"doors": f"{ {2: 'two', 3: 'three'}.get(len(leaves) // 2, len(leaves) // 2) } leaves a gear, cut to the gear's own track through the skin: " + ", ".join(
                    f"{said[k_]} opens {abs(v_[0]):.0f} deg" for k_, v_ in known["angles"].items()),
                "gear": {"kind": "the mod's twist gear (asm_twist), two of it, the right one a mirror image", "scale": f["k"], "legs": 2, "wheels": 2,
                         "leaning out, deg": f["splay"], "wheel leaning when down, deg": f["camber"], "leg made longer by, m": f["longer"],
                         "wheel across, m": f["wheel"], "tyre wide, m": f["tyre wide"], "track, m": f["track"], "belly over the ground, m": f["clear"],
                         "track, share of the body": round(f["track"] / t["D"], 2), "belly, share of the body": round(f["clear"] / t["D"], 2),
                         "wheel against its own gear, touches": f'{known["self"][0]} with the longer leg, {known["self"][1]} as the gear was',
                         "open doors over the ground, m": round(float(hang - ground), 2), "ground, z": round(float(ground), 3),
                         "folds": "aft, the wheel turning to lie flat under the deck", "made smaller to clear, %": 2 * known["tries"],
                         "turning test": f'{known["test"]["steps"]} steps of its own animation, {known["test"]["touches"]} touches',
                         "control": f'the gear 8 % bigger: {known["control"]["touches"]} touches',
                         "door cut": {"edges": cut["edges"], "cut area, m2": round(cut["area"], 2), "opening area, m2": round(cut["opening area"], 2),
                                      "leaves": len(leaves) // 2, "hinges a gear": sum(q.hinges for q in leaves) // 2,
                                      "angles left touching": {k_: v_[1] for k_, v_ in known["angles"].items()}},
                         "in the section": {"wheels": [[(sg * q[0], q[1]) for q in f["folded wheel"]] for sg in (1, -1)],
                                            "deck": round(f["zd"], 3), "openings": [round(R * math.sin(cut["bottom"] / R), 3), round(R * math.sin(min(cut["top"] / R, 0.5 * math.pi)), 3)]}}}
    return parts


_POD = None


def pod():
    """The twist gear's pod as it was made and baked: the fixed shell, the two doors and their hardware, with doors shut and open."""
    global _POD
    if _POD is None:
        d = np.load(POSES)
        if "pod_names" not in d.files:
            raise RuntimeError(f"{POSES} has no pod in it: run blender/extract_gear_poses.py again")
        _POD = [{"name": str(n), "v": d[f"pod_verts_{i}"].astype(np.float64), "t": d[f"pod_tris_{i}"], "uv": d[f"pod_uv_{i}"],
                 "shut": d[f"pod_shut_{i}"], "open": d[f"pod_open_{i}"]} for i, n in enumerate(d["pod_names"])]
    return _POD


def pod_fit(t):
    """
    Two of the twist gear's pods under the lower half, a left one and its mirror image, upright, as
    they were made: how big and where. Nothing of the pod or the gear is changed but the size.

    A pod's two doors swing out sideways and up until they lie nearly level with the pod's top
    (0.72 m from its middle at full size). So the two pods can only stand so near each other that
    their inner doors do not meet on the centre line, and that is what sets the size: the largest
    at which the inner door stops 20 mm short of the centre line with the pod's outer side no wider
    than the body. And a pod can only hang so high that its open doors pass under the body's
    skin: its top comes level with the keel line, and a pylon fills the gap up to the body.
    """
    R = 0.5 * t["D"]
    pd, tw = pod(), twist(0.0, 0.0)
    at = lambda q, key: q["v"] @ q[key][:3, :3].T + q[key][:3, 3]
    fixed = np.vstack([at(q, "shut") for q in pd if q["name"].startswith("fixed")])
    doors = np.vstack([at(q, "open") for q in pd if q["name"].startswith("door")])
    st = tw["steps"]
    gear = np.vstack([at_step(q, f_) for q in tw["pieces"] for f_ in (st if not q["fixed"] else st[:1])])
    tyre = at_step(next(q for q in tw["pieces"] if q["name"] == "Tyre"), st[0])
    top = fixed[:, 2].max()
    k = (R - 0.02) / (fixed[:, 1].max() - doors[:, 1].min())
    yp = 0.02 - k * doors[:, 1].min()
    under = np.vstack((doors, gear, fixed[fixed[:, 2] < top - 0.10]))      # what must stay outside the body: all but the pod's own top
    Y = yp + k * under[:, 1]
    inside = np.abs(Y) < R - 1e-3
    z_top = float((-np.sqrt(R * R - Y[inside] ** 2) - 0.02 - k * (under[inside, 2] - top)).min())
    x0, x1 = RING + 0.004, t["L"] - RING - 0.004
    x_off = 0.5 * (x0 + x1) - 0.5 * k * (fixed[:, 0].max() + fixed[:, 0].min())

    def put(P, side=1):
        return np.column_stack((x_off + k * P[:, 0], side * (yp + k * P[:, 1]), z_top + k * (P[:, 2] - top)))

    face = fixed[fixed[:, 2] > top - 0.02]                  # the pod's top face, where the pylon stands
    return {"k": round(float(k), 3), "put": put, "tw": tw, "yp": yp, "z_top": z_top, "x0": x0, "x1": x1,
            "pylon": (x_off + k * face[:, 0].min(), x_off + k * face[:, 0].max(), yp + k * face[:, 1].min(), yp + k * face[:, 1].max()),
            "ground": z_top - k * top, "clear": round(float(-(z_top - k * top) - R), 2),
            "track": round(float(2 * (yp + k * 0.5 * (tyre[:, 1].max() + tyre[:, 1].min()))), 2),
            "wheel": round(0.774 * k, 2), "tyre wide": round(0.295 * k, 2),
            "pod": (round(float(k * np.ptp(fixed[:, 0])), 2), round(float(k * np.ptp(fixed[:, 1])), 2), round(float(k * np.ptp(fixed[:, 2])), 2)),
            "gap": round(float(-math.sqrt(R * R - yp * yp) - z_top), 2)}


def pod_mesh(f, key, which):
    """Both pods' fixed pieces ("fixed") or doors ("door") with the doors shut or open: points, triangles, materials, texture coordinates."""
    V, T, UV, n = [], [], [], 0
    for side in (1, -1):
        for q in pod():
            if not q["name"].startswith(which):
                continue
            pts = f["put"](q["v"] @ q[key][:3, :3].T + q[key][:3, 3], side)
            V.append(pts)
            T.append((q["t"] if side > 0 else q["t"][:, ::-1]) + n)
            UV.append(q["uv"] if side > 0 else q["uv"][:, ::-1])
            n += len(pts)
    T = np.vstack(T)
    return np.vstack(V), T, np.full(len(T), PODSKIN, dtype=np.int32), np.vstack(UV)


def pod_half(t, name):
    """
    The landing gear half with the twist gear AS IT WAS MADE: a plain half (nothing folds into it),
    and under it two pods on pylons, each the baked fixed shell, its own two doors and the gear
    inside, in their own textures. The gear's movement inside its pod and its doors' is the
    original's, which was checked there; what is checked here is only that pods, open doors and
    gear stay outside the body and on their own side of the centre line, which pod_fit places them by.
    """
    R = 0.5 * t["D"]
    f = pod_fit(t)
    hs = half_span(R)
    body = Part(name, solid=True)
    faces = sector(body.bm, f["x0"], f["x1"], BOTTOM - hs, BOTTOM + hs, R, None, mat("gear"))
    faces[64].material_index = mat("deck")
    pyl = Part(name + " pylons", solid=True)
    xa, xb, ya, yb = f["pylon"]
    for sg in (1, -1):
        y0, y1 = sorted((sg * ya, sg * yb))
        box(pyl.bm, (xa, y0, f["z_top"] - 0.01), (xb, y1, -0.45 * R), mat("gear"))
    shell, doors, fixed, gear = Part(name + " pod shells"), Part(name + " pod doors"), Part(name + " gear mounts and bearings"), Part(name + " gear")
    shell.poses = {q: pod_mesh(f, "shut", "fixed") for q in ("down", "folded")}
    doors.poses = {"down": pod_mesh(f, "open", "door"), "folded": pod_mesh(f, "shut", "door"), "stowed": pod_mesh(f, "open", "door")}
    fixed.poses = {q: twist_mesh(f, q, True) for q in ("down", "folded")}
    gear.poses = {q: twist_mesh(f, q, False) for q in ("down", "folded")}
    parts = [body, pyl, shell, doors, fixed, gear]
    for q in parts[1:]:
        q.parent = body
    for q in parts:
        q.group = "gear"
    lowest = float(doors.poses["down"][0][:, 2].min())
    body.note = {"doors": "the pod's own two doors a gear, as made: they swing out sideways and up",
                 "gear": {"kind": "the mod's twist gear (asm_twist) as it was made: pod, doors and gear, two of it, the right one a mirror image",
                          "scale": f["k"], "legs": 2, "wheels": 2, "leaning out, deg": 0.0, "leg made longer by, m": 0.0,
                          "wheel across, m": f["wheel"], "tyre wide, m": f["tyre wide"], "track, m": f["track"], "belly over the ground, m": f["clear"],
                          "track, share of the body": round(f["track"] / t["D"], 2), "belly, share of the body": round(f["clear"] / t["D"], 2),
                          "pod, long wide high, m": f["pod"], "pod's top under the body's skin, m": f["gap"],
                          "open doors over the ground, m": round(lowest - f["ground"], 2), "ground, z": round(float(f["ground"]), 3),
                          "folds": "aft into its pod, the wheel turning to lie flat", "turning test": "the pod's own doors and gear, as checked in the original",
                          "in the section": {"wheels": [], "deck": -(0.5 * BEAM + DECK), "openings": [],
                                             "pods": [[sg * (f["yp"] - 0.41 * f["k"]), f["z_top"] - 0.79 * f["k"], sg * (f["yp"] + 0.41 * f["k"]), f["z_top"]] for sg in (1, -1)]}}}
    return parts


def one_piece(t):
    """The 1 m cabin: a plain cylinder, two windows each side, a door on the left between the two kittens."""
    R, L = 0.5 * t["D"], t["L"]
    body = Part("cabin", solid=True)
    prism(body.bm, arc(0.0, 2 * math.pi, R, 96)[:-1], 0.0, L, mat("paint"))
    marks = Part("cabin marks")
    marks.parent = body
    phw, phd = math.radians(62), math.radians(62)
    for sg in (1, -1):
        for x in (0.42, L - 0.42):
            patch(marks.bm, R, rect(x, sg * R * phw, 0.30, 0.24, 0.07), "glass")
    for x in (RING, L - RING):                              # where a joining ring would end
        patch(marks.bm, R, rect(x, 0.0, 0.012, 2 * math.pi * R - 0.02, 0.0), "seam")
    dw, dh = 0.50, 0.50
    patch(marks.bm, R, rect(0.5 * L, R * phd, dw + 0.03, dh + 0.03, 0.105), "open", -0.001)
    dr = door("cabin door", R, rect(0.5 * L, R * phd, dw, dh, 0.09), pt(0.5 * L + 0.5 * dw, phd, R + 0.03), (0.0, math.cos(phd), -math.sin(phd)), 100.0)
    patch(dr.bm, R, rect(0.5 * L, R * phd, 0.22, 0.18, 0.06), "glass", 0.0055)
    dr.parent = body
    body.note = {"door": f"{dw:g} m wide, {dh:g} m round the skin, hinged at its front edge, opens 100 deg"}
    return [body, marks, dr]


# ---------------------------------------------------------------------------------------- do kittens fit

def inside(rects, r):
    return all(math.hypot(y, z) <= r - FIT for (y0, z0, y1, z1) in rects for y in (y0, y1) for z in (z0, z1))


def crew_fit(t):
    """
    How many kittens a crew half (or the one-piece cabin) holds, and how they have to sit. Tried in
    this order: sitting up, as many abreast as fit; then lying on their backs; then both again with
    no room to spare at the wall ("tight": the envelope touches it within 20 mm). The seats' outlines
    in the cross section come back too, for the picture.
    """
    R = 0.5 * t["D"]
    r_in = R - WALL[t["D"]]
    length = t["L"] - 2 * RING - 0.10 if t["split"] else t["L"] - 0.20
    floor = 0.5 * BEAM + 0.02               # a half's own deck, over the beam
    out = {"inside radius, m": round(r_in, 3), "room along, m": round(length, 2)}
    if t["split"]:
        out["a half's own room, m"] = round(r_in - floor, 2)
    for spare, how, env in ((FIT, "sitting", SIT), (FIT, "lying on their backs", LIE), (0.0, "sitting", SIT), (0.0, "lying on their backs", LIE)):
        for n in (4, 3, 2, 1):
            width = n * env["across"] + (n - 1) * 0.06
            if t["split"] == "level":
                rects = [(-0.5 * width + i * (env["across"] + 0.06), floor, -0.5 * width + i * (env["across"] + 0.06) + env["across"], floor + env["up"]) for i in range(n)]
            elif t["split"] == "upright":
                rects = [(floor + i * (env["across"] + 0.06), -0.5 * env["up"], floor + i * (env["across"] + 0.06) + env["across"], 0.5 * env["up"]) for i in range(n)]
            else:
                rects = [(-0.5 * width + i * (env["across"] + 0.06), -0.5 * env["up"], -0.5 * width + i * (env["across"] + 0.06) + env["across"], 0.5 * env["up"]) for i in range(n)]
            rows = int(length / env["along"])
            if rows and inside(rects, r_in + FIT - spare):
                out.update({"tight": spare == 0.0, "kittens": n * rows, "how": f"{how}, {n} abreast, {rows} row{'s' if rows > 1 else ''}", "sitting up": how == "sitting",
                            "seats in the section": [tuple(round(v, 3) for v in q) for q in rects]})
                return out
    out.update({"kittens": 0, "how": "none fit", "sitting up": False, "seats in the section": []})
    return out


# ---------------------------------------------------------------------------------------- putting a trial in a scene

def textured(name, colour, normal=None, rough=None, metal=None, orm=None, sharp=False):
    """A material from texture files, made once: the gear's own (its palette) or its pod's (the baked maps)."""
    m = bpy.data.materials.get(name)
    if m is not None:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]

    def tex(path, data):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = bpy.data.images.load(path, check_existing=True)
        if data:
            n.image.colorspace_settings.name = "Non-Color"
        if sharp:
            n.interpolation = "Closest"
        return n
    nt.links.new(tex(colour, False).outputs["Color"], bsdf.inputs["Base Color"])
    if normal:
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(tex(normal, True).outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    if rough:
        nt.links.new(tex(rough, True).outputs["Color"], bsdf.inputs["Roughness"])
    if metal:
        nt.links.new(tex(metal, True).outputs["Color"], bsdf.inputs["Metallic"])
    if orm:
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(tex(orm, True).outputs["Color"], sep.inputs[0])
        nt.links.new(sep.outputs[1], bsdf.inputs["Roughness"])
        nt.links.new(sep.outputs[2], bsdf.inputs["Metallic"])
    return m


PALETTE, PODSKIN = len(ORDER), len(ORDER) + 1               # the two textured materials' places after the plain ones


def materials():
    """The plain trial materials, then the gear's own palette, then its pod's baked maps (as the game is handed them)."""
    bake, out = os.path.join(HERE, "bake"), os.path.join(HERE, "out")
    return [WW.material(*MATS[k]) for k in ORDER] + [
        textured("CabinTrial gear palette", os.path.join(out, "palette_albedo.png"), orm=os.path.join(out, "palette_orm.png"), sharp=True),
        textured("CabinTrial twist pod (baked)", os.path.join(bake, "shell_asm_twist_color.png"), os.path.join(bake, "shell_asm_twist_normal.png"),
                 os.path.join(bake, "shell_asm_twist_rough.png"), os.path.join(bake, "shell_asm_twist_metal.png"))]


def build_trial(t, coll, location, state):
    """
    state "shut": everything in place, doors shut, gear folded away. "open": the halves drawn out, the
    spare fuel half behind, doors open, gear down. "stowed": the gear half alone, doors open, gear folded away.
    "down": everything in place, standing on its gear on a piece of ground, gear doors open: the stance.
    """
    R, L = 0.5 * t["D"], t["L"]
    name = f'CabinTrial {t["code"]} {state}'
    parts, notes = [], {}
    if t["split"] is None:
        parts = one_piece(t)
        notes.update(parts[0].note)
    else:
        if state != "stowed":
            parts.append(frame(t))
        a, b = (TOP, BOTTOM) if t["split"] == "level" else (LEFT, RIGHT)
        pull = 0.75 * R + 0.35
        for kind, slot, vec in (("crew", a, pt(0.0, a, pull)), ("gear", b, pt(0.0, b, pull)), ("fuel", a, Vector((-(L - 2 * RING) - 0.6 - 0.9 * R, 0.0, 0.0)))):
            if (kind == "fuel" and state in ("shut", "down")) or (kind != "gear" and state == "stowed"):
                continue
            got = half(t, kind, slot, f"{kind} half")
            for p in got:
                p.out = vec
            parts += got
            notes.update(got[0].note)
    if state == "stowed":
        parts = [q for q in parts if q.group == "gear"]
    root = bpy.data.objects.new(name, None)
    root.empty_display_size = 0.3
    root.location = location
    coll.objects.link(root)
    root["code"] = t["code"]
    made = {}
    mats = materials()
    for p in parts:
        turn = p.hinge or p.stow
        org = turn[0] if turn else Vector()
        if turn:
            bmesh.ops.translate(p.bm, verts=p.bm.verts, vec=-org)
        if p.solid:
            bmesh.ops.recalc_face_normals(p.bm, faces=p.bm.faces)
        me = bpy.data.meshes.new(f"{name} {p.name}")
        if p.poses:                                         # the mod's gear: triangles as they stand, down or folded
            got = p.poses[state] if state in p.poses else p.poses["down" if state in ("open", "down") else "folded"]
            V, T, M = got[:3]
            me.from_pydata(V.tolist(), [], T.tolist())
            me.polygons.foreach_set("material_index", M)
            me.polygons.foreach_set("use_smooth", np.ones(len(T), dtype=bool))
            if len(got) > 3:                                # its own texture coordinates, a pair for each corner
                me.uv_layers.new(name="UV").data.foreach_set("uv", np.asarray(got[3], dtype=np.float32).reshape(-1))
            me.update()
        else:
            p.bm.to_mesh(me)
        p.bm.free()
        for m in mats:
            me.materials.append(m)
        if p.solid or p.poses or getattr(p, "sharp", False):
            me.set_sharp_from_angle(angle=math.radians(35))
        ob = bpy.data.objects.new(f"{name} {p.name}", me)
        ob.parent = root
        ob.location = org + (p.out if state == "open" else Vector())
        if p.hinge:
            ob["hinge_axis"] = list(p.hinge[1])
            ob["open_deg"] = p.hinge[2]
            if state in ("open", "stowed") or (state == "down" and p.group == "gear"):
                ob.rotation_mode = "AXIS_ANGLE"
                ob.rotation_axis_angle = (math.radians(p.hinge[2]), *p.hinge[1])
        if p.stow:
            ob["fold_axis"] = list(p.stow[1])
            ob["fold_deg"] = p.stow[2]
            if state in ("shut", "stowed"):
                ob.rotation_mode = "AXIS_ANGLE"
                ob.rotation_axis_angle = (math.radians(p.stow[2]), *p.stow[1])
        coll.objects.link(ob)
        made[p.name] = ob
    if state == "down" and "gear" in notes:                # the ground it stands on
        gz = notes["gear"]["ground, z"]
        me = bpy.data.meshes.new(f"{name} ground")
        w = 1.3 * t["D"]
        me.from_pydata([(-0.6, -w, gz), (L + 0.6, -w, gz), (L + 0.6, w, gz), (-0.6, w, gz)], [], [(0, 1, 2, 3)])
        for m in mats:
            me.materials.append(m)
        me.polygons[0].material_index = mat("deck")
        ob = bpy.data.objects.new(f"{name} ground", me)
        ob.parent = root
        coll.objects.link(ob)
        made["ground"] = ob
    rep = {"body": f'{t["D"]:g} m across, {t["L"]:g} m long', "split": t["split"] or "none", "crew": crew_fit(t), **notes}
    return root, made, rep


def labels(coll, root, t):
    ink = WW.material("WrapTrial label", (0.02, 0.02, 0.025), 0.6)
    for suffix, body, size, dx in ((" code", t["code"], 1.15, 0.0), (" label", t["pattern"], 0.34, 2.5)):
        cu = bpy.data.curves.new(root.name + suffix, "FONT")
        cu.body = body
        cu.size = size
        cu.materials.append(ink)
        ob = bpy.data.objects.new(root.name + suffix, cu)
        ob.location = (root.location.x + dx, root.location.y - 0.5 * t["D"] - 2.4, 0.0)
        coll.objects.link(ob)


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


def build_all(origin=(18.0, 38.0, 0.0), step_x=10.0, open_dy=9.0):
    """The trials in the open scene: a row of them shut, behind each the same one open, and behind that its gear half alone. Replaces the last lot."""
    coll = collection()
    out = {}
    for j, t in enumerate(TRIALS):
        root, _, rep = build_trial(t, coll, (origin[0] + step_x * j, origin[1], origin[2]), "shut")
        labels(coll, root, t)
        build_trial(t, coll, (origin[0] + step_x * j, origin[1] + open_dy, origin[2]), "open")
        if t["split"]:
            build_trial(t, coll, (origin[0] + step_x * j, origin[1] + 2 * open_dy, origin[2]), "stowed")
            build_trial(t, coll, (origin[0] + step_x * j, origin[1] + 3 * open_dy, origin[2]), "down")
        out[t["code"]] = rep
        log(t["code"], rep)
    return out


def bounds(obs):
    lo, hi = Vector((1e9,) * 3), Vector((-1e9,) * 3)
    for o in obs:
        if o.type == "MESH":
            for c in o.bound_box:
                w = o.matrix_world @ Vector(c)
                lo, hi = Vector(map(min, lo, w)), Vector(map(max, hi, w))
    return lo, hi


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
    world = bpy.data.worlds.new("cabins")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.60, 0.65, 0.72, 1.0)
    bg.inputs[1].default_value = 0.9
    sc.world = world
    for nm, energy, rot in (("sun", 2.6, (50, 0, 120)), ("fill", 1.2, (150, 0, 120))):       # the fill shines from below, for the view from under
        ob = bpy.data.objects.new(nm, bpy.data.lights.new(nm, "SUN"))
        ob.data.energy = energy
        ob.rotation_euler = tuple(math.radians(v) for v in rot)
        sc.collection.objects.link(ob)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.lens = 70
    sc.collection.objects.link(cam)
    sc.camera = cam
    coll = collection()
    result = {}
    for t in TRIALS:
        for state, views in (("shut", (("shut", (1.0, 0.75, 0.42)), ("belly", (0.25, 0.55, -1.0)))), ("open", (("open", (1.0, 0.75, 0.42)), ("under", (1.0, 0.9, -0.55)))),
                             ("stowed", (("stowed", (0.30, 0.50, -1.0)),)),
                             ("down", (("stance", (1.0, 0.0, 0.04)), ("standing", (1.0, 0.85, 0.22)), ("doors", (0.55, 1.0, -0.45))))):
            if state in ("stowed", "down") and not t["split"]:
                continue
            for o in list(coll.objects):
                o.hide_render = True
            root, made, rep = build_trial(t, coll, (0.0, 0.0, 0.0), state)
            bpy.context.view_layer.update()
            lo, hi = bounds(made.values())
            if state not in ("stowed", "down"):
                result[t["code"]] = {"pattern": t["pattern"], "summary": rep}
            for vname, d in views:
                if vname == "doors":                        # close on the left gear's doors, from outside and below
                    made["ground"].hide_render = True
                    WW.look(cam, Vector((0.5 * t["L"], 0.32 * t["D"], 0.5 * (-0.5 * t["D"] + lo.z) - 0.1 * t["D"])), d, 0.5 * (hi - lo).length * 2.9)
                else:
                    WW.look(cam, 0.5 * (lo + hi), d, 0.5 * (hi - lo).length * 5.6)
                sc.render.filepath = os.path.join(out_dir, f'{t["code"]}_{vname}.png')
                bpy.ops.render.render(write_still=True)
        log(t["code"], result[t["code"]]["summary"])
    with open(os.path.join(out_dir, "cabins_report.json"), "w", encoding="utf-8") as f:
        json.dump(result, f, indent=1)
    keep = {}
    for t in TRIALS:
        if t["code"] in _GEAR:
            k = _GEAR[t["code"]]
            lean = next(v["splay"] for (code, sm), v in _LEAN.items() if code == t["code"] and abs(sm - 0.02 * k["tries"]) < 1e-9)
            keep[t["code"]] = {"stamp": stamp(t), "lean": lean, "smaller": 0.02 * k["tries"], "tries": k["tries"], "angles": k["angles"],
                               "test": k["test"], "control": k["control"], "self": list(k["self"])}
    with open(FOUND, "w", encoding="utf-8") as f:
        json.dump(keep, f, indent=1)
    return result


if __name__ == "crew_cabins_live":
    RESULT = build_all()
elif __name__ == "crew_cabins_crossings":
    for t_ in TRIALS:
        if t_["split"]:
            f_ = gear_fit(t_)
            np.save(os.path.join(HERE, "out", f"crossings_{t_['code']}.npy"), crossings(t_, f_))
            print("CROSS", t_["code"], f_["xa"], f_["xb"], 0.5 * t_["D"] * f_["ba"], 0.5 * t_["D"] * f_["bb"])
elif __name__ == "crew_cabins_scan":
    for row in scan():
        print("SCAN", row)
elif __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    render_all(os.path.abspath(argv[0]) if argv else os.path.join(HERE, "renders", "crew_cabins"))
