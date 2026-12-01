"""
Placeholder shapes for the jet engine, its air intakes and the procedural duct between them.

Owner, 2026-11-23: the engine is a fixed model like a rocket engine, the intake is a fixed model,
and the procedural part is the duct swept between them. "I'd make it so the engine always has a
duct, and it has procedural settings that lets it move in different directions, with symmetry mode
so 2 ducts are generated on that engine (for symmetric air intakes on that engine), as well as roll
of the intake so the intakes can conform better to the body shape." Then: "we'll need a way to make
the symmetric ones blend into each other", and "make a lowpoly engine on the inside as well with a
painted casing on the outside of the engine. make sure to account for the common diameters of KSA".

KSA's sizes (read from the stock part files, Content/Core/Core*Assets.xml): a part's width class
"1W" is 1 m across, "2W" 2 m, "3W" 3 m, with HalfW 0.5 m and QuarterW 0.25 m for small things;
heights "1H" are 1 m. Stack connectors carry the diameter as their Scale. So:

  - the engine's painted casing is exactly 1W: 1.000 m across, 3 m long (1W3H), a stack face at
    each end, so it sits in line with a stock 1 m stack and inside a 2W or 3W fuselage;
  - the duct leaves the casing at the casing's own outside diameter, flush with its paint;
  - a single duct's round intake is 1W at its outlet as well, so the whole run is one 1 m body;
  - two ducts each carry half the air: their intakes are 0.70 m round or HalfW (0.5 m) wide boxes.
    Those hang on a fuselage's side, not in a stack, so they follow the air they need, not a class.
  - other engine sizes (HalfW, 2W) are this model scaled; nothing here depends on the size.

What this builds, all in the collection "Jet placeholders" (rebuilt on every run, nothing else in
the file is touched):

  - the engine alone, its casing cut away over a quarter so the low-poly engine inside shows;
  - the intakes alone (ramp, pitot, shock cone), with a stock 1W tank's outline for scale;
  - three assembled examples showing the duct's settings: length, sideways and upward offset of the
    intake end, roll of the intake end, and the two-duct symmetry mode.

Axes are the game's for a part of this mod: +X forward, +Z up, +Y to the side, metres. The
casing's front face is at x = 0 and the engine runs back along -X. An intake's outlet is at its own
x = 0 and it opens toward +X.

The duct here is the same loft the game mod will make at run time, so its numbers (stations,
points round, the section's blend from the engine end to the intake's outlet) are the ones to
carry over to the C# generator.

Run in the open Blender over the MCP (object mode), or headless:
    blender -b <file.blend> --python blender/build_jet_placeholders.py
"""
import math

import bmesh
import bpy
from mathutils import Matrix, Vector

COLLECTION = "Jet placeholders"
W1 = 1.0                      # KSA's 1W, metres across
CASING_R = W1 / 2             # the painted casing's outside
CASING_IN = CASING_R - 0.022  # and inside
CASING_LEN = 3.0              # 3H
DUCT_POINTS = 28              # points round a duct section
DUCT_STATIONS = 26            # sections along a duct
TWIN_R = 0.35                 # outside radius at the outlet of each of two round intakes
RAMP_W, RAMP_H = 0.50, 0.70   # a ramp intake's box: HalfW wide

MATERIALS = {"paint": (0.86, 0.86, 0.84), "stripe": (0.09, 0.09, 0.10), "steel": (0.42, 0.44, 0.47), "hot": (0.30, 0.24, 0.20),
             "dark": (0.05, 0.05, 0.06), "lip": (0.55, 0.56, 0.58), "label": (0.9, 0.75, 0.2), "ghost": (0.3, 0.6, 0.9)}
SLOTS = list(MATERIALS)


# ---------------------------------------------------------------- small mesh helpers

def material(key):
    name = "JetPH_" + key
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
    m.diffuse_color = (*MATERIALS[key], 1.0)
    m.metallic = 0.7 if key in ("steel", "hot", "lip") else 0.0
    m.roughness = 0.45 if key != "paint" else 0.6
    return m


def new_object(name, bm, smooth, coll, matrix=None):
    """A mesh object from a bmesh whose faces carry a material index into SLOTS; unused slots are dropped."""
    bm.normal_update()
    used = sorted({f.material_index for f in bm.faces})
    remap = {old: new for new, old in enumerate(used)}
    for f in bm.faces:
        f.material_index = remap[f.material_index]
        f.smooth = smooth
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


