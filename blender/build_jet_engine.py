"""
The jet engine, its air intakes and the duct between them: the design pass after the placeholders
(build_jet_placeholders.py, kept as it was).

Owner, 2026-11-23: the engine is a fixed model, the intake is a fixed model, and the procedural part
is the duct swept between them, one duct or a mirrored pair. This file is the seven design phases
the owner set as the goal ("finish all 7 phases on the jet engine"); nothing here is UVs, baking or
game work.

PHASE 1, reference and proportions (figures as published, then scaled to a 1 m casing):

  engine                 length   diameter          length / diameter
  GE J79-GE-17           5.30 m   0.98 m            5.4     turbojet, 17 compressor stages, 3 turbine
  P&W F100-PW-229        4.85 m   1.18 m (0.88 in)  4.1     low-bypass turbofan
  this engine            4.18 m   1.00 m            4.2     casing 3.0 m (1W3H), nozzle past it

  - The afterburner and nozzle are a little under half of a real afterburning engine's length. Here
    the afterburner pipe starts at 2.13 m and the nozzle ends at 4.18 m: 49 %.
  - The J79 is a bare turbojet, so its shape shows: a compressor case that narrows toward the back,
    a wider combustor, a turbine, then the long afterburner pipe. That is the shape taken, because
    an F100's bypass duct hides all of it under one plain tube.
  - Nozzle: throat area roughly doubles from dry thrust to full afterburner. Here the throat radius
    goes 0.275 m to 0.375 m, an area ratio of 1.86.
  - Intake throat against engine face: an F-16's capture area is about 0.77 of its F100's face. The
    pitot's throat here is 0.69 of its outlet's area, the ramp's 0.79, the cone's annulus 0.60.
  - Shock cone: a 25 degree half-angle cone at Mach 2 throws its shock at about 40 degrees, so the
    tip stands 1.07 outlet radii ahead of the lip to lay the shock on the lip.
  - Boundary layer gap between a side intake and the body: 5 to 10 cm on an F-4 or F-16 for an
    intake of this size. Here 0.16 of the intake's outlet radius: 5.7 cm on a twin intake.

KSA's sizes (Content/Core/Core*Assets.xml): width class 1W is 1 m across, 2W 2 m, 3W 3 m, HalfW
0.5 m; heights 1H are 1 m; a stack connector's Scale is the diameter. The painted casing is exactly
1W3H. Other engine sizes are this model scaled. An intake is sized by its outlet: 0.5, 1 and 2 m are
shown, and each of two intakes on one engine carries half the air, so its outlet is the engine's
diameter over root two (0.707 m on a 1 m engine).

Axes are the game's for a part of this mod: +X forward, +Z up, +Y to the side, metres. The casing's
front face is at x = 0 and the engine runs back along -X. An intake's outlet is at its own x = 0 and
it opens toward +X.

Everything goes in the collection "Jet engine", rebuilt on every run; nothing else in the file is
touched. Run in the open Blender over the MCP (Object Mode), or headless:
    blender -b <file.blend> --python blender/build_jet_engine.py
"""
import json
import math
import re

import bmesh
import bpy
from mathutils import Matrix, Vector

TAU = 2 * math.pi
COLLECTION = "Jet engine"
GAME_COLLECTION = "Jet engine game"      # the low-poly meshes, rebuilt on every run like the rest
GAME_INTAKES_AHEAD = 26.0                # and each game intake ahead of its own
GAME_AHEAD = 11.0                        # how far ahead of its bake source each game engine stands
CASING_R = 0.5                # 1W
CASING_IN = 0.478
CASING_LEN = 3.0              # 3H
DUCT_POINTS = 28              # points round a duct section
DUCT_STATIONS = 26            # sections along a duct
DUCT_WALL = 0.93              # a duct's inside, as a share of its outside
TWIN_R = CASING_R / math.sqrt(2.0)   # each of two intakes carries half the air

MATERIALS = {"paint": (0.86, 0.86, 0.84), "stripe": (0.10, 0.10, 0.11), "warn": (0.70, 0.08, 0.06), "alloy": (0.62, 0.64, 0.66),
             "steel": (0.40, 0.42, 0.45), "titan": (0.50, 0.44, 0.38), "hot": (0.27, 0.21, 0.18), "dark": (0.04, 0.04, 0.05),
             "lip": (0.72, 0.73, 0.75), "blade": (0.55, 0.57, 0.60), "pipe": (0.62, 0.45, 0.20), "gear": (0.33, 0.38, 0.34),
             "label": (0.9, 0.75, 0.2), "ghost": (0.3, 0.6, 0.9),
             "frost": (0.80, 0.88, 0.96), "lox": (0.20, 0.42, 0.78), "ram": (0.20, 0.21, 0.23), "ram2": (0.29, 0.30, 0.32)}
SLOTS = list(MATERIALS)
METAL = ("alloy", "steel", "titan", "hot", "lip", "blade", "pipe", "gear")


# ---------------------------------------------------------------- the two levels of detail
# Owner, 2026-11-24: "lets work on making the lowpoly versions to bake on to. I think we should keep
# the internal engines too so maybe we can show the damaged engine eventually."
#
# Every engine is built twice by the same code (the modelling workflow's rule for generated parts):
#   "bake"  the bake source: every bolt, clamp, pipe, rib and seal as geometry;
#   "game"  the game mesh, to bake onto: fewer sides on round things, and small hardware left out.
# One switch, LOD, read by every helper below, so the two can never drift apart in shape. Nothing in
# an engine's own code asks which level it is being built at. The engine inside the casing is kept
# at both levels.
#
# What the game level leaves out, by size alone (engine numbers: a large engine's are doubled):
#   - a box, wedge or curved block whose longest side is under GAME_SMALL: bolts, bosses, eyes, cheeks;
#   - a curved block or ring that stands under GAME_THIN off its surface: panels, doors, louvres,
#     stack rings, case joints. These are what the normal map is for;
#   - a pipe thinner than GAME_PIPE across its radius: hydraulic and fuel lines, the loom, pins.
# Round things keep GAME_SIDES of their sides. The casing and the big shrouds keep the most: their
# outline is what the eye reads, and a normal map cannot round a silhouette.

LOD = "bake"
GAME_SIDES = {96: 48, 72: 36, 64: 32, 48: 32, 40: 24, 36: 18, 32: 20, 28: 14, 24: 16, 20: 12, 16: 10, 12: 8, 10: 6, 8: 6, 6: 4, 5: 4, 4: 3}
GAME_SMALL = 0.030
GAME_THIN = 0.016
GAME_PIPE = 0.007


def game():
    return LOD == "game"


def sides_for(n):
    """How many sides a round thing drawn with n gets at this level of detail."""
    return GAME_SIDES.get(n, max(3, round(n * 0.55))) if game() else n


# ---------------------------------------------------------------- mesh helpers
# Every helper leaves its faces pointing the right way by construction, so nothing is recalculated
# over a whole mesh: an inside skin stays facing in.

def material(key):
    name = "Jet_" + key
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
    m.diffuse_color = (*MATERIALS[key], 1.0)
    m.metallic = 0.8 if key in METAL else 0.0
    m.roughness = 0.75 if key in ("ram", "ram2") else 0.6 if key in ("paint", "stripe", "warn", "dark") else 0.35
    return m


def new_object(name, bm, coll, matrix=None, sharp=35.0):
    """A mesh object from a bmesh whose faces carry a material index into SLOTS. Smooth, with edges past `sharp` degrees kept hard."""
    bm.normal_update()
    limit = math.radians(sharp)
    hard = bm.edges.layers.int.get("hard")      # set by a carved solid (harden): a flat cut's edge is hard however shallow it is
    for e in bm.edges:
        e.smooth = e.calc_face_angle(0.0) < limit and not (hard is not None and e[hard])
    used = sorted({f.material_index for f in bm.faces})
    remap = {old: new for new, old in enumerate(used)}
    for f in bm.faces:
        f.material_index = remap[f.material_index]
        f.smooth = True
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    for old in used:
        mesh.materials.append(material(SLOTS[old]))
    obj = bpy.data.objects.new(name, mesh)
    if matrix is not None:
        obj.matrix_world = matrix
    coll.objects.link(obj)
    return obj


def cyl(x, r, a):
    return Vector((x, r * math.cos(a), r * math.sin(a)))


def move(bm, n0, m):
    """Moves every vertex made since bm had n0 of them."""
    for i, v in enumerate(bm.verts):
        if i >= n0:
            v.co = m @ v.co


def radial(bm, count, fn, phase=0.0):
    """fn(j) builds one thing at angle 0, where local Y is outward and local Z is round the engine; it is turned to each place in turn."""
    for j in range(count):
        n0 = len(bm.verts)
        fn(j)
        move(bm, n0, Matrix.Rotation(phase + TAU * j / count, 4, "X"))


def revolve(bm, profile, segments=24, mats="steel", start=0.0, sweep=TAU, flip=False):
    """
    A profile of (x, radius) turned about the X axis. mats: one material, or one per profile segment.
    A face looks to the left of the profile's direction of travel, drawn with x to the right and
    radius up: a skin drawn back to front (+X) faces out, one drawn front to back faces in, and a
    closed outline drawn clockwise faces out all round. flip turns that over.
    """
    if game():
        xs, rs = [q[0] for q in profile], [q[1] for q in profile]
        if max(rs) - min(rs) < 0.010 and max(xs) - min(xs) < 0.060 and min(rs) > 0.05:
            return                              # a thin band standing off a skin: baked
        segments = sides_for(segments)
    full = sweep >= TAU - 1e-6
    count = segments if full else segments + 1
    rings = []
    for x, r in profile:
        if r <= 1e-6:
            rings.append([bm.verts.new((x, 0.0, 0.0))])
        else:
            rings.append([bm.verts.new(cyl(x, r, start + sweep * k / segments)) for k in range(count)])
    for i, (a, b) in enumerate(zip(rings, rings[1:])):
        m = SLOTS.index(mats if isinstance(mats, str) else mats[i])
        for k in range(segments):
            k2 = (k + 1) % count
            if len(a) == 1 and len(b) == 1:
                continue
            if len(a) == 1:
                vs = (a[0], b[k2], b[k])
            elif len(b) == 1:
                vs = (a[k], a[k2], b[0])
            else:
                vs = (a[k], a[k2], b[k2], b[k])
            bm.faces.new(tuple(reversed(vs)) if flip else vs).material_index = m


def closed(bm, faces, mat):
    """Faces of one closed solid: set outward."""
    for f in faces:
        f.material_index = SLOTS.index(mat)
    bmesh.ops.recalc_face_normals(bm, faces=faces)


def prism(bm, poly, axis, lo, hi, mat="steel"):
    """A flat polygon pushed out along one axis: poly holds the other two coordinates, in axis order."""
    def at(p, d):
        if axis == "y":
            return (p[0], d, p[1])      # poly in (x, z)
        if axis == "z":
            return (p[0], p[1], d)      # poly in (x, y)
        return (d, p[0], p[1])          # poly in (y, z)
    if game() and max(max(q[0] for q in poly) - min(q[0] for q in poly), max(q[1] for q in poly) - min(q[1] for q in poly), abs(hi - lo)) < GAME_SMALL:
        return
    a = [bm.verts.new(at(p, lo)) for p in poly]
    b = [bm.verts.new(at(p, hi)) for p in poly]
    n = len(poly)
    faces = [bm.faces.new(a), bm.faces.new(list(reversed(b)))]
    for k in range(n):
        faces.append(bm.faces.new((a[k], b[k], b[(k + 1) % n], a[(k + 1) % n])))
    closed(bm, faces, mat)


def box(bm, x0, x1, y0, y1, z0, z1, mat="steel"):
    prism(bm, [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], "z", z0, z1, mat)


def rod(bm, x0, x1, y, z, r, sides=8, mat="steel"):
    """A cylinder along X."""
    sides = sides_for(sides)
    prism(bm, [(y + r * math.cos(TAU * j / sides), z + r * math.sin(TAU * j / sides)) for j in range(sides)], "x", x0, x1, mat)


def hexa(bm, a4, b4, mat="steel", front=None):
    """A six-sided solid between two quads whose corners correspond. front: another material for the first quad."""
    if game():
        every = [Vector(q) for q in list(a4) + list(b4)]
        if max(max(q[i] for q in every) - min(q[i] for q in every) for i in range(3)) < GAME_SMALL:
            return
    a = [bm.verts.new(p) for p in a4]
    b = [bm.verts.new(p) for p in b4]
    faces = [bm.faces.new(a), bm.faces.new(list(reversed(b)))]
    for k in range(4):
        faces.append(bm.faces.new((a[k], b[k], b[(k + 1) % 4], a[(k + 1) % 4])))
    closed(bm, faces, mat)
    if front:
        faces[0].material_index = SLOTS.index(front)


def sector_block(bm, x0, x1, r0, r1, a0, a1, seg=2, mat="steel"):
    """A block curved round the engine: between two stations, two radii and two angles."""
    if game():
        if abs(r1 - r0) < GAME_THIN or max(abs(x1 - x0), abs(a1 - a0) * max(r0, r1), abs(r1 - r0)) < GAME_SMALL:
            return
        seg = max(1, round(seg * 0.6))
    cols = []
    for k in range(seg + 1):
        a = a0 + (a1 - a0) * k / seg
        cols.append([bm.verts.new(cyl(x, r, a)) for x, r in ((x0, r0), (x0, r1), (x1, r1), (x1, r0))])
    faces = []
    for p, q in zip(cols, cols[1:]):
        for j in range(4):
            faces.append(bm.faces.new((p[j], p[(j + 1) % 4], q[(j + 1) % 4], q[j])))
    faces.append(bm.faces.new(cols[0]))
    faces.append(bm.faces.new(list(reversed(cols[-1]))))
    closed(bm, faces, mat)


def pipe(bm, pts, r, sides=6, mat="pipe", keep=False):
    """
    A round pipe through the points, closed at both ends. keep: it moves or crosses open space (a
    link, a ram's rod), so it stays geometry at the game level however thin it is.
    """
    if game():
        if r < GAME_PIPE and not keep:
            return
        sides = sides_for(sides)
    pts = [Vector(p) for p in pts]
    rings, u = [], None
    for i, p in enumerate(pts):
        d = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
        if u is None:
            ref = Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))
            u = d.cross(ref).normalized()
        else:
            u = (u - d * u.dot(d)).normalized()
        v = d.cross(u)
        rings.append([bm.verts.new(p + (u * math.cos(TAU * j / sides) + v * math.sin(TAU * j / sides)) * r) for j in range(sides)])
    faces = [bm.faces.new(rings[0]), bm.faces.new(list(reversed(rings[-1])))]
    for a, b in zip(rings, rings[1:]):
        for j in range(sides):
            faces.append(bm.faces.new((a[j], a[(j + 1) % sides], b[(j + 1) % sides], b[j])))
    closed(bm, faces, mat)


def hoop(bm, x, big, small, seg=24, sides=6, mat="pipe"):
    """A pipe bent into a ring round the engine."""
    if game():
        if small < 0.012:
            return
        sides = sides_for(sides)
    revolve(bm, [(x + small * math.cos(-TAU * j / sides), big + small * math.sin(-TAU * j / sides)) for j in range(sides + 1)], seg, mat)


def flange(bm, x, r, h=0.02, w=0.02, seg=24, mat="steel"):
    """A raised ring standing h off a skin of radius r."""
    if game() and h < 0.020:
        return                                  # a case joint: baked
    revolve(bm, [(x - w / 2, r), (x - w / 2, r + h), (x + w / 2, r + h), (x + w / 2, r)], seg, mat)


def quad(bm, pts, mat, inward=False, both=False, toward=None):
    """
    One flat face. It looks away from the X axis, or at it with inward, or along `toward` when
    given; both makes it show from either side.
    """
    p = [Vector(q) for q in pts]
    n = sum((a.cross(b) for a, b in zip(p, p[1:] + p[:1])), Vector())      # the whole outline's normal: a bent face's one corner can mislead
    c = sum(p, Vector()) / len(p)
    want = Vector(toward) if toward is not None else Vector((0.0, c.y, c.z)) * (-1.0 if inward else 1.0)
    if n.dot(want) < 0.0:
        p.reverse()
    f = bm.faces.new([bm.verts.new(q) for q in p])
    f.material_index = SLOTS.index(mat)
    if both:
        bm.faces.new([bm.verts.new(q) for q in reversed(p)]).material_index = SLOTS.index(mat)
    return f


# ---------------------------------------------------------------- the engine: phases 2, 4 and 5

# The engine's bare outside, front to back: front frame, compressor case narrowing to the waist,
# the combustor's bulge, the turbine, the afterburner pipe. All inside the casing's 0.478.
SKIN = [(0.0, 0.425), (0.0, 0.47), (-0.035, 0.47), (-0.035, 0.445), (-0.17, 0.445), (-0.20, 0.43),
        (-1.20, 0.335), (-1.27, 0.335), (-1.36, 0.385), (-1.72, 0.385), (-1.82, 0.345), (-1.88, 0.345),
        (-2.10, 0.405), (-2.16, 0.415), (-2.45, 0.435), (-3.32, 0.435)]
SKIN_MATS = ["lip", "steel", "steel", "steel", "steel", "alloy", "alloy", "steel", "steel", "steel", "hot", "hot", "hot", "titan", "titan"]
AB_START, NOZZLE_END = -2.13, -4.18


def core_r(x):
    """The bare engine's radius at a station."""
    for (x0, r0), (x1, r1) in zip(SKIN[3:], SKIN[4:]):
        if x1 <= x <= x0 and x0 > x1:
            return r0 + (r1 - r0) * (x0 - x) / (x0 - x1)
    return SKIN[-1][1]


def engine_core(bm):
    revolve(bm, SKIN, 32, SKIN_MATS, flip=True)
    # case joints: compressor splits, the combustor's two ends, the turbine's big joint, the pipe's bands
    for x, h, mat in ((-0.45, 0.014, "alloy"), (-0.70, 0.014, "alloy"), (-0.95, 0.014, "alloy"), (-1.235, 0.02, "steel"),
                      (-1.74, 0.02, "steel"), (-2.11, 0.026, "steel"), (-2.75, 0.012, "titan"), (-3.05, 0.012, "titan")):
        flange(bm, x, core_r(x) - 0.002, h, 0.022, 32, mat)
    # the rings that turn the compressor's stator vanes, and the two rams that push them
    for x in (-0.28, -0.365, -0.535, -0.62):
        flange(bm, x, core_r(x) + 0.012, 0.009, 0.012, 24, "steel")
    for a in (math.radians(38.0), math.radians(218.0)):
        pipe(bm, [cyl(-0.24, 0.452, a), cyl(-0.66, core_r(-0.66) + 0.045, a)], 0.017, 6, "steel")

    # ---- phase 4, the front: what shows down the duct
    revolve(bm, [(0.0, 0.425), (-0.22, 0.425)], 32, "alloy")
    revolve(bm, [(-0.22, 0.425), (-0.22, 0.14)], 32, "dark")
    revolve(bm, [(-0.22, 0.15), (-0.02, 0.15), (0.06, 0.125), (0.13, 0.075), (0.17, 0.0)], 20, ["alloy", "alloy", "alloy", "stripe"])
    # fixed inlet guide vanes holding the nose bullet, leaning back toward the tip
    radial(bm, 14, lambda j: hexa(bm, [(-0.085, 0.145, -0.006), (-0.085, 0.145, 0.006), (-0.005, 0.145, 0.006), (-0.005, 0.145, -0.006)],
                                  [(-0.105, 0.428, -0.005), (-0.105, 0.428, 0.005), (-0.035, 0.428, 0.005), (-0.035, 0.428, -0.005)], "alloy"))
    # first rotor stage behind them: twisted blades, more twist at the tip
    radial(bm, 23, lambda j: quad(bm, [(-0.125, 0.15, -0.022), (-0.205, 0.15, 0.022), (-0.205, 0.422, 0.050), (-0.135, 0.422, -0.050)],
                                  "blade", both=True), phase=0.07)

    # ---- phase 4, the back: what shows up the nozzle
    # the afterburner's liner: five overlapping rings, each lifting a cooling film off the one ahead of it
    liner, lmats, x = [(-2.14, 0.385), (-2.45, 0.405)], ["hot"], -2.45
    while x > -3.39:
        liner += [(x - 0.19, 0.396), (x - 0.19, 0.405)]
        lmats += ["dark", "hot"]
        x -= 0.19
    revolve(bm, liner, 32, lmats)
    revolve(bm, [(-2.14, 0.20), (-2.14, 0.385)], 32, "dark")
    revolve(bm, [(-2.74, 0.0), (-2.56, 0.10), (-2.30, 0.185), (-2.14, 0.20)], 20, "hot")
    radial(bm, 30, lambda j: quad(bm, [(-2.145, 0.205, -0.014), (-2.185, 0.205, 0.014), (-2.185, 0.38, 0.026), (-2.145, 0.38, -0.026)],
                                  "blade", both=True))
    # the rear frame's struts, then the afterburner: spray bars, two V-gutter flame holder rings and the gutters tying them
    radial(bm, 6, lambda j: box(bm, -2.36, -2.22, 0.15, 0.40, -0.011, 0.011, "hot"), phase=TAU / 12)
    radial(bm, 16, lambda j: box(bm, -2.475, -2.455, 0.17, 0.405, -0.005, 0.005, "steel"))
    for big in (0.19, 0.31):
        revolve(bm, [(-2.68, big - 0.030), (-2.61, big), (-2.68, big + 0.030)], 32, "hot")
        revolve(bm, [(-2.68, big - 0.030), (-2.61, big), (-2.68, big + 0.030)], 32, "hot", flip=True)
    radial(bm, 8, lambda j: hexa(bm, [(-2.615, 0.19, 0.0), (-2.615, 0.405, 0.0), (-2.68, 0.405, 0.022), (-2.68, 0.19, 0.022)],
                                 [(-2.616, 0.19, 0.0), (-2.616, 0.405, 0.0), (-2.68, 0.405, -0.022), (-2.68, 0.19, -0.022)], "hot"))

    # ---- phase 5, dressing
    # the accessory gearbox wrapped under the compressor, with a starter, a fuel pump and a generator on its back face
    sector_block(bm, -0.82, -0.34, 0.36, 0.463, math.radians(232.0), math.radians(308.0), 6, "gear")
    sector_block(bm, -0.86, -0.30, 0.40, 0.452, math.radians(262.0), math.radians(278.0), 2, "gear")
    for a, r, length, mat in ((248.0, 0.040, 0.22, "alloy"), (270.0, 0.034, 0.30, "steel"), (292.0, 0.040, 0.18, "gear")):
        c = cyl(0.0, 0.420, math.radians(a))
        rod(bm, -0.82 - length, -0.82, c.y, c.z, r, 8, mat)
        rod(bm, -0.82 - length - 0.02, -0.82 - length, c.y, c.z, r * 0.6, 6, "steel")
    # an oil tank saddled on the compressor's lower right
    sector_block(bm, -1.16, -0.90, 0.33, 0.455, math.radians(312.0), math.radians(346.0), 4, "alloy")
    rod(bm, -1.02, -0.99, *cyl(0, 0.450, math.radians(329.0)).yz, 0.02, 6, "warn")
    # fuel: pump to the manifold ring round the combustor's front, an injector stub at each burner can
    pipe(bm, [cyl(-1.12, 0.42, math.radians(270.0)), cyl(-1.26, 0.425, math.radians(270.0)), cyl(-1.40, 0.42, math.radians(262.0))], 0.011)
    hoop(bm, -1.40, 0.42, 0.011, 32, 6)
    radial(bm, 10, lambda j: box(bm, -1.412, -1.388, 0.38, 0.415, -0.012, 0.012, "steel"), phase=0.3)
    for a in (60.0, 120.0):
        sector_block(bm, -1.58, -1.50, 0.38, 0.43, math.radians(a - 4), math.radians(a + 4), 1, "steel")
    # two bleed air pipes from the compressor's back to the turbine case, over the combustor
    for a in (math.radians(140.0), math.radians(40.0)):
        pipe(bm, [cyl(-1.02, 0.34, a), cyl(-1.03, 0.415, a), cyl(-1.12, 0.44, a), cyl(-1.95, 0.44, a), cyl(-2.03, 0.425, a), cyl(-2.04, 0.39, a)],
             0.026, 8, "alloy")
        for x in (-1.30, -1.62, -1.90):
            pipe(bm, [cyl(x - 0.012, 0.44, a), cyl(x + 0.012, 0.44, a)], 0.031, 8, "steel")     # a clamp
    # afterburner fuel: a long line down the left side to a second ring, a boss for every spray bar
    pipe(bm, [cyl(-1.04, 0.42, math.radians(248.0)), cyl(-1.25, 0.445, math.radians(236.0)), cyl(-2.30, 0.455, math.radians(236.0)),
              cyl(-2.465, 0.455, math.radians(240.0))], 0.010)
    hoop(bm, -2.465, 0.455, 0.010, 32, 6)
    radial(bm, 16, lambda j: box(bm, -2.477, -2.453, 0.43, 0.452, -0.011, 0.011, "steel"))
    # the wiring loom along the upper left, clipped to the case
    loom = [(-0.20, 0.462), (-0.45, 0.445), (-0.95, 0.40), (-1.22, 0.375), (-1.36, 0.41), (-1.72, 0.41), (-1.85, 0.375), (-2.08, 0.445), (-2.60, 0.452)]
    pipe(bm, [cyl(x, r, math.radians(165.0)) for x, r in loom], 0.008, 4, "stripe")
    # mounts: a trunnion each side of the front frame and a link lug on top of the turbine joint
    for a in (0.0, 180.0):
        sector_block(bm, -0.16, -0.07, 0.44, 0.474, math.radians(a - 5), math.radians(a + 5), 1, "steel")
    sector_block(bm, -2.17, -2.05, 0.42, 0.474, math.radians(84.0), math.radians(96.0), 1, "steel")


# ---------------------------------------------------------------- the nozzle: phase 3

NOZZLE_FLAPS = 16
NOZZLE_PIVOT = -3.47          # the swivel's centre: on the axis, in the plane of the shroud's back face
NOZZLE_GIMBAL = 10.0          # degrees either way, in pitch and in yaw
NOZZLE_SOCKET = 0.474         # the fixed socket: a sphere of this radius about the swivel's centre
NOZZLE_WALL = 0.006           # the socket's wall: nothing that swivels may come within it
# The socket stops this many degrees short of the swivel's centre plane. The ball skirt reaches
# NOZZLE_BALL_REACH degrees either side, so at 10 degrees of deflection ball and socket still
# overlap by one degree and no hole opens. Stopping short is what lets a strut, which runs as a straight chord from the
# socket to the carrier ring, pass over the lip without sinking into it: with the socket carried
# right to the centre plane the struts cut 8 mm into its lip at full deflection.
NOZZLE_LIP = 7.0
NOZZLE_BALL_REACH = 18.0
NOZZLE_BALL = 0.436           # the ball skirt that turns inside it
NOZZLE_HINGE = (-3.52, 0.452) # a petal's hinge pin: station, distance off the axis
NOZZLE_LINK = 0.060           # a petal link's length, eye to eye
NOZZLE_LUG_AT = 0.45          # how far down a petal its link's clevis sits, as a share of the petal's length
NOZZLE_LUG_LIFT = 0.016       # and how far the clevis pin stands off the petal's skin
NOZZLE_RAM_R = 0.480          # the four ring cylinders' distance off the axis
# Whatever hangs on the carrier ring outside the socket's sphere (the ring cylinders' tails, the
# struts' heads) is carried this far behind the swivel's centre on an arm, so that at full
# deflection it is still behind the socket's lip. Owner, 2026-11-24: "i marked some spots where some
# collisions happen where they shouldnt": the cylinders' brackets used to sit 25 mm behind the lip
# and swung 83 mm forward through the socket's wall.
NOZZLE_ARM_X = -3.575
# The vectoring struts: four pairs. A petal gap is the only place an arm can pass, and sixteen gaps
# take pairs four ways round, not three.
NOZZLE_STRUT_FOOT = (-3.360, 0.486)       # a foot's pin on the socket: station, distance off the axis
NOZZLE_STRUT_HEAD = (NOZZLE_ARM_X, 0.486) # a head's pin, on an arm of the carrier ring
NOZZLE_STRUT_BARREL = 0.115               # the barrel's length; the rod makes up the rest
NOZZLE_STRUTS = tuple((56.25 + 90.0 * k + side * 15.0, 56.25 + 90.0 * k + side * 22.5) for k in range(4) for side in (-1.0, 1.0))   # (foot angle, head angle)
NOZZLE_TRUNNIONS = tuple(foot for foot, _ in NOZZLE_STRUTS)
NOZZLE_STRUT_LUGS = tuple(head for _, head in NOZZLE_STRUTS)
MOUNT_STATIONS = (-0.5, -2.5)            # the middles of the first and last 1H module
STACK_RINGS = (-0.045, -CASING_LEN + 0.145)   # a 1W bolt ring inside each end; the back one clear of the dark seam
STACK_BOLTS = 24
PETAL = "Nozzle petal"                    # the hand-edited master, in the collection HAND_MADE
HAND_MADE = "Jet engine hand-made"


def exit_radius(opened):
    return 0.318 + 0.125 * opened


def petal_length():
    """A petal is rigid: its length from hinge pin to tip, set by the closed nozzle."""
    return math.hypot(NOZZLE_END - NOZZLE_HINGE[0], exit_radius(0.0) + 0.02 - NOZZLE_HINGE[1])


def petal_angle(opened):
    """How far a petal's line stands out from straight back, in radians. Negative closed, about zero open."""
    return math.asin((exit_radius(opened) + 0.02 - NOZZLE_HINGE[1]) / petal_length())


NOZZLE_THROAT_HINGE = (-3.40, 0.405)      # a convergent flap's hinge pin, at the afterburner liner's end
NOZZLE_THROAT_X = -3.74                  # the throat's station with the nozzle closed
THROAT_FLAP, EXIT_FLAP = "Nozzle throat flap", "Nozzle exit flap"      # the two inner flaps' hand-edited masters


def throat_radius(opened):
    return 0.275 + 0.100 * opened


def throat_point(opened):
    """The throat: where the convergent flaps end. They are rigid, so as they swing out the throat also moves forward a little."""
    xh, rh = NOZZLE_THROAT_HINGE
    length = math.hypot(NOZZLE_THROAT_X - xh, rh - throat_radius(0.0))
    return xh - math.sqrt(length ** 2 - (rh - throat_radius(opened)) ** 2), throat_radius(opened)