def revolve(bm, profile, segments=24, mats="steel", start=0.0, sweep=2 * math.pi, cap_first=None, cap_last=None):
    """
    A profile of (x, radius) turned about the X axis. mats: one material for all of it, or one per
    profile segment. sweep under a full turn leaves the shape open (a cutaway).
    """
    full = sweep >= 2 * math.pi - 1e-6
    count = segments if full else segments + 1
    rings = []
    for x, r in profile:
        if r <= 1e-6:
            rings.append([bm.verts.new((x, 0.0, 0.0))])
        else:
            rings.append([bm.verts.new((x, r * math.cos(start + sweep * k / segments), r * math.sin(start + sweep * k / segments)))
                          for k in range(count)])
    for i, (a, b) in enumerate(zip(rings, rings[1:])):
        m = SLOTS.index(mats if isinstance(mats, str) else mats[i])
        for k in range(segments):
            k2 = (k + 1) % count
            if len(a) == 1 and len(b) == 1:
                continue
            if len(a) == 1:
                f = bm.faces.new((a[0], b[k2], b[k]))
            elif len(b) == 1:
                f = bm.faces.new((a[k], a[k2], b[0]))
            else:
                f = bm.faces.new((a[k], a[k2], b[k2], b[k]))
            f.material_index = m
    if cap_first and len(rings[0]) > 1:
        bm.faces.new(rings[0]).material_index = SLOTS.index(cap_first)
    if cap_last and len(rings[-1]) > 1:
        bm.faces.new(list(reversed(rings[-1]))).material_index = SLOTS.index(cap_last)


def prism(bm, poly, axis, lo, hi, mat="steel"):
    """A flat polygon pushed out along one axis: poly holds the other two coordinates, in axis order."""
    def at(p, d):
        if axis == "y":
            return (p[0], d, p[1])      # poly in (x, z)
        if axis == "z":
            return (p[0], p[1], d)      # poly in (x, y)
        return (d, p[0], p[1])          # poly in (y, z)
    a = [bm.verts.new(at(p, lo)) for p in poly]
    b = [bm.verts.new(at(p, hi)) for p in poly]
    n = len(poly)
    faces = [bm.faces.new(a), bm.faces.new(list(reversed(b)))]
    for k in range(n):
        faces.append(bm.faces.new((a[k], b[k], b[(k + 1) % n], a[(k + 1) % n])))
    for f in faces:
        f.material_index = SLOTS.index(mat)


def box(bm, x0, x1, y0, y1, z0, z1, mat="steel"):
    prism(bm, [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], "z", z0, z1, mat)


def fix_normals(bm):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])


# ---------------------------------------------------------------- the engine

def engine_core(coll, origin, name="Jet engine"):
    """
    The engine inside the casing, low-poly: what shows through the nozzle and when the casing is
    off. Everything is under 0.45 m radius, inside the casing's 0.478.
    """
    bm = bmesh.new()
    k = 0.90
    # front to back: inlet flange, compressor, combustor waist, turbine, afterburner pipe
    revolve(bm, [(-0.04, 0.47 * k), (-0.04, 0.50 * k), (-0.10, 0.50 * k), (-0.10, 0.46 * k), (-1.05, 0.46 * k), (-1.25, 0.40 * k),
                 (-1.80, 0.38 * k), (-1.95, 0.44 * k), (-2.25, 0.44 * k), (-2.35, 0.40 * k), (-2.95, 0.40 * k)], 24, "steel")
    for x, r in ((-0.45, 0.46), (-0.80, 0.46), (-1.25, 0.40), (-1.80, 0.38), (-2.10, 0.44), (-2.65, 0.40)):
        revolve(bm, [(x + 0.015, r * k), (x + 0.015, r * k + 0.025), (x - 0.015, r * k + 0.025), (x - 0.015, r * k)], 24, "steel")
    # accessory gearbox under the compressor, two pipes along the side
    box(bm, -0.95, -0.45, -0.17, 0.17, -0.455, -0.39)
    for y, z in ((0.30, 0.31), (-0.32, 0.29)):
        prism(bm, [(y + 0.02 * math.cos(a), z + 0.02 * math.sin(a)) for a in [j * math.pi / 3 for j in range(6)]], "x", -2.30, -0.30)
    # the fan: a dark disc, a spinner and blades
    revolve(bm, [(-0.07, 0.47 * k), (-0.07, 0.14)], 24, "dark")
    revolve(bm, [(-0.07, 0.14), (0.00, 0.11), (0.06, 0.06), (0.10, 0.0)], 16, "steel")
    for j in range(16):
        a = 2 * math.pi * j / 16
        c, s = math.cos(a), math.sin(a)
        pts = [(-0.065, 0.14, -0.018), (-0.065, 0.415, -0.045), (-0.025, 0.415, 0.045), (-0.025, 0.14, 0.018)]
        bm.faces.new([bm.verts.new((x, r * c - t * s, r * s + t * c)) for x, r, t in pts]).material_index = SLOTS.index("lip")
    # the afterburner pipe's inside as seen from behind, the turbine's exit cone and a flame-holder ring
    revolve(bm, [(-2.95, 0.385 * k), (-2.36, 0.385 * k)], 24, "dark", cap_last="dark")
    revolve(bm, [(-2.36, 0.20), (-2.62, 0.13), (-2.80, 0.0)], 12, "hot")
    revolve(bm, [(-2.66, 0.24), (-2.72, 0.27), (-2.66, 0.30)], 16, "hot")
    # the nozzle: sixteen flaps closing to a throat and opening a little, with an inner skin
    revolve(bm, [(-2.95, 0.40 * k), (-3.42, 0.30), (-3.66, 0.34), (-3.66, 0.325), (-3.42, 0.285), (-2.95, 0.385 * k)], 16, "hot")
    fix_normals(bm)
    return new_object(f"{name}: core", bm, False, coll, Matrix.Translation(origin))