def throat_flap_angle(opened):
    """How far a convergent flap leans in toward the axis, radians."""
    xh, rh = NOZZLE_THROAT_HINGE
    xt, rt = throat_point(opened)
    return math.atan2(rh - rt, xh - xt)


def exit_flap_length():
    xt, rt = throat_point(0.0)
    return math.hypot(xt - NOZZLE_END, exit_radius(0.0) - rt)


def exit_flap_angle(opened):
    """
    How far a divergent flap leans out from straight back, radians. It hinges on the convergent
    flap's end and lies against the underside of the petal's tip. It is rigid too, so its own tip
    slides a few millimetres along the petal as the nozzle opens, as a real one does on a slider.
    """
    xt, rt = throat_point(opened)
    return math.atan2(exit_radius(opened) - rt, xt - petal_point(opened, 1.0)[0])


def exit_flap_tip(opened):
    xt, rt = throat_point(opened)
    a = exit_flap_angle(opened)
    return xt - exit_flap_length() * math.cos(a), rt + exit_flap_length() * math.sin(a)


def fit(f):
    """f over 0..1 as a + b x + c x x, exact at 0, a half and 1: what a driver can evaluate."""
    f0, fh, f1 = f(0.0), f(0.5), f(1.0)
    c = 2.0 * (f1 - 2.0 * fh + f0)
    return f0, f1 - f0 - c, c


def petal_point(opened, s, lift=0.0):
    """A point on a petal: s of the way from hinge to tip, `lift` off its skin. (station, distance off the axis)."""
    a = petal_angle(opened)
    d = s * petal_length()
    return NOZZLE_HINGE[0] - d * math.cos(a) + lift * math.sin(a), NOZZLE_HINGE[1] + d * math.sin(a) + lift * math.cos(a)


def nozzle_petal(bm):
    """
    One outer flap, the part the owner shapes by hand: "isolate the engine bell slats/leafs ... so i
    can modify them" (2026-11-24). A flat plate with a hinge knuckle at its root, a flange down each
    edge, a spine, the clevis its link pulls on, and a heat-stained lip at the tip.

    Built closed, in its own frame: origin on the hinge pin, +Z out from the engine, X along the
    engine (the petal runs toward -X), Y across. Sixteen copies share this one mesh on every engine,
    each turning about its own hinge, so an edit to it shows on all of them at once.
    This is only the starting shape. Once the master exists in the file the build leaves it alone.
    """
    xo, ro = NOZZLE_HINGE

    def at(s, lift=0.0):
        return petal_point(0.0, s, lift)

    (x0, r0), (x1, r1) = at(0.0), at(1.0)
    (x0b, r0b), (x1b, r1b) = at(0.0, -0.012), at(1.0, -0.012)
    hexa(bm, [(x0b, r0b, -0.0625), (x0b, r0b, 0.0625), (x0, r0, 0.0625), (x0, r0, -0.0625)],
         [(x1b, r1b, -0.0625), (x1b, r1b, 0.0625), (x1, r1, 0.0625), (x1, r1, -0.0625)], "hot")
    pipe(bm, [(xo, ro, -0.060), (xo, ro, 0.060)], 0.011, 8, "steel")
    for side in (-1.0, 1.0):
        (xa, ra_), (xb, rb) = at(0.06), at(0.92)
        t0, t1 = sorted((side * 0.052, side * 0.060))
        hexa(bm, [(xa, ra_ - 0.002, t0), (xa, ra_ - 0.002, t1), (xa, ra_ + 0.007, t1), (xa, ra_ + 0.007, t0)],
             [(xb, rb - 0.002, t0), (xb, rb - 0.002, t1), (xb, rb + 0.005, t1), (xb, rb + 0.005, t0)], "titan")
    for s0, s1 in ((0.08, NOZZLE_LUG_AT - 0.035), (NOZZLE_LUG_AT + 0.035, 0.80)):
        (xa, ra_), (xb, rb) = at(s0), at(s1)
        hexa(bm, [(xa, ra_ - 0.002, -0.012), (xa, ra_ - 0.002, 0.012), (xa, ra_ + 0.010, 0.008), (xa, ra_ + 0.010, -0.008)],
             [(xb, rb - 0.002, -0.012), (xb, rb - 0.002, 0.012), (xb, rb + 0.008, 0.008), (xb, rb + 0.008, -0.008)], "titan")
    xl, rl = at(NOZZLE_LUG_AT, NOZZLE_LUG_LIFT)
    for side in (-1.0, 1.0):
        t0, t1 = sorted((side * 0.008, side * 0.014))
        box(bm, xl - 0.015, xl + 0.015, rl - NOZZLE_LUG_LIFT - 0.004, rl + 0.010, t0, t1, "steel")
    pipe(bm, [(xl, rl, -0.017), (xl, rl, 0.017)], 0.0045, 6, "lip")
    (xa, ra_), (xb, rb) = at(0.90, 0.001), at(1.0, 0.001)
    hexa(bm, [(xa, ra_, -0.0627), (xa, ra_, 0.0627), (xa, ra_ + 0.004, 0.0627), (xa, ra_ + 0.004, -0.0627)],
         [(xb, rb, -0.0627), (xb, rb, 0.0627), (xb, rb + 0.004, 0.0627), (xb, rb + 0.004, -0.0627)], "dark")
    # from the builder's frame (station, out, across) into the petal's own: origin on the hinge pin, Z out
    move(bm, 0, Matrix(((1, 0, 0, -xo), (0, 0, -1, 0), (0, 1, 0, -ro), (0, 0, 0, 1))))


def own_frame(bm, hinge):
    """From the builder's frame (station, out, across) into a flap's own: origin on its hinge pin, Z out from the engine."""
    move(bm, 0, Matrix(((1, 0, 0, -hinge[0]), (0, 0, -1, 0), (0, 1, 0, -hinge[1]), (0, 0, 0, 1))))


def nozzle_throat_flap(bm):
    """
    One convergent flap, hand-editable like the petal (owner, 2026-11-24: "can you make the pedals in
    the throat editable as well?"). It hinges at the afterburner liner's end and narrows the exhaust
    to the throat. Built closed, origin on its hinge pin. The face toward the axis is the hot one.
    """
    xh, rh = NOZZLE_THROAT_HINGE
    xt, rt = throat_point(0.0)
    a = throat_flap_angle(0.0)
    nx, nr = -math.sin(a) * 0.008, math.cos(a) * 0.008           # the flap's thickness, off its hot face
    hexa(bm, [(xh, rh, -0.070), (xh, rh, 0.070), (xh + nx, rh + nr, 0.070), (xh + nx, rh + nr, -0.070)],
         [(xt, rt, -0.049), (xt, rt, 0.049), (xt + nx, rt + nr, 0.049), (xt + nx, rt + nr, -0.049)], "hot")
    pipe(bm, [(xh + nx, rh + nr, -0.060), (xh + nx, rh + nr, 0.060)], 0.008, 6, "steel")            # hinge knuckle
    (x0, r0), (x1, r1) = (xh + (xt - xh) * 0.12 + nx, rh + (rt - rh) * 0.12 + nr), (xh + (xt - xh) * 0.90 + nx, rh + (rt - rh) * 0.90 + nr)
    hexa(bm, [(x0, r0, -0.010), (x0, r0, 0.010), (x0 + nx, r0 + nr, 0.007), (x0 + nx, r0 + nr, -0.007)],
         [(x1, r1, -0.010), (x1, r1, 0.010), (x1 + nx, r1 + nr, 0.007), (x1 + nx, r1 + nr, -0.007)], "titan")
    own_frame(bm, NOZZLE_THROAT_HINGE)


def nozzle_exit_flap(bm):
    """
    One divergent flap, hand-editable: from the throat to the exit. It hinges on the convergent
    flap's end. Built closed, origin on that hinge.
    """
    xt, rt = throat_point(0.0)
    xe, re = exit_flap_tip(0.0)
    a = exit_flap_angle(0.0)
    nx, nr = math.sin(a) * 0.008, math.cos(a) * 0.008
    hexa(bm, [(xt, rt, -0.049), (xt, rt, 0.049), (xt + nx, rt + nr, 0.049), (xt + nx, rt + nr, -0.049)],
         [(xe, re, -0.056), (xe, re, 0.056), (xe + nx, re + nr, 0.056), (xe + nx, re + nr, -0.056)], "hot")
    pipe(bm, [(xt + nx, rt + nr, -0.044), (xt + nx, rt + nr, 0.044)], 0.007, 6, "steel")            # hinge knuckle
    (x0, r0), (x1, r1) = (xt + (xe - xt) * 0.10 + nx, rt + (re - rt) * 0.10 + nr), (xt + (xe - xt) * 0.92 + nx, rt + (re - rt) * 0.92 + nr)
    hexa(bm, [(x0, r0, -0.010), (x0, r0, 0.010), (x0 + nx, r0 + nr, 0.007), (x0 + nx, r0 + nr, -0.007)],
         [(x1, r1, -0.010), (x1, r1, 0.010), (x1 + nx, r1 + nr, 0.007), (x1 + nx, r1 + nr, -0.007)], "titan")
    own_frame(bm, throat_point(0.0))


def seat(angle, hinge):
    """Where a flap's own frame sits on the engine, for the flap at `angle` round it: a matrix in the engine's frame."""
    c, sn = math.cos(angle), math.sin(angle)
    x, r = hinge
    return Matrix(((1, 0, 0, x), (0, sn, c, r * c), (0, -c, sn, r * sn), (0, 0, 0, 1)))


def petal_seat(angle):
    return seat(angle, NOZZLE_HINGE)


NOZZLE_RING = (0.466, 0.484)  # the unison ring's inner and outer radius


def nozzle_ring_x(opened):
    """Where the unison ring sits: its links are of fixed length, so the petals' angle decides."""
    xl, rl = petal_point(opened, NOZZLE_LUG_AT, NOZZLE_LUG_LIFT)
    return xl + math.sqrt(max(NOZZLE_LINK ** 2 - (NOZZLE_RING[0] - rl) ** 2, 0.0))


def nozzle_link_angle(opened):
    """How far a petal link leans out from straight back, from its eye on the ring to its eye in the petal's clevis. Radians."""
    xl, rl = petal_point(opened, NOZZLE_LUG_AT, NOZZLE_LUG_LIFT)
    return math.atan2(rl - NOZZLE_RING[0], nozzle_ring_x(opened) - xl)


def nozzle(bm, opened=0.0, part="all", piece=None):
    """
    A variable convergent-divergent nozzle that also swivels for thrust vectoring. opened 0 is dry
    thrust (throat 0.55 m across), 1 is full afterburner (0.75 m).

    Owner, 2026-11-24: "can you put more proper engineering work into the supersonic nozzles? the
    hydraulics for example are just rectangles." So every moving thing here is carried by something:

    fixed to the engine (part "fixed")
      - a socket: the shroud's back end is part of a sphere about NOZZLE_PIVOT;
      - eight trunnion brackets on it, in four pairs, for the vectoring struts (the struts themselves
        are separate objects, rig_turbojet: a barrel that aims and a rod that slides).

    swivelling (part "moving")
      - a ball skirt that turns inside the socket, and on it the carrier ring everything else hangs from;
      - for each of sixteen petals: two hinge lugs and the pin, and narrower seal plates between
        petals, inside and out. The flaps themselves are separate objects sharing three hand-edited
        meshes: the outer petal (nozzle_petal), the convergent flap ahead of the throat
        (nozzle_throat_flap) and the divergent flap behind it (nozzle_exit_flap). All are rigid and
        turn about their pins;
      - a machined unison ring round the petals. Four hydraulic cylinders (barrel, gland, polished rod,
        eye ends, two ports and their pipes) push it along the axis;
      - sixteen links with an eye each end, from the ring down to the clevis on each petal's back;
      - twelve arms off the carrier ring, each through a gap between petals: four carry the ring
        cylinders' tails and eight the vectoring struts' heads, all far enough back to clear the socket.

    A petal's length and a link's length are fixed, so where the exit and the ring sit is worked out
    from the petals' angle, not chosen: they are drawn where real ones would have to be.

    piece: one rigid piece of the moving half on its own, for the game level. KSA's mesh files hold
    no animation and no shape keys (its own engines are rigid sub-meshes moved by code), so there
    every moving thing must be a rigid mesh: "carrier" (ball, carrier ring, lugs, arms, ram barrels),
    "ring" (the unison ring and its four rods), "link" (one link), and one each of the three seal
    plates, "seal_out", "seal_in", "seal_div". The single pieces are built at the first petal's place.
    """

    def want(p):
        return piece is None or piece == p
    n = NOZZLE_FLAPS
    P = NOZZLE_PIVOT
    xh, rh = NOZZLE_THROAT_HINGE
    xt, rt = throat_point(opened)          # the throat: where the rigid convergent flaps end
    xo, ro = NOZZLE_HINGE
    xe, re = exit_flap_tip(opened)         # the exit: where the rigid divergent flaps end
    half = TAU / n / 2

    if part != "moving":
        inside = NOZZLE_SOCKET - NOZZLE_WALL

        def on(radius, degrees):
            return P + radius * math.sin(math.radians(degrees)), radius * math.cos(math.radians(degrees))
        revolve(bm, [(-3.28, 0.436), (-3.31, 0.452)] + [on(NOZZLE_SOCKET, a) for a in (16.0, 13.0, 10.0, NOZZLE_LIP)] + [on(inside, NOZZLE_LIP)], 32, "titan", flip=True)
        revolve(bm, [on(inside, a) for a in (NOZZLE_LIP, 11.5, 16.0)], 32, "dark", flip=True)
        flange(bm, -3.352, 0.4575, 0.006, 0.012, 32, "titan")
        for a in NOZZLE_TRUNNIONS:
            n0 = len(bm.verts)
            x, r = NOZZLE_STRUT_FOOT
            box(bm, x - 0.016, x + 0.016, r - 0.030, r + 0.004, -0.019, -0.011, "steel")
            box(bm, x - 0.016, x + 0.016, r - 0.030, r + 0.004, 0.011, 0.019, "steel")
            pipe(bm, [(x, r, -0.022), (x, r, 0.022)], 0.0045, 6, "lip")
            move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))
    if part == "fixed":
        return

    # ---- the ball skirt and the carrier ring
    if want("carrier"):
        revolve(bm, [(P + NOZZLE_BALL * math.sin(math.radians(a)), NOZZLE_BALL * math.cos(math.radians(a))) for a in [NOZZLE_BALL_REACH * k / 3.0 for k in range(-3, 4)]],
                32, "titan")
        revolve(bm, [(-3.505, 0.437), (-3.505, 0.466), (-3.478, 0.466), (-3.478, 0.437)], 32, "steel")

    # ---- what each petal hangs from and closes onto
    def station(j):
        # the hinge: two lugs of the carrier ring and the pin through them and the petal's knuckle
        pipe(bm, [(xo, ro, -0.078), (xo, ro, 0.078)], 0.005, 6, "lip")
        for side in (-1.0, 1.0):
            t0, t1 = sorted((side * 0.064, side * 0.072))
            hexa(bm, [(-3.505, 0.438, t0), (-3.505, 0.438, t1), (-3.505, 0.456, t1), (-3.505, 0.456, t0)],
                 [(xo - 0.014, ro - 0.012, t0), (xo - 0.014, ro - 0.012, t1), (xo - 0.014, ro + 0.008, t1), (xo - 0.014, ro + 0.008, t0)], "steel")
        # the two inner flaps (convergent, then divergent) are separate objects sharing hand-edited meshes: rig_turbojet

    def seal_in():
        quad(bm, [(xh, rh + 0.006, -0.060), (xh, rh + 0.006, 0.060), (xt, rt + 0.006, 0.042), (xt, rt + 0.006, -0.042)], "dark", inward=True)

    def seal_div():
        quad(bm, [(xt, rt + 0.006, -0.046), (xt, rt + 0.006, 0.046), (xe - 0.012, re + 0.006, 0.062), (xe - 0.012, re + 0.006, -0.062)],
             "dark", inward=True)

    def seal_out():
        (x0, r0), (x1, r1) = petal_point(opened, 0.0, -0.007), petal_point(opened, 0.96, -0.007)
        quad(bm, [(x0, r0, -0.050), (x0, r0, 0.050), (x1, r1, 0.052), (x1, r1, -0.052)], "titan")

    if want("carrier"):
        radial(bm, n, station)
    if piece is None:
        radial(bm, n, lambda j: (seal_in(), seal_div(), seal_out()), phase=half)
    elif piece in ("seal_in", "seal_div", "seal_out"):
        {"seal_in": seal_in, "seal_div": seal_div, "seal_out": seal_out}[piece]()

    # ---- the unison ring, where the links put it
    xl, rl = petal_point(opened, NOZZLE_LUG_AT, NOZZLE_LUG_LIFT)
    ring_in, ring_out = NOZZLE_RING
    xr = nozzle_ring_x(opened)
    if want("ring"):
        revolve(bm, [(xr - 0.012, ring_in), (xr - 0.012, ring_out), (xr + 0.012, ring_out), (xr + 0.012, ring_in)], 32, "steel")

    def link(j):
        pipe(bm, [(xr, ring_in, 0.0), (xl, rl, 0.0)], 0.0055, 6, "alloy", keep=True)
        pipe(bm, [(xr, ring_in, -0.006), (xr, ring_in, 0.006)], 0.010, 8, "steel")       # the eye on the ring
        pipe(bm, [(xl, rl, -0.006), (xl, rl, 0.006)], 0.010, 8, "steel")                 # the eye in the clevis
    if piece is None:
        radial(bm, n, link)
    elif piece == "link":
        link(0)

    # ---- arms off the carrier ring, through the gaps between petals, to a pin well behind the socket's lip
    ax = NOZZLE_ARM_X

    def arm(r_pin):
        box(bm, ax - 0.013, -3.505, 0.455, 0.466, -0.008, 0.008, "steel")                # the beam, inside the socket's sphere
        for side in (-1.0, 1.0):                                                         # two cheeks standing up at its end
            t0, t1 = sorted((side * 0.009, side * 0.016))
            box(bm, ax - 0.013, ax + 0.013, 0.455, r_pin + 0.010, t0, t1, "steel")
        pipe(bm, [(ax, r_pin, -0.019), (ax, r_pin, 0.019)], 0.0045, 6, "lip")

    # ---- four hydraulic cylinders between their arms and the unison ring
    ra = NOZZLE_RAM_R

    def ram(j):
        if want("carrier"):
            arm(ra)
            box(bm, ax - 0.030, ax + 0.010, ra - 0.009, ra + 0.009, -0.008, 0.008, "steel")  # the cylinder's tail eye, between the cheeks
            pipe(bm, [(ax - 0.028, ra, 0.0), (ax - 0.115, ra, 0.0)], 0.013, 10, "steel")     # barrel
            pipe(bm, [(ax - 0.028, ra, 0.0), (ax - 0.036, ra, 0.0)], 0.0155, 10, "alloy")    # end cap
            pipe(bm, [(ax - 0.110, ra, 0.0), (ax - 0.126, ra, 0.0)], 0.0155, 10, "alloy")    # gland
            for k, x in enumerate((ax - 0.046, ax - 0.100)):                                 # two ports, and a pipe from each along the arm to the carrier ring
                box(bm, x - 0.007, x + 0.007, ra - 0.006, ra + 0.006, 0.011, 0.020, "alloy")
                pipe(bm, [(x, ra, 0.020), (x + 0.010, 0.470, 0.024 + 0.006 * k), (ax + 0.020, 0.461, 0.024 + 0.006 * k), (-3.505, 0.461, 0.024 + 0.006 * k)], 0.0032, 4, "pipe")
        if want("ring"):
            # The polished rod, and its eye against the ring. It is drawn from well inside the barrel so
            # that, as a rigid piece sliding with the ring, it never pulls out of the gland.
            pipe(bm, [(ax - 0.060, ra, 0.0) if piece else (ax - 0.126, ra, 0.0), (xr + 0.030, ra, 0.0)], 0.006, 8, "lip", keep=True)
            box(bm, xr + 0.012, xr + 0.034, ra - 0.009, ra + 0.004, -0.008, 0.008, "steel")
    if want("carrier") or want("ring"):
        radial(bm, 4, ram, phase=half)

    # ---- eight arms for the vectoring struts' rod ends
    if want("carrier"):
        for a in NOZZLE_STRUT_LUGS:
            n0 = len(bm.verts)
            arm(NOZZLE_STRUT_HEAD[1])
            move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))


# ---------------------------------------------------------------- the painted casing: phases 2 and 5

def engine_casing(bm, cutaway=False):
    """
    The 1W3H painted shell: dark band at the front, a red turbine-plane line, a dark seam where the
    paint ends, then bare heat-stained metal narrowing to the nozzle's shroud. Cut away over a
    quarter turn to show the engine when asked.
    """
    start, sweep = (math.radians(185.0), math.radians(270.0)) if cutaway else (0.0, TAU)     # the upper quarter on the -Y side is off
    L = CASING_LEN
    revolve(bm, [(-3.34, 0.462), (-3.30, 0.468), (-L - 0.02, 0.493), (-L, CASING_R), (-L + 0.10, CASING_R), (-2.02, CASING_R), (-1.98, CASING_R),
                 (-0.14, CASING_R), (0.0, CASING_R), (0.0, CASING_IN), (-L, CASING_IN), (-3.34, 0.447)],
            48, ["titan", "titan", "stripe", "stripe", "paint", "warn", "paint", "stripe", "lip", "dark", "dark"], start, sweep)

    def here(a0, a1):
        return not cutaway or not (a1 > 95.0 and a0 < 185.0)

    def block(x0, x1, r1, a0, a1, seg, mat):
        if here(a0, a1):
            sector_block(bm, x0, x1, CASING_R - 0.004, r1, math.radians(a0), math.radians(a1), seg, mat)

    # two access doors over the gearbox, either side of the keel, each with three latches
    for a0, a1, keel in ((216.0, 263.0, 263.0), (277.0, 324.0, 277.0)):
        block(-1.15, -0.30, CASING_R + 0.006, a0, a1, 6, "paint")
        for x in (-0.42, -0.72, -1.02):
            block(x - 0.035, x + 0.035, CASING_R + 0.011, keel - 2.2, keel + 2.2, 1, "steel")
    # The mounts, on KSA's grid. A 1W3H part is three 1H modules, so the hard points sit at the
    # middle of the first and the last (x = -0.5 and -2.5, 2 m apart): one on top and one each side,
    # where a pylon or a strut from a neighbouring 1W stack lands. Each end carries a 1W stack ring
    # (1.000 m outside, 24 bolts) just inside the face, so a stock 1 m part mates flush on either end.
    for x in MOUNT_STATIONS:
        for a in (0.0, 90.0, 180.0):
            block(x - 0.06, x + 0.06, CASING_R + 0.028, a - 5.0, a + 5.0, 1, "steel")
            block(x - 0.10, x + 0.10, CASING_R + 0.008, a - 8.0, a + 8.0, 2, "alloy")
    for x in STACK_RINGS:
        if cutaway:
            revolve(bm, [(x - 0.022, CASING_R), (x - 0.022, CASING_R + 0.007), (x + 0.022, CASING_R + 0.007), (x + 0.022, CASING_R)], 36, "alloy", start, sweep)
        else:
            flange(bm, x, CASING_R, 0.007, 0.044, 48, "alloy")
        for j in range(STACK_BOLTS):
            a = 360.0 * (j + 0.5) / STACK_BOLTS
            block(x - 0.011, x + 0.011, CASING_R + 0.013, a - 1.3, a + 1.3, 1, "steel")
    # a cooling scoop on each shoulder, feeding the bay round the combustor
    for a in (35.0, 145.0):
        if here(a - 8, a + 8):
            n0 = len(bm.verts)
            R = CASING_R
            hexa(bm, [(-1.10, R - 0.004, -0.060), (-1.10, R - 0.004, 0.060), (-1.10, R + 0.040, 0.050), (-1.10, R + 0.040, -0.050)],
                 [(-1.55, R - 0.004, -0.035), (-1.55, R - 0.004, 0.035), (-1.55, R + 0.002, 0.030), (-1.55, R + 0.002, -0.030)], "paint", front="dark")
            move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))
    # louvres where the bay's air leaves, low on each side ahead of the turbine line, and a data plate
    for a in (238.0, 302.0):
        for x in (-2.72, -2.62, -2.52):
            block(x - 0.03, x + 0.03, CASING_R + 0.004, a - 7, a + 7, 2, "dark")
    block(-1.52, -1.40, CASING_R + 0.002, 176.0, 184.0, 1, "alloy")
    # two stiffening hoops on the bare metal, and its vent slots
    if not cutaway:
        for x, rr in ((-3.07, 0.4885), (-3.29, 0.469)):
            flange(bm, x, rr - 0.002, 0.007, 0.014, 48, "titan")
    for j in range(12):
        a = 15.0 + 30.0 * j
        if here(a - 5, a + 5):
            r = 0.4725
            sector_block(bm, -3.27, -3.13, r, r + 0.012, math.radians(a - 4.5), math.radians(a + 4.5), 1, "dark")


# ---------------------------------------------------------------- the three engine types
# Owner, 2026-11-24: "3 different engine types for the exhaust? one is a more efficient subsonic, one
# is the supersonic one you have but needs more work, and the last is a skylon switchable mode
# between fuel and fuel+lox mode."
#
#   turbojet   the afterburning engine above: supersonic, thirsty. 1W3H casing, variable nozzle.
#   turbofan   high bypass, subsonic, efficient. 1W2H casing. Most of the air goes round the core:
#              a big fan, a cold ring of air out between the casing's saw-toothed lip and the core's
#              cowl, and the hot core out round a plug cone. Nothing moves in the exhaust.
#   combined   breathes air to burn its fuel low and fast, then shuts the air off and burns the same
#              fuel with liquid oxygen from its own tank. 1W3H casing. A precooler drum chills the
#              air ahead of the compressor; four rocket chambers with bell nozzles serve both modes;
#              a ring of small burners round them takes the air the chambers cannot swallow.
#
# All three keep the same front: a 1W stack face at x = 0 with the duct's joint on it, so one duct
# and one set of intakes serves them all.

def fittings(bm, cutaway, stations, rings, bolts=None):
    """What every casing carries: hard points at the stations, a 24-bolt 1W stack ring at each ring station. Returns block() and here() for more."""
    start, sweep = (math.radians(185.0), math.radians(270.0)) if cutaway else (0.0, TAU)

    def here(a0, a1):
        return not cutaway or not (a1 > 95.0 and a0 < 185.0)

    def block(x0, x1, r1, a0, a1, seg, mat):
        if here(a0, a1):
            sector_block(bm, x0, x1, CASING_R - 0.004, r1, math.radians(a0), math.radians(a1), seg, mat)

    for x in stations:
        for a in (0.0, 90.0, 180.0):
            block(x - 0.06, x + 0.06, CASING_R + 0.028, a - 5.0, a + 5.0, 1, "steel")
            block(x - 0.10, x + 0.10, CASING_R + 0.008, a - 8.0, a + 8.0, 2, "alloy")
    for x in rings:
        revolve(bm, [(x - 0.022, CASING_R), (x - 0.022, CASING_R + 0.007), (x + 0.022, CASING_R + 0.007), (x + 0.022, CASING_R)], 36 if cutaway else 48,
                "alloy", start, sweep)
        for j in range(bolts or STACK_BOLTS):
            a = 360.0 * (j + 0.5) / (bolts or STACK_BOLTS)
            block(x - 0.011, x + 0.011, CASING_R + 0.013, a - 1.3, a + 1.3, 1, "steel")
    return block, here, start, sweep


# ---- turbofan

FAN_LEN = 2.0                 # 2H
FAN_CHEVRONS = 12
FAN_PLUG_END = -2.62


def fan_core(bm):
    """Fan, its case, the bypass duct's inner wall (the core's cowl) and what shows down the intake and up the cold nozzle."""
    # fan case: flange, a containment band round the fan, ribs
    revolve(bm, [(0.0, 0.44), (0.0, 0.47), (-0.035, 0.47), (-0.035, 0.455), (-0.60, 0.455), (-1.45, 0.462), (-1.45, 0.45)], 40,
            ["lip", "steel", "steel", "alloy", "alloy", "alloy"], flip=True)
    revolve(bm, [(-0.10, 0.455), (-0.10, 0.471), (-0.36, 0.471), (-0.36, 0.455)], 40, "gear")
    for x in (-0.48, -0.60, -0.90, -1.20):
        flange(bm, x, 0.455 + 0.007 * max(0.0, (-x - 0.6) / 0.85), 0.012, 0.02, 40, "alloy")
    # inside the fan case: a dark acoustic lining ahead of and behind the fan, then the bypass duct's outer wall
    revolve(bm, [(0.0, 0.44), (-0.08, 0.44), (-0.30, 0.44), (-0.55, 0.44), (-1.45, 0.45)], 40, ["dark", "alloy", "dark", "dark"])
    # spinner, and eighteen wide-chord blades: swept, and twisted more toward the tip
    revolve(bm, [(-0.30, 0.16), (-0.10, 0.16), (0.02, 0.12), (0.14, 0.05), (0.20, 0.0)], 20, ["alloy", "alloy", "alloy", "stripe"])

    def blade(j):
        hub, mid, tip = [(-0.115, 0.16, -0.030), (-0.275, 0.16, 0.030)], [(-0.090, 0.30, -0.062), (-0.270, 0.30, 0.058)], [(-0.105, 0.436, -0.088), (-0.250, 0.436, 0.078)]
        quad(bm, [hub[0], hub[1], mid[1], mid[0]], "blade", both=True)
        quad(bm, [mid[0], mid[1], tip[1], tip[0]], "blade", both=True)
    radial(bm, 18, blade, phase=0.1)
    # behind the fan: the splitter lip that parts core air from bypass air, the core's dark mouth, the outlet guide vanes
    revolve(bm, [(-0.30, 0.16), (-0.36, 0.16)], 24, "dark", flip=True)
    revolve(bm, [(-0.36, 0.16), (-0.36, 0.215)], 24, "dark")
    revolve(bm, [(-0.40, 0.235), (-0.345, 0.225), (-0.36, 0.215)], 32, "lip", flip=True)
    radial(bm, 32, lambda j: quad(bm, [(-0.42, 0.24, -0.006), (-0.52, 0.25, 0.022), (-0.52, 0.442, 0.030), (-0.42, 0.44, -0.008)], "alloy", both=True))
    # the core's cowl: the bypass duct's inner wall, fat over the core then narrowing to the hot nozzle
    revolve(bm, [(-0.40, 0.235), (-0.70, 0.275), (-1.20, 0.30), (-1.75, 0.285), (-1.95, 0.262)], 32, ["alloy", "alloy", "alloy", "titan"], flip=True)
    # the pylon's fairing across the bypass duct on top, a smaller one below carrying the services
    for a, half in ((90.0, 0.045), (270.0, 0.028)):
        n0 = len(bm.verts)
        prism(bm, [(-0.62, 0.0), (-0.80, half), (-1.45, half), (-1.45, -half), (-0.80, -half)], "y", 0.27, 0.452, "alloy")
        move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))
    # accessories live on the fan case's underside here, since the core is buried in the bypass duct
    sector_block(bm, -1.05, -0.66, 0.45, 0.474, math.radians(240.0), math.radians(300.0), 5, "gear")
    for a, r in ((250.0, 0.011), (290.0, 0.011)):
        pipe(bm, [cyl(-1.05, 0.462, math.radians(a)), cyl(-1.40, 0.463, math.radians(a))], r, 5)
    pipe(bm, [cyl(-0.40, 0.464, math.radians(165.0)), cyl(-1.42, 0.466, math.radians(165.0))], 0.007, 4, "stripe")
    for a in (0.0, 180.0):
        sector_block(bm, -0.16, -0.07, 0.45, 0.474, math.radians(a - 5), math.radians(a + 5), 1, "steel")


def fan_exhaust(bm, opened=0.0):
    """The hot end: the core's nozzle past the cold one, the turbine's last stage up it, and the plug cone."""
    revolve(bm, [(-1.95, 0.262), (-2.26, 0.218), (-2.26, 0.205), (-1.95, 0.245)], 32, ["titan", "hot", "dark"], flip=True)
    flange(bm, -1.97, 0.258, 0.008, 0.02, 32, "titan")
    revolve(bm, [(-1.95, 0.13), (-1.95, 0.245)], 32, "dark")
    radial(bm, 26, lambda j: quad(bm, [(-1.955, 0.135, -0.010), (-1.99, 0.135, 0.010), (-1.99, 0.24, 0.020), (-1.955, 0.24, -0.020)], "blade", both=True))
    revolve(bm, [(FAN_PLUG_END, 0.0), (-2.45, 0.07), (-2.26, 0.122), (-1.95, 0.13)], 24, "hot")
    radial(bm, 6, lambda j: box(bm, -2.12, -2.00, 0.12, 0.25, -0.008, 0.008, "hot"), phase=TAU / 12)


def fan_casing(bm, cutaway=False):
    """
    The 1W2H painted shell, and the cold nozzle it ends in: the last half metre narrows to a thin lip
    cut in twelve saw teeth, which mix the cold ring of air into the air outside and quieten it.
    """
    block, here, start, sweep = fittings(bm, cutaway, (-0.5, -1.5), (-0.045, -1.36))
    seg = 96        # eight to a saw tooth, and at the game level 48: four to a tooth, so each tooth keeps its point. A count the teeth do not divide evenly cuts them crooked
    n0 = len(bm.verts)
    revolve(bm, [(-FAN_LEN, 0.452), (-1.62, 0.497), (-1.50, CASING_R), (-1.44, CASING_R), (-0.14, CASING_R), (0.0, CASING_R), (0.0, CASING_IN),
                 (-1.50, CASING_IN), (-FAN_LEN, 0.444)], seg, ["paint", "paint", "stripe", "paint", "stripe", "lip", "dark", "dark"], start, sweep)
    # the saw teeth: each tooth four segments wide, its point 0.11 m behind its roots
    for i, v in enumerate(bm.verts):
        if i >= n0 and v.co.x < -FAN_LEN + 1e-6:
            a = (math.atan2(v.co.z, v.co.y) - start) % TAU
            t = (a / (TAU / FAN_CHEVRONS)) % 1.0
            back = 0.11 * (1.0 - abs(2.0 * t - 1.0))
            k = (0.452 - 0.012 * back / 0.11) / 0.452
            v.co = Vector((v.co.x - back, v.co.y * k, v.co.z * k))
    for a0, a1, keel in ((222.0, 263.0, 263.0), (277.0, 318.0, 277.0)):
        block(-1.10, -0.55, CASING_R + 0.006, a0, a1, 6, "paint")
        for x in (-0.65, -1.00):
            block(x - 0.035, x + 0.035, CASING_R + 0.011, keel - 2.2, keel + 2.2, 1, "steel")
    block(-0.95, -0.83, CASING_R + 0.002, 176.0, 184.0, 1, "alloy")


# ---- combined cycle

CC_BELLS = 4
CC_BELL_AT = 0.26             # each chamber's distance off the engine's axis
CC_BELL_END = -3.58

# Owner, 2026-11-24: "for the dual mode engine can you make the small one have a single large bell, and
# the large version is 4 of those large single bells? the intermediate size is 4 small bells." Asked
# which sizes: 0.5 m, 1 m and 2 m, the large engine's bells each the small engine's at twice the size.
#
# One engine, drawn once in the 1 m engine's numbers, at three scales with three sets of bells:
#   kind: (bells, each bell's size against the 1 m engine's, each chamber's distance off the axis, gimbal degrees)
# The small engine (drawn at half size) carries one bell 0.80 across in these numbers: 0.40 m. The
# large engine (drawn at twice size) carries four 0.40 across: 0.80 m each, the same bell twice the
# size. Four of that size 0.29 off the axis clear each other by 10 mm and just stay inside the stack
# at rest; they are given 3 degrees of swivel, not 5, and still swing 30 mm outside it at the stop.
CC_LAYOUTS = {"combined": (CC_BELLS, 1.0, CC_BELL_AT, 5.0), "combined_small": (1, 2.326, 0.0, 6.0), "combined_large": (4, 1.163, 0.29, 3.0),
              "combined_huge": (7, 0.872, 0.325, 3.0)}
# The 3 m engine (owner, 2026-11-25: "for the next size up of the dual mode version can you use as many
# 0.9m nozzzles as will fit?"). Drawn at three times size, a bell 0.872 of the 1 m engine's is 0.90 m
# across its mouth. Seven go in a 3 m circle: one in the middle and six round it, 0.975 m out. They
# stand 75 mm apart and 75 mm inside the casing's circle at rest. An eighth would need a ring of seven
# at 1.04 m with nothing between them, so seven it is.
CC_NOW = ["combined"]


def cc_layout():
    return CC_LAYOUTS[CC_NOW[0]]


def cc_bells():
    """Where the current size's bells hang: (the angle round the engine, the distance off its axis) for each."""
    n, _, off, _ = cc_layout()
    if n == 7:
        return [(0.0, 0.0)] + [(TAU * k / 6, off) for k in range(6)]        # one in the middle and six round it
    return [(TAU / 8 + TAU * b / n, off) for b in range(n)]


def cc_as(kind, fn):
    """fn, run with that size's set of bells: everything of the dual-mode engine asks cc_layout() what it is building."""
    def run(*args, **kw):
        was = CC_NOW[0]
        CC_NOW[0] = kind
        try:
            return fn(*args, **kw)
        finally:
            CC_NOW[0] = was
    return run


def cc_end(kind):
    """Where that size's bells end, in the engine's own numbers."""
    return CC_PIVOT_X + (CC_BELL_END - CC_PIVOT_X) * CC_LAYOUTS[kind][1]



def cc_core(bm):
    """Precooler drum, turbo-compressor, the two propellant rings and the thrust frame the chambers hang from."""
    # front frame, as on the others, then the precooler: a frosted drum of fine tubes, helium headers along it
    revolve(bm, [(0.0, 0.425), (0.0, 0.47), (-0.035, 0.47), (-0.035, 0.445), (-0.12, 0.445)], 32, ["lip", "steel", "steel", "steel"], flip=True)
    drum = [(-0.12, 0.445)]
    x = -0.12
    while x > -1.24:
        drum += [(x - 0.035, 0.458), (x - 0.07, 0.445)]
        x -= 0.07
    revolve(bm, drum, 32, "frost", flip=True)
    for a in range(0, 360, 45):
        pipe(bm, [cyl(-0.10, 0.462, math.radians(a + 22.5)), cyl(-1.26, 0.462, math.radians(a + 22.5))], 0.012, 5, "alloy")
    for xr in (-0.12, -1.25):
        flange(bm, xr, 0.445, 0.024, 0.03, 32, "steel")
    # down the intake: a nose bullet on eight struts, the drum's inside ribbed with its tubes, the compressor's face at the bottom
    revolve(bm, [(-1.20, 0.17), (-0.05, 0.17), (0.05, 0.13), (0.13, 0.06), (0.17, 0.0)], 20, ["frost", "alloy", "alloy", "stripe"])
    radial(bm, 8, lambda j: box(bm, -0.09, -0.01, 0.165, 0.427, -0.007, 0.007, "alloy"))
    inner = [(0.0, 0.425)]
    x = 0.0
    while x > -1.19:
        inner += [(x - 0.03, 0.405), (x - 0.06, 0.425)]
        x -= 0.06
    revolve(bm, inner, 32, ["dark" if i % 2 else "frost" for i in range(len(inner) - 1)])
    revolve(bm, [(-1.20, 0.425), (-1.20, 0.17)], 32, "dark")
    radial(bm, 20, lambda j: quad(bm, [(-1.13, 0.175, -0.020), (-1.19, 0.175, 0.020), (-1.19, 0.41, 0.045), (-1.13, 0.41, -0.045)], "blade", both=True))
    # turbo-compressor and the helium loop's turbine behind it
    revolve(bm, [(-1.25, 0.40), (-1.34, 0.36), (-1.80, 0.30), (-1.86, 0.33), (-2.05, 0.33), (-2.10, 0.30)], 32, ["alloy", "alloy", "steel", "steel", "steel"], flip=True)
    for xr, r in ((-1.50, 0.34), (-1.66, 0.319), (-1.80, 0.30), (-2.05, 0.33)):
        flange(bm, xr, r - 0.002, 0.016, 0.022, 32, "steel")
    for a in (60.0, 120.0, 240.0, 300.0):
        ar = math.radians(a)
        pipe(bm, [cyl(-1.22, 0.435, ar), cyl(-1.34, 0.43, ar), cyl(-1.80, 0.40, ar), cyl(-1.92, 0.345, ar)], 0.03, 8, "alloy")
    # the thrust frame: a cone from the machinery out to the ring the chambers hang from, eight struts over it
    revolve(bm, [(-2.10, 0.30), (-2.55, 0.43), (-2.86, 0.43)], 32, ["steel", "titan"], flip=True)
    radial(bm, 8, lambda j: hexa(bm, [(-2.10, 0.30, -0.012), (-2.10, 0.30, 0.012), (-2.10, 0.325, 0.012), (-2.10, 0.325, -0.012)],
                                 [(-2.55, 0.43, -0.012), (-2.55, 0.43, 0.012), (-2.55, 0.455, 0.012), (-2.55, 0.455, -0.012)], "steel"), phase=TAU / 16)
    # two propellant rings: fuel (copper) always feeds the chambers, liquid oxygen (blue, frosted lagging) only in rocket mode
    hoop(bm, -2.62, 0.452, 0.016, 32, 6, "pipe")
    hoop(bm, -2.76, 0.450, 0.020, 32, 6, "frost")
    for a in (0.0, 90.0, 180.0, 270.0):
        ar = math.radians(a)
        # the oxygen shut-off valve on each chamber's feed: this is the part that switches the mode
        sector_block(bm, -2.80, -2.72, 0.43, 0.474, ar - math.radians(5), ar + math.radians(5), 1, "lox")
        pipe(bm, [cyl(-2.62, 0.452, ar + 0.5), cyl(-2.70, 0.40, ar + 0.6), cyl(-2.86, 0.33, ar + TAU / 8)], 0.012, 5, "pipe")
    pipe(bm, [cyl(-1.30, 0.44, math.radians(200.0)), cyl(-2.05, 0.43, math.radians(200.0)), cyl(-2.60, 0.452, math.radians(200.0))], 0.014, 5, "pipe")
    pipe(bm, [cyl(-1.30, 0.452, math.radians(340.0)), cyl(-2.20, 0.452, math.radians(340.0)), cyl(-2.74, 0.450, math.radians(340.0))], 0.018, 6, "frost")
    for a in (0.0, 180.0):
        sector_block(bm, -0.11, -0.04, 0.44, 0.474, math.radians(a - 5), math.radians(a + 5), 1, "steel")
    sector_block(bm, -2.17, -2.05, 0.31, 0.474, math.radians(86.0), math.radians(94.0), 1, "steel")


CC_PIVOT_X = -2.90            # each bell swivels about its chamber's head
CC_GIMBAL = 5.0               # degrees either way: more and a bell's rim leaves the 1 m stack
CC_RAMS = ((-2.96, 0.03, 0.17), (-3.19, 0.02, 0.112))     # a gimbal ram's two ends: on the base plate, on the bell (x, out from the bell's axis, to the side)


def cc_exhaust(bm, opened=0.0):
    """
    The fixed part of the base: a heat-shield plate, the oxygen feed to each chamber's head, and a
    ring of sixteen small burners for the air the chambers cannot take. The bells, their rams and
    the burners' shutters are separate objects, because they move.
    """
    revolve(bm, [(-2.86, 0.43), (-2.92, 0.468), (-2.96, 0.468), (-2.96, 0.0)], 40, ["titan", "titan", "hot"], flip=True)
    radial(bm, 16, lambda j: hexa(bm, [(-2.96, 0.395, -0.050), (-2.96, 0.395, 0.050), (-2.96, 0.455, 0.058), (-2.96, 0.455, -0.058)],
                                  [(-3.02, 0.405, -0.040), (-3.02, 0.405, 0.040), (-3.02, 0.450, 0.046), (-3.02, 0.450, -0.046)], "hot"), phase=TAU / 32)
    radial(bm, 16, lambda j: quad(bm, [(-3.021, 0.412, -0.032), (-3.021, 0.412, 0.032), (-3.021, 0.444, 0.037), (-3.021, 0.444, -0.037)], "dark",
                                  toward=(-1, 0, 0)), phase=TAU / 32)
    size = cc_layout()[1]
    for angle, off in cc_bells():
        n0 = len(bm.verts)
        pipe(bm, [(-2.96, off + 0.13 * size, 0.0), (-2.90, off + 0.09 * size, 0.0)], 0.018 * size, 6, "frost")
        move(bm, n0, Matrix.Rotation(angle, 4, "X"))


def cc_bell(bm):
    """
    One regeneratively cooled chamber and its bell, built about its own axis with the swivel's centre
    at the origin. Exit 0.34 m across: four of them, 0.26 m off the engine's axis, clear each other
    by 12 mm and stay inside the casing's circle.
    """
    size = cc_layout()[1]
    sides = 20 if size < 1.1 else 32            # a bell over twice the size needs more sides to stay round
    bell = [(-2.82, 0.0), (-2.82, 0.078), (-2.98, 0.078), (-3.05, 0.047), (-3.13, 0.086), (-3.26, 0.130), (-3.42, 0.160), (CC_BELL_END, 0.172)]
    revolve(bm, bell, sides, ["steel", "steel", "steel", "hot", "hot", "hot", "hot"], flip=True)
    revolve(bm, [(CC_BELL_END, 0.172), (CC_BELL_END, 0.165), (-3.42, 0.153), (-3.26, 0.123), (-3.13, 0.079), (-3.05, 0.040), (-2.98, 0.065)], sides,
            ["hot", "dark", "dark", "dark", "dark", "dark"], flip=True)
    for xr, r in ((-3.20, 0.111), (-3.36, 0.150), (-3.555, 0.170)):
        flange(bm, xr, r, 0.008, 0.014, sides, "steel")
    hoop(bm, -3.09, 0.078, 0.010, 16, 5, "pipe")
    # the lugs the two gimbal rams pull on
    for side in (-1.0, 1.0):
        x, out, across = CC_RAMS[1]
        box(bm, x - 0.016, x + 0.016, out - 0.012, out + 0.012, side * across - 0.012, side * across + 0.012, "steel")
    move(bm, 0, Matrix.Translation((-CC_PIVOT_X, 0.0, 0.0)))
    if abs(size - 1.0) > 1e-9:
        move(bm, 0, Matrix.Scale(size, 4))      # about the swivel's centre: a bigger bell hangs from the same place


def cc_shutters(bm, closed=0.0, piece=False):
    """
    A shutter on each bypass burner's mouth. Open (0), it lies folded forward along the burner's
    inner wall, out of the flame. Closed (1), it swings back over the mouth: the engine has shut its
    air off and is burning its fuel with liquid oxygen.
    """
    a = math.radians(4.0 + 86.0 * closed)                      # the shutter's angle off the burner's inner wall
    hinge, reach = (-3.022, 0.412), 0.034
    tip = (hinge[0] + reach * math.cos(a), hinge[1] + reach * math.sin(a))
    def plate(j):
        quad(bm, [(hinge[0], hinge[1], -0.032), (hinge[0], hinge[1], 0.032), (tip[0], tip[1], 0.037), (tip[0], tip[1], -0.037)], "steel", both=True)
    if piece:
        plate(0)            # one shutter on its own, a rigid piece for the game level
    else:
        radial(bm, 16, plate, phase=TAU / 32)


def cc_casing(bm, cutaway=False):
    """The 1W3H painted shell: a blue band for the oxygen it carries, frost-white vent doors over the precooler, a short bare skirt round the base."""
    block, here, start, sweep = fittings(bm, cutaway, MOUNT_STATIONS, STACK_RINGS)
    L = CASING_LEN
    revolve(bm, [(-L, 0.488), (-L + 0.10, CASING_R), (-L + 0.20, CASING_R), (-2.30, CASING_R), (-2.18, CASING_R), (-0.14, CASING_R), (0.0, CASING_R),
                 (0.0, CASING_IN), (-L + 0.10, CASING_IN), (-L, 0.474)], 48, ["titan", "stripe", "paint", "lox", "paint", "stripe", "lip", "dark", "dark"], start, sweep)
    # louvred doors where the precooler's cold boil-off vents, either side, and service doors under the machinery
    for a in (25.0, 155.0, 205.0, 335.0):
        for x in (-0.45, -0.62, -0.79, -0.96):
            block(x - 0.06, x + 0.06, CASING_R + 0.004, a - 9.0, a + 9.0, 2, "frost")
    for a0, a1, keel in ((222.0, 263.0, 263.0), (277.0, 318.0, 277.0)):
        block(-2.05, -1.35, CASING_R + 0.006, a0, a1, 6, "paint")
        for x in (-1.45, -1.70, -1.95):
            block(x - 0.035, x + 0.035, CASING_R + 0.011, keel - 2.2, keel + 2.2, 1, "steel")
    # the oxygen fill point on the blue band, and a data plate
    block(-2.27, -2.21, CASING_R + 0.012, 43.0, 47.0, 1, "steel")
    block(-1.52, -1.40, CASING_R + 0.002, 176.0, 184.0, 1, "alloy")


# ---- hybrid: a jet core with an electric motor on its fan, and a plug nozzle that shuts
#
# Owner, 2026-11-24: "can you create one more jet engine nozzle that is a hybrid engine? its advantage is
# that it can turn off super quickly, is more efficient than the other supersonic thruster but has no
# afterburner. it's not a turboprop though." Asked which hybrid: an electric-assisted jet. Then: "it can
# turn on and off super quickly, so for VTOL it'd be ideal. it'd have very good static thrust", and its
# thrust falls away about Mach 0.9, or Mach 1.2 "when it has excess electricity for boost".
#
# Then: "go ahead and make it look stealthy and futuristic, but not sci-fi. maybe a cross between an F35
# and F22 engine", and "it can still operate so long as there is electrical power".
#
# What that is, drawn: a wide fan for static thrust, turned by a ring motor round its hub as well as by
# a small gas core behind it, so the fan can be spun up and stopped by the motor far faster than a
# turbine alone spools, and can be turned by the motor alone. No afterburner, so no long jet pipe: the
# engine is 1W2H. The nozzle is the F-22's kind, flat: the round jet pipe is squeezed to a slot 0.88
# wide and 0.60 tall between two fixed side walls, and closed top and bottom by two flaps hinged at
# the slot. The flaps do everything. Together they swing 20 degrees up or down and the thrust goes
# with them. Toward each other, their trailing edges meet on the centre line and the nozzle is shut:
# that is the quick shut-off. The F-35's part is the edges: every trailing edge is cut in saw teeth,
# and the skin is the dark matt grey of a low-observable coating, with no bright metal showing.
#
# Then: "make it half the length as the other longer engines and make it a decent bit lighter". The long
# engines' casings are 3 m; this one's is 1.5 m. It was first drawn at 2 m. Everything behind the fan
# is drawn at those stations still and pulled forward by hy_x(): the motor drum, the gas core and the
# doors over them come out seven tenths as long, and the nozzle moves forward whole.
HY_LEN = 1.5                  # 1.5H
HY_DRAWN = 2.0                # the casing's length as its parts are written below
HY_KEEP = -0.36               # ahead of this station (the fan) nothing is shortened


def hy_x(x):
    """A station as drawn, on the shortened engine."""
    return x if x > HY_KEEP else HY_KEEP + (x - HY_KEEP) * (HY_LEN + HY_KEEP) / (HY_DRAWN + HY_KEEP)


def hy_shorten(bm, n0):
    for i, v in enumerate(bm.verts):
        if i >= n0:
            v.co.x = hy_x(v.co.x)


# The nozzle, second time (owner, 2026-11-24, of the first: "the sawtooth looks very bad ... try using
# booleans to cut the wedges, also make the nozzle itself wider. the side panels should be more uniform
# instead of greebling to add interest, try a single stealthy looking mesh with interesting facets from
# booleans at different angles"). The first was put together from flat polygons, with ribs, hinge
# knuckles and actuator blisters stuck on. This one is carved, and nothing is stuck on:
#   - The fixed part is ONE solid: a round bar the casing's size, cut by flat planes at different
#     angles (hy_cuts: a slope top and bottom, a side panel each side, a chine on each corner), then
#     hollowed by cutting the gas path out of it, then opened behind the hinge line for the flaps.
#   - Each flap is one thick wedge cut by the SAME slope and chines, so with the nozzle shut the two
#     flaps lie flush in the body's own facets and the whole reads as one wedge. Its saw teeth are cut
#     through it by leaning wedge cutters, so a tooth's flanks are facets too, not walls.
#   - A flap hinges on the outside skin, where slope and flap meet, so the skin only creases as it opens.
#   - The side walls behind the hinge line stand as high as the flaps do RUNNING, not shut: running,
#     the flaps' skins lie in the walls' top edges and the jet is shut in at the sides; shut, the flaps
#     dip between the walls. (First they were cut level with the shut flaps: one clean wedge at rest,
#     and open sides with a slit into the gas path at each hinge corner whenever the engine ran.)
#   - What there is to look at is where the cuts meet.
#
# Third time (owner, 2026-11-25, of the second: "facets don't look like facets just like tiny cuts on a
# circle"). The second was a round bar the casing's size with planes cut into it. A plane that has
# to stay inside a round bar only shaves it: the side panels were 12 mm deep, the chines 9 mm, and
# every facet ended on the bar's skin in a curve. Now the body is NOT cut from the bar. It is an
# eight-sided solid of its own, every side a whole flat panel from the casing's end to the hinge
# line, meeting its neighbours on straight edges. It stands on a short round collar inside the
# casing's end, its eight corners on the collar's rim and its flats up to 46 mm inside it, so the
# collar's end shows as a bulkhead with eight lands round the body. Nothing round is left behind
# that bulkhead.
# The exit is 0.84 across by 0.30 tall at the throat, in a body 0.94 wide at the casing and 0.91
# at the hinge line: a little narrower than the second, which is what a flat side panel costs
# inside a 1 m casing.
HY_FRONT = hy_x(-1.86)        # the nozzle's front: the turbine's face, a little inside the casing's end
HY_BAR = 0.490                # the casing's own end, radius
HY_COLLAR = 0.486             # the round collar the body stands on, radius
HY_SLOPE_X = -HY_LEN          # where the eight-sided body starts: the casing's end
HY_HINGE_X = -HY_LEN - 0.46   # the flaps' hinge line, and the throat
HY_FLAP = 0.52                # a flap's length along the engine from its hinge to the points of its teeth, shut
HY_END = HY_HINGE_X - HY_FLAP
HY_EDGE = 0.006               # how far off the centre plane a slope ends: the two flaps' points stand 2 x this apart, shut
HY_ROOF = 0.44                # the top and bottom panels' height at the casing's end
HY_TOP = HY_EDGE + (HY_ROOF - HY_EDGE) * (HY_HINGE_X - HY_END) / (HY_SLOPE_X - HY_END)   # their height at the hinge line: the hinge
HY_SLOT = (0.42, 0.15)        # the gas path at the throat: half width, half height
HY_SIDE0, HY_SIDE = 0.47, 0.455   # the side panels' distance off the centre plane at the casing's end and at the hinge line
HY_SIDE_TALL0, HY_SIDE_TALL = 0.125, 0.14   # their half height at those two places: where the corner panels meet them
HY_TEETH = 4                  # saw teeth across a flap
HY_TOOTH = 0.10               # how deep the teeth are cut at the trailing edge's own height: on the skin their edges lie 42 degrees off the flow
HY_TOOTH_LEAN = 0.4           # how far a tooth cutter leans: its point runs this far forward for every metre outward
HY_OPEN = 11.0                # degrees a flap swings out from shut to running
HY_VECTOR = 20.0              # degrees the pair swing together, up or down
HY_STATIONS = (-0.5, -1.0)    # its hard points


def hy_core(bm):
    """Fan and its ring motor, the small gas core, and the power electronics and their cooling. Written at the 2 m stations, shortened at the end."""
    hy_core_drawn(bm)
    hy_shorten(bm, 0)


def hy_core_drawn(bm):
    # front frame and fan case, as on the turbofan, with a containment band
    revolve(bm, [(0.0, 0.44), (0.0, 0.47), (-0.035, 0.47), (-0.035, 0.455), (-0.55, 0.455), (-1.50, 0.462), (-1.50, 0.45)], 40,
            ["lip", "steel", "steel", "alloy", "alloy", "alloy"], flip=True)
    revolve(bm, [(-0.10, 0.455), (-0.10, 0.471), (-0.34, 0.471), (-0.34, 0.455)], 40, "gear")
    revolve(bm, [(0.0, 0.44), (-0.08, 0.44), (-0.30, 0.44), (-0.55, 0.44), (-1.50, 0.45)], 40, ["dark", "alloy", "dark", "dark"])
    # spinner and fourteen broad blades: fewer and wider than the turbofan's, for thrust at a standstill
    revolve(bm, [(-0.32, 0.20), (-0.10, 0.20), (0.03, 0.15), (0.14, 0.07), (0.20, 0.0)], 20, ["ram2", "ram2", "ram2", "stripe"])

    def blade(j):
        hub, mid, tip = [(-0.105, 0.20, -0.040), (-0.290, 0.20, 0.040)], [(-0.085, 0.32, -0.075), (-0.285, 0.32, 0.070)], [(-0.100, 0.436, -0.100), (-0.265, 0.436, 0.090)]
        quad(bm, [hub[0], hub[1], mid[1], mid[0]], "blade", both=True)
        quad(bm, [mid[0], mid[1], tip[1], tip[0]], "blade", both=True)
    radial(bm, 14, blade, phase=0.1)
    # The ring motor: a fat drum just behind the fan's hub, its stator a row of copper windings between
    # cooling fins, a terminal box on top, and three heavy cables (orange, the high-voltage colour) to the back.
    revolve(bm, [(-0.32, 0.20), (-0.34, 0.20), (-0.34, 0.30), (-0.40, 0.335), (-0.78, 0.335), (-0.84, 0.30), (-0.84, 0.21)], 32,
            ["dark", "dark", "gear", "gear", "gear", "dark"], flip=True)
    for x in (-0.44, -0.51, -0.58, -0.65, -0.72):
        flange(bm, x, 0.333, 0.010, 0.022, 32, "alloy")
    radial(bm, 24, lambda j: box(bm, -0.755, -0.425, 0.336, 0.350, -0.014, 0.014, "pipe"), phase=TAU / 48)
    sector_block(bm, -0.70, -0.48, 0.335, 0.39, math.radians(78.0), math.radians(102.0), 2, "gear")
    for a in (84.0, 90.0, 96.0):
        ar = math.radians(a)
        pipe(bm, [cyl(-0.70, 0.385, ar), cyl(-0.86, 0.40, ar), cyl(-1.30, 0.40, ar), cyl(-1.42, 0.43, ar)], 0.016, 6, "pipe")
    radial(bm, 20, lambda j: quad(bm, [(-0.36, 0.34, -0.006), (-0.46, 0.35, 0.022), (-0.46, 0.442, 0.030), (-0.36, 0.44, -0.008)], "alloy", both=True))
    # the gas core: short and small, since the motor does half the work. Compressor, a can of burners, turbine.
    revolve(bm, [(-0.84, 0.21), (-0.92, 0.25), (-1.20, 0.25), (-1.26, 0.275), (-1.52, 0.275), (-1.60, 0.24), (-1.86, 0.20)], 32,
            ["alloy", "alloy", "steel", "steel", "titan", "titan"], flip=True)
    for x, r in ((-0.96, 0.25), (-1.10, 0.25), (-1.26, 0.273), (-1.52, 0.273)):
        flange(bm, x, r, 0.012, 0.02, 32, "steel")
    radial(bm, 8, lambda j: pipe(bm, [(-1.24, 0.30, 0.0), (-1.30, 0.31, 0.0), (-1.36, 0.285, 0.0)], 0.011, 5, "pipe"))
    hoop(bm, -1.30, 0.318, 0.011, 32, 5, "pipe")
    # power electronics on the underside, where the turbofan keeps its gearbox: two finned boxes and a cold plate's pipes
    sector_block(bm, -1.36, -0.92, 0.45, 0.474, math.radians(232.0), math.radians(266.0), 4, "gear")
    sector_block(bm, -1.36, -0.92, 0.45, 0.474, math.radians(274.0), math.radians(308.0), 4, "gear")
    for a in range(236, 264, 4):
        sector_block(bm, -1.34, -0.94, 0.436, 0.452, math.radians(a), math.radians(a + 1.4), 1, "alloy")
    for a in range(278, 306, 4):
        sector_block(bm, -1.34, -0.94, 0.436, 0.452, math.radians(a), math.radians(a + 1.4), 1, "alloy")
    for a in (228.0, 312.0):
        pipe(bm, [cyl(-0.94, 0.462, math.radians(a)), cyl(-0.60, 0.463, math.radians(a)), cyl(-0.50, 0.462, math.radians(a))], 0.010, 5, "frost")
    # two struts across the duct carry the services, and the lifting lugs as on the others
    for a, half in ((90.0, 0.040), (270.0, 0.030)):
        n0 = len(bm.verts)
        prism(bm, [(-0.90, 0.0), (-1.02, half), (-1.46, half), (-1.46, -half), (-1.02, -half)], "y", 0.27, 0.452, "alloy")
        move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))
    for a in (0.0, 180.0):
        sector_block(bm, -0.16, -0.07, 0.45, 0.474, math.radians(a - 5), math.radians(a + 5), 1, "steel")