def engine_casing(coll, origin, name="Jet engine", cutaway=False):
    """
    The painted casing: a 1W shell, 3 m long, white with a dark band at each end and a bare-metal
    boat-tail round the nozzle. Cut away over a quarter turn to show the engine when asked.
    """
    bm = bmesh.new()
    start, sweep = (math.radians(55.0), math.radians(270.0)) if cutaway else (0.0, 2 * math.pi)
    L = CASING_LEN
    profile = [(0.0, CASING_R), (-0.12, CASING_R), (-L + 0.55, CASING_R), (-L + 0.43, CASING_R), (-L + 0.30, CASING_R),
               (-L, 0.455), (-L, 0.44), (-L + 0.30, CASING_IN), (0.0, CASING_IN), (0.0, CASING_R)]
    mats = ["stripe", "paint", "stripe", "paint", "hot", "hot", "dark", "dark", "lip"]
    revolve(bm, profile, 32, mats, start, sweep)
    # two raised access panels and the mount pads: what a painted cowling has to break up the white
    for a0 in (math.radians(150.0), math.radians(205.0)):
        revolve(bm, [(-0.55, CASING_R), (-0.55, CASING_R + 0.008), (-1.45, CASING_R + 0.008), (-1.45, CASING_R)], 3, "paint", a0, math.radians(32.0))
    box(bm, -0.48, -0.36, -0.07, 0.07, CASING_R - 0.01, CASING_R + 0.05, "steel")
    box(bm, -2.26, -2.14, -0.07, 0.07, CASING_R - 0.01, CASING_R + 0.05, "steel")
    fix_normals(bm)
    return new_object(f"{name}: casing", bm, True, coll, Matrix.Translation(origin))


def engine(coll, origin, name="Jet engine", cutaway=False):
    return [engine_core(coll, origin, name), engine_casing(coll, origin, name, cutaway)]


# ---------------------------------------------------------------- the intakes (outlet at x = 0, opening toward +X)

def intake_ramp(bm, mirror=False):
    """A two-dimensional ramp intake: a raked box with sharp lips, a wedge under the top lip, a splitter plate inboard."""
    w, h, t = RAMP_W, RAMP_H, 0.022
    s = -1.0 if mirror else 1.0
    lip = 0.10
    # side walls: raked back from the top lip to the bottom, sharpened at the front
    side = [(0.0, -h / 2), (1.00, -h / 2), (1.62, h / 2), (0.0, h / 2)]
    for y0, y1 in ((w / 2 - t, w / 2), (-w / 2, -w / 2 + t)):
        prism(bm, side, "y", y0, y1, "paint")
    # top and bottom skins, each ending in a wedge-shaped lip
    prism(bm, [(0.0, h / 2 - t), (1.62 - lip, h / 2 - t), (1.64, h / 2), (0.0, h / 2)], "y", -w / 2, w / 2, "paint")
    prism(bm, [(0.0, -h / 2), (1.02, -h / 2), (1.00 - lip, -h / 2 + t), (0.0, -h / 2 + t)], "y", -w / 2, w / 2, "paint")
    # the compression ramp under the top lip, with a bleed slot behind its hinge line
    top = h / 2 - t
    prism(bm, [(1.60, top), (0.95, top - 0.19), (0.34, top - 0.11), (0.34, top)], "y", -w / 2 + t, w / 2 - t, "lip")
    box(bm, 0.50, 0.90, -w / 2 + 0.07, w / 2 - 0.07, h / 2, h / 2 + 0.004, "dark")
    # the splitter plate stands off the body on the inboard side, on a wedge that parts the slow air along the skin
    y = -s * (w / 2 + 0.09)
    lo, hi = min(y, y - s * 0.014), max(y, y - s * 0.014)
    box(bm, 0.12, 1.70, lo, hi, -h / 2, h / 2, "lip")
    wedge = [(1.30, -s * (w / 2 + 0.045)), (0.20, -s * w / 2), (0.20, y)]
    prism(bm, wedge if s > 0 else list(reversed(wedge)), "z", -h / 2 + 0.05, h / 2 - 0.05, "paint")
    fix_normals(bm)