def plane_cut(bm, point, normal, mat):
    """
    Cuts a closed solid by a flat plane, throws away what lies on the side the normal points to, and
    closes the cut with one flat face of `mat`. A boolean with half of space: exact, and it cannot
    turn the solid inside out.
    """
    geom = list(bm.verts) + list(bm.edges) + list(bm.faces)
    cut = bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6, plane_co=Vector(point), plane_no=Vector(normal).normalized(), clear_outer=True, clear_inner=False)
    edges = [e for e in cut["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
    if edges:
        made = bmesh.ops.edgeloop_fill(bm, edges=edges, mat_nr=SLOTS.index(mat))
        for f in made["faces"]:
            f.normal_update()
            if f.normal.dot(Vector(normal)) < 0.0:
                f.normal_flip()


def carve(bm, cutters, operation="DIFFERENCE"):
    """
    The solid `bm` less every solid in `cutters` (bmeshes), or joined with them (operation "UNION"):
    Blender's exact boolean, run through throwaway objects. Faces keep their material numbers, the cut faces taking the cutter's. Returns a
    new bmesh, checked: a boolean that comes back empty, open or inside out raises, not passes.
    """
    scene = bpy.context.scene
    made = []

    def as_object(b, name):
        me = bpy.data.meshes.new(name)
        b.to_mesh(me)
        for key in SLOTS:
            me.materials.append(material(key))          # the same slots on both, so material numbers mean the same
        ob = bpy.data.objects.new(name, me)
        scene.collection.objects.link(ob)
        made.append(ob)
        return ob
    try:
        base = as_object(bm, "carve base")
        for k, c in enumerate(cutters):
            mod = base.modifiers.new(f"cut {k}", "BOOLEAN")
            mod.operation, mod.solver, mod.object = operation, "EXACT", as_object(c, f"carve cutter {k}")
        bpy.context.view_layer.update()
        me = bpy.data.meshes.new_from_object(base.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        out = bmesh.new()
        out.from_mesh(me)
        bpy.data.meshes.remove(me)
    finally:
        for ob in made:                                  # never left in the owner's scene, whatever happened
            data = ob.data
            bpy.data.objects.remove(ob, do_unlink=True)
            bpy.data.meshes.remove(data)
    # A cutter's face lying in the same plane as one of the solid's can leave a sliver: a seam a hair
    # open, a hole three edges round. Welded and filled here; what is still open after that is an error.
    bmesh.ops.remove_doubles(out, verts=out.verts, dist=2e-5)
    loose = [e for e in out.edges if len(e.link_faces) == 1]
    if 0 < len(loose) <= 12:
        bmesh.ops.holes_fill(out, edges=loose, sides=12)
    counts = {}
    for e in out.edges:
        counts[len(e.link_faces)] = counts.get(len(e.link_faces), 0) + 1
    if not out.faces or any(k < 2 for k in counts):
        raise RuntimeError(f"a boolean came back empty or open: {len(out.faces)} faces, edges by the faces they join {counts}")
    bmesh.ops.recalc_face_normals(out, faces=out.faces)   # a closed solid: this is safe here
    if out.calc_volume(signed=True) < 0.0:
        bmesh.ops.reverse_faces(out, faces=out.faces)
    return out


def solid(rings, mat):
    """A closed solid through rings of points, one ring to the next, capped at both ends. Every ring the same count, the same way round."""
    b = bmesh.new()
    m = SLOTS.index(mat)
    rs = [[b.verts.new(q) for q in ring] for ring in rings]
    n = len(rs[0])
    for a, c in zip(rs, rs[1:]):
        for k in range(n):
            b.faces.new((a[k], a[(k + 1) % n], c[(k + 1) % n], c[k])).material_index = m
    b.faces.new(rs[0]).material_index = m
    b.faces.new(rs[-1]).material_index = m
    bmesh.ops.recalc_face_normals(b, faces=b.faces)
    if b.calc_volume(signed=True) < 0.0:
        bmesh.ops.reverse_faces(b, faces=b.faces)
    return b


def block_solid(x0, x1, y0, y1, z0, z1, mat):
    return solid([[(x, y0, z0), (x, y1, z0), (x, y1, z1), (x, y0, z1)] for x in (x0, x1)], mat)


def facet(bm):
    """
    A carved solid made ready to be a mesh: the splinters a boolean leaves inside a flat face are
    dissolved, and every face is then cut into triangles here, properly, a cut face being many-sided
    and often hollow-cornered. Left to the exporter and to the checks' own fans, a face like the one
    round the throat is drawn across its own opening.
    """
    bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(0.05), verts=list(bm.verts), edges=list(bm.edges), delimit={"MATERIAL"})
    bmesh.ops.triangulate(bm, faces=list(bm.faces), quad_method="BEAUTY", ngon_method="BEAUTY")
    if any(len(e.link_faces) != 2 for e in bm.edges):
        raise RuntimeError("a carved solid came open when it was cut into triangles")


def harden(bm, planes):
    """
    Marks, for new_object, every edge of a carved solid that borders a flat cut and is not flat itself.
    A plane that only grazes a round bar meets it at a couple of degrees: by angle alone that edge
    would be shaded smooth, and the facet would melt into the bar.
    """
    bm.normal_update()
    layer = bm.edges.layers.int.get("hard") or bm.edges.layers.int.new("hard")

    def flat(f):
        return any(abs(f.normal.dot(n)) > 0.99999 and all(abs((v.co - pt).dot(n)) < 2e-4 for v in f.verts) for pt, n in planes)
    is_flat = {f: flat(f) for f in bm.faces}
    for e in bm.edges:
        e[layer] = int(any(is_flat[f] for f in e.link_faces) and e.calc_face_angle(0.0) > math.radians(0.5))


def hy_cuts():
    """
    The planes the nozzle is made of, each (a point on it, its outward normal), by name. The body and
    both flaps are cut by the same ones: that is what makes the shut nozzle one shape.
      slope +1/-1    top and bottom: HY_ROOF high at the casing's end, HY_EDGE off the centre plane at HY_END
      run +1/-1      where a flap's skin lies running: the slope turned HY_OPEN degrees out about the hinge. The side walls' tops.
      side +1/-1     the side panels: HY_SIDE0 off the centre plane at the casing's end, HY_SIDE at the hinge line
      chine (sy, sz) a corner panel each, through three points: where it meets the side panel at the casing's
                     end and at the hinge line, and the collar's rim at the roof's height at the casing's end
      rake +1/-1     the side walls' ends: steeper than the slopes, so each wall ends in a blunt arrowhead short of the teeth
    """
    cuts = {}
    for sz in (1.0, -1.0):
        cuts["slope", sz] = (Vector((HY_END, 0.0, sz * HY_EDGE)), Vector((-(HY_ROOF - HY_EDGE), 0.0, sz * (HY_SLOPE_X - HY_END))).normalized())
        fall = math.atan2(HY_ROOF - HY_EDGE, HY_SLOPE_X - HY_END) - math.radians(HY_OPEN)
        cuts["run", sz] = (Vector((HY_HINGE_X, 0.0, sz * HY_TOP)), Vector((-math.sin(fall), 0.0, sz * math.cos(fall))))
        cuts["rake", sz] = (Vector((HY_END + 0.15, 0.0, 0.0)), Vector((-math.sin(math.radians(58.0)), 0.0, sz * math.cos(math.radians(58.0)))))
    for sy in (1.0, -1.0):
        cuts["side", sy] = (Vector((HY_HINGE_X, sy * HY_SIDE, 0.0)), Vector((-(HY_SIDE0 - HY_SIDE), sy * (HY_SLOPE_X - HY_HINGE_X), 0.0)).normalized())
        for sz in (1.0, -1.0):
            a = Vector((HY_SLOPE_X, sy * HY_SIDE0, sz * HY_SIDE_TALL0))
            b = Vector((HY_SLOPE_X, sy * math.sqrt(HY_COLLAR ** 2 - HY_ROOF ** 2), sz * HY_ROOF))
            c = Vector((HY_HINGE_X, sy * HY_SIDE, sz * HY_SIDE_TALL))
            n = (b - a).cross(c - a).normalized()
            cuts["chine", sy, sz] = (a, n if n.dot(Vector((0.0, sy, sz))) > 0.0 else -n)
    return cuts


HY_CUTTER = "Hybrid cutter"                # the owner's own cutters start with this name, in the collection HAND_MADE
HY_ROWS = ((0.0, -57.0, 0.0), (0.0, -59.2, 0.0), (0.0, -61.4, 0.0), (GAME_AHEAD, -57.0, 0.0))   # where build() stands the hybrid engines


def hy_owner_cutters():
    """
    The owner's cutters for the nozzle body (2026-11-25: "I will make some faces that you should use as
    boolean cuts, they will be large boxy shapes that look obviously wrong, those are the cutters").
    Every mesh in HAND_MADE whose name starts with HY_CUTTER, as closed solids in the engine's frame:
    each is taken to have been drawn on the hybrid engine it stands nearest. Used as drawn, not
    mirrored. A cutter that is not a closed solid is an error, said by name.
    """
    # A cutter that has gone from the scene but is still on disk (hand_masters/, master_to_disk) is put back,
    # hidden. They went once already, between two builds, after the owner had approved the nozzle they cut
    # (2026-11-25: an undo, or cleared away as clutter): the next build made the nozzle without them and nothing
    # said so. To stop a cutter being used, rename it; deleting it does not.
    import os
    if bpy.data.filepath and os.path.isdir(masters_dir()):
        for f in sorted(os.listdir(masters_dir())):
            name = f[:-5]
            if f.endswith(".json") and name.startswith(HY_CUTTER) and bpy.data.objects.get(name) is None:
                back = master_from_disk(name)
                if back is not None:
                    back.display_type, back.hide_render = "WIRE", True
                    back.hide_set(True)
    hand = bpy.data.collections.get(HAND_MADE)
    out = []
    for ob in sorted(hand.objects if hand else [], key=lambda o: o.name):
        if ob.type != "MESH" or not ob.name.startswith(HY_CUTTER):
            continue
        # (matrix_basis, not matrix_world: a cutter just put back from disk has no world matrix until the scene
        # is next evaluated, and read as standing at the origin it cut nothing, with no error.)
        place = ob.matrix_basis.copy()
        at = place.translation
        row = min(HY_ROWS, key=lambda r: (Vector(r) - at).length)
        b = bmesh.new()
        b.from_mesh(ob.data)
        b.transform(Matrix.Translation(-Vector(row)) @ place)
        bmesh.ops.remove_doubles(b, verts=b.verts, dist=1e-6)
        if not b.faces or any(len(e.link_faces) != 2 for e in b.edges):
            raise RuntimeError(f"'{ob.name}' is not a closed solid: a cutter has to be one")
        for f in b.faces:
            f.material_index = SLOTS.index("ram")
        bmesh.ops.recalc_face_normals(b, faces=b.faces)
        if b.calc_volume(signed=True) < 0.0:
            bmesh.ops.reverse_faces(b, faces=b.faces)
        out.append(b)
    return out


def hy_body():
    """The nozzle's fixed part, one solid, in the engine's frame: see the notes over HY_FRONT."""
    f, hx, xs = HY_FRONT, HY_HINGE_X, HY_SLOPE_X
    w, h = HY_SLOT
    cuts = hy_cuts()
    shape = [c for key, c in cuts.items() if key[0] in ("slope", "side", "chine")]      # what the gas path has to stay inside, ahead of the hinge line
    # the eight-sided body: a block, cut flat on its sides and corners
    b = block_solid(HY_END - 0.02, xs, -0.7, 0.7, -0.7, 0.7, "ram")
    for key, (pt, n) in cuts.items():
        if key[0] in ("side", "chine"):
            plane_cut(b, pt, n, "ram")
    # Top and bottom are not one plane each but two, meeting at the hinge line: the slope ahead of it,
    # the running flap's skin behind (the side walls' tops). Hollow-cornered seen from outside, so not
    # a plane cut: one cutter each, everything above both.
    tops = []
    for sz in (1.0, -1.0):
        (p0, n0), (p1, n1) = cuts["slope", sz], cuts["run", sz]
        ahead, behind = xs + 0.05, HY_END - 0.10
        za = p0.z - n0.x * (ahead - p0.x) / n0.z
        zb = p1.z - n1.x * (behind - p1.x) / n1.z
        tops.append(solid([[(ahead, y, za), (hx, y, sz * HY_TOP), (behind, y, zb), (behind, y, sz * 1.0), (ahead, y, sz * 1.0)] for y in (-1.0, 1.0)], "ram"))
    b = carve(b, tops)
    # the round collar it stands on, from the turbine's face to a hair behind the casing's end: its end is the bulkhead
    collar = solid([[(x, HY_COLLAR * math.cos(TAU * k / 64), HY_COLLAR * math.sin(TAU * k / 64)) for k in range(64)] for x in (f, xs - 0.004)], "ram2")
    b = carve(b, [collar], "UNION")
    # The gas path: round at the turbine, the slot at the throat. One solid, cut out. Each section is
    # drawn as wanted and then shrunk about the axis, if it has to be, until it clears the collar's
    # skin and every panel by `wall`: the first try's path was fatter than the carved body half way
    # along, and cutting it out left nothing.
    wall = 0.022

    def path(x):
        t = min(max((f + 0.02 - x) / (f + 0.02 - hx), 0.0), 1.0)
        t = t * t * (3.0 - 2.0 * t)
        pts = section(0.452 + (w - 0.452) * t, 0.452 + (h - 0.452) * t, 2.0 + 7.0 * t ** 3, 48)
        k = 1.0
        if x > hx + 1e-6:                                # the throat itself is as specified
            for y, z in pts:
                k = min(k, (HY_COLLAR - wall) / max(math.hypot(y, z), 1e-9))
                for pt, n in shape:
                    out = y * n.y + z * n.z
                    if out > 1e-9:
                        k = min(k, (-wall - n.x * (x - pt.x) + pt.y * n.y + pt.z * n.z) / out)
        return [(x, y * k, z * k) for y, z in pts]
    # the throat's corners and the side walls' inner edges against the corner panels: checked, not hoped
    for sy in (1.0, -1.0):
        pt, n = cuts["chine", sy, 1.0]
        edge = (pt.dot(n) - n.x * hx - n.y * sy * (w + 0.002)) / n.z          # the corner panel's height over a side wall's inner face, at the hinge line
        if edge < h + 0.015:
            raise RuntimeError(f"a corner panel stands {1000 * edge:.0f} mm high over the side wall's inner face at the hinge line: under the throat's roof ({1000 * h:.0f} mm)")
    stations = [f + 0.02] + [f + (hx - f) * k / 9.0 for k in range(1, 10)] + [hx - 0.03]
    duct = solid([path(x) for x in stations], "dark")
    # Behind the hinge line everything between the side walls is the flaps': cut away, top to bottom.
    # (Its faces stand a hair off the throat's own planes: two faces in one plane are what a boolean handles worst.)
    gap = block_solid(HY_END - 0.10, hx - 0.0015, -w - 0.002, w + 0.002, -1.0, 1.0, "ram")
    b = carve(b, [duct, gap])
    for sz in (1.0, -1.0):
        plane_cut(b, *cuts["rake", sz], "ram")
    owners = hy_owner_cutters()
    if owners:
        b = carve(b, owners)
    walls = [(Vector((0.0, sy * (w + 0.002), 0.0)), Vector((0.0, 1.0, 0.0))) for sy in (1.0, -1.0)]
    walls += [(Vector((hx - 0.0015, 0.0, 0.0)), Vector((1.0, 0.0, 0.0))), (Vector((xs - 0.004, 0.0, 0.0)), Vector((1.0, 0.0, 0.0)))]
    facet(b)
    harden(b, list(cuts.values()) + walls)
    return b


def hy_exhaust(bm, opened=0.0):
    """
    The fixed half of the flat nozzle: the carved body (hy_body), and up it the turbine's face and a
    short tail cone. The flaps are separate objects: they move.
    """
    body = hy_body()
    me = bpy.data.meshes.new("hy body")
    body.to_mesh(me)
    body.free()
    bm.from_mesh(me)
    bpy.data.meshes.remove(me)
    f = HY_FRONT
    revolve(bm, [(f, 0.20), (f, 0.452)], 32, "dark")
    radial(bm, 22, lambda j: quad(bm, [(f - 0.005, 0.205, -0.012), (f - 0.04, 0.205, 0.012), (f - 0.04, 0.44, 0.030), (f - 0.005, 0.44, -0.030)], "blade", both=True))
    revolve(bm, [(f - 0.30, 0.0), (f - 0.20, 0.10), (f, 0.20)], 24, "dark")


def hy_flap(bm, up=1.0):
    """
    One flap, about its own origin: the middle of its hinge line, on the outside skin. Drawn where it
    lies shut, in the engine's frame, as the upper one, then moved to its origin and mirrored for the
    lower. A block cut by the body's own slope and chines outside, by the gas side inside (from the
    throat's roof to HY_EDGE / 2 off the centre plane at the points), and raked back under the hinge
    so its inner corner clears the body as it swings in. Then the teeth: HY_TEETH + 1 wedge cutters,
    each leaning forward as it goes outward, so the notch is deeper on the skin than on the gas side
    and a tooth's flanks show as facets.
    """
    hx, xt = HY_HINGE_X, HY_END
    w = HY_SLOT[0] - 0.004
    cuts = hy_cuts()
    b = block_solid(xt, hx - 0.006, -w, w, -0.05, 0.60, "ram")
    plane_cut(b, *cuts["slope", 1.0], "ram")
    for sy in (1.0, -1.0):
        plane_cut(b, *cuts["chine", sy, 1.0], "ram")
    inner = Vector((HY_SLOT[1] - HY_EDGE / 2.0, 0.0, -(hx - xt))).normalized()
    plane_cut(b, Vector((xt, 0.0, HY_EDGE / 2.0)), inner, "dark")
    rake = math.radians(12.0)
    plane_cut(b, Vector((hx - 0.006, 0.0, HY_TOP)), Vector((math.cos(rake), 0.0, -math.sin(rake))), "ram")
    pitch = 2.0 * w / HY_TEETH
    m = (pitch / 2.0) / HY_TOOTH                         # a cutter's half width for every metre ahead of... behind its point
    back = xt - 0.05
    cutters = []
    for k in range(HY_TEETH + 1):
        y = -w + k * pitch
        rings = []
        for z in (-0.25, 0.55):
            xa = xt + HY_TOOTH + HY_TOOTH_LEAN * (z - HY_EDGE * 0.75)
            half = m * (xa - back)
            rings.append([(xa, y, z), (back, y - half, z), (back, y + half, z)])
        cutters.append(solid(rings, "ram"))
    b = carve(b, cutters)
    b.normal_update()
    for face in b.faces:
        face.material_index = SLOTS.index("dark" if face.normal.dot(inner) > 0.999 else "ram")
    facet(b)
    layer = b.edges.layers.int.new("hard")               # all flat faces: every edge that is an edge is hard
    for e in b.edges:
        e[layer] = int(e.calc_face_angle(0.0) > math.radians(0.5))
    bmesh.ops.translate(b, vec=(-hx, 0.0, -HY_TOP), verts=b.verts)
    if up < 0.0:
        bmesh.ops.transform(b, matrix=Matrix.Diagonal((1.0, 1.0, -1.0, 1.0)), verts=b.verts)
        bmesh.ops.reverse_faces(b, faces=b.faces)
    me = bpy.data.meshes.new("hy flap")
    b.to_mesh(me)
    b.free()
    bm.from_mesh(me)
    bpy.data.meshes.remove(me)


def hy_flap_lean(opened, up=1.0):
    """How far a flap is turned about its hinge (its own Y) from where it lies shut, radians: outward as it opens."""
    return up * math.radians(HY_OPEN * opened)


def hy_casing(bm, cutaway=False):
    """The 1W1.5H shell in a low-observable aircraft's dark matt grey: lighter grey bands and doors, no bright metal, no colour."""
    block, here, start, sweep = fittings(bm, cutaway, HY_STATIONS, (-0.045, hy_x(-1.36)))
    n0 = len(bm.verts)                      # the fittings stand where they are put; the shell and its doors are shortened
    L = HY_DRAWN
    revolve(bm, [(-L, HY_BAR), (-L + 0.12, CASING_R), (-1.50, CASING_R), (-1.44, CASING_R), (-0.62, CASING_R), (-0.50, CASING_R), (-0.14, CASING_R), (0.0, CASING_R),
                 (0.0, CASING_IN), (-L + 0.12, CASING_IN), (-L, 0.452)], 48, ["ram", "ram", "ram2", "ram", "ram2", "ram", "stripe", "ram2", "dark", "dark"], start, sweep)
    # doors over the power electronics, both sides low down, and their latches; louvres higher up
    for a0, a1, keel in ((228.0, 264.0, 264.0), (276.0, 312.0, 276.0)):
        block(-1.34, -0.94, CASING_R + 0.006, a0, a1, 6, "ram2")
        for x in (-1.00, -1.14, -1.28):
            block(x - 0.035, x + 0.035, CASING_R + 0.011, keel - 2.2, keel + 2.2, 1, "ram")
    for a in (20.0, 160.0):
        for x in (-0.98, -1.10, -1.22):
            block(x - 0.04, x + 0.04, CASING_R + 0.004, a - 8.0, a + 8.0, 2, "dark")
    # the cable entry on top where the craft's power comes in, and a data plate
    block(-0.74, -0.58, CASING_R + 0.014, 84.0, 96.0, 2, "ram2")
    block(-1.02, -0.90, CASING_R + 0.002, 176.0, 184.0, 1, "ram2")
    hy_shorten(bm, n0)


HY_FLAP_MASTER = "Hybrid nozzle flap"     # the owner's hand-edited flap, in the collection HAND_MADE; hy_flap only makes it the first time


def rig_hybrid(coll, name, m):
    """
    The two flaps. Each rides on an empty on its hinge line that swings with the vectoring (keyed, as a
    gimbal's pitch empty is), and is itself turned about that hinge by one number, "open": 0 shut, the
    teeth's points together on the centre line, and 1 running. Over 240 frames: shut at the start, open
    in half a second (1 to 12), vectoring 20 degrees up then down (48 to 144), shut as fast (180 to 192).
    Rigid pieces off one control at both levels of detail: there is nothing here that bends.
    """
    opening = [(1, 0.0), (12, 1.0), (180, 1.0), (192, 0.0), (FRAMES, 0.0)]
    ctl = control(coll, name, m, {"open": opening})
    made = [ctl]
    master = hand_master(HY_FLAP_MASTER, lambda b: hy_flap(b, 1.0), (-7.6, -4.0, 0.3), "")
    for tag, up in (("upper", 1.0), ("lower", -1.0)):
        pitch = bpy.data.objects.new(f"{name}: nozzle flap {tag} pitch", None)
        pitch.empty_display_type, pitch.empty_display_size = "ARROWS", 0.12
        coll.objects.link(pitch)
        pitch.matrix_world = m @ Matrix.Translation((HY_HINGE_X, 0.0, up * HY_TOP))
        keys(pitch, "rotation_euler", 1, [(1, 0.0), (48, 0.0), (72, HY_VECTOR), (120, -HY_VECTOR), (144, 0.0), (FRAMES, 0.0)])
        # One mesh for both flaps, the owner's (2026-11-25: "I Fixed Hybrid engine cutaway: nozzle flap upper,
        # can you make that the standard mesh for the 2 pedals on each one?"). The lower flap is the same
        # mesh turned half round about the engine's axis, so its own Y is the upper one's backwards and
        # the same turn about it opens it downward. At both levels of detail: it is 94 triangles.
        seat = Matrix.Identity(4) if up > 0.0 else Matrix.Rotation(math.pi, 4, "X")
        flap = hinged(coll, f"{name}: nozzle flap {tag}", master.data, pitch, seat, ctl, "open", lambda o: hy_flap_lean(o, 1.0))
        made += [pitch, flap]
    return made


# kind: (core, exhaust, casing, casing length, hard point stations, back end of the whole engine, scale, width class)
# Lengths are in the engine's own numbers; an engine drawn at half size has scale 2.
ENGINES = {"turbojet": (lambda b: engine_core(b), lambda b, o: nozzle(b, o, "fixed"), lambda b, c: engine_casing(b, c), CASING_LEN, MOUNT_STATIONS, NOZZLE_END, 1.0, "1W"),
           "turbofan": (fan_core, fan_exhaust, fan_casing, FAN_LEN, (-0.5, -1.5), FAN_PLUG_END, 1.0, "1W"),
           "combined": (cc_core, cc_exhaust, cc_casing, CASING_LEN, MOUNT_STATIONS, CC_BELL_END, 1.0, "1W"),
           "combined_small": (cc_as("combined_small", cc_core), cc_as("combined_small", cc_exhaust), cc_as("combined_small", cc_casing), CASING_LEN, MOUNT_STATIONS,
                              cc_end("combined_small"), 0.5, "0.5W"),
           "combined_large": (cc_as("combined_large", cc_core), cc_as("combined_large", cc_exhaust), cc_as("combined_large", cc_casing), CASING_LEN, MOUNT_STATIONS,
                              cc_end("combined_large"), 2.0, "2W"),
           "hybrid": (hy_core, hy_exhaust, hy_casing, HY_LEN, HY_STATIONS, HY_END, 1.0, "1W"),
           # Owner, 2026-11-25, once the nozzle was right: "make sure to make different scale ones". The same
           # engine at half and at twice the size, as the dual mode has: nothing redrawn, only the scale.
           "hybrid_small": (hy_core, hy_exhaust, hy_casing, HY_LEN, HY_STATIONS, HY_END, 0.5, "0.5W"),
           "hybrid_large": (hy_core, hy_exhaust, hy_casing, HY_LEN, HY_STATIONS, HY_END, 2.0, "2W"),
           # Owner, 2026-11-25: "are the sizes correct for common KSA parts? they look a bit small, and the largest
           # doesn't look like it fits the largest tank size". The sizes were true (0.5, 1 and 2 m are KSA's HalfW,
           # 1W and 2W), but KSA's largest tanks are 3W, 3 m across, and nothing here fitted them. So each family
           # has a 3 m engine: its 2 m one (the hybrid: its only one) at a larger scale, nothing redrawn.
           "hybrid_huge": (hy_core, hy_exhaust, hy_casing, HY_LEN, HY_STATIONS, HY_END, 3.0, "3W"),
           "combined_huge": (cc_as("combined_huge", cc_core), cc_as("combined_huge", cc_exhaust), cc_as("combined_huge", cc_casing), CASING_LEN, MOUNT_STATIONS,
                             cc_end("combined_huge"), 3.0, "3W")}


FRAMES, FPS = 240, 24


def keys(target, path, index, frames):
    """Keyframes on one number: frames is [(frame, value)]. A shape key's value, or one axis of a rotation in degrees."""
    for f, v in frames:
        if index is None:
            setattr(target, path, v)
            target.keyframe_insert(path, frame=f)
        else:
            getattr(target, path)[index] = math.radians(v)
            target.keyframe_insert(path, index=index, frame=f)


def swivel(coll, name, world):
    """
    A two-axis gimbal as two empties, one inside the other: the outer turns in yaw (about Z), the
    inner in pitch (about Y). Each is keyed on its one angle, so nothing tumbles between keys.
    Returns (yaw, pitch); what swivels is parented to pitch.
    """
    made = []
    for tag, parent in (("yaw", None), ("pitch", None)):
        e = bpy.data.objects.new(f"{name} {tag}", None)
        e.empty_display_type, e.empty_display_size = "ARROWS", 0.12
        coll.objects.link(e)
        made.append(e)
    yaw, pitch = made
    yaw.matrix_world = world
    pitch.parent = yaw
    return yaw, pitch


def gimbal_keys(yaw, pitch, limit, start):
    """Pitch up, down and back, then yaw left, right and back, starting at frame `start` and taking 108 frames."""
    sweep = [(start, 0.0), (start + 12, limit), (start + 36, -limit), (start + 48, 0.0)]
    keys(pitch, "rotation_euler", 1, sweep + [(start + 108, 0.0)])
    keys(yaw, "rotation_euler", 2, [(start, 0.0)] + [(f + 60, v) for f, v in sweep])


def keyed_mesh(coll, name, build, key_name, parent=None, world=None, middle=False):
    """A mesh with one shape key: build(0) is its rest shape, build(1) the key's. Both must come out with the same points in the same order."""
    bm = bmesh.new()
    build(bm, 0.0)
    ob = new_object(name, bm, coll, world)
    if parent is not None:
        ob.parent = parent
    other = bmesh.new()
    build(other, 1.0)
    other.verts.ensure_lookup_table()
    if len(other.verts) != len(ob.data.vertices):
        raise RuntimeError(f"{name}: the two shapes do not have the same points")
    ob.shape_key_add(name="Basis")
    key = ob.shape_key_add(name=key_name)
    for i, v in enumerate(other.verts):
        key.data[i].co = v.co
    if middle:
        # A shape key moves every point in a straight line from one pose to the other, at an even
        # pace. A mechanism does not: with only the two end poses a link came out 7 mm short half
        # way through the nozzle's travel. So the half-way pose is built too, and a second key
        # carries how far it lies off the straight line. Driven by 4 x (1 - x), it is full at the
        # half-way point and nothing at either end: the three poses are met exactly.
        half = bmesh.new()
        build(half, 0.5)
        bend = ob.shape_key_add(name=key_name + " half way")
        for i, v in enumerate(half.verts):
            bend.data[i].co = ob.data.vertices[i].co + (v.co - (ob.data.vertices[i].co + other.verts[i].co) / 2.0)
        half.free()
        dr = bend.driver_add("value").driver
        dr.type = "SCRIPTED"
        var = dr.variables.new()
        var.name, var.type = "x", "SINGLE_PROP"
        var.targets[0].id_type, var.targets[0].id = "KEY", ob.data.shape_keys
        var.targets[0].data_path = f'key_blocks["{key_name}"].value'
        dr.expression = "4 * x * (1 - x)"
    other.free()
    return ob, key


def strut_barrel(bm, length):
    """A vectoring strut's barrel, along +Y from its foot pin: tail eye, end cap, barrel, gland, and two ports on one side."""
    def y(points, r, sides, mat):
        pipe(bm, [(0.0, a, 0.0) for a in points], r, sides, mat)
    box(bm, -0.007, 0.007, -0.010, 0.016, -0.009, 0.009, "steel")
    y((0.014, 0.024), 0.011, 10, "alloy")
    y((0.020, length - 0.010), 0.0095, 10, "steel")
    y((length - 0.014, length), 0.011, 10, "alloy")
    for at in (0.036, length - 0.026):
        box(bm, 0.007, 0.012, at - 0.006, at + 0.006, -0.005, 0.005, "alloy")


GAME_ROD_TAIL = 0.040          # where a vectoring strut's rod starts at the game level, from its foot pin


def strut_rod(bm, length):
    """A vectoring strut's rod, along +Y from the foot pin to the head pin: it slides in the barrel, so only its far end shows."""
    # In the game the rod cannot stretch: it is a rigid piece that rides on the head pin and slides in
    # the barrel (JetParts.cs). The small engine's strut runs from 0.148 to 0.302 long about 0.224, so a
    # rod drawn from the foot pin would stand 77 mm out behind it at its shortest. Drawn from
    # GAME_ROD_TAIL it stands out 37 mm there and still reaches the gland at its longest.
    pipe(bm, [(0.0, GAME_ROD_TAIL if game() else 0.0, 0.0), (0.0, length - 0.012, 0.0)], 0.0048, 8, "lip", keep=True)
    box(bm, -0.006, 0.006, length - 0.016, length + 0.008, -0.008, 0.008, "steel")


def masters_dir():
    import os
    return os.path.join(os.path.dirname(bpy.data.filepath), "hand_masters")


def master_to_disk(ob):
    """
    A hand-made master's mesh written beside the .blend, hand_masters/<name>.json, on every build.
    A master lives only in the owner's open Blender, and one Ctrl-Z there can take it out again: on
    2026-11-25 the owner's hand-fixed flap had just been made the hybrid's master when an undo
    removed the object, and the next build, finding no master, quietly made a generated one in its
    place. With the copy on disk a missing master is put back as the owner left it.
    """
    import os
    me = ob.data
    data = {"location": list(ob.location), "verts": [list(v.co) for v in me.vertices], "faces": [list(f.vertices) for f in me.polygons],
            "material_index": [f.material_index for f in me.polygons], "smooth": [f.use_smooth for f in me.polygons],
            "materials": [m.name if m else None for m in me.materials],
            "sharp": [list(e.vertices) for e in me.edges if e.use_edge_sharp]}
    os.makedirs(masters_dir(), exist_ok=True)
    path = os.path.join(masters_dir(), ob.name + ".json")
    text = json.dumps(data)
    if not os.path.exists(path) or open(path, encoding="utf-8").read() != text:
        with open(path, "w", encoding="utf-8") as f:
            f.write(text)


def master_from_disk(name):
    """The master of that name as it was last written to disk (master_to_disk), back in HAND_MADE; None if there is no copy."""
    import os
    path = os.path.join(masters_dir(), name + ".json")
    if not bpy.data.filepath or not os.path.exists(path):
        return None
    data = json.load(open(path, encoding="utf-8"))
    me = bpy.data.meshes.new(name)
    me.from_pydata(data["verts"], [], data["faces"])
    for key in data["materials"]:
        me.materials.append(bpy.data.materials.get(key) if key else None)
    me.polygons.foreach_set("material_index", data["material_index"])
    me.polygons.foreach_set("use_smooth", data["smooth"])
    sharp = {tuple(sorted(e)) for e in data["sharp"]}
    for e in me.edges:
        e.use_edge_sharp = tuple(sorted(e.vertices)) in sharp
    me.update()
    hand = bpy.data.collections.get(HAND_MADE)
    if hand is None:
        hand = bpy.data.collections.new(HAND_MADE)
        bpy.context.scene.collection.children.link(hand)
    ob = bpy.data.objects.new(name, me)
    hand.objects.link(ob)
    ob.location = data["location"]
    print(f"jet engine: the hand-made master '{name}' was missing and has been put back from {path}")
    return ob


def hand_master(name, build, at, note):
    """
    A hand-edited part: one object in the collection HAND_MADE, which build() never clears. Made from
    `build` the first time only. After that it is the owner's, and every copy on the engines shares its mesh.
    """
    ob = bpy.data.objects.get(name) or master_from_disk(name)
    if ob is not None:
        return ob
    hand = bpy.data.collections.get(HAND_MADE)
    if hand is None:
        hand = bpy.data.collections.new(HAND_MADE)
        bpy.context.scene.collection.children.link(hand)
    bm = bmesh.new()
    build(bm)
    ob = new_object(name, bm, hand, Matrix.Translation(at))
    ob.data.name = name
    if note:
        label(hand, name, Vector(at) + Vector((-0.7, 0.35, -at[2])), note)
    return ob


def flap_mesh(master):
    """
    The mesh a flap's copies use. At the bake level it is the hand-edited master's own. At the game
    level it is a cut-down copy made from that master each build, so the owner's shape carries over:
    the master is a set of separate pieces (plate, knuckle, ribs, clevis, pin, lip), and the game
    flap keeps the plate and whatever else is nearly as wide as the plate and has some length to it.
    The master itself is never changed.
    """
    if not game():
        return master.data
    name = master.name + " game"
    old = bpy.data.meshes.get(name)
    if old is not None:
        if old.users:
            return old
        bpy.data.meshes.remove(old)
    bm = bmesh.new()
    bm.from_mesh(master.data)
    left, islands = set(bm.verts), []
    while left:
        seed = left.pop()
        group, stack = {seed}, [seed]
        while stack:
            v = stack.pop()
            for e in v.link_edges:
                o = e.other_vert(v)
                if o not in group:
                    group.add(o)
                    stack.append(o)
        left -= group
        islands.append(group)

    def spans(group):
        return [max(v.co[i] for v in group) - min(v.co[i] for v in group) for i in range(3)]
    plate = max(islands, key=lambda g: spans(g)[0] * spans(g)[1])
    width = spans(plate)[1]
    for g in islands:
        sx, sy, sz = spans(g)
        if g is not plate and not (sy >= 0.6 * width and sx >= 0.02):
            bmesh.ops.delete(bm, geom=list(g), context="VERTS")
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    for mat in master.data.materials:
        mesh.materials.append(mat)
    return mesh


def control(coll, name, world, tracks):
    """
    An empty carrying the numbers a game engine's moving pieces follow, one custom property each,
    keyed over the timeline: tracks is {property: [(frame, value)]}. At the game level there are no
    shape keys to read, so the pieces' drivers read this. It stands for what the game's own code
    will feed the part: how far the nozzle is open, and so on.
    """
    e = bpy.data.objects.new(f"{name}: controls", None)
    e.empty_display_type, e.empty_display_size = "CUBE", 0.05
    e.matrix_world = world
    coll.objects.link(e)
    for prop, frames in tracks.items():
        e[prop] = 0.0
        for f, v in frames:
            e[prop] = float(v)
            e.keyframe_insert(f'["{prop}"]', frame=f)
    return e


def drive(ob, key_owner, key_name, f, axis=1, path="rotation_euler"):
    """
    Drives one number of `ob` (a turn about its own Y by default, radians) as f(x), where x is a shape
    key's value on key_owner, or a property of that name on a control empty. f is fitted as a
    quadratic so a plain driver can work it out.
    """
    a, b, c = fit(f)
    d = ob.driver_add(path, axis).driver
    d.type = "SCRIPTED"
    v = d.variables.new()
    v.name, v.type = "x", "SINGLE_PROP"
    if key_owner.type == "EMPTY":
        v.targets[0].id_type, v.targets[0].id = "OBJECT", key_owner
        v.targets[0].data_path = f'["{key_name}"]'
    else:
        v.targets[0].id_type, v.targets[0].id = "KEY", key_owner.data.shape_keys
        v.targets[0].data_path = f'key_blocks["{key_name}"].value'
    d.expression = f"{a:.7f} + {b:.7f} * x + {c:.7f} * x * x"


def petal_master():
    """The outer petal's master (hand_master); kept as its own function because its note says what must stay put."""
    ob = bpy.data.objects.get(PETAL) or master_from_disk(PETAL)
    if ob is not None:
        return ob
    hand = bpy.data.collections.get(HAND_MADE)
    if hand is None:
        hand = bpy.data.collections.new(HAND_MADE)
        bpy.context.scene.collection.children.link(hand)
    bm = bmesh.new()
    nozzle_petal(bm)
    ob = new_object(PETAL, bm, hand, Matrix.Translation((-7.6, 1.2, 0.3)))
    ob.data.name = PETAL
    label(hand, PETAL, Vector((-8.3, 1.55, 0.0)), "Nozzle petal: edit this one (Tab), all 48 on the engines follow.\nOrigin is the hinge pin. Keep the clevis pin and the tip where they are, or the links and the exit move off.")
    return ob


def hinged(coll, name, mesh, parent, local, owner, key_name, f):
    """A rigid piece on a hinge: an object using `mesh`, seated at `local` in its parent's frame, turning about its own Y by f of the control."""
    ob = bpy.data.objects.new(name, mesh)
    coll.objects.link(ob)
    ob.parent = parent
    # Its seat turns it about X to its place round the engine. The driven turn must then be about its
    # own Y, so Y has to be applied before X: with the default order the piece swings about its parent's Y.
    ob.rotation_mode = "ZYX"
    ob.matrix_local = local
    if f is not None:
        drive(ob, owner, key_name, f)
    return ob


def piece_mesh(name, build, hinge=None):
    """A mesh for one rigid piece: built by build(bm), then put in its own frame on `hinge` (station, distance off the axis) if given."""
    bm = bmesh.new()
    build(bm)
    if hinge is not None:
        own_frame(bm, hinge)
    ob = new_object(name, bm, bpy.context.scene.collection)
    mesh = ob.data
    bpy.data.objects.remove(ob, do_unlink=True)
    return mesh


def rig_turbojet(coll, name, m):
    """
    The nozzle's moving half on a swivel, and the six struts that hold it there. Over 240 frames:
    opens for afterburner (1 to 36), vectors 10 degrees up, down, left and right (48 to 156), closes
    again (168 to 204).

    A strut is two objects on the socket's trunnion. The barrel only aims at the lug on the carrier
    ring; the rod aims and stretches to it. So the barrel keeps its length and the rod is seen to
    slide out of it, as a hydraulic cylinder does.
    """
    yaw, pitch = swivel(coll, f"{name}: nozzle", m @ Matrix.Translation((NOZZLE_PIVOT, 0.0, 0.0)))

    centre = Matrix.Translation((-NOZZLE_PIVOT, 0.0, 0.0))
    opening = [(1, 0.0), (36, 1.0), (168, 1.0), (204, 0.0), (FRAMES, 0.0)]
    gimbal_keys(yaw, pitch, NOZZLE_GIMBAL, 48)
    half = TAU / NOZZLE_FLAPS / 2
    if game():
        # Rigid pieces only, each moved by a driver off one control: what the game's code will do.
        petals = control(coll, name, m, {"open": opening})
        made = [yaw, pitch, petals]

        def about_pivot(piece):
            bm = bmesh.new()
            nozzle(bm, 0.0, "moving", piece)
            move(bm, 0, centre)
            ob = new_object(f"{name}: nozzle {piece}", bm, coll)
            ob.parent = pitch
            made.append(ob)
            return ob
        about_pivot("carrier")
        ring = about_pivot("ring")
        drive(ring, petals, "open", lambda o: nozzle_ring_x(o) - nozzle_ring_x(0.0), axis=0, path="location")
        ring_pin = (nozzle_ring_x(0.0), NOZZLE_RING[0])
        link_mesh = piece_mesh(f"{name}: nozzle link", lambda b: nozzle(b, 0.0, "moving", "link"), ring_pin)
        out_mesh = piece_mesh(f"{name}: nozzle seal outer", lambda b: nozzle(b, 0.0, "moving", "seal_out"), NOZZLE_HINGE)
        in_mesh = piece_mesh(f"{name}: nozzle seal throat", lambda b: nozzle(b, 0.0, "moving", "seal_in"), NOZZLE_THROAT_HINGE)
        div_mesh = piece_mesh(f"{name}: nozzle seal exit", lambda b: nozzle(b, 0.0, "moving", "seal_div"), throat_point(0.0))
        xt0, rt0 = throat_point(0.0)
        for k in range(NOZZLE_FLAPS):
            a = TAU * k / NOZZLE_FLAPS
            made.append(hinged(coll, f"{name}: nozzle link {k + 1:02d}", link_mesh, ring, centre @ seat(a, ring_pin), petals, "open",
                               lambda o: nozzle_link_angle(o) - nozzle_link_angle(0.0)))
            made.append(hinged(coll, f"{name}: nozzle seal outer {k + 1:02d}", out_mesh, pitch, centre @ seat(a + half, NOZZLE_HINGE), petals, "open",
                               lambda o: petal_angle(o) - petal_angle(0.0)))
            inner_seal = hinged(coll, f"{name}: nozzle seal throat {k + 1:02d}", in_mesh, pitch, centre @ seat(a + half, NOZZLE_THROAT_HINGE), petals, "open",
                                lambda o: throat_flap_angle(0.0) - throat_flap_angle(o))
            made.append(inner_seal)
            made.append(hinged(coll, f"{name}: nozzle seal exit {k + 1:02d}", div_mesh, inner_seal,
                               Matrix.Translation((xt0 - NOZZLE_THROAT_HINGE[0], 0.0, rt0 - NOZZLE_THROAT_HINGE[1])), petals, "open",
                               lambda o: (exit_flap_angle(o) - exit_flap_angle(0.0)) - (throat_flap_angle(0.0) - throat_flap_angle(o))))
    else:
        def build(bm, opened):
            nozzle(bm, opened, "moving")
            move(bm, 0, centre)
        petals, key = keyed_mesh(coll, f"{name}: nozzle petals", build, "open", pitch, middle=True)
        keys(key, "value", None, opening)
        made = [yaw, pitch, petals]
    # The sixteen petals: copies of the one hand-edited mesh, each on its own hinge. A petal turns
    # with the nozzle's "open" shape key, so playing the timeline or dragging that key moves all of it.
    master = petal_master()
    # a petal's angle against the "open" key, exactly: its tip rides the exit, whose radius grows evenly with the key
    sine0 = (exit_radius(0.0) + 0.02 - NOZZLE_HINGE[1]) / petal_length()
    sine1 = (exit_radius(1.0) + 0.02 - NOZZLE_HINGE[1]) / petal_length()
    for k in range(NOZZLE_FLAPS):
        ob = bpy.data.objects.new(f"{name}: nozzle petal {k + 1:02d}", flap_mesh(master))
        coll.objects.link(ob)
        ob.parent = pitch
        ob.matrix_parent_inverse = Matrix.Identity(4)
        hinge = bpy.data.objects.new(f"{name}: nozzle petal {k + 1:02d} hinge", None)
        hinge.empty_display_type, hinge.empty_display_size = "PLAIN_AXES", 0.02
        coll.objects.link(hinge)
        hinge.parent = pitch
        hinge.matrix_local = Matrix.Translation((-NOZZLE_PIVOT, 0.0, 0.0)) @ petal_seat(TAU * k / NOZZLE_FLAPS)
        ob.parent = hinge
        if game():
            drive(ob, petals, "open", lambda o: petal_angle(o) - petal_angle(0.0))
        else:
            d = ob.driver_add("rotation_euler", 1).driver
            d.type = "SCRIPTED"
            v = d.variables.new()
            v.name, v.type = "open", "SINGLE_PROP"
            v.targets[0].id_type, v.targets[0].id = "KEY", petals.data.shape_keys
            v.targets[0].data_path = 'key_blocks["open"].value'
            d.expression = f"asin({sine0:.7f} + open * {sine1 - sine0:.7f}) - {math.asin(sine0):.7f}"
        made += [hinge, ob]
    # The inner flaps, the same way: a convergent flap on the liner's end, and a divergent flap hinged
    # on the convergent flap's own end, so it is carried along and only its lean is driven.
    throat_master = hand_master(THROAT_FLAP, nozzle_throat_flap, (-7.6, 2.2, 0.3),
                                "Nozzle throat flap (convergent): edit this one, all 48 follow.\nOrigin is its hinge pin. The far end carries the exit flap's hinge.")
    exit_master = hand_master(EXIT_FLAP, nozzle_exit_flap, (-7.6, 3.2, 0.3),
                              "Nozzle exit flap (divergent): edit this one, all 48 follow.\nOrigin is its hinge, on the throat flap's end. Its tip lies under the petal's tip.")
    xt0, rt0 = throat_point(0.0)
    for k in range(NOZZLE_FLAPS):
        hinge = bpy.data.objects.new(f"{name}: nozzle throat flap {k + 1:02d} hinge", None)
        hinge.empty_display_type, hinge.empty_display_size = "PLAIN_AXES", 0.02
        coll.objects.link(hinge)
        hinge.parent = pitch
        hinge.matrix_local = Matrix.Translation((-NOZZLE_PIVOT, 0.0, 0.0)) @ seat(TAU * k / NOZZLE_FLAPS, NOZZLE_THROAT_HINGE)
        inner = bpy.data.objects.new(f"{name}: nozzle throat flap {k + 1:02d}", flap_mesh(throat_master))
        coll.objects.link(inner)
        inner.parent = hinge
        drive(inner, petals, "open", lambda o: throat_flap_angle(0.0) - throat_flap_angle(o))
        outer_ = bpy.data.objects.new(f"{name}: nozzle exit flap {k + 1:02d}", flap_mesh(exit_master))
        coll.objects.link(outer_)
        outer_.parent = inner
        outer_.location = (xt0 - NOZZLE_THROAT_HINGE[0], 0.0, rt0 - NOZZLE_THROAT_HINGE[1])
        drive(outer_, petals, "open", lambda o: (exit_flap_angle(o) - exit_flap_angle(0.0)) - (throat_flap_angle(0.0) - throat_flap_angle(o)))
        made += [hinge, inner, outer_]
    for k, (foot_a, head_a) in enumerate(NOZZLE_STRUTS):
        foot = cyl(NOZZLE_STRUT_FOOT[0], NOZZLE_STRUT_FOOT[1], math.radians(foot_a))
        head = cyl(NOZZLE_STRUT_HEAD[0], NOZZLE_STRUT_HEAD[1], math.radians(head_a))
        aim = bpy.data.objects.new(f"{name}: nozzle strut {k + 1} end", None)
        aim.empty_display_type, aim.empty_display_size = "SPHERE", 0.012
        coll.objects.link(aim)
        aim.parent = pitch
        aim.location = head - Vector((NOZZLE_PIVOT, 0.0, 0.0))
        length = (head - foot).length
        bb, rb = bmesh.new(), bmesh.new()
        strut_barrel(bb, NOZZLE_STRUT_BARREL)
        strut_rod(rb, length)
        barrel = new_object(f"{name}: nozzle strut {k + 1} barrel", bb, coll, m @ Matrix.Translation(foot))
        c = barrel.constraints.new("DAMPED_TRACK")
        c.target, c.track_axis = aim, "TRACK_Y"
        rod = new_object(f"{name}: nozzle strut {k + 1} rod", rb, coll, m @ Matrix.Translation(foot))
        c = rod.constraints.new("STRETCH_TO")
        c.target, c.rest_length, c.volume = aim, length, "NO_VOLUME"
        made += [aim, barrel, rod]
    return made


def rig_combined(coll, name, m):
    """
    Four bells, each on its own swivel and worked by two rams, all four moving together; and the
    bypass burners' shutters. Over 240 frames: air-breathing with the shutters open, vectoring 5
    degrees each way (12 to 120); the shutters close for rocket mode (132 to 156); a second pitch
    sweep on oxygen (168 to 216).
    """
    made = []
    switching = [(1, 0.0), (132, 0.0), (156, 1.0), (FRAMES, 1.0)]
    if game():
        # sixteen rigid shutters, each turning on its hinge off one control: 0 breathing air, 1 on oxygen
        ctl = control(coll, name, m, {"rocket": switching})
        made.append(ctl)
        hinge_at = (-3.022, 0.412)
        plate = piece_mesh(f"{name}: burner shutter", lambda b: cc_shutters(b, 0.0, True), hinge_at)
        for k in range(16):
            made.append(hinged(coll, f"{name}: burner shutter {k + 1:02d}", plate, None, m @ seat(TAU / 32 + TAU * k / 16, hinge_at), ctl, "rocket",
                               lambda o: -math.radians(86.0) * o))
    else:
        shut, key = keyed_mesh(coll, f"{name}: burner shutters", cc_shutters, "closed", None, m)
        keys(key, "value", None, switching)
        made.append(shut)
    _, size, _, swing = cc_layout()
    for b, (angle, off) in enumerate(cc_bells()):
        turn = Matrix.Rotation(angle, 4, "X")
        at = turn @ Vector((CC_PIVOT_X, off, 0.0))
        yaw, pitch = swivel(coll, f"{name}: bell {b + 1}", m @ Matrix.Translation(at))
        bm = bmesh.new()
        cc_bell(bm)
        move(bm, 0, turn)             # the lugs face the way this bell's rams come from
        bell = new_object(f"{name}: bell {b + 1}", bm, coll)
        bell.parent = pitch
        gimbal_keys(yaw, pitch, swing, 12)
        keys(pitch, "rotation_euler", 1, [(168, 0.0), (180, swing), (204, -swing), (216, 0.0), (FRAMES, 0.0)])
        made += [yaw, pitch, bell]
        # each ram is a rod anchored on the base plate that stretches to a point on the bell and follows it
        for r, side in enumerate((-1.0, 1.0)):
            (x0, o0, a0), (x1, o1, a1) = CC_RAMS
            # a bigger bell's rams stand further out on the base plate and reach a lug further down it
            foot = turn @ Vector((x0, off + o0 * size, side * a0 * size))
            head = turn @ Vector((CC_PIVOT_X + (x1 - CC_PIVOT_X) * size, off + o1 * size, side * a1 * size))
            aim = bpy.data.objects.new(f"{name}: bell {b + 1} ram {r + 1} end", None)
            aim.empty_display_type, aim.empty_display_size = "SPHERE", 0.015
            coll.objects.link(aim)
            aim.parent = pitch
            aim.location = head - at
            rb = bmesh.new()
            length = (head - foot).length
            prism(rb, [(0.011 * size * math.cos(TAU * k / 6), 0.011 * size * math.sin(TAU * k / 6)) for k in range(6)], "y", 0.0, length, "steel")
            ram = new_object(f"{name}: bell {b + 1} ram {r + 1}", rb, coll, m @ Matrix.Translation(foot))
            c = ram.constraints.new("STRETCH_TO")
            c.target, c.rest_length, c.volume = aim, length, "NO_VOLUME"
            made += [aim, ram]
    return made


# ---------------------------------------------------------------- the large supersonic engine (2W)
# Owner, 2026-11-24: "can we make a larger class of supersonic engine based off of the General
# Electric GE4?", then "go ahead and go through every phase, same as the previous jet engine you
# made. i want it at the same quality level."
#
# PHASE 1, reference and proportions (GE4/J5P as published: Wikipedia, all-aero.com, Smithsonian):
#
#   GE4/J5P                8.33 m long   1.80 m across   length / diameter 4.6
#     inlet 1.54 m (0.855 of the diameter), exhaust nozzle 1.88 m (1.04 of it: wider than the engine)
#     nine compressor stages on one shaft, annular combustor, two turbine stages, afterburner
#     "the largest straight turbojet engine ever built" (Smithsonian); for the Boeing 2707 at Mach 2.7
#   this engine            9.24 m long   2.00 m across   length / diameter 4.6
#     casing 2W7H (2.000 m x 7 m); fan face 1.70 m (0.85); ejector 1.99 m, the engine's full width
#
# What makes it a different engine from the 1 m turbojet, not that one enlarged:
#   - its back end does not narrow. An SST engine's nozzle is a two-stage ejector: a variable primary
#     nozzle buried inside a full-width shroud. At low speed doors in the shroud blow in to feed the
#     ejector outside air; at speed they shut and the free-floating flaps on the shroud's end open
#     out straight. So the silhouette is a plain 2 m cylinder to the very end, with a ring of doors;
#   - the compressor is short and fat (nine stages, not seventeen) and the afterburner long;
#   - the whole nozzle swivels on a ball in the casing's end, 8 degrees either way (owner, 2026-11-24:
#     "can you put more detail into the GE4 gimbal and nozzle pedals?"). The real GE4 did not vector.
#     Straight, nothing leaves the 2 m stack; vectored, the shroud's end swings 0.3 m outside it.
#
# Everything below is drawn at half size, in the same numbers as the 1 m engine (casing radius 0.5),
# and the engine's objects are scaled by BIG_SCALE. So a "0.44" here is 0.88 m on the engine, the
# same checks measure both engines, and a 2 m intake is the 1 m intake's own shape.

BIG_SCALE = 2.0
BIG_LEN = 3.5                 # casing: 7H at full size
BIG_END = -4.62
BIG_FLAPS = 24                # primary flaps, and tail flaps
BIG_DOORS = 12
BIG_BOLTS = 36
BIG_STATIONS = (-0.25, -3.25) # hard points: the middles of the first and last 1H module
BIG_RINGS = (-0.04, -3.42)
BIG_HINGE = (-3.55, 0.405)    # a primary flap's hinge pin
BIG_THROAT_X = -3.90          # the throat's station, nozzle closed
BIG_LINK = 0.100
BIG_LUG_AT, BIG_LUG_LIFT = 0.5, 0.016
BIG_RING = (0.420, 0.436)     # the unison ring's inner and outer radius: small enough to ride inside the ball
BIG_RAM_R = 0.428
BIG_RAM_TAIL, BIG_RAM_GLAND = -4.10, -3.815   # a ring ram's tail pin, on the shroud's rear frame, and the end of its gland: it pulls the ring
BIG_SHROUD = (0.476, 0.497)   # the ejector shroud's inner and outer radius
BIG_SHROUD_FRONT = -3.70      # the shroud's front frame, standing on the ball
BIG_DOOR_X = (-3.80, -4.04)   # a blow-in door's hinge line and its free edge
BIG_DOOR_OPEN = 16.0          # degrees a door swings in
BIG_TAIL_HINGE = (-4.28, 0.494)    # 3 mm inside the shroud's skin: a flat flap's corners stand further off the axis than its middle
BIG_TAIL_IN = 11.0            # degrees the tail flaps close in at low speed
# The swivel. The socket is the casing's end ring; its lip, BIG_LIP degrees ahead of the swivel's
# centre plane, falls exactly on the casing's end. The ball reaches 18 degrees ahead, so at 8
# degrees of deflection it still laps the lip by three.
BIG_PIVOT = -3.56
BIG_GIMBAL = 8.0
BIG_SOCKET, BIG_SOCKET_WALL, BIG_LIP = 0.497, 0.008, 7.0
BIG_BALL, BIG_BALL_BACK = 0.455, 14.0
# The ball is 42 mm smaller in radius than the socket, not a sliding fit: a vectoring strut runs as a
# straight chord from the socket's lip to the shroud's front frame, and with a ball that filled the
# socket the struts cut 7 mm into it at full deflection. A ring of spring fingers on the socket's lip
# closes the gap and wipes the ball; BIG_SEAL is its inner radius.
BIG_SEAL = 0.458
BIG_INNER = 0.430             # the inner skirt, between the afterburner pipe's liner and its skin
BIG_STRUT_FOOT = (-3.512, 0.485)
BIG_STRUT_HEAD = (BIG_SHROUD_FRONT, 0.485)
BIG_STRUT_BARREL = 0.105
BIG_STRUTS = tuple((30.0 + 120.0 * k + side * 6.0, 30.0 + 120.0 * k + side * 20.0) for k in range(3) for side in (-1.0, 1.0))   # (foot angle, head angle)
BIG_TRUNNIONS = tuple(foot for foot, _ in BIG_STRUTS)
BIG_STRUT_LUGS = tuple(head for _, head in BIG_STRUTS)
BIG_FLAP, BIG_TAIL, BIG_DOOR = "Big nozzle flap", "Big nozzle tail flap", "Big nozzle door"

BIG_SKIN = [(0.0, 0.425), (0.0, 0.47), (-0.03, 0.47), (-0.03, 0.448), (-0.20, 0.448), (-0.24, 0.44),
            (-1.20, 0.365), (-1.26, 0.365), (-1.34, 0.405), (-1.74, 0.405), (-1.80, 0.372), (-1.84, 0.372),
            (-2.02, 0.412), (-2.08, 0.422), (-2.30, 0.44), (-3.50, 0.44)]
BIG_SKIN_MATS = ["lip", "steel", "steel", "steel", "steel", "alloy", "alloy", "steel", "steel", "steel", "hot", "hot", "hot", "titan", "titan"]


def big_r(x):
    """The bare engine's radius at a station."""
    for (x0, r0), (x1, r1) in zip(BIG_SKIN[3:], BIG_SKIN[4:]):
        if x1 <= x <= x0 and x0 > x1:
            return r0 + (r1 - r0) * (x0 - x) / (x0 - x1)
    return BIG_SKIN[-1][1]


def big_throat(opened):
    return 0.300 + 0.085 * opened


def big_flap_length():
    return math.hypot(BIG_THROAT_X - BIG_HINGE[0], BIG_HINGE[1] - big_throat(0.0))


def big_flap_angle(opened):
    """How far a primary flap leans in toward the axis, radians."""
    return math.asin((BIG_HINGE[1] - big_throat(opened)) / big_flap_length())


def big_flap_point(opened, s, lift=0.0):
    """A point on a primary flap: s of the way from hinge to tip, `lift` off its back. (station, distance off the axis)."""
    a = big_flap_angle(opened)
    d = s * big_flap_length()
    return BIG_HINGE[0] - d * math.cos(a) - lift * math.sin(a), BIG_HINGE[1] - d * math.sin(a) + lift * math.cos(a)


def big_ring_x(opened):
    """Where the unison ring sits: its links are of fixed length, so the flaps' angle decides."""
    xc, rc = big_flap_point(opened, BIG_LUG_AT, BIG_LUG_LIFT)
    return xc + math.sqrt(BIG_LINK ** 2 - (BIG_RING[0] - rc) ** 2)


# ---- phases 2, 4 and 5: the engine

def big_core(bm):
    revolve(bm, BIG_SKIN, 40, BIG_SKIN_MATS, flip=True)
    for x, h, mat in ((-0.42, 0.014, "alloy"), (-0.62, 0.014, "alloy"), (-0.82, 0.014, "alloy"), (-1.02, 0.014, "alloy"), (-1.23, 0.02, "steel"),
                      (-1.77, 0.02, "steel"), (-2.05, 0.026, "steel"), (-2.55, 0.012, "titan"), (-2.85, 0.012, "titan"), (-3.15, 0.012, "titan"), (-3.44, 0.014, "titan")):
        flange(bm, x, big_r(x) - 0.002, h, 0.022, 40, mat)
    # six rings turn the front stators (a short fat compressor is all variable stators at the front); four small rams push them
    for x in (-0.27, -0.33, -0.39, -0.47, -0.53, -0.59):
        flange(bm, x, big_r(x) + 0.010, 0.008, 0.011, 32, "steel")
    for a in (30.0, 120.0, 210.0, 300.0):
        ar = math.radians(a)
        pipe(bm, [cyl(-0.215, 0.462, ar), cyl(-0.34, 0.462, ar)], 0.011, 8, "steel")                 # barrel
        pipe(bm, [cyl(-0.335, 0.462, ar), cyl(-0.350, 0.462, ar)], 0.0135, 8, "alloy")               # gland
        pipe(bm, [cyl(-0.350, 0.462, ar), cyl(-0.60, big_r(-0.60) + 0.030, ar)], 0.005, 6, "lip")    # rod
        sector_block(bm, -0.225, -0.205, 0.446, 0.474, ar - 0.035, ar + 0.035, 1, "steel")

    # ---- phase 4, the front: a big hub (the fan face is 0.85 of the engine), eight frame struts, twenty guide vanes, thirty-one blades
    revolve(bm, [(0.0, 0.425), (-0.26, 0.425)], 40, "alloy")
    revolve(bm, [(-0.26, 0.425), (-0.26, 0.17)], 40, "dark")
    revolve(bm, [(-0.26, 0.18), (-0.03, 0.18), (0.07, 0.15), (0.16, 0.09), (0.22, 0.0)], 24, ["alloy", "alloy", "alloy", "stripe"])
    radial(bm, 8, lambda j: hexa(bm, [(-0.070, 0.175, -0.010), (-0.070, 0.175, 0.010), (-0.005, 0.175, 0.004), (-0.005, 0.175, -0.004)],
                                 [(-0.085, 0.428, -0.008), (-0.085, 0.428, 0.008), (-0.030, 0.428, 0.003), (-0.030, 0.428, -0.003)], "alloy"))
    radial(bm, 20, lambda j: quad(bm, [(-0.095, 0.18, -0.006), (-0.135, 0.18, 0.012), (-0.135, 0.424, 0.020), (-0.095, 0.424, -0.008)], "alloy", both=True), phase=0.05)
    radial(bm, 31, lambda j: quad(bm, [(-0.155, 0.18, -0.018), (-0.235, 0.18, 0.018), (-0.235, 0.422, 0.038), (-0.165, 0.422, -0.038)], "blade", both=True), phase=0.07)

    # ---- phase 4, the back: liner in seven lapped rings, two turbine stages' worth of blades, tail cone, three flame-holder rings
    liner, lmats, x = [(-2.06, 0.385), (-2.30, 0.405)], ["hot"], -2.30
    while x > -3.54:
        step = min(0.18, x + 3.55)
        liner += [(x - step, 0.396), (x - step, 0.405)]
        lmats += ["dark", "hot"]
        x -= step
    revolve(bm, liner, 40, lmats)
    revolve(bm, [(-2.06, 0.21), (-2.06, 0.385)], 40, "dark")
    revolve(bm, [(-2.80, 0.0), (-2.58, 0.11), (-2.26, 0.195), (-2.06, 0.21)], 24, "hot")
    radial(bm, 44, lambda j: quad(bm, [(-2.065, 0.215, -0.010), (-2.100, 0.215, 0.010), (-2.100, 0.38, 0.018), (-2.065, 0.38, -0.018)], "blade", both=True))
    radial(bm, 8, lambda j: box(bm, -2.30, -2.16, 0.16, 0.40, -0.011, 0.011, "hot"), phase=TAU / 16)
    radial(bm, 24, lambda j: box(bm, -2.445, -2.425, 0.17, 0.405, -0.004, 0.004, "steel"))
    for big in (0.16, 0.25, 0.34):
        for way in (False, True):
            revolve(bm, [(-2.66, big - 0.026), (-2.60, big), (-2.66, big + 0.026)], 40, "hot", flip=way)
    radial(bm, 12, lambda j: hexa(bm, [(-2.605, 0.16, 0.0), (-2.605, 0.405, 0.0), (-2.66, 0.405, 0.020), (-2.66, 0.16, 0.020)],
                                  [(-2.606, 0.16, 0.0), (-2.606, 0.405, 0.0), (-2.66, 0.405, -0.020), (-2.66, 0.16, -0.020)], "hot"))

    # ---- phase 5, dressing
    sector_block(bm, -0.98, -0.42, 0.40, 0.468, math.radians(228.0), math.radians(312.0), 8, "gear")      # the gearbox, wrapped under the compressor
    sector_block(bm, -1.02, -0.38, 0.43, 0.455, math.radians(263.0), math.radians(277.0), 2, "gear")
    for a, r, length, mat in ((240.0, 0.030, 0.20, "alloy"), (256.0, 0.026, 0.26, "steel"), (284.0, 0.026, 0.16, "alloy"), (300.0, 0.030, 0.22, "gear")):
        c = cyl(0.0, 0.438, math.radians(a))
        rod(bm, -0.98 - length, -0.98, c.y, c.z, r, 8, mat)
        rod(bm, -0.98 - length - 0.018, -0.98 - length, c.y, c.z, r * 0.6, 6, "steel")
    sector_block(bm, -1.18, -0.86, 0.37, 0.462, math.radians(318.0), math.radians(350.0), 4, "alloy")     # oil tank
    rod(bm, -1.00, -0.975, *cyl(0, 0.452, math.radians(334.0)).yz, 0.018, 6, "warn")
    sector_block(bm, -1.16, -0.90, 0.37, 0.462, math.radians(190.0), math.radians(216.0), 3, "alloy")     # the nozzle's hydraulic reservoir
    # fuel: a ring round the combustor's front and twenty injectors; two igniters
    pipe(bm, [cyl(-1.24, 0.438, math.radians(256.0)), cyl(-1.30, 0.44, math.radians(256.0)), cyl(-1.40, 0.44, math.radians(250.0))], 0.010)
    hoop(bm, -1.40, 0.44, 0.010, 40, 6)
    radial(bm, 20, lambda j: box(bm, -1.411, -1.389, 0.40, 0.436, -0.010, 0.010, "steel"), phase=0.15)
    for a in (55.0, 125.0):
        sector_block(bm, -1.58, -1.50, 0.40, 0.445, math.radians(a - 3.5), math.radians(a + 3.5), 1, "steel")
    # four bleed pipes over the combustor, each clamped three times
    for a in (40.0, 140.0, 215.0, 325.0):
        ar = math.radians(a)
        pipe(bm, [cyl(-1.06, 0.37, ar), cyl(-1.07, 0.43, ar), cyl(-1.16, 0.448, ar), cyl(-1.93, 0.448, ar), cyl(-2.00, 0.435, ar), cyl(-2.01, 0.40, ar)], 0.022, 8, "alloy")
        for x in (-1.30, -1.60, -1.88):
            pipe(bm, [cyl(x - 0.011, 0.448, ar), cyl(x + 0.011, 0.448, ar)], 0.026, 8, "steel")
    # afterburner fuel: two rings, a boss for each of twenty-four spray bars; a line to them down the left side
    pipe(bm, [cyl(-1.20, 0.44, math.radians(240.0)), cyl(-1.30, 0.456, math.radians(232.0)), cyl(-2.30, 0.462, math.radians(232.0)), cyl(-2.435, 0.462, math.radians(236.0))], 0.009)
    for x in (-2.435, -2.50):
        hoop(bm, x, 0.462, 0.009, 40, 6)
    radial(bm, 24, lambda j: box(bm, -2.446, -2.424, 0.438, 0.458, -0.010, 0.010, "steel"))
    # hydraulic lines to the six vectoring struts along the afterburner pipe, and the wiring loom
    for k in range(6):
        ar = TAU * k / 6 + TAU / 12 + 0.05
        pipe(bm, [cyl(-2.20, 0.452, ar), cyl(-3.40, 0.452, ar)], 0.0045, 4, "pipe")
    pipe(bm, [cyl(-1.16, 0.455, math.radians(203.0)), cyl(-1.30, 0.462, math.radians(203.0)), cyl(-2.14, 0.462, math.radians(203.0)), cyl(-2.20, 0.452, math.radians(213.0))], 0.006, 4, "pipe")
    hoop(bm, -2.20, 0.452, 0.0045, 40, 4)
    loom = [(-0.22, 0.462), (-0.45, 0.452), (-1.00, 0.41), (-1.22, 0.40), (-1.36, 0.432), (-1.72, 0.432), (-1.84, 0.40), (-2.06, 0.452), (-3.20, 0.458)]
    pipe(bm, [cyl(x, r, math.radians(168.0)) for x, r in loom], 0.007, 4, "stripe")
    # mounts: a trunnion each side of the front frame, a thrust link lug on top of the turbine joint, a steady at the afterburner's end
    for a in (0.0, 180.0):
        sector_block(bm, -0.16, -0.06, 0.444, 0.474, math.radians(a - 4), math.radians(a + 4), 1, "steel")
    sector_block(bm, -2.10, -2.00, 0.42, 0.474, math.radians(85.5), math.radians(94.5), 1, "steel")
    sector_block(bm, -3.07, -3.00, 0.438, 0.474, math.radians(86.5), math.radians(93.5), 1, "steel")


def big_casing(bm, cutaway=False):
    """
    The 2W7H painted shell. Plain to its end, as the engine is: a dark band at each end, a red
    turbine-plane line, a raceway fairing down the upper left over the wiring, four cooling scoops.
    """
    block, here, start, sweep = fittings(bm, cutaway, BIG_STATIONS, BIG_RINGS, BIG_BOLTS)
    L = BIG_LEN
    revolve(bm, [(-L, CASING_R), (-L + 0.10, CASING_R), (-2.07, CASING_R), (-2.04, CASING_R), (-0.12, CASING_R), (0.0, CASING_R), (0.0, CASING_IN), (-L, CASING_IN)],
            64, ["stripe", "paint", "warn", "paint", "stripe", "lip", "dark"], start, sweep)
    revolve(bm, [(-L, CASING_IN), (-L, CASING_R)], 64, "lip", start, sweep)
    # service doors under the gearbox either side of the keel, four latches each; smaller ones under the afterburner
    for a0, a1, keel in ((220.0, 264.0, 264.0), (276.0, 320.0, 276.0)):
        block(-1.25, -0.36, CASING_R + 0.005, a0, a1, 8, "paint")
        for x in (-0.46, -0.72, -0.98, -1.18):
            block(x - 0.028, x + 0.028, CASING_R + 0.010, keel - 1.8, keel + 1.8, 1, "steel")
        block(-3.05, -2.40, CASING_R + 0.005, a0 + 8.0, a1 - 8.0, 6, "paint")
        for x in (-2.55, -2.90):
            block(x - 0.028, x + 0.028, CASING_R + 0.010, keel - 1.8, keel + 1.8, 1, "steel")
    # the raceway: a long low fairing over the loom
    block(-3.25, -0.22, CASING_R + 0.011, 164.5, 171.5, 2, "paint")
    for x in (-0.60, -1.40, -2.20, -3.00):
        block(x - 0.02, x + 0.02, CASING_R + 0.014, 163.5, 172.5, 2, "steel")
    # four cooling scoops for the bay round the combustor, and the louvres its air leaves by
    for a in (35.0, 145.0, 215.0, 325.0):
        if here(a - 7, a + 7):
            n0 = len(bm.verts)
            R = CASING_R
            hexa(bm, [(-1.12, R - 0.004, -0.048), (-1.12, R - 0.004, 0.048), (-1.12, R + 0.032, 0.040), (-1.12, R + 0.032, -0.040)],
                 [(-1.48, R - 0.004, -0.028), (-1.48, R - 0.004, 0.028), (-1.48, R + 0.002, 0.024), (-1.48, R + 0.002, -0.024)], "paint", front="dark")
            move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))
    for a in (238.0, 302.0, 58.0, 122.0):
        for x in (-2.26, -2.19, -2.12):
            block(x - 0.022, x + 0.022, CASING_R + 0.003, a - 6, a + 6, 2, "dark")
    block(-1.60, -1.50, CASING_R + 0.002, 176.5, 183.5, 1, "alloy")