def intake_pitot(bm, radius):
    """A plain round intake with a blunt lip: subsonic. radius is its outside at the outlet."""
    R, L = radius, 2.3 * radius
    revolve(bm, [(0.0, R), (0.70 * L, R), (0.90 * L, 0.975 * R), (0.975 * L, 0.93 * R), (L, 0.875 * R), (0.975 * L, 0.825 * R),
                 (0.80 * L, 0.84 * R), (0.0, 0.93 * R)], 32, ["paint", "paint", "lip", "lip", "lip", "dark", "dark"])
    fix_normals(bm)


def intake_cone(bm, radius):
    """A round intake with a sharp lip and a centre spike: supersonic. radius is its outside at the outlet."""
    R, L = radius, 2.6 * radius
    revolve(bm, [(0.0, R), (0.72 * L, R), (L, 0.90 * R), (0.74 * L, 0.875 * R), (0.0, 0.93 * R)], 32, ["paint", "lip", "dark", "dark"])
    revolve(bm, [(0.0, 0.0), (0.05 * L, 0.28 * R), (0.42 * L, 0.55 * R), (0.80 * L, 0.50 * R), (1.42 * L, 0.0)], 24,
            ["dark", "paint", "paint", "lip"])
    for j in range(3):
        a = 2 * math.pi * j / 3 + math.pi / 6
        c, sn = math.cos(a), math.sin(a)
        tt = 0.035 * R
        pts = [(0.28 * L, 0.45 * R, -tt), (0.28 * L, 0.90 * R, -tt), (0.58 * L, 0.90 * R, -tt), (0.58 * L, 0.45 * R, -tt),
               (0.28 * L, 0.45 * R, tt), (0.28 * L, 0.90 * R, tt), (0.58 * L, 0.90 * R, tt), (0.58 * L, 0.45 * R, tt)]
        v = [bm.verts.new((x, r * c - q * sn, r * sn + q * c)) for x, r, q in pts]
        for f in ((0, 1, 2, 3), (7, 6, 5, 4), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)):
            bm.faces.new([v[i] for i in f]).material_index = SLOTS.index("lip")
    fix_normals(bm)


def intake(bm, kind, radius, mirror=False):
    """Builds an intake and returns its outlet's outline for the duct: (half width, half height, power)."""
    if kind == "ramp":
        intake_ramp(bm, mirror)
        return (RAMP_W / 2, RAMP_H / 2, 6.0)
    (intake_pitot if kind == "pitot" else intake_cone)(bm, radius)
    return (radius, radius, 2.0)


# ---------------------------------------------------------------- the duct

def smooth(t):
    return t * t * (3.0 - 2.0 * t)


def section(half_y, half_z, power, n=DUCT_POINTS):
    """A superellipse: power 2 is an ellipse, 6 a rectangle with tightly rounded corners."""
    pts = []
    for k in range(n):
        a = 2 * math.pi * k / n
        c, s = math.cos(a), math.sin(a)
        pts.append((half_y * math.copysign(abs(c) ** (2.0 / power), c), half_z * math.copysign(abs(s) ** (2.0 / power), s)))
    return pts