# ---- phase 3: the two-stage ejector nozzle, on a swivel

def big_on(radius, degrees):
    """A point on a sphere about the swivel's centre: (station, distance off the axis). Degrees are ahead of the centre's plane."""
    return BIG_PIVOT + radius * math.sin(math.radians(degrees)), radius * math.cos(math.radians(degrees))


def big_exhaust(bm, opened=0.0):
    """
    What is fixed to the engine: the socket, which is the casing's own end ring made part of a sphere
    about BIG_PIVOT, the ring that bolts it to the afterburner pipe, and six trunnions for the
    vectoring struts with a hydraulic pipe to each.
    """
    inside = BIG_SOCKET - BIG_SOCKET_WALL
    revolve(bm, [big_on(BIG_SOCKET, a) for a in (16.0, 13.0, 10.0, BIG_LIP)] + [big_on(inside, BIG_LIP)], 72, "titan", flip=True)
    revolve(bm, [big_on(inside, a) for a in (BIG_LIP, 11.5, 16.0)], 72, "dark", flip=True)
    x16, r16 = big_on(BIG_SOCKET, 16.0)
    revolve(bm, [(x16, 0.44), (x16, r16)], 72, "steel")                                   # the web to the afterburner pipe, facing back
    revolve(bm, [(x16, r16), (x16, 0.44)], 72, "steel", flip=True)
    radial(bm, 36, lambda j: box(bm, x16 - 0.006, x16 + 0.006, 0.446, 0.456, -0.006, 0.006, "steel"))     # its bolts
    xl, rl = big_on(BIG_SOCKET, BIG_LIP)
    revolve(bm, [(xl - 0.004, BIG_SEAL), (xl - 0.004, inside), (xl, inside), (xl, BIG_SEAL)], 72, "lip")       # the finger seal, wiping the ball
    radial(bm, 72, lambda j: box(bm, xl - 0.0045, xl + 0.0005, BIG_SEAL + 0.002, inside - 0.002, -0.0012, 0.0012, "dark"))     # the slits between its fingers
    for a in BIG_TRUNNIONS:
        n0 = len(bm.verts)
        x, r = BIG_STRUT_FOOT
        box(bm, xl - 0.004, x + 0.012, r - 0.020, r + 0.006, -0.026, 0.026, "steel")      # base pad on the lip's back face
        for side in (-1.0, 1.0):
            t0, t1 = sorted((side * 0.011, side * 0.018))
            box(bm, x - 0.014, x + 0.014, r - 0.016, r + 0.008, t0, t1, "steel")          # two cheeks
        pipe(bm, [(x, r, -0.021), (x, r, 0.021)], 0.004, 6, "lip")                        # the pin
        pipe(bm, [(x - 0.004, r - 0.018, 0.030), (x + 0.05, r - 0.020, 0.034), (x16 + 0.01, 0.462, 0.034)], 0.0035, 4, "pipe")
        move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))