def half_disc(radius, sgn, n=DUCT_POINTS):
    """
    Half of the casing's front face, for one of two ducts: the half circle on the sgn side of the
    centre plane and the straight edge along that plane, as n points taken at the same angles round
    the half's own middle as section() uses, so the loft's points line up with the intake end's.
    The two halves together are the whole face, so two ducts leave the engine as one round pipe
    with a wall down the middle and part from each other as they go.
    Returns the points relative to the half's middle, and that middle's offset from the engine's axis.
    """
    mid = 4.0 * radius / (3.0 * math.pi)
    pts = []
    for k in range(n):
        a = 2 * math.pi * k / n
        c, s = math.cos(a), math.sin(a)          # a ray from the middle; y here is measured outward
        b = mid * c
        t_arc = -b + math.sqrt(b * b - mid * mid + radius * radius)     # the arc: |(mid + t c, t s)| = radius
        t = t_arc if c >= -1e-9 else min(t_arc, -mid / c)               # the straight edge: mid + t c = 0
        pts.append((sgn * t * c, t * s))
    if sgn < 0:
        pts = [pts[(n // 2 - k) % n] for k in range(n)]                 # the same way round as section()
    return pts, sgn * mid


def duct(bm, start, start_pts, end, end_shape, roll, joined=0.0):
    """
    The loft from the engine end to the intake end.

    start, end: centres of the two ends. start_pts: the engine end's outline round its centre.
    Both ends face along +X, so the path leaves the engine straight and arrives at the intake
    straight (a cubic with both end tangents along X). The section blends, point by point, from
    start_pts to end_shape = (half width, half height, power), and turns about the path by `roll`
    (radians), all of it by the intake end. `joined` is how far, in metres, the duct runs straight
    on at the engine's own shape first: for two ducts, how long they stay one pipe before parting.
    Returns the frame at the intake end, for seating the intake.
    """
    p0, p1 = Vector(start), Vector(end)
    lead = max(0.0, min(joined, 0.6 * (p1.x - p0.x)))
    q0 = p0 + Vector((lead, 0.0, 0.0))
    reach = max(0.5, p1.x - q0.x)
    m0 = m1 = Vector((0.9 * reach, 0.0, 0.0))
    end_pts = section(*end_shape)
    rings, frame = [], None
    if lead > 1e-6:
        rings.append([bm.verts.new(p0 + Vector((0.0, y, z))) for y, z in start_pts])
    for i in range(DUCT_STATIONS):
        t = i / (DUCT_STATIONS - 1)
        h00, h10, h01, h11 = 2 * t ** 3 - 3 * t ** 2 + 1, t ** 3 - 2 * t ** 2 + t, -2 * t ** 3 + 3 * t ** 2, t ** 3 - t ** 2
        c = h00 * q0 + h10 * m0 + h01 * p1 + h11 * m1
        d = (6 * t ** 2 - 6 * t) * q0 + (3 * t ** 2 - 4 * t + 1) * m0 + (-6 * t ** 2 + 6 * t) * p1 + (3 * t ** 2 - 2 * t) * m1
        tan = d.normalized()
        right = Vector((0, 0, 1)).cross(tan).normalized()
        up = tan.cross(right).normalized()
        s = smooth(t)
        a = roll * s
        ca, sa = math.cos(a), math.sin(a)
        mixed = [(y0 + (y1 - y0) * s, z0 + (z1 - z0) * s) for (y0, z0), (y1, z1) in zip(start_pts, end_pts)]
        rings.append([bm.verts.new(c + right * (y * ca - z * sa) + up * (y * sa + z * ca)) for y, z in mixed])
        frame = (c, tan, right * ca + up * sa, -right * sa + up * ca)
    n = DUCT_POINTS
    paint = SLOTS.index("paint")
    for a, b in zip(rings, rings[1:]):
        for k in range(n):
            bm.faces.new((a[k], a[(k + 1) % n], b[(k + 1) % n], b[k])).material_index = paint
    return frame


def assembly(coll, name, origin, kind, length, side, up, roll_deg, twin, joined=0.0):
    """An engine with its duct or two ducts and the intake on each."""
    o = Vector(origin)
    made = engine(coll, o, name)
    for sgn in ((1.0, -1.0) if twin else (1.0,)):
        tag = "" if not twin else (" left" if sgn > 0 else " right")
        ibm = bmesh.new()
        shape = intake(ibm, kind, TWIN_R if twin else CASING_R, mirror=sgn < 0)
        bm = bmesh.new()
        if twin:
            start_pts, off = half_disc(CASING_R, sgn)
            start = (0.0, off, 0.0)
        else:
            start_pts, start = section(CASING_R, CASING_R, 2.0), (0.0, 0.0, 0.0)
        c, tan, right, upv = duct(bm, start, start_pts, (length, sgn * side, up), shape, sgn * math.radians(roll_deg), joined)
        fix_normals(bm)
        made.append(new_object(f"{name}: duct{tag}", bm, True, coll, Matrix.Translation(o)))
        m = Matrix((tan, right, upv)).transposed().to_4x4()
        m.translation = o + c
        made.append(new_object(f"{name}: {kind} intake{tag}", ibm, kind != "ramp", coll, m))
    text = f"{name}\nlength {length:g} m, side {side:g} m, up {up:g} m, roll {roll_deg:g} deg, {'two ducts' if twin else 'one duct'}"
    if twin:
        text += f", joined for {joined:g} m"
    label(coll, name, o + Vector((-3.7, -1.5 - (side if twin else 0.0), 0.0)), text)
    return made


def label(coll, name, at, text):
    cu = bpy.data.curves.new("Label " + name, "FONT")
    cu.body = text
    cu.size = 0.26
    ob = bpy.data.objects.new("Label " + name, cu)
    ob.location = at
    cu.materials.append(material("label"))
    coll.objects.link(ob)


def reference_tank(coll, at, width, height, name):
    """A stock tank's outline, for scale: wire only."""
    bm = bmesh.new()
    revolve(bm, [(height / 2, width / 2), (-height / 2, width / 2)], 24, "ghost", cap_first="ghost", cap_last="ghost")
    ob = new_object(name, bm, False, coll, Matrix.Translation(at))
    ob.display_type = "WIRE"
    ob.hide_render = True
    return ob


def build():
    if bpy.context.mode != "OBJECT":
        raise RuntimeError("Blender is not in Object Mode; leave Edit Mode first")
    coll = bpy.data.collections.get(COLLECTION)
    if coll is None:
        coll = bpy.data.collections.new(COLLECTION)
        bpy.context.scene.collection.children.link(coll)
    for ob in list(coll.objects):
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        if data is not None and data.users == 0:
            (bpy.data.meshes if isinstance(data, bpy.types.Mesh) else bpy.data.curves).remove(data)

    # the engine on its own, casing cut away, with a stock 1W tank ahead of it for scale
    engine(coll, Vector((-9.0, 0.0, 0.0)), "Jet engine alone", cutaway=True)
    reference_tank(coll, Vector((-8.0, 0.0, 0.0)), 1.0, 2.0, "Reference: stock 1W2H tank")
    label(coll, "engine", Vector((-12.9, -1.3, 0.0)),
          "Jet engine: painted casing 1W3H (1.000 m x 3 m), cut away here\nlow-poly engine inside, nozzle 0.66 m past the casing")
    rows = (("ramp", TWIN_R, "Ramp intake, HalfW wide (0.50 x 0.70 m)\nsupersonic, for two ducts"),
            ("pitot", TWIN_R, "Pitot intake 0.70 m\nsubsonic, for two ducts"),
            ("cone", TWIN_R, "Shock cone intake 0.70 m\nsupersonic, for two ducts"),
            ("pitot", CASING_R, "Pitot intake 1W (1.000 m)\nsubsonic, for one duct"),
            ("cone", CASING_R, "Shock cone intake 1W (1.000 m)\nsupersonic, for one duct"))
    for k, (kind, radius, text) in enumerate(rows):
        bm = bmesh.new()
        intake(bm, kind, radius)
        at = Vector((-9.0, 2.6 + 2.0 * k, 0.0))
        new_object(f"Intake alone: {kind} {2 * radius:.2f} m", bm, kind != "ramp", coll, Matrix.Translation(at))
        label(coll, f"intake {kind} {k}", at + Vector((-3.9, -0.25, 0.0)), text)

    # the duct's settings, shown on three engines
    assembly(coll, "A twin ramp", (0.0, 0.0, 0.0), "ramp", 4.6, 1.15, 0.25, 20.0, True, joined=0.6)
    assembly(coll, "B single pitot", (0.0, 6.5, 0.0), "pitot", 4.0, 0.0, 0.7, 0.0, False)
    assembly(coll, "C twin cone", (0.0, 12.0, 0.0), "cone", 3.0, 0.85, 0.0, 0.0, True, joined=0.0)
    report = {}
    for ob in coll.objects:
        if ob.type == "MESH" and (ob.name.startswith("Jet engine alone") or ob.name.startswith("Intake alone") or ob.name.startswith("A twin ramp: duct left")):
            report[ob.name] = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    return {"objects": len(coll.objects), "triangles": report}


RESULT = build()
print("jet placeholders:", RESULT)