def big_frame(bm):
    """
    What swivels and keeps its shape: the ball that turns in the socket (with two wiper seals), an
    inner skirt that keeps the hot gas path shut as it turns, the carrier ring the primary flaps
    hinge on, the shroud's front frame with six lugs for the struts, the ejector shroud with its
    twelve door frames and inside frames, and the six rams that pull the unison ring, one under
    every other post.
    """
    xh, rh = BIG_HINGE
    r_in, r_out = BIG_SHROUD
    xf = BIG_SHROUD_FRONT
    # the ball, from well inside the socket back to where the shroud's front frame stands on it
    arc = [big_on(BIG_BALL, a) for a in (-BIG_BALL_BACK, -9.0, -4.0, 0.0, 4.0, 8.0, 12.0, 15.0, 18.0)]
    revolve(bm, arc, 72, "titan")
    for a0, a1 in ((1.5, 3.0), (9.5, 11.0)):                                              # wiper seals: polished bands standing a millimetre proud
        revolve(bm, [big_on(BIG_BALL, a0), big_on(BIG_BALL + 0.0015, a0), big_on(BIG_BALL + 0.0015, a1), big_on(BIG_BALL, a1)], 72, "lip")
    xb, rb = big_on(BIG_BALL, -BIG_BALL_BACK)
    revolve(bm, [(xf, rb), (xb, rb)], 72, "titan")
    revolve(bm, [(xf - 0.012, rb), (xf - 0.012, r_out), (xf, r_out), (xf, rb)], 72, "steel")          # the front frame
    radial(bm, 24, lambda j: hexa(bm, [(xf, rb, -0.004), (xf, rb, 0.004), (xf, r_out - 0.006, 0.004), (xf, r_out - 0.006, -0.004)],
                                  [(xf + 0.022, rb, -0.004), (xf + 0.022, rb, 0.004), (xf + 0.001, rb + 0.002, 0.004), (xf + 0.001, rb + 0.002, -0.004)], "steel"),
           phase=TAU / 48)                                                                # gussets under it
    for a in BIG_STRUT_LUGS:
        n0 = len(bm.verts)
        x, r = BIG_STRUT_HEAD
        box(bm, xf - 0.002, x + 0.004, r - 0.018, r + 0.008, -0.024, 0.024, "steel")
        for side in (-1.0, 1.0):
            t0, t1 = sorted((side * 0.010, side * 0.017))
            box(bm, x - 0.002, x + 0.026, r - 0.014, r + 0.008, t0, t1, "steel")
        pipe(bm, [(x + 0.012, r, -0.020), (x + 0.012, r, 0.020)], 0.004, 6, "lip")
        move(bm, n0, Matrix.Rotation(math.radians(a), 4, "X"))
    # inside: a skirt that laps the afterburner liner's end, the carrier ring on a web, two hinge lugs and a pin for each primary flap
    revolve(bm, [big_on(BIG_INNER, a) for a in (1.0, 5.0, 9.0, 14.0)], 48, "dark", flip=True)
    revolve(bm, [big_on(BIG_INNER, 1.0), (big_on(BIG_INNER, 1.0)[0], 0.445)], 48, "steel", flip=True)
    revolve(bm, [(-3.53, 0.405), (-3.53, 0.445), (-3.50, 0.445), (-3.50, 0.405)], 48, "steel")
    revolve(bm, [(-3.515, 0.445), (-3.515, big_on(BIG_BALL, 2.6)[1] - 0.002)], 48, "steel")
    revolve(bm, [(-3.515, big_on(BIG_BALL, 2.6)[1] - 0.002), (-3.515, 0.445)], 48, "steel", flip=True)

    def lugs(j):
        for side in (-1.0, 1.0):
            t0, t1 = sorted((side * 0.047, side * 0.053))
            hexa(bm, [(-3.53, 0.412, t0), (-3.53, 0.412, t1), (-3.53, 0.440, t1), (-3.53, 0.440, t0)],
                 [(xh - 0.012, rh + 0.002, t0), (xh - 0.012, rh + 0.002, t1), (xh - 0.012, rh + 0.022, t1), (xh - 0.012, rh + 0.022, t0)], "steel")
        pipe(bm, [(xh, rh + 0.010, -0.056), (xh, rh + 0.010, 0.056)], 0.004, 6, "lip")
    radial(bm, BIG_FLAPS, lugs)

    # the ejector shroud: a double skin, whole ahead of and behind the door bay, twelve posts between the doors, four frames inside
    xd0, xd1 = BIG_DOOR_X
    for x0, x1 in ((xf - 0.012, xd0), (xd1, BIG_TAIL_HINGE[0])):
        revolve(bm, [(x1, r_in), (x1, r_out), (x0, r_out), (x0, r_in), (x1, r_in)], 72, ["titan", "titan", "titan", "dark"])
    gap = TAU / BIG_DOORS
    wide = math.radians(20.0)
    radial(bm, BIG_DOORS, lambda j: sector_block(bm, xd1, xd0, r_in, r_out, wide / 2, gap - wide / 2, 2, "titan"))
    for x in (xf - 0.04, xd0 + 0.014, xd1 - 0.014, BIG_TAIL_HINGE[0] + 0.03):
        revolve(bm, [(x - 0.010, r_in), (x - 0.010, r_in - 0.014), (x + 0.010, r_in - 0.014), (x + 0.010, r_in)], 72, "steel", flip=True)
    # two hinge brackets for every door, and two knuckles for every tail flap
    radial(bm, BIG_DOORS, lambda j: [box(bm, xd0 - 0.004, xd0 + 0.024, r_in - 0.008, r_in + 0.012, s * 0.055 - 0.011, s * 0.055 + 0.011, "steel") for s in (-1.0, 1.0)])
    radial(bm, BIG_FLAPS, lambda j: [box(bm, BIG_TAIL_HINGE[0] - 0.006, BIG_TAIL_HINGE[0] + 0.022, r_in - 0.008, r_in + 0.010, s * 0.036 - 0.004, s * 0.036 + 0.004, "steel")
                                     for s in (-1.0, 1.0)])

    # six hydraulic rams under alternate posts: they pull the unison ring. Bracket and pin on the rear frame, tail eye, barrel, end cap, gland, two ports and their pipes
    ra = BIG_RAM_R

    def ram(j):
        x0 = BIG_RAM_TAIL
        box(bm, x0 - 0.012, x0 + 0.012, ra - 0.010, r_in - 0.012, -0.016, -0.009, "steel")
        box(bm, x0 - 0.012, x0 + 0.012, ra - 0.010, r_in - 0.012, 0.009, 0.016, "steel")
        pipe(bm, [(x0, ra, -0.019), (x0, ra, 0.019)], 0.004, 6, "lip")
        box(bm, x0 - 0.010, x0 + 0.030, ra - 0.008, ra + 0.008, -0.007, 0.007, "steel")
        pipe(bm, [(x0 + 0.028, ra, 0.0), (BIG_RAM_GLAND - 0.010, ra, 0.0)], 0.0115, 10, "steel")
        pipe(bm, [(x0 + 0.028, ra, 0.0), (x0 + 0.036, ra, 0.0)], 0.0125, 10, "alloy")
        pipe(bm, [(BIG_RAM_GLAND - 0.015, ra, 0.0), (BIG_RAM_GLAND, ra, 0.0)], 0.0125, 10, "alloy")
        for x in (x0 + 0.048, BIG_RAM_GLAND - 0.030):
            box(bm, x - 0.006, x + 0.006, ra + 0.006, ra + 0.014, -0.005, 0.005, "alloy")
            pipe(bm, [(x, ra + 0.014, 0.0), (x + 0.008, r_in - 0.006, 0.010), (xd0 + 0.03, r_in - 0.006, 0.010)], 0.003, 4, "pipe")
    radial(bm, 6, ram, phase=gap / 2)


def big_flap(bm):
    """
    One primary flap, hand-editable. A plate hinged on the carrier ring that narrows the exhaust to
    the throat. On its back: two hinge knuckles, two spines tied by four cross ribs, a doubler under
    the clevis its link pulls on, a seal land down each edge, a stiffener across the tip. On its hot
    face: three film-cooling slots near the root. Built closed, origin on its hinge pin.
    """
    xh, rh = BIG_HINGE
    P = lambda s, lift=0.0: big_flap_point(0.0, s, lift)

    def bar(s0, s1, t0, t1, lo, hi, mat="titan", u0=None, u1=None):
        """A block on the flap's back between two stations and two widths, from `lo` to `hi` off its hot face. u0, u1: its width at the far end."""
        u0, u1 = (t0 if u0 is None else u0), (t1 if u1 is None else u1)
        (xa, ra_), (xb, rb), (xc, rc), (xd, rd) = P(s0, lo), P(s0, hi), P(s1, lo), P(s1, hi)
        hexa(bm, [(xa, ra_, t0), (xa, ra_, t1), (xb, rb, t1), (xb, rb, t0)], [(xc, rc, u0), (xc, rc, u1), (xd, rd, u1), (xd, rd, u0)], mat)

    bar(0.0, 1.0, -0.046, 0.046, 0.0, 0.010, "hot", -0.034, 0.034)                         # the plate
    for side in (-1.0, 1.0):
        (xk, rk) = P(0.0, 0.010)
        t0, t1 = sorted((side * 0.014, side * 0.040))
        pipe(bm, [(xk, rk, t0), (xk, rk, t1)], 0.008, 8, "steel")                           # hinge knuckles
        a, b = sorted((side * 0.012, side * 0.019))
        bar(0.05, 0.93, a, b, 0.008, 0.022, "titan", a * 0.78, b * 0.78)                    # spines
        a, b = sorted((side * 0.039, side * 0.045))
        c, e = sorted((side * 0.028, side * 0.033))
        bar(0.04, 0.96, a, b, 0.008, 0.014, "steel", c, e)                                  # seal lands
    for s in (0.16, 0.34, 0.68, 0.86):
        w = 0.040 - 0.012 * s
        bar(s - 0.012, s + 0.012, -w, w, 0.008, 0.016)                                      # cross ribs
    bar(0.955, 0.995, -0.033, 0.033, 0.008, 0.017, "steel")                                 # tip stiffener
    bar(BIG_LUG_AT - 0.07, BIG_LUG_AT + 0.07, -0.020, 0.020, 0.008, 0.013, "steel")         # the doubler
    (xl, rl) = P(BIG_LUG_AT, BIG_LUG_LIFT)
    for side in (-1.0, 1.0):
        a, b = sorted((side * 0.007, side * 0.012))
        bar(BIG_LUG_AT - 0.04, BIG_LUG_AT + 0.04, a, b, 0.012, BIG_LUG_LIFT + 0.008, "steel")   # clevis cheeks
    pipe(bm, [(xl, rl, -0.015), (xl, rl, 0.015)], 0.004, 6, "lip")
    for s in (0.10, 0.17, 0.24):
        bar(s - 0.006, s + 0.006, -0.036 + 0.010 * s, 0.036 - 0.010 * s, -0.0006, 0.0006, "dark")   # cooling slots, on the hot face
    own_frame(bm, BIG_HINGE)


def big_tail_flap(bm):
    """
    One of the free-floating flaps on the shroud's end, hand-editable. A hollow wedge, thick at the
    hinge and thin at the tip, with a spine and two rails on its outer skin tied by three stiffeners,
    two hinge knuckles, a lug each side for the link to its neighbour, a liner and two ribs inside,
    and a heat-stained trailing edge. Built straight (the supersonic position), origin on its hinge line.
    """
    xh, rh = BIG_TAIL_HINGE
    xe = BIG_END
    r_in = BIG_SHROUD[0]
    L = xh - xe

    def at(s):
        return xh - s * L

    hexa(bm, [(xh, r_in, -0.060), (xh, r_in, 0.060), (xh, rh, 0.060), (xh, rh, -0.060)],
         [(xe, rh - 0.007, -0.056), (xe, rh - 0.007, 0.056), (xe, rh, 0.056), (xe, rh, -0.056)], "titan")
    quad(bm, [(xh, r_in - 0.0005, -0.058), (xh, r_in - 0.0005, 0.058), (xe + 0.002, rh - 0.0075, 0.054), (xe + 0.002, rh - 0.0075, -0.054)], "dark", inward=True)
    for t0, t1, h in ((-0.006, 0.006, 0.0045), (-0.050, -0.043, 0.003), (0.043, 0.050, 0.003)):       # spine and two rails
        hexa(bm, [(at(0.06), rh, t0), (at(0.06), rh, t1), (at(0.06), rh + h, t1), (at(0.06), rh + h, t0)],
             [(at(0.86), rh, t0 * 0.95), (at(0.86), rh, t1 * 0.95), (at(0.86), rh + h * 0.6, t1 * 0.95), (at(0.86), rh + h * 0.6, t0 * 0.95)], "titan")
    for s in (0.22, 0.48, 0.74):                                                                      # stiffeners across
        box(bm, at(s) - 0.006, at(s) + 0.006, rh, rh + 0.0025, -0.050, 0.050, "titan")
    for side in (-1.0, 1.0):
        t0, t1 = sorted((side * 0.016, side * 0.032))
        pipe(bm, [(xh, r_in + 0.004, t0), (xh, r_in + 0.004, t1)], 0.007, 8, "steel")                 # hinge knuckles
        a, b = sorted((side * 0.050, side * 0.059))
        a, b = sorted((side * 0.049, side * 0.057))
        box(bm, at(0.10) - 0.012, at(0.10) + 0.012, rh - 0.004, rh + 0.001, a, b, "steel")            # the lug for the link to the next flap
        a, b = sorted((side * 0.020, side * 0.026))
        hexa(bm, [(at(0.05), r_in - 0.008, a), (at(0.05), r_in - 0.008, b), (at(0.05), r_in, b), (at(0.05), r_in, a)],
             [(at(0.80), rh - 0.012, a), (at(0.80), rh - 0.012, b), (at(0.80), rh - 0.008, b), (at(0.80), rh - 0.008, a)], "steel")     # ribs inside
    hexa(bm, [(xe + 0.035, rh - 0.0085, -0.0565), (xe + 0.035, rh - 0.0085, 0.0565), (xe + 0.035, rh + 0.0005, 0.0565), (xe + 0.035, rh + 0.0005, -0.0565)],
         [(xe - 0.001, rh - 0.0075, -0.0565), (xe - 0.001, rh - 0.0075, 0.0565), (xe - 0.001, rh + 0.0005, 0.0565), (xe - 0.001, rh + 0.0005, -0.0565)], "dark")
    own_frame(bm, BIG_TAIL_HINGE)


def big_door(bm):
    """
    One blow-in door, hand-editable: a piece of the shroud's skin that swings in about its front
    edge. Inside it: a frame round its edge, three ribs, two gooseneck hinge arms with their eyes,
    and the lug its spring strut pushes on. A seal strip runs round its outer edge. Built shut,
    origin on the middle of its hinge line.
    """
    xd0, xd1 = BIG_DOOR_X
    r_in, r_out = BIG_SHROUD
    half = math.radians(10.0) - 0.004
    sector_block(bm, xd1 + 0.004, xd0 - 0.004, r_in + 0.004, r_out, -half, half, 4, "titan")            # the skin
    sector_block(bm, xd1 + 0.004, xd0 - 0.004, r_in, r_in + 0.004, -half, half, 4, "dark")              # its liner
    for x0, x1 in ((xd0 - 0.020, xd0 - 0.004), (xd1 + 0.004, xd1 + 0.020)):                             # frame: front and back
        sector_block(bm, x0, x1, r_in - 0.012, r_in, -half, half, 4, "steel")
    for a0, a1 in ((-half, -half + 0.030), (half - 0.030, half)):                                       # frame: the two sides
        sector_block(bm, xd1 + 0.020, xd0 - 0.020, r_in - 0.012, r_in, a0, a1, 1, "steel")
    for a in (-half * 0.5, 0.0, half * 0.5):                                                            # ribs
        sector_block(bm, xd1 + 0.02, xd0 - 0.02, r_in - 0.010, r_in, a - 0.010, a + 0.010, 1, "steel")
    for side in (-1.0, 1.0):                                                                            # gooseneck hinge arms and their eyes
        t = side * 0.055
        hexa(bm, [(xd0 - 0.050, r_in - 0.010, t - 0.006), (xd0 - 0.050, r_in - 0.010, t + 0.006), (xd0 - 0.050, r_in, t + 0.006), (xd0 - 0.050, r_in, t - 0.006)],
             [(xd0 + 0.006, r_in - 0.004, t - 0.006), (xd0 + 0.006, r_in - 0.004, t + 0.006), (xd0 + 0.006, r_in + 0.008, t + 0.006), (xd0 + 0.006, r_in + 0.008, t - 0.006)], "steel")
        pipe(bm, [(xd0 + 0.006, r_in + 0.002, t - 0.009), (xd0 + 0.006, r_in + 0.002, t + 0.009)], 0.006, 8, "lip")
    box(bm, (xd0 + xd1) / 2 - 0.012, (xd0 + xd1) / 2 + 0.012, r_in - 0.022, r_in - 0.008, -0.008, 0.008, "steel")     # spring strut lug
    sector_block(bm, xd1 + 0.0015, xd1 + 0.004, r_in + 0.006, r_out - 0.001, -half, half, 4, "stripe")  # seal strip on the free edge
    own_frame(bm, (xd0, r_out))


def big_link_angle(opened):
    """How far a primary flap's link leans out from straight back, from its eye on the ring to its eye in the flap's clevis. Radians."""
    xl, rl = big_flap_point(opened, BIG_LUG_AT, BIG_LUG_LIFT)
    return math.atan2(rl - BIG_RING[0], big_ring_x(opened) - xl)


def big_primary(bm, opened=0.0, piece=None):
    """
    What moves with the primary nozzle and is not a flap: the unison ring, the six rods that pull it,
    the twenty-four links, and the seals between flaps. piece: one rigid piece on its own for the
    game level, "ring" (with its rods), "link" or "seal", built at the first flap's place.
    """
    xr = big_ring_x(opened)
    r0, r1 = BIG_RING
    if piece in (None, "ring"):
        revolve(bm, [(xr - 0.012, r0), (xr - 0.012, r1), (xr + 0.012, r1), (xr + 0.012, r0)], 48, "steel")
    xl, rl = big_flap_point(opened, BIG_LUG_AT, BIG_LUG_LIFT)

    def link(j):
        pipe(bm, [(xr, r0, 0.0), (xl, rl, 0.0)], 0.005, 6, "alloy", keep=True)
        pipe(bm, [(xr, r0, -0.005), (xr, r0, 0.005)], 0.009, 8, "steel")
        pipe(bm, [(xl, rl, -0.005), (xl, rl, 0.005)], 0.009, 8, "steel")
    if piece is None:
        radial(bm, BIG_FLAPS, link)
    elif piece == "link":
        link(0)

    def rod_(j):
        # as a rigid piece sliding with the ring it is drawn from well inside the barrel, so it never pulls out of the gland
        pipe(bm, [(xr - 0.028, BIG_RAM_R, 0.0), (BIG_RAM_GLAND - (0.08 if piece else 0.0), BIG_RAM_R, 0.0)], 0.0052, 8, "lip", keep=True)
        box(bm, xr - 0.032, xr - 0.012, BIG_RAM_R - 0.008, BIG_RAM_R + 0.006, -0.007, 0.007, "steel")
    if piece in (None, "ring"):
        radial(bm, 6, rod_, phase=TAU / BIG_DOORS / 2)

    def seal(j):
        (x0, ra_), (x1, rb) = big_flap_point(opened, 0.0, 0.0045), big_flap_point(opened, 0.98, 0.0045)
        quad(bm, [(x0, ra_, -0.030), (x0, ra_, 0.030), (x1, rb, 0.026), (x1, rb, -0.026)], "dark", both=True)
        for s in (0.25, 0.55, 0.85):                                                      # the seal's retainers, bridging onto the flaps either side
            (xa, ra2), (xb, rb2) = big_flap_point(opened, s - 0.012, 0.023), big_flap_point(opened, s + 0.012, 0.023)
            w = 0.040 - 0.010 * s
            quad(bm, [(xa, ra2, -w), (xa, ra2, w), (xb, rb2, w), (xb, rb2, -w)], "steel", both=True)
    if piece is None:
        radial(bm, BIG_FLAPS, seal, phase=TAU / BIG_FLAPS / 2)
    elif piece == "seal":
        seal(0)


def big_tail_angle(supersonic):
    """How far a tail flap leans out from straight back, radians: closed in at low speed, straight at speed."""
    return -math.radians(BIG_TAIL_IN) * (1.0 - supersonic)


def big_ejector(bm, supersonic=0.0, piece=None):
    """What moves with the tail flaps and is not one: the seal strip between each pair, riding inside them, and the link that ties each flap to the next so they float together."""
    xh, rh = BIG_TAIL_HINGE
    a = big_tail_angle(supersonic)
    length = xh - BIG_END

    def seal(j):
        r0 = BIG_SHROUD[0] - 0.003
        x1, r1 = xh - 0.97 * length * math.cos(a), rh - 0.012 + 0.97 * length * math.sin(a)
        quad(bm, [(xh, r0, -0.030), (xh, r0, 0.030), (x1, r1, 0.026), (x1, r1, -0.026)], "steel", both=True)
        d = 0.10 * length
        xk, rk = xh - d * math.cos(a), rh - 0.001 + d * math.sin(a)
        pipe(bm, [(xk, rk, -0.014), (xk, rk, 0.014)], 0.003, 5, "lip")                    # the link between neighbouring flaps' lugs
    if piece is None:
        radial(bm, BIG_FLAPS, seal, phase=TAU / BIG_FLAPS / 2)
    else:
        seal(0)             # one seal on its own, at the first flap's place: a rigid piece for the game level


def rig_big(coll, name, m):
    """
    The large engine's nozzle, all of it on one swivel. Over 240 frames: the primary opens for
    afterburner (1 to 36); the whole nozzle vectors up, down, left and right (48 to 156); meanwhile
    the blow-in doors, open at low speed, shut and the tail flaps open out straight as it goes
    supersonic (60 to 110) and back (150 to 200); the primary closes (168 to 204).
    """
    yaw, pitch = swivel(coll, f"{name}: nozzle", m @ Matrix.Translation((BIG_PIVOT, 0.0, 0.0)))
    gimbal_keys(yaw, pitch, BIG_GIMBAL, 48)
    centre = Matrix.Translation((-BIG_PIVOT, 0.0, 0.0))

    def about_pivot(build):
        def shifted(bm, value):
            build(bm, value)
            move(bm, 0, centre)
        return shifted
    fb = bmesh.new()
    big_frame(fb)
    move(fb, 0, centre)
    frame = new_object(f"{name}: nozzle frame", fb, coll)
    frame.parent = pitch
    opening = [(1, 0.0), (36, 1.0), (168, 1.0), (204, 0.0), (FRAMES, 0.0)]
    speeding = [(1, 0.0), (60, 0.0), (110, 1.0), (150, 1.0), (200, 0.0), (FRAMES, 0.0)]
    if game():
        # Rigid pieces only, each moved by a driver off one control: what the game's code will do.
        primary = ejector = control(coll, name, m, {"open": opening, "supersonic": speeding})
        made = [yaw, pitch, frame, primary]
        rb = bmesh.new()
        big_primary(rb, 0.0, "ring")
        move(rb, 0, centre)
        ring = new_object(f"{name}: nozzle ring", rb, coll)
        ring.parent = pitch
        drive(ring, primary, "open", lambda o: big_ring_x(o) - big_ring_x(0.0), axis=0, path="location")
        made.append(ring)
        ring_pin = (big_ring_x(0.0), BIG_RING[0])
        link_mesh = piece_mesh(f"{name}: nozzle link", lambda b: big_primary(b, 0.0, "link"), ring_pin)
        seal_mesh = piece_mesh(f"{name}: nozzle seal", lambda b: big_primary(b, 0.0, "seal"), BIG_HINGE)
        tail_mesh = piece_mesh(f"{name}: nozzle tail seal", lambda b: big_ejector(b, 1.0, "seal"), BIG_TAIL_HINGE)
        gap = TAU / BIG_FLAPS / 2
        for i in range(BIG_FLAPS):
            a = TAU * i / BIG_FLAPS
            made.append(hinged(coll, f"{name}: nozzle link {i + 1:02d}", link_mesh, ring, centre @ seat(a, ring_pin), primary, "open",
                               lambda o: big_link_angle(o) - big_link_angle(0.0)))
            made.append(hinged(coll, f"{name}: nozzle seal {i + 1:02d}", seal_mesh, pitch, centre @ seat(a + gap, BIG_HINGE), primary, "open",
                               lambda o: big_flap_angle(0.0) - big_flap_angle(o)))
            made.append(hinged(coll, f"{name}: nozzle tail seal {i + 1:02d}", tail_mesh, pitch, centre @ seat(a + gap, BIG_TAIL_HINGE), ejector, "supersonic",
                               big_tail_angle))
    else:
        primary, k_open = keyed_mesh(coll, f"{name}: nozzle primary", about_pivot(big_primary), "open", pitch, None, middle=True)
        ejector, k_fast = keyed_mesh(coll, f"{name}: nozzle ejector", about_pivot(big_ejector), "supersonic", pitch, None, middle=True)
        keys(k_open, "value", None, opening)
        keys(k_fast, "value", None, speeding)
        made = [yaw, pitch, frame, primary, ejector]
    flap = hand_master(BIG_FLAP, big_flap, (-7.6, -1.0, 0.3), "")
    tail = hand_master(BIG_TAIL, big_tail_flap, (-7.6, -2.0, 0.3), "")
    door = hand_master(BIG_DOOR, big_door, (-7.6, -3.0, 0.3), "")

    def copies(master, tag, count, hinge, owner, key_name, f):
        for k in range(count):
            h = bpy.data.objects.new(f"{name}: {tag} {k + 1:02d} hinge", None)
            h.empty_display_type, h.empty_display_size = "PLAIN_AXES", 0.02
            coll.objects.link(h)
            h.parent = pitch
            h.matrix_local = centre @ seat(TAU * k / count, hinge)
            ob = bpy.data.objects.new(f"{name}: {tag} {k + 1:02d}", flap_mesh(master))
            coll.objects.link(ob)
            ob.parent = h
            drive(ob, owner, key_name, f)
            made.extend([h, ob])
    copies(flap, "nozzle flap", BIG_FLAPS, BIG_HINGE, primary, "open", lambda o: big_flap_angle(0.0) - big_flap_angle(o))
    copies(tail, "nozzle tail flap", BIG_FLAPS, BIG_TAIL_HINGE, ejector, "supersonic", big_tail_angle)
    copies(door, "nozzle door", BIG_DOORS, (BIG_DOOR_X[0], BIG_SHROUD[1]), ejector, "supersonic", lambda o: -math.radians(BIG_DOOR_OPEN) * (1.0 - o))
    # six vectoring struts in three pairs: a barrel that aims and a rod that slides, as on the small engine
    for k, (foot_a, head_a) in enumerate(BIG_STRUTS):
        foot = cyl(BIG_STRUT_FOOT[0], BIG_STRUT_FOOT[1], math.radians(foot_a))
        head = cyl(BIG_STRUT_HEAD[0] + 0.012, BIG_STRUT_HEAD[1], math.radians(head_a))
        aim = bpy.data.objects.new(f"{name}: nozzle strut {k + 1} end", None)
        aim.empty_display_type, aim.empty_display_size = "SPHERE", 0.012
        coll.objects.link(aim)
        aim.parent = pitch
        aim.location = head - Vector((BIG_PIVOT, 0.0, 0.0))
        length = (head - foot).length
        bb, rb = bmesh.new(), bmesh.new()
        strut_barrel(bb, BIG_STRUT_BARREL)
        strut_rod(rb, length)
        barrel = new_object(f"{name}: nozzle strut {k + 1} barrel", bb, coll, m @ Matrix.Translation(foot))
        c = barrel.constraints.new("DAMPED_TRACK")
        c.target, c.track_axis = aim, "TRACK_Y"
        rod = new_object(f"{name}: nozzle strut {k + 1} rod", rb, coll, m @ Matrix.Translation(foot))
        c = rod.constraints.new("STRETCH_TO")
        c.target, c.rest_length, c.volume = aim, length, "NO_VOLUME"
        made += [aim, barrel, rod]
    return made


ENGINES["bigjet"] = (big_core, big_exhaust, big_casing, BIG_LEN, BIG_STATIONS, BIG_END, BIG_SCALE, "2W")
ENGINES["bigjet_huge"] = (big_core, big_exhaust, big_casing, BIG_LEN, BIG_STATIONS, BIG_END, 1.5 * BIG_SCALE, "3W")      # the same engine at 3 m
RIGS = {"turbojet": rig_turbojet, "combined": rig_combined, "bigjet": rig_big, "hybrid": rig_hybrid, "hybrid_small": rig_hybrid, "hybrid_large": rig_hybrid, "hybrid_huge": rig_hybrid, "bigjet_huge": rig_big,
        "combined_huge": cc_as("combined_huge", rig_combined),
        "combined_small": cc_as("combined_small", rig_combined), "combined_large": cc_as("combined_large", rig_combined)}


def engine(coll, origin, name, casing="full", opened=0.0, scale=None, kind="turbojet", lod="bake"):
    """Builds an engine at one level of detail: sets LOD for as long as its meshes are being made, then puts it back."""
    global LOD
    LOD = lod
    try:
        return engine_at(coll, origin, name, casing, opened, scale, kind)
    finally:
        LOD = "bake"


def engine_at(coll, origin, name, casing, opened, scale, kind):
    """
    An engine as objects: core, nozzle (the fixed part of its exhaust), casing, and for the turbojet
    and the combined engine the moving parts on their swivels, animated. casing: "full", "cut" or None.
    """
    core, exhaust, shell, length, stations, _, own_scale, width = ENGINES[kind]
    m = Matrix.Translation(origin) @ Matrix.Scale(scale or own_scale, 4)
    made = []
    for part, fn in (("core", core), ("nozzle", lambda b: exhaust(b, opened))):
        bm = bmesh.new()
        fn(bm)
        made.append(new_object(f"{name}: {part}", bm, coll, m))
    if kind in RIGS:
        made += RIGS[kind](coll, name, m)
    if casing:
        bm = bmesh.new()
        shell(bm, casing == "cut")
        made.append(new_object(f"{name}: casing", bm, coll, m))
        # where the game's connectors go: a 1W stack node on each end face, and the hard points
        marks = [(f"stack front {width}", (0.0, 0.0, 0.0), "CIRCLE", CASING_R), (f"stack back {width}", (-length, 0.0, 0.0), "CIRCLE", CASING_R)]
        for x in stations:
            for tag, y, z in (("top", 0.0, CASING_R), ("left", CASING_R, 0.0), ("right", -CASING_R, 0.0)):
                marks.append((f"mount {tag} x={x:g}", (x, y, z), "PLAIN_AXES", 0.12))
        for tag, at, how, size in marks:
            e = bpy.data.objects.new(f"{name}: connector {tag}", None)
            e.empty_display_type, e.empty_display_size = how, size
            e.matrix_world = m @ Matrix.Translation(at) @ Matrix.Rotation(math.radians(90.0), 4, "Z")
            coll.objects.link(e)
            made.append(e)
    return made


# ---------------------------------------------------------------- the intakes: phase 6
# Outlet at x = 0, opening toward +X. R is the outlet's outside radius; each returns the outlet's
# outline for the duct as (half width, half height, power).

def intake_pitot(bm, R):
    """
    Subsonic. A thin rounded lip (highlight to throat area 1.19), a throat 0.69 of the outlet's
    area, the face raked 12 degrees so the top leads, and a ring of blow-in doors behind the lip
    that open for more air at low speed.
    """
    L = 2.2 * R
    n0 = len(bm.verts)
    revolve(bm, [(0.0, R), (0.10 * R, R), (0.55 * L, R), (0.80 * L, 0.985 * R), (0.93 * L, 0.94 * R), (0.985 * L, 0.885 * R),
                 (L, 0.845 * R), (0.985 * L, 0.805 * R), (0.90 * L, 0.775 * R), (0.50 * L, 0.82 * R), (0.0, DUCT_WALL * R)],
            40, ["stripe", "paint", "paint", "paint", "lip", "lip", "lip", "lip", "dark", "dark"])
    rake = math.tan(math.radians(12.0))
    for i, v in enumerate(bm.verts):
        if i >= n0 and v.co.x > 0.55 * L:
            v.co.x += rake * v.co.z * (v.co.x - 0.55 * L) / (0.45 * L)
    for j in range(8):
        a = TAU * j / 8 + TAU / 16
        sector_block(bm, 0.30 * L, 0.47 * L, R - 0.01 * R, R + 0.012 * R, a - math.radians(13.0), a + math.radians(13.0), 3, "alloy")
    return (R, R, 2.0)


def intake_cone(bm, R):
    """
    Supersonic. A sharp cowl lip and a 25 degree shock cone whose tip stands 1.07 R ahead of the
    lip, a bleed band on the cone's shoulder, three swept struts and a probe on the tip.
    """
    L = 2.4 * R
    xt = L + 1.07 * R
    revolve(bm, [(0.0, R), (0.10 * R, R), (0.60 * L, R), (0.92 * L, 0.92 * R), (L, 0.90 * R), (0.80 * L, 0.865 * R), (0.0, DUCT_WALL * R)],
            40, ["stripe", "paint", "paint", "lip", "lip", "dark"])
    revolve(bm, [(0.25 * R, 0.0), (0.60 * R, 0.22 * R), (1.08 * R, 0.36 * R), (L - 0.60 * R, 0.47 * R), (L - 0.15 * R, 0.50 * R),
                 (L + 0.10 * R, 0.45 * R), (xt - 0.22 * R, 0.102 * R), (xt, 0.0)], 28, ["paint", "paint", "paint", "dark", "stripe", "stripe", "steel"])
    rod(bm, xt - 0.03 * R, xt + 0.40 * R, 0.0, 0.0, 0.014 * R, 4, "steel")

    def strut(j):
        hexa(bm, [(0.95 * R, 0.30 * R, -0.035 * R), (0.95 * R, 0.30 * R, 0.035 * R), (1.60 * R, 0.40 * R, 0.012 * R), (1.60 * R, 0.40 * R, -0.012 * R)],
             [(0.70 * R, 0.915 * R, -0.030 * R), (0.70 * R, 0.915 * R, 0.030 * R), (1.25 * R, 0.90 * R, 0.010 * R), (1.25 * R, 0.90 * R, -0.010 * R)], "alloy")
    radial(bm, 3, strut, phase=TAU / 12)
    return (R, R, 2.0)


def intake_ramp(bm, R, mirror=False):
    """
    Supersonic, two-dimensional: a box 1.43 R wide and 2 R tall with the top lip leading. Under the
    top lip an 8 degree ramp, then a 15 degree one down to the throat (0.79 of the capture area), a
    bleed slot, and a ramp back up into the duct. The inboard wall runs forward as a splitter plate
    and stands 0.16 R off the body on a wedge that parts the slow air along the body's skin.
    """
    s = -1.0 if mirror else 1.0
    h, w = R, 0.715 * R
    ts, tt = (1 - DUCT_WALL) * w, (1 - DUCT_WALL) * h
    top, low = 4.6 * R, 3.0 * R
    # outboard wall, raked, with two stiffeners; inboard wall carried forward as the splitter plate
    y0, y1 = sorted((s * (w - ts), s * w))
    prism(bm, [(0.0, -h), (low, -h), (top, h), (0.0, h)], "y", y0, y1, "paint")
    for z in (-0.36 * R, 0.36 * R):
        ya, yb = sorted((s * w, s * (w + 0.022 * R)))
        box(bm, 0.45 * R, 2.5 * R + 0.8 * (z + 0.36 * R), ya, yb, z - 0.035 * R, z + 0.035 * R, "paint")
    y0, y1 = sorted((-s * (w - ts), -s * w))
    prism(bm, [(0.0, -h), (low - 0.4 * R, -h), (top - 0.4 * R, h), (0.0, h)], "y", y0, y1, "paint")
    prism(bm, [(low - 0.4 * R, -h), (low + 0.35 * R, -h), (top + 0.45 * R, 0.55 * h), (top + 0.30 * R, h), (top - 0.4 * R, h)], "y", y0, y1, "lip")
    # the top: first ramp as a sharp wedge from the lip, second ramp to the throat, then back up into the duct
    a, b = -(w - ts), w - ts
    prism(bm, [(top, h), (3.5 * R, h - 0.155 * R), (3.5 * R, h)], "y", -w, w, "paint")
    prism(bm, [(3.5 * R, h), (3.5 * R, h - 0.155 * R), (2.7 * R, h - 0.37 * R), (2.5 * R, h - 0.37 * R), (2.5 * R, h)], "y", a, b, "alloy")
    prism(bm, [(2.5 * R, h), (2.5 * R, h - 0.37 * R), (1.0 * R, h - tt), (1.0 * R, h)], "y", a, b, "alloy")
    prism(bm, [(1.0 * R, h), (1.0 * R, h - tt), (0.0, h - tt), (0.0, h)], "y", a, b, "alloy")
    box(bm, 0.0, 3.5 * R, -w, w, h - 0.002 * R, h + 0.006 * R, "paint")
    box(bm, 2.52 * R, 2.68 * R, a + 0.05 * R, b - 0.05 * R, h - 0.376 * R, h - 0.36 * R, "dark")
    for x in (1.75 * R, 2.0 * R, 2.25 * R):
        box(bm, x, x + 0.14 * R, -0.5 * w, 0.5 * w, h + 0.004 * R, h + 0.016 * R, "dark")
    # the bottom skin and its sharp lip
    prism(bm, [(0.0, -h), (low, -h), (low - 0.45 * R, -h + tt), (0.0, -h + tt)], "y", -w, w, "paint")
    # the diverter wedge between the splitter plate and the body
    gap = 0.16 * R
    wedge = [(3.3 * R, -s * (w + gap / 2)), (0.3 * R, -s * w), (0.3 * R, -s * (w + gap))]
    prism(bm, wedge, "z", -0.8 * h, 0.8 * h, "stripe")
    # the frame where the duct takes over
    f = 0.025 * R
    for (ya, yb, za, zb) in ((-w - f, w + f, h, h + f), (-w - f, w + f, -h - f, -h), (w, w + f, -h, h), (-w - f, -w, -h, h)):
        box(bm, -0.03 * R, 0.12 * R, ya, yb, za, zb, "stripe")
    return (w, h, 10.0)


CHIN_POINTS = 32              # points round a chin intake's section
CHIN_GAP = 0.16               # the boundary-layer gap between its splitter plate and the body, in outlet radii


def chin_section(R, mouth, scale=1.0, n=None):
    """
    A chin intake's cross-section, as (across, up) points. mouth 0 is the round outlet, 1 the mouth:
    half as wide again as the outlet, nearly flat along the top where it lies under the body, and
    deep and round along the bottom. That curved lower lip is the "smile".
    """
    n = n or sides_for(CHIN_POINTS)
    half = R * (1.0 + 0.25 * mouth)
    top, bottom = R * (1.0 - 0.66 * mouth), R * (1.0 - 0.28 * mouth)
    p_top, p_bottom = 2.0 + 3.0 * mouth, 2.0 + 0.3 * mouth
    pts = []
    for k in range(n):
        a = TAU * k / n
        c, sn = math.cos(a), math.sin(a)
        c, sn = (0.0 if abs(c) < 1e-12 else c), (0.0 if abs(sn) < 1e-12 else sn)
        p = p_top if sn >= 0 else p_bottom
        pts.append((scale * half * math.copysign(abs(c) ** (2.0 / p), c), scale * (top if sn >= 0 else bottom) * math.copysign(abs(sn) ** (2.0 / p), sn)))
    return pts


def chin_top(R):
    """How far above its own axis a chin intake's splitter plate stands, and how far the body's skin is above that."""
    return 1.05 * R * (1.0 - 0.66), CHIN_GAP * R


def intake_chin(bm, R):
    """
    A chin intake, as under an F-16 (owner, 2026-11-24: "can you make a curved air intake? F16
    style?"). Fixed, for speeds up to about Mach 2: a normal-shock intake with no moving ramp.

    - a wide curved mouth, flat on top and deep below, with a rounded lip all round;
    - the face raked 8 degrees so the top leads;
    - the top lip carried forward as a splitter plate, standing CHIN_GAP radii off the body on a
      wedge that parts the slow air creeping along the body's skin;
    - one upright strut inside the mouth, stiffening the flat top against the round bottom;
    - a diffuser that turns the wide mouth into the round outlet the duct takes over.

    Outlet at x = 0, radius R, opening toward +X. The body it hangs under is above it (+Z): the mouth
    and its diverter lie under the body's skin, and the round back end is sunk into the body, as the
    duct behind it must be to reach the engine.
    """
    L = 3.2 * R
    n = sides_for(CHIN_POINTS)
    # (station, how far toward the mouth's shape, scale): outside from the outlet forward, round the lip, inside back to the outlet
    rings = [(0.0, 0.0, 1.0), (0.10 * R, 0.02, 1.0), (0.35 * L, 0.35, 1.0), (0.70 * L, 0.82, 1.02), (L - 0.20 * R, 1.0, 1.05), (L - 0.06 * R, 1.0, 1.035),
             (L, 1.0, 0.985), (L - 0.06 * R, 1.0, 0.935), (L - 0.32 * R, 1.0, 0.90), (0.55 * L, 0.60, 0.91), (0.25 * L, 0.20, 0.92), (0.0, 0.0, DUCT_WALL)]
    mats = ["stripe", "paint", "paint", "paint", "lip", "lip", "lip", "lip", "dark", "dark", "dark"]
    n0 = len(bm.verts)
    made = [[bm.verts.new((x, y, z)) for y, z in chin_section(R, mouth, scale, n)] for x, mouth, scale in rings]
    for i, (a, b) in enumerate(zip(made, made[1:])):
        for k in range(n):
            bm.faces.new((a[k], a[(k + 1) % n], b[(k + 1) % n], b[k])).material_index = SLOTS.index(mats[i])
    rake = math.tan(math.radians(8.0))
    for i, v in enumerate(bm.verts):
        if i >= n0 and v.co.x > 0.6 * L:
            v.co.x += rake * v.co.z * (v.co.x - 0.6 * L) / (0.4 * L)
    top, gap = chin_top(R)
    wide = 1.25 * R
    # the splitter plate: the top lip carried forward, its front corners cut back
    plate = [(L - 0.30 * R, -0.98 * wide), (L + 0.30 * R, -0.80 * wide), (L + 0.50 * R, -0.40 * wide), (L + 0.50 * R, 0.40 * wide), (L + 0.30 * R, 0.80 * wide), (L - 0.30 * R, 0.98 * wide)]
    prism(bm, plate, "z", top - 0.035 * R, top, "lip")
    # the diverter wedge between the plate and the body, point forward
    prism(bm, [(L + 0.20 * R, 0.0), (1.2 * R, 0.55 * wide), (1.2 * R, -0.55 * wide)], "z", top, top + gap, "stripe")
    # Behind the wedge nothing fills the gap: from about two fifths of the way back the intake's own
    # skin, swelling toward its round outlet, rises through the body's underside and is buried in it.
    # the strut inside the mouth
    hexa(bm, [(L - 0.10 * R, -0.022 * R, -0.60 * R), (L - 0.10 * R, 0.022 * R, -0.60 * R), (L - 0.02 * R, 0.022 * R, 0.30 * R), (L - 0.02 * R, -0.022 * R, 0.30 * R)],
         [(L - 0.75 * R, -0.008 * R, -0.66 * R), (L - 0.75 * R, 0.008 * R, -0.66 * R), (L - 0.70 * R, 0.008 * R, 0.33 * R), (L - 0.70 * R, -0.008 * R, 0.33 * R)], "alloy")
    return (R, R, 2.0)


CHIN = "Chin intake"          # the owner's hand-edited chin intake, in the collection HAND_MADE
CHIN_MASTER_R = 0.5           # it is the 1 m intake: outlet radius 0.5, outlet at its own x = 0


def chin_master():
    """
    The hand-edited chin intake, if there is one. Owner, 2026-11-24: "i modified this one to be a bit
    better, can we use this instead? 'Intake: chin 1 m'". It was taken out of the rebuilt collection
    into HAND_MADE under the name CHIN; every chin intake in the scene is now a copy of its mesh,
    scaled to size. intake_chin() below is only what it was first made from.
    """
    return bpy.data.objects.get(CHIN)


# The owner's hand-edited intakes, in the collection HAND_MADE: kind: (master's name, the outlet radius it was made at).
# Owner, 2026-11-24: "i also made 'Intake: ramp 2 m' improved a bit can we use that for all sizes?"
HAND_INTAKES = {"chin": (CHIN, CHIN_MASTER_R), "ramp": ("Ramp intake", 1.0)}


def ramp_reach(R):
    """
    How far a ramp intake's body side stands from its own axis: where the body's skin has to be.
    Read from the owner's ramp where there is one. The ramp as first generated stood its splitter
    plate 0.16 R off the body on a diverter wedge; the owner's has neither, so its own inboard wall
    lies on the body.
    """
    master_name, master_r = HAND_INTAKES["ramp"]
    master = bpy.data.objects.get(master_name)
    if master is None:
        return (0.715 + 0.16) * R
    return -min(v.co.y for v in master.data.vertices) * R / master_r


CHIN_BODY = 2.0               # the body a chin intake hangs under, in outlet radii: its mouth's top is hollowed to it


def chin_rise(R):
    """How far above its own axis the body's underside lies over a chin intake's mouth: the top of its diverter."""
    master = chin_master()
    if master is None:
        top, gap = chin_top(R)
        return top + gap
    # The mouth's top is hollowed to a body CHIN_BODY times the outlet's radius (bean_chin_intake.py).
    # The body's lowest line stands this far up: as low as it goes without any point of the mouth end inside it.
    body = CHIN_BODY * CHIN_MASTER_R
    front = [v.co.z - (body - math.sqrt(max(body * body - v.co.y ** 2, 0.0))) for v in master.data.vertices
             if v.co.x > 0.72 * 3.2 * CHIN_MASTER_R and abs(v.co.y) < body]
    return max(front) * R / CHIN_MASTER_R


def master_outline(master, k, n=None):
    """
    The outline of a hand-edited intake's back end, where the duct takes over, as n points at the
    same angles round the intake's axis as section() uses, scaled by k. Read from the mesh: the hull
    of its points at x = 0, cut by a ray at each angle. Made the same on both sides of the centre
    plane, so a pair of ducts still mirror each other.
    """
    n = n or DUCT_POINTS
    pts = sorted({(round(v.co.y, 6), round(v.co.z, 6)) for v in master.data.vertices if abs(v.co.x) < 1e-4})

    def turn(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lower, upper = [], []
    for p in pts:
        while len(lower) >= 2 and turn(lower[-2], lower[-1], p) <= 0:
            lower.pop()
        lower.append(p)
    for p in reversed(pts):
        while len(upper) >= 2 and turn(upper[-2], upper[-1], p) <= 0:
            upper.pop()
        upper.append(p)
    hull = lower[:-1] + upper[:-1]
    out = []
    for i in range(n):
        a = TAU * i / n
        c, sn = math.cos(a), math.sin(a)
        best = 0.0
        for (y0, z0), (y1, z1) in zip(hull, hull[1:] + hull[:1]):
            den = c * (z1 - z0) - sn * (y1 - y0)
            if abs(den) < 1e-12:
                continue
            t = (y0 * (z1 - z0) - z0 * (y1 - y0)) / den
            u = (y0 * sn - z0 * c) / den
            if t > 0 and -1e-9 <= u <= 1 + 1e-9:
                best = max(best, t)
        out.append((best * c, best * sn))
    even = []
    for i in range(n):
        y, z = out[i]
        ym, zm = out[(n // 2 - i) % n]
        even.append((k * (y - ym) / 2.0, k * (z + zm) / 2.0))
    return even


def intake_outline(kind, R):
    """
    An intake's outlet outline for the duct: (half width, half height, power), or a list of points
    where the owner's hand-edited intake has a back end no such curve fits (the chin intake's is a
    circle flattened along the top).
    """
    master_name, master_r = HAND_INTAKES.get(kind, (None, 1.0))
    master = bpy.data.objects.get(master_name) if master_name else None
    if master is not None:
        k = R / master_r
        back = [v.co for v in master.data.vertices if abs(v.co.x) < 1e-4]
        if kind == "ramp":
            return (k * max(abs(q.y) for q in back), k * (max(q.z for q in back) - min(q.z for q in back)) / 2.0, 10.0)
        return master_outline(master, k)
    return (0.715 * R, R, 10.0) if kind == "ramp" else (R, R, 2.0)


def place_intake(coll, name, kind, R, matrix, mirror=False):
    """
    Puts an intake in the scene: a scaled copy of the hand-edited mesh where there is one, a generated
    mesh otherwise. A ramp intake's splitter plate is on one side, so the copy for the other side of
    a pair is the same mesh turned over in Y.
    """
    master_name, master_r = HAND_INTAKES.get(kind, (None, 1.0))
    master = bpy.data.objects.get(master_name) if master_name else None
    if master is not None:                  # the owner's intakes are game-weight meshes already: they serve at both levels
        ob = bpy.data.objects.new(name, master.data)
        k = R / master_r
        ob.matrix_world = matrix @ Matrix.Diagonal((k, -k if mirror else k, k, 1.0))
        coll.objects.link(ob)
        return ob
    bm = bmesh.new()
    intake(bm, kind, R, mirror)
    return new_object(name, bm, coll, matrix)


def game_intake(coll, name, kind, R, matrix):
    """An intake at the game level: sets LOD for as long as its mesh is being made, then puts it back."""
    global LOD
    LOD = "game"
    try:
        return place_intake(coll, name, kind, R, matrix)
    finally:
        LOD = "bake"


def intake(bm, kind, R, mirror=False):
    if kind == "ramp":
        return intake_ramp(bm, R, mirror)
    if kind == "chin":
        return intake_chin(bm, R)
    return (intake_pitot if kind == "pitot" else intake_cone)(bm, R)


# ---------------------------------------------------------------- the duct: phase 7

def smooth(t):
    return t * t * (3.0 - 2.0 * t)


def section(half_y, half_z, power, n=DUCT_POINTS):
    """A superellipse: power 2 is an ellipse, 10 a rectangle with tight corners."""
    pts = []
    for k in range(n):
        a = TAU * k / n
        c, s = math.cos(a), math.sin(a)
        # A cosine that should be zero comes out near 1e-16, and a high power's root turns that into
        # a tenth of a millimetre: enough to make a pair of ducts not quite mirror each other.
        c, s = (0.0 if abs(c) < 1e-12 else c), (0.0 if abs(s) < 1e-12 else s)
        pts.append((half_y * math.copysign(abs(c) ** (2.0 / power), c), half_z * math.copysign(abs(s) ** (2.0 / power), s)))
    return pts


def half_disc(radius, sgn, n=DUCT_POINTS):
    """
    Half of the casing's front face, for one of two ducts: the half circle on the sgn side of the
    centre plane and the straight edge along that plane, as n points at the same angles round the
    half's own middle as section() uses. The two halves together are the whole face, so two ducts
    leave the engine as one round pipe with a wall down the middle and part as they go.
    Returns the points relative to the half's middle, and that middle's offset from the engine's axis.
    """
    mid = 4.0 * radius / (3.0 * math.pi)
    pts = []
    for k in range(n):
        a = TAU * k / n
        c, s = math.cos(a), math.sin(a)
        b = mid * c
        t_arc = -b + math.sqrt(b * b - mid * mid + radius * radius)
        t = t_arc if c >= -1e-9 else min(t_arc, -mid / c)
        pts.append((sgn * t * c, t * s))
    if sgn < 0:
        pts = [pts[(n // 2 - k) % n] for k in range(n)]
    return pts, sgn * mid


def area(pts):
    return 0.5 * abs(sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(pts, pts[1:] + pts[:1])))


def duct(bm, start, start_pts, end, end_shape, roll, joined=0.0):
    """
    The loft from the engine end to the intake end, with an inside skin so the engine's face shows
    down it.

    Both ends face along +X: the path is a cubic with both end tangents along X. The section blends
    point by point from start_pts to end_shape = (half width, half height, power) and turns about
    the path by `roll` radians, all of it by the intake end. `joined` is how far the duct runs
    straight on at the engine's own shape first: for two ducts, how long they stay one pipe.
    Returns the outside rings, the frame at the intake end, and each station's area.
    """
    p0, p1 = Vector(start), Vector(end)
    lead = max(0.0, min(joined, 0.6 * (p1.x - p0.x)))
    q0 = p0 + Vector((lead, 0.0, 0.0))
    reach = max(0.5, p1.x - q0.x)
    m0 = m1 = Vector((0.9 * reach, 0.0, 0.0))
    end_pts = list(end_shape) if isinstance(end_shape, list) else section(*end_shape)
    outer, inner, areas, frame = [], [], [], None
    Y, Z = Vector((0, 1, 0)), Vector((0, 0, 1))

    def ring(c, right, up, pts, k=1.0):
        return [bm.verts.new(c + right * (y * k) + up * (z * k)) for y, z in pts]

    if lead > 1e-6:
        outer.append(ring(p0, Y, Z, start_pts))
        inner.append(ring(p0, Y, Z, start_pts, DUCT_WALL))
    for i in range(DUCT_STATIONS):
        t = i / (DUCT_STATIONS - 1)
        h00, h10, h01, h11 = 2 * t ** 3 - 3 * t ** 2 + 1, t ** 3 - 2 * t ** 2 + t, -2 * t ** 3 + 3 * t ** 2, t ** 3 - t ** 2
        c = h00 * q0 + h10 * m0 + h01 * p1 + h11 * m1
        d = (6 * t ** 2 - 6 * t) * q0 + (3 * t ** 2 - 4 * t + 1) * m0 + (-6 * t ** 2 + 6 * t) * p1 + (3 * t ** 2 - 2 * t) * m1
        tan = d.normalized()
        right = Z.cross(tan).normalized()
        up = tan.cross(right).normalized()
        s = smooth(t)
        a = roll * s
        r2, u2 = right * math.cos(a) + up * math.sin(a), -right * math.sin(a) + up * math.cos(a)
        mixed = [(y0 + (y1 - y0) * s, z0 + (z1 - z0) * s) for (y0, z0), (y1, z1) in zip(start_pts, end_pts)]
        areas.append(area(mixed))
        outer.append(ring(c, r2, u2, mixed))
        if i % 2 == 0 or i == DUCT_STATIONS - 1:
            inner.append(ring(c, r2, u2, mixed, DUCT_WALL))
        frame = (c, tan, r2, u2)
    n = DUCT_POINTS
    for rings, mat, turn in ((outer, "paint", False), (inner, "dark", True)):
        m = SLOTS.index(mat)
        for a, b in zip(rings, rings[1:]):
            for k in range(n):
                vs = (a[k], a[(k + 1) % n], b[(k + 1) % n], b[k])
                bm.faces.new(tuple(reversed(vs)) if turn else vs).material_index = m
    return [[v.co.copy() for v in r] for r in outer], frame, areas


# No fairing between two ducts. One was built (a strip top and bottom and a closing wall over the
# notch where the ducts part) and the owner had it taken off every intake, 2026-11-24: "we can also
# remove 'C twin cone: duct fairing' for all of the intakes". The ducts meet along the engine's
# centre plane and part cleanly; the body they are built into covers the notch.


def assembly(coll, name, origin, kind, length, side, up, roll_deg, twin, joined=0.0, body=None, engine_kind="turbojet"):
    """
    An engine with its duct or two ducts and the intake on each. body: a stack's radius to show in
    outline, running forward of the engine. Lengths are in the engine's own numbers: for an engine
    drawn at half size everything here is scaled up with it, so its 1 m intake is a 2 m one.
    """
    o = Vector(origin)
    k = ENGINES[engine_kind][6]
    grow = Matrix.Scale(k, 4)
    made = engine(coll, o, name, kind=engine_kind)
    R = TWIN_R if twin else CASING_R
    note, rings = "", {}
    for sgn in ((1.0, -1.0) if twin else (1.0,)):
        tag = "" if not twin else (" left" if sgn > 0 else " right")
        shape = intake_outline(kind, R)
        bm = bmesh.new()
        if twin:
            start_pts, off = half_disc(CASING_R, sgn)
            start = (0.0, off, 0.0)
        else:
            start_pts, start = section(CASING_R, CASING_R, 2.0), (0.0, 0.0, 0.0)
        outer, (c, tan, right, upv), areas = duct(bm, start, start_pts, (length, sgn * side, up), shape, sgn * math.radians(roll_deg), joined)
        rings[sgn] = outer
        if sgn > 0:
            # the joint band where the duct, or the pair of them, meets the casing
            revolve(bm, [(0.0, CASING_R), (0.0, CASING_R + 0.012), (0.09, CASING_R + 0.012), (0.09, CASING_R)], 48, "stripe")
            note = f"duct area {min(areas) / areas[0]:.2f} to {max(areas) / areas[0]:.2f} of the engine end's"
        made.append(new_object(f"{name}: duct{tag}", bm, coll, Matrix.Translation(o) @ grow))
        m = Matrix((tan, right, upv)).transposed().to_4x4()
        m.translation = c
        made.append(place_intake(coll, f"{name}: {kind} intake{tag}", kind, R, Matrix.Translation(o) @ grow @ m, mirror=sgn < 0))
    if body:
        ghost(coll, f"{name}: body outline", o + Vector((0.0, 0.0, 0.0)), body * k, (length + 2.5) * k, forward=True)
    text = f"{name}\nlength {length * k:g} m, side {side * k:g} m, up {up * k:g} m, roll {roll_deg:g} deg, {'two ducts' if twin else 'one duct'}"
    if twin:
        text += f", joined for {joined * k:g} m"
    label(coll, name, o + Vector((ENGINES[engine_kind][5] * k - 0.4, -0.3, 0.0)), text + "\n" + note, right=True)
    return made


def label(coll, name, at, text, right=False):
    # No text in the scene. Owner, 2026-11-24: "can you remove all of the text?" The calls stay, since
    # what each one says is the note on what stands there; nothing is made from them.
    return
    cu = bpy.data.curves.new("Label " + name, "FONT")
    cu.body = text
    cu.size = 0.22
    if right:
        cu.align_x = "RIGHT"
    ob = bpy.data.objects.new("Label " + name, cu)
    ob.location = at
    cu.materials.append(material("label"))
    coll.objects.link(ob)


def ghost(coll, name, at, radius, length, forward=False):
    """An outline for scale: wire only. It runs back from `at`, or forward of it."""
    bm = bmesh.new()
    x0, x1 = (length, 0.0) if forward else (0.0, -length)
    revolve(bm, [(x1, 0.0), (x1, radius), (x0, radius), (x0, 0.0)], 24, "ghost")
    ob = new_object(name, bm, coll, Matrix.Translation(at))
    ob.display_type = "WIRE"
    ob.hide_render = True
    return ob


def tris(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def rescue(collections):
    """
    Anything in the collections a build clears that the last build did not put there is the owner's: a
    copy pulled aside to look at, a cutter they have drawn. It is moved to HAND_MADE, where it stays,
    before anything is cleared. (The owner works in these collections while builds go on: 2026-11-25
    they fixed a flap in place and said cutters would follow.) Returns the names moved.
    """
    scene = bpy.context.scene
    known = set(json.loads(scene["jet_built"])) if "jet_built" in scene.keys() else None
    hand = bpy.data.collections.get(HAND_MADE)
    if hand is None:
        hand = bpy.data.collections.new(HAND_MADE)
        scene.collection.children.link(hand)
    moved = []
    for coll in collections:
        for ob in list(coll.objects):
            # with no record yet: whatever does not carry a generated name ("engine: part"), or is a numbered copy of one
            mine = ob.name in known if known is not None else (": " in ob.name and not re.search(r"\.\d{3}$", ob.name))
            if mine:
                continue
            world = ob.matrix_world.copy()
            ob.parent = None
            ob.animation_data_clear()
            ob.matrix_world = world
            if ob.data is not None and ob.data.users > 1:
                ob.data = ob.data.copy()                 # its own mesh: the generated one it shared is about to go
            coll.objects.unlink(ob)
            if ob.name not in hand.objects:
                hand.objects.link(ob)
            moved.append(ob.name)
    return moved


def adopt_cutters():
    """
    The owner's new cutters, found and named. Any mesh that is not one of the generator's (not in the
    collections it builds or the baked copies, not a hand-made master, not a copy of a generated
    piece) and stands within 4 m of a hybrid engine is taken for a cutter for its nozzle: renamed
    HY_CUTTER + a number, moved to HAND_MADE, and shown as wire so it stops hiding the nozzle it cuts.
    To stop one being used, rename it or move it away. Returns the names given.
    """
    hand = bpy.data.collections.get(HAND_MADE)
    if hand is None:
        return []
    masters = {PETAL, THROAT_FLAP, EXIT_FLAP, BIG_FLAP, BIG_TAIL, BIG_DOOR, CHIN, "Ramp intake", "Chin intake (flat top)", HY_FLAP_MASTER}
    off_limits = {COLLECTION, GAME_COLLECTION, "Jet engine baked"}
    taken = {ob.name for ob in bpy.data.objects if ob.name.startswith(HY_CUTTER)}
    named = []
    for ob in list(bpy.context.scene.objects):
        if ob.type != "MESH" or ob.name in masters or ": " in ob.name or ob.name.startswith(HY_CUTTER):
            continue
        if any(c.name in off_limits for c in ob.users_collection):
            continue
        if min((Vector(r) - ob.matrix_world.translation).length for r in HY_ROWS) > 4.0:
            continue
        n = 1
        while f"{HY_CUTTER} {n}" in taken:
            n += 1
        ob.name = f"{HY_CUTTER} {n}"
        taken.add(ob.name)
        for c in list(ob.users_collection):
            c.objects.unlink(ob)
        hand.objects.link(ob)
        ob.display_type, ob.hide_render = "WIRE", True
        named.append(ob.name)
    return named


HUGE_ROWS = (("hybrid_huge", "Hybrid huge engine", -78.0), ("combined_huge", "Combined huge engine", -86.0), ("bigjet_huge", "Big engine 3m", -96.0))


def build():
    if bpy.context.mode != "OBJECT":
        raise RuntimeError("Blender is not in Object Mode; leave Edit Mode first")
    coll = bpy.data.collections.get(COLLECTION)
    if coll is None:
        coll = bpy.data.collections.new(COLLECTION)
        bpy.context.scene.collection.children.link(coll)
    rescued = rescue([c for c in (coll, bpy.data.collections.get(GAME_COLLECTION)) if c is not None])
    rescued += [f"{name} (taken as a cutter)" for name in adopt_cutters()]
    for ob in list(coll.objects):
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        if data is not None and data.users == 0:
            (bpy.data.meshes if isinstance(data, bpy.types.Mesh) else bpy.data.curves).remove(data)
    game_coll = bpy.data.collections.get(GAME_COLLECTION)
    if game_coll is None:
        game_coll = bpy.data.collections.new(GAME_COLLECTION)
        bpy.context.scene.collection.children.link(game_coll)
    for ob in list(game_coll.objects):
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        if isinstance(data, bpy.types.Mesh) and data.users == 0:
            bpy.data.meshes.remove(data)
    for text in [ob for ob in bpy.data.objects if ob.type == "FONT" and any(c.name in (COLLECTION, HAND_MADE) for c in ob.users_collection)]:
        curve = text.data
        bpy.data.objects.remove(text, do_unlink=True)
        if curve.users == 0:
            bpy.data.curves.remove(curve)
    for group in (bpy.data.actions, bpy.data.shape_keys):
        for block in list(group):
            if block.users == 0:
                group.remove(block)
    scene = bpy.context.scene
    scene.frame_start, scene.frame_end, scene.render.fps = 1, FRAMES, FPS

    # the engine three ways, then the two real engines it is proportioned from, scaled to a 1 m casing
    engine(coll, Vector((0.0, 0.0, 0.0)), "Engine", "full", 0.0)
    label(coll, "engine", Vector((0.5, -0.3, 0.0)), "Turbojet: supersonic, afterburning. Casing 1W3H (1.000 m x 3 m), 4.18 m over all\nplay the timeline: nozzle opens 0.55 to 0.75 m, vectors 10 degrees each way, closes")
    engine(coll, Vector((0.0, -2.2, 0.0)), "Engine cutaway", "cut", 0.0)
    label(coll, "cutaway", Vector((0.5, -2.5, 0.0)), "The same, casing cut away over a quarter")
    engine(coll, Vector((0.0, -4.4, 0.0)), "Engine bare", None, 0.0)
    label(coll, "bare", Vector((0.5, -4.7, 0.0)), "The engine without its casing")
    ghost(coll, "Reference: J79 at 1 m", Vector((0.0, -6.6, 0.0)), 0.5, 5.30 / 0.98)
    label(coll, "j79", Vector((0.5, -6.9, 0.0)), "GE J79 scaled to 1 m across: 5.41 m long")
    ghost(coll, "Reference: F100 at 1 m", Vector((0.0, -8.4, 0.0)), 0.5, 4.85 / 1.18)
    label(coll, "f100", Vector((0.5, -8.7, 0.0)), "P&W F100 scaled to 1 m across: 4.11 m long")

    # the other two engine types, each whole, cut away and bare
    rows = (("turbofan", "Fan engine", -11.5, "Turbofan: subsonic, efficient. Casing 1W2H (1.000 m x 2 m), 2.62 m over all\ncold air out past the saw-toothed lip, hot core out round the plug"),
            ("combined", "Combined engine", -18.5, "Combined cycle: fuel with air, or fuel with liquid oxygen. Casing 1W3H, 3.58 m over all\nplay the timeline: bells vector 5 degrees each way, burner shutters close for rocket mode"))
    for kind, name, y, text in rows:
        engine(coll, Vector((0.0, y, 0.0)), name, "full", 0.0, kind=kind)
        label(coll, name, Vector((0.5, y - 0.3, 0.0)), text)
        engine(coll, Vector((0.0, y - 2.2, 0.0)), name + " cutaway", "cut", 0.0, kind=kind)
        label(coll, name + " cut", Vector((0.5, y - 2.5, 0.0)), "The same, casing cut away over a quarter")
        engine(coll, Vector((0.0, y - 4.4, 0.0)), name + " bare", None, 0.0, kind=kind)
        label(coll, name + " bare", Vector((0.5, y - 4.7, 0.0)), "The same without its casing")

    # the large engine, whole, cut away and bare, and the GE4 it is proportioned from, scaled to 2 m
    big_text = ("Large turbojet, after the GE4: supersonic cruise. Casing 2W7H (2.000 m x 7 m), 9.24 m over all\n"
                "play the timeline: primary nozzle opens, then blow-in doors shut and tail flaps open out as it goes supersonic")
    for tag, y, how, text in (("Big engine", -28.0, "full", big_text), ("Big engine cutaway", -32.5, "cut", "The same, casing cut away over a quarter"),
                              ("Big engine bare", -37.0, None, "The same without its casing")):
        engine(coll, Vector((0.0, y, 0.0)), tag, how, 0.0, kind="bigjet")
        label(coll, tag, Vector((0.6, y - 0.4, 0.0)), text)
    ghost(coll, "Reference: GE4 at 2 m", Vector((0.0, -41.5, 0.0)), 1.0, 8.33 / 1.80 * 2.0)
    label(coll, "ge4", Vector((0.6, -41.9, 0.0)), "GE GE4 scaled to 2 m across: 9.26 m long")

    # the dual-mode engine's other two sizes, and the hybrid: each whole and cut away (the hybrid bare as well)
    for kind, name, y, gap, bare in (("combined_small", "Combined small engine", -46.0, 1.4, False), ("combined_large", "Combined large engine", -50.0, 3.4, False),
                                     ("hybrid", "Hybrid engine", -57.0, 2.2, True),
                                     ("hybrid_small", "Hybrid small engine", -66.0, 1.4, False), ("hybrid_large", "Hybrid large engine", -70.0, 3.4, False)):
        engine(coll, Vector((0.0, y, 0.0)), name, "full", 0.0, kind=kind)
        engine(coll, Vector((0.0, y - gap, 0.0)), name + " cutaway", "cut", 0.0, kind=kind)
        if bare:
            engine(coll, Vector((0.0, y - 2 * gap, 0.0)), name + " bare", None, 0.0, kind=kind)

    # the 3 m engines, each whole only: they are the 2 m ones larger, and those are shown cut away above
    for kind, name, y in HUGE_ROWS:
        engine(coll, Vector((0.0, y, 0.0)), name, "full", 0.0, kind=kind)

    # The game meshes: one of each engine, whole, in its own collection, 11 m ahead of its bake source
    # (the same row, so the pair is easy to compare). They animate the same way.
    for kind, tag, y in (("turbojet", "Game turbojet", 0.0), ("turbofan", "Game turbofan", -11.5), ("combined", "Game combined", -18.5), ("bigjet", "Game large", -28.0),
                         ("combined_small", "Game combined small", -46.0), ("combined_large", "Game combined large", -50.0), ("hybrid", "Game hybrid", -57.0),
                         ("hybrid_small", "Game hybrid small", -66.0), ("hybrid_large", "Game hybrid large", -70.0),
                         ("hybrid_huge", "Game hybrid huge", -78.0), ("combined_huge", "Game combined huge", -86.0), ("bigjet_huge", "Game large 3m", -96.0)):
        engine(game_coll, Vector((GAME_AHEAD, y, 0.0)), tag, "full", 0.0, kind=kind, lod="game")

    # the intake family: three kinds, each at 0.5, 1 and 2 m outlets
    texts = {"pitot": "Pitot intake: subsonic\nrounded lip, face raked 12 degrees, blow-in doors",
             "cone": "Shock cone intake: supersonic\n25 degree cone, sharp lip, bleed band, probe",
             "ramp": "Ramp intake: supersonic, 1.43 x 2 outlet radii\ntwo ramps, bleed slot, splitter plate and diverter",
             "chin": "Chin intake: fixed, to about Mach 2, as under an F-16\ncurved mouth, rounded lip, splitter plate and diverter, one strut"}
    for row, kind in enumerate(("pitot", "cone", "ramp", "chin")):
        y = 3.5 + 3.4 * (row % 3)
        ahead = 13.0 * (row // 3)           # the fourth kind stands in a second block, ahead of the first row
        for x, R in ((ahead, 0.25), (ahead + 2.4, 0.5), (ahead + 6.2, 1.0)):
            place_intake(coll, f"Intake: {kind} {2 * R:g} m", kind, R, Matrix.Translation(Vector((x, y, 0.0))))
        label(coll, "intake " + kind, Vector((-0.6, y - 0.1, 0.0)), texts[kind] + "\noutlets 0.5 m, 1 m, 2 m", right=True)

    # The game intakes: one of each kind at the 1 m outlet, in the game collection, 26 m ahead of its
    # bake source. The other sizes are this mesh scaled. The chin and the ramp are the owner's meshes.
    for row, kind in enumerate(("pitot", "cone", "ramp", "chin")):
        game_intake(game_coll, f"Game intake: {kind}", kind, CASING_R, Matrix.Translation(Vector((GAME_INTAKES_AHEAD + 13.0 * (row // 3) + 2.4, 3.5 + 3.4 * (row % 3), 0.0))))

    # the duct's settings on three engines
    cheek = CASING_R + ramp_reach(TWIN_R)                  # a ramp intake's middle when its body side lies on a 1W body
    a = math.radians(20.0)
    assembly(coll, "A twin ramp on a 1W body", (0.0, 15.5, 0.0), "ramp", 4.4, round(cheek * math.cos(a), 3), round(cheek * math.sin(a), 3), 20.0, True,
             joined=0.5, body=CASING_R)
    assembly(coll, "B single pitot", (0.0, 20.0, 0.0), "pitot", 4.0, 0.0, 0.7, 0.0, False)
    assembly(coll, "C twin cone", (0.0, 24.5, 0.0), "cone", 3.2, 0.80, 0.0, 0.0, True, joined=0.0)
    assembly(coll, "D twin ramp laid flat", (0.0, 29.5, 0.0), "ramp", 4.0, 0.95, 0.0, 90.0, True, joined=0.3)
    # the large engine with the same intakes at twice the size: one shock cone straight ahead, and a pair of ramps on a 2W body
    assembly(coll, "E large engine, shock cone", (0.0, 37.0, 0.0), "cone", 3.0, 0.0, 0.0, 0.0, False, engine_kind="bigjet")
    assembly(coll, "F large engine, twin ramps on a 2W body", (0.0, 46.0, 0.0), "ramp", 4.4, round(cheek * math.cos(a), 3), round(cheek * math.sin(a), 3), 20.0, True,
             joined=0.5, body=CASING_R, engine_kind="bigjet")
    # A chin intake hung under a 2W body, the body its bean-shaped mouth is hollowed to: its top lies
    # on the body's underside from side to side, and the duct rises to the engine behind.
    assembly(coll, "G chin under a 2W body", (0.0, 55.0, 0.0), "chin", 5.0, 0.0, -(CHIN_BODY * CASING_R + chin_rise(CASING_R)), 0.0, False, body=CHIN_BODY * CASING_R)

    scene.frame_set(1)
    game_report = {}
    for ob in game_coll.objects:
        if ob.type == "MESH":
            game_report.setdefault(ob.name.split(":")[0], {})[ob.data.name] = tris(ob)
    report = {ob.name: tris(ob) for ob in coll.objects
              if ob.type == "MESH" and (ob.name.startswith(("Engine:", "Fan engine:", "Combined engine:", "Big engine:", "Combined small engine:", "Combined large engine:", "Hybrid engine:")) or ob.name.startswith("Intake:") or ob.name.startswith("A twin ramp on a 1W body: duct"))}
    hand_now = bpy.data.collections.get(HAND_MADE)
    if hand_now is not None and bpy.data.filepath:
        for ob in hand_now.objects:
            if ob.type == "MESH" and ": " not in ob.name:
                master_to_disk(ob)
    bpy.context.scene["jet_built"] = json.dumps([ob.name for ob in list(coll.objects) + list(game_coll.objects)])
    return {"owner's objects moved to the hand-made collection": rescued, "objects": len(coll.objects), "triangles": report, "game": game_report,
            "notes": [ob.data.body.split("\n")[-1] for ob in coll.objects if ob.type == "FONT" and ob.name[6:7] in "ABCDEFG" and ":" not in ob.name]}


RESULT = build()
print("jet engine:", RESULT)
