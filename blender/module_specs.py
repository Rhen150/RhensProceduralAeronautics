"""
The modules, as numbers (docs/parts/23_modules.md has the reasons): the frames, the half modules that
slot into them, the 1 m crew cabin and the inline cockpits. They are built by the cockpits' own
builder (build_cockpits.py), each in files of its own (cockpit_set.py), so a spec here has the same
keys a cockpit's has, with the few more that build_cockpits.py's header lists.

    K, L    frame, 2 m and 3 m         a ring at each end, a beam along each side, a spreader across each ring
    M, N    crew half, 2 m and 3 m     an upper half: cabin, windows, a door
    O, P    fuel half, 2 m and 3 m     a half with a tank in it, for the upper bay
    S, T    the same for the lower bay (in the belly tone, its filler up and its drain down)
    Q, R    gear half, 2 m and 3 m     a lower half: a bay, its doors, two of the twist gear
    H       crew cabin, 1 m            a whole cylinder
    F       inline cockpit, 1 m        a whole cylinder with the canopy on top
    I, J    inline cockpit, 2 m and 3 m, the top half only

HOW A FRAME AND ITS HALVES GO TOGETHER. A frame is as long as its body's modules: 2.5 m at 2 m,
3.3 m at 3 m (LENGTH). Its rings are RING long and BEAM deep; its beams, BEAM square, run along the
skin where the level split meets it. A half fills one side between the rings: its skin is the
body's own (flush with the rings), it stops GAP short of each ring and of the beams, and its flat
face lies level with the beams' faces. So in the FRAME'S coordinates (x from the frame's back face)
a half runs from RING + GAP to LENGTH - RING - GAP, and its flat is at z = +-(BEAM / 2 + GAP).
A half's OWN coordinates have x = 0 at its back end (HALF_X0 from the frame's back face), the
body's axis as their x axis, so a half placed in a frame is moved along x by HALF_X0 and nothing else.

PAINT. A module continues the lines of the cockpit of its diameter: the belly tone begins the same
angle round the body (BELLY), in that cockpit's own colours (PALETTES), which are the defaults until
the owner picks a scheme set. Unreviewed.
"""
import math

import cockpit_specs as S

RING, BEAM, GAP = 0.14, 0.10, 0.004
LENGTH = {1.0: 2.4, 2.0: 2.5, 3.0: 3.3}
HALF_X0 = RING + GAP
WALL = {1.0: 0.035, 2.0: 0.05, 3.0: 0.06}
BELLY = {1.0: 112.5, 2.0: 123.75, 3.0: 101.25}             # where the belly tone begins, degrees round from the top: A's, D's and E's
PALETTES = {                                               # A's, D's and E's own colours
    1.0: {"paint": ((0.36, 0.39, 0.42), 0.46), "paint2": ((0.50, 0.53, 0.56), 0.48)},
    2.0: {"paint": ((0.70, 0.70, 0.68), 0.44), "paint2": ((0.55, 0.56, 0.56), 0.5), "stripe": ((0.70, 0.17, 0.02), 0.45)},
    3.0: {"paint": ((0.20, 0.25, 0.30), 0.46), "paint2": ((0.48, 0.51, 0.53), 0.5), "stripe": ((0.72, 0.56, 0.05), 0.45)},
}
MESH = {1.0: (40, 144), 2.0: (48, 160), 3.0: (56, 192)}


def band_of(D, Lh):
    """
    The stripe every half of a diameter carries near each end, at the same stations and the same
    width whatever is in the half, so that an upper half over a lower one closes it into a ring
    (asked for by session b9's review of K to P, 2026-11-27: the fuel halves had it and the crew
    halves did not, which left half a ring under a plain top). It lies on the halves only, clear
    of the frame's rings by the 0.10 m it starts in from each end.

    Width: a third of what it first was (0.05 D: 0.10 m at 2 m, 0.15 m at 3 m). The owner, looking at
    the six schemes on the modules, 2026-11-27: "the orange and yellow stripes for most of them other
    than cockpits are too thick, lets make them about 1/3". So 33 mm at 2 m, 50 mm at 3 m. The
    cockpits' own bands are not touched.
    """
    w = 0.05 * D / 3.0
    return ((0.10, 0.10 + w), (Lh - 0.10 - w, Lh - 0.10))     # sections round the body: game, bake (the cockpits' of the same sizes)


def half_len(D):
    return LENGTH[D] - 2.0 * (RING + GAP)


def cylinder(D):
    R = 0.5 * D
    return lambda x: {"w": R, "zt": R, "zb": -R, "zc": 0.0, "nt": 2.0, "nb": 2.0}


def scheme_of(D, bands=()):
    """The cockpits' regions at this diameter: stripes between the given stations, the belly tone below its line, paint above."""
    def scheme(x, th):
        for a, b in bands:
            if a < x < b:
                return "stripe"
        return "paint2" if th > BELLY[D] else "paint"
    return scheme


def common(letter, D, L, title, name, display, blurb):
    n_game, n_bake = MESH[D]
    m = max(6, int(round(L / 0.12)))
    return {"name": letter, "title": title, "id": name, "display": display, "blurb": blurb, "D": D, "L": L, "wall": WALL[D],
            "n_game": n_game, "n_bake": n_bake, "m_game": max(4, m // 3), "m_bake": m, "nose_cluster": 1.0,
            "shape": cylinder(D), "scheme": scheme_of(D), "palette": dict(PALETTES[D]), "both_ends": True,
            "skin_breaks": [], "bands": [], "windows": [], "seats": [], "cabin": None, "floor": 0.0,
            "wants_pilot": False, "wants_mover": False}


# ---------------------------------------------------------------------------------------- K, L: the frames

def frame_solid(spec, lod, G, skin):
    """
    A frame's solid: a ring at each end, a beam each side between them, a spreader across each ring.
    Each is a closed solid of its own in the one mesh, butted against the next with the hidden end
    left open, so that no two faces lie in the same place: joined with booleans, the beams' outer
    faces and the rings' are the same cylinder, which is what booleans cut slivers from.
    """
    import bmesh
    from mathutils import Vector

    D, L = spec["D"], spec["L"]
    R, ri = 0.5 * D, 0.5 * D - BEAM
    n = spec["n_bake"] if lod == "bake" else spec["n_game"]
    # A ring's end faces and its bore are tagged in eight arcs: as one face each they unwrap as whole rings two
    # metres across with nothing in the middle, and the sheet came out a third used.
    arc = lambda th: int(8.0 * (th % (2.0 * math.pi)) / (2.0 * math.pi)) % 8
    inner_at = lambda th: G.tag("edge", cutter="structure", q=arc(th))
    back_at = lambda th: G.tag("rear", q=arc(th))
    front_at = lambda th: G.tag("rear", end="front", q=arc(th))
    inner = G.tag("edge", cutter="structure")
    bm = bmesh.new()
    P = lambda x, th, r: bm.verts.new((x, r * math.sin(th), r * math.cos(th)))

    def quad(pts, t):
        f = bm.faces.new(pts)
        f.material_index = t
        f.smooth = True

    for x0, x1, t0, t1 in ((0.0, RING, back_at, inner_at), (L - RING, L, inner_at, front_at)):       # the rings
        for j in range(n):
            a, b = 2.0 * math.pi * j / n, 2.0 * math.pi * (j + 1) / n
            m = 0.5 * (a + b)
            quad([P(x0, a, R), P(x1, a, R), P(x1, b, R), P(x0, b, R)], skin(0.5 * (x0 + x1), m))
            quad([P(x0, b, ri), P(x1, b, ri), P(x1, a, ri), P(x0, a, ri)], inner_at(m))
            quad([P(x0, a, ri), P(x0, a, R), P(x0, b, R), P(x0, b, ri)], t0(m))
            quad([P(x1, a, R), P(x1, a, ri), P(x1, b, ri), P(x1, b, R)], t1(m))
    d = math.asin(0.5 * BEAM / R)                           # the beams: flush with the skin, level with the split
    for mid in (0.5 * math.pi, 1.5 * math.pi):
        a, b = mid - d, mid + d
        xs = [RING + (L - 2 * RING) * i / 6 for i in range(7)]
        for x0, x1 in zip(xs, xs[1:]):
            for u, w in ((a, mid), (mid, b)):
                quad([P(x0, u, R), P(x1, u, R), P(x1, w, R), P(x0, w, R)], skin(0.5 * (x0 + x1), 0.5 * (u + w)))
                quad([P(x0, w, ri), P(x1, w, ri), P(x1, u, ri), P(x0, u, ri)], inner)
            quad([P(x0, a, ri), P(x1, a, ri), P(x1, a, R), P(x0, a, R)], inner)
            quad([P(x0, b, R), P(x1, b, R), P(x1, b, ri), P(x0, b, ri)], inner)
    h, reach = 0.5 * BEAM, ri + 0.012                       # the spreaders: across each ring's bore, a little into the ring each end
    for x0, x1 in ((0.006, RING - 0.006), (L - RING + 0.006, L - 0.006)):
        c = [Vector((x, y, z)) for x in (x0, x1) for y in (-reach, reach) for z in (-h, h)]
        for idx in ((0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6)):       # the four long faces; the ends are inside the ring
            quad([bm.verts.new(c[i]) for i in idx], inner)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-6)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def frame(letter, D):
    L = LENGTH[D]
    s = common(letter, D, L, f"module frame, {D:g} m", f"Frame{D:g}", f"MB-{D:g} Bay Frame",
               f"The frame of a modular bay: a ring at each end, a beam along each side. Two half modules (crew, landing gear or fuel) slot into it. Joins a {D:g} m body at both ends.")
    z = 0.5 * BEAM + GAP
    s.update({
        "solid": frame_solid, "tag": "Structural",
        "rings": [0.5 * RING, L - 0.5 * RING], "strakes": [(90, 0.0, L)],
        "skin_breaks": [RING, L - RING],
        # Every joint carries fuel ("fluid"): a fuel half slots into the frame, and KSA fills a tank, and feeds an
        # engine from it, only along joints that pass fuel. Without it the fuel halves launched empty (owner,
        # 2026-12-01: "the tanks didn't fill on launch", an MB-2 Fuel Half (lower)).
        "connectors": [{"key": "_stack_back", "pos": (0.0, 0.0, 0.0), "rot": (0.0, 0.0, math.pi), "fluid": True},
                       {"key": "_stack_front", "pos": (L, 0.0, 0.0), "rot": (0.0, 0.0, 0.0), "fluid": True},
                       {"key": "_bay_upper", "pos": (0.5 * L, 0.0, z), "rot": (0.0, -0.5 * math.pi, 0.0), "fluid": True},
                       {"key": "_bay_lower", "pos": (0.5 * L, 0.0, -z), "rot": (0.0, 0.5 * math.pi, 0.0), "fluid": True}],
    })
    return s


# ---------------------------------------------------------------------------------------- M, N: the crew halves

FLAT = 0.5 * BEAM + GAP                                    # a half's flat face, above (or below) the body's axis
DECK = 0.03                                                # the floor's thickness over it

# THE KITTEN, for doors. Read from the game's own files (Content/Core/Characters/Kitten/KSA_Cat.gltf and
# KittenHelmet/KSA_Cat_Helmet.gltf, 2026.11): the body is 0.70 m across, 0.57 deep and 1.06 tall; the helmet it
# wears outside is 0.81 across, 0.76 deep and 0.72 tall, so the helmet is what a door has to pass. The owner,
# 2026-11-27: "also make sure the doors are big enough for the kittens to get out". A door here is DOOR_CLEAR
# wide and at least as much from sill to head, measured straight across the opening (blender/egress_test.py
# moves the kitten through it and is the test; these numbers are only where the doors start from).
DOOR_CLEAR = 0.90


def skin_y(D, z):
    """Half the body's width at height z."""
    return math.sqrt(max((0.5 * D) ** 2 - z * z, 0.0))


def crew_half(letter, D, seats, windows, rings):
    """
    An upper half with a cabin: a floor on its flat, windows each side, and a door on the left at
    the front, hinged on its front edge so that it swings forward and stands out from the body.

    It was first hinged along its top edge, to swing up. The way-out test (egress_test.py) failed
    that on the 2 m half: a door is as thick as the wall, and one hinged on the outer skin at its top
    swings its thick upper edge 11 cm down into the opening, which left 0.64 m of the 0.76 a kitten's
    helmet needs. Hinged at the front the same thickness comes off the opening's length, which has it
    to spare. One that opened downward would lie on the frame's beam and the gear doors of the half below.

    The hinge is a straight line and the door's front edge is an arc of the body, so the line stands
    on the skin at the middle of the door's height and off it at the sill and the head, as the
    cockpits' side doors' hinges do.
    """
    R, Lh = 0.5 * D, half_len(D)
    s = common(letter, D, Lh, f"crew half, {D:g} m", f"CrewHalf{D:g}", f"MB-{D:g} Crew Half",
               f"A crew cabin for the upper bay of a {D:g} m frame. {len(seats)} kitten{'s' if len(seats) != 1 else ''}"
               f"{', lying down' if seats and seats[0].get('lying') else ''}. A door on the left that opens forward.")
    floor = FLAT + DECK
    z0, z1 = (0.10, 0.90) if D < 2.5 else (0.12, 1.05)     # the door, sill to head, in the side view
    xb = Lh - 0.15                                          # its front edge, short of the cabin's front wall
    xa = xb - DOOR_CLEAR
    ph = 0.5 * (math.asin(z0 / R) + math.asin(z1 / R))      # the middle of the door's height, as an angle up from level
    hy, hz = (R + 0.012) * math.cos(ph), (R + 0.012) * math.sin(ph)
    half = 0.5 * math.hypot(skin_y(D, z1) - skin_y(D, z0), z1 - z0)
    # lower end first: a mover turns left-handed about a -> b, which swings this door's back edge outward and forward
    hinge = ((xb, hy + half * math.sin(ph), hz - half * math.cos(ph)), (xb, hy - half * math.sin(ph), hz + half * math.cos(ph)))
    edge = math.degrees(math.acos(FLAT / R)) - 0.4          # how far round from the top the skin goes
    s.update({
        "trim": [{"co": (0.0, 0.0, FLAT), "no": (0.0, 0.0, -1.0), "name": "seat"}],
        "cabin": (0.07, Lh - 0.07), "floor": floor, "round": (-edge, edge),
        "windows": windows + [{"name": "doorwin", "view": "left1", "moving": True, "r": 0.07, "from": 0.2,
                               "pts": [(xa + 0.22, 0.40), (xb - 0.22, 0.40), (xb - 0.22, 0.40 + 0.30 * (D / 2.0)), (xa + 0.22, 0.40 + 0.30 * (D / 2.0))]}],
        "mover": {"name": "Hatch", "view": "left1", "from": 0.2, "r": 0.10, "pts": [(xa, z0), (xb, z0), (xb, z1), (xa, z1)],
                  "hinge": tuple(tuple(round(c, 4) for c in p) for p in hinge), "open_deg": 100.0},
        "scheme": scheme_of(D, band_of(D, Lh)), "bands": [x for b in band_of(D, Lh) for x in b],
        "seats": seats, "lights": [{"at": (0.5 * Lh, 0.0, floor + 0.62 * (R - floor))}],
        "rings": rings, "strakes": [(0, 0.0, Lh)],          # the rings: between the windows, clear of their frames
        "panels": [],
        "kit": {"style": "cabin"}, "tag": "Capsules", "wants_mover": True,
        "connectors": [{"key": "_bay", "pos": (0.5 * Lh, 0.0, FLAT), "rot": (0.0, 0.5 * math.pi, 0.0)}],
    })
    return s


def crew_m():
    D, Lh = 2.0, half_len(2.0)
    floor = FLAT + DECK
    win = lambda n, view, x: {"name": n, "view": view, "r": 0.08, "from": 0.2, "pts": [(x, 0.42), (x + 0.40, 0.42), (x + 0.40, 0.72), (x, 0.72)]}
    return crew_half("M", D, [{"eye": (0.72, 0.0, round(floor + 0.39, 3)), "role": "operator", "lying": True}],
                     [win("r1", "right1", 0.32), win("r2", "right1", 0.92), win("r3", "right1", 1.52), win("l1", "left1", 0.32)], [0.82, 1.42])


def crew_n():
    D, Lh = 3.0, half_len(3.0)
    floor = FLAT + DECK
    seats = [{"eye": (x, y, round(floor + 0.75, 3)), "role": "operator"} for x in (0.42, 1.14, 1.86) for y in (0.36, -0.36)]
    win = lambda n, view, x: {"name": n, "view": view, "r": 0.09, "from": 0.2, "pts": [(x, 0.62), (x + 0.46, 0.62), (x + 0.46, 1.00), (x, 1.00)]}
    return crew_half("N", D, seats,
                     # the windows: clear of the stripe at each end (0.10 to 0.25 m in), their frames too
                     [win("r1", "right1", 0.32), win("r2", "right1", 0.94), win("r3", "right1", 1.56), win("r4", "right1", 2.18),
                      win("l1", "left1", 0.32), win("l2", "left1", 0.94)], [0.86, 1.48])


# ---------------------------------------------------------------------------------------- O, P: the fuel halves

def fuel_half(letter, D, lower=False):
    """
    A half that is all tank: the body's skin, closed flat where it meets the frame, nothing inside to
    see. There are two of a diameter, one drawn for the upper bay and one for the lower (O and S at
    2 m, P and T at 3 m): turned over, an upper half would carry the upper paint under the body, where
    the cockpit of its diameter is in its belly tone, and its filler would hang underneath.

    Outside it carries the cockpits' kinds of detail and a tank's own: seams at two stations and
    along the body, an access panel each side, the stripe near each end that every half of its
    diameter has (band_of), two straps round it that hold the tank in the bay, a filler and a vent
    high on it and a drain low on it. The straps and fittings are relief in the bake with palette
    entries of their own (bare metal, the stripe colour for the filler's cap), so a paint scheme can
    tell them from the skin.

    The tank the game is given is a cylinder of the same volume as the half inside its wall (the
    stock tanks are written as cylinders, Content/Core/CoreFairingAGameData.xml), lying along the half.
    """
    R, Lh, wall = 0.5 * D, half_len(D), WALL[D]
    where = "lower" if lower else "upper"
    s = common(letter, D, Lh, f"fuel half, {D:g} m, {where}", f"FuelHalf{D:g}{'Lower' if lower else ''}", f"MB-{D:g} Fuel Half ({where})",
               f"A fuel tank for the {where} bay of a {D:g} m frame.")
    ri = R - wall
    zf = FLAT + wall                                        # the tank's own flat, inside the wall
    seg = ri * ri * math.acos(zf / ri) - zf * math.sqrt(ri * ri - zf * zf)       # the area of the tank's section
    length = Lh - 2.0 * wall
    volume = seg * length
    edge = math.degrees(math.acos(FLAT / R)) - 0.4
    up = -1.0 if lower else 1.0                             # which way this half's crest points
    crest = 180.0 if lower else 0.0
    bands = band_of(D, Lh)
    pz0, pz1 = 0.22 * R, 0.22 * R + 0.16 * D
    px0 = 0.5 * Lh - 0.11 * D
    panel = [(px0, pz0), (px0 + 0.22 * D, pz0), (px0 + 0.22 * D, pz1), (px0, pz1)]
    zc = zf + 0.42 * (ri - zf)
    # high on the half: the filler and the vent. Low on it: the drain. For an upper half "high" is its crest and
    # "low" its edges by the frame's beams; for a lower half it is the other way about.
    high, low = (22.0, edge - 9.0) if not lower else (180.0 - (edge - 14.0), 180.0 - 7.0)
    s.update({
        "trim": [{"co": (0.0, 0.0, up * FLAT), "no": (0.0, 0.0, -up), "name": "seat"}],
        "round": (crest - edge, crest + edge), "tag": "Fuel Tanks",
        "scheme": scheme_of(D, bands), "bands": [x for b_ in bands for x in b_],
        "rings": [round(Lh / 3.0, 3), round(2.0 * Lh / 3.0, 3)], "strakes": [(crest, 0.0, Lh), (crest - 45.0 if lower else 45.0, 0.0, Lh)],
        "panels": [{"pts": [(x, up * z) for x, z in panel], "r": 0.04}],
        "straps": [{"x": round(0.19 * Lh + 0.05, 3), "w": 0.03 * D, "h": 0.004, "mat": "bare"},
                   {"x": round(0.81 * Lh - 0.05, 3), "w": 0.03 * D, "h": 0.004, "mat": "bare"}],
        "fittings": [{"x": round(0.5 * Lh, 3), "deg": high, "r": 0.035 * D, "h": 0.006, "mat": "stripe", "bolts": 8},        # the filler
                     {"x": round(0.5 * Lh + 0.16 * D, 3), "deg": -high if not lower else 360.0 - high, "r": 0.016 * D, "h": 0.005, "mat": "bare", "bolts": 4},   # the vent
                     {"x": round(0.40 * Lh, 3), "deg": low, "r": 0.014 * D, "h": 0.004, "mat": "bare", "bolts": 4}],          # the drain
        "tank": {"at": (round(0.5 * Lh, 3), 0.0, round(up * zc, 3)), "length": round(length, 3),
                 "radius": round(math.sqrt(volume / (math.pi * length)), 3), "volume_m3": round(volume, 3)},
        "connectors": [{"key": "_bay", "pos": (0.5 * Lh, 0.0, up * FLAT), "rot": (0.0, up * 0.5 * math.pi, 0.0), "fluid": True}],
    })
    return s


# ---------------------------------------------------------------------------------------- H: the 1 m crew cabin

def crew_cabin():
    """
    The 1 m cabin (trial H1): a whole cylinder, two kittens lying one behind the other, head aft.

    Its way out is a hatch over the top, hinged along its right edge, and not the trial's 0.5 m
    door in the side. A kitten's helmet needs 0.76 m (crew_half's note); a body 1 m across has no
    side that wide, so the opening has to take in the top of it: 0.84 m across the body, which is
    112 degrees of its skin, and 0.95 m along it. The side windows sit under the hatch's edge.
    """
    D, L, R = 1.0, LENGTH[1.0], 0.5
    s = common("H", D, L, "crew cabin, 1 m", "CrewCabin1", "MB-1 Crew Cabin",
               "A crew cabin in a 1 m body: two kittens lying down, a hatch over the top. Joins a 1 m body at both ends.")
    floor = -0.32                                           # 0.785 m under the roof's inside: the helmet's 0.76 and a little (at -0.30 the way-out test read 0.75)
    hy = 0.42                                               # half the hatch's width
    hz = math.sqrt(R * R - hy * hy)
    xa, xb = 0.5 * L - 0.475, 0.5 * L + 0.475
    win = lambda n, x: {"name": n, "view": "left", "r": 0.06, "from": 0.2, "pts": [(x, -0.10), (x + 0.30, -0.10), (x + 0.30, 0.13), (x, 0.13)]}
    s.update({
        "cabin": (0.07, L - 0.07), "floor": floor, "scheme": lambda x, th: "paint2" if th > BELLY[D] else "paint",
        "windows": [win("a", 0.30), win("b", L - 0.60), win("c", 0.5 * L - 0.15),
                    {"name": "roof", "view": "top", "moving": True, "r": 0.06, "from": 0.2,
                     "pts": [(0.5 * L - 0.25, -0.16), (0.5 * L + 0.25, -0.16), (0.5 * L + 0.25, 0.16), (0.5 * L - 0.25, 0.16)]}],
        "mover": {"name": "Hatch", "view": "top", "from": 0.2, "r": 0.09, "pts": [(xa, -hy), (xb, -hy), (xb, hy), (xa, hy)],
                  # front end first: left-handed about a -> b lifts the hatch's left edge up and over to the right
                  "hinge": ((xb, -hy - 0.012 * hy / R, hz + 0.012 * hz / R), (xa, -hy - 0.012 * hy / R, hz + 0.012 * hz / R)), "open_deg": 110.0},
        "seats": [{"eye": (0.34, 0.0, round(floor + 0.39, 3)), "role": "operator", "lying": True},
                  {"eye": (1.36, 0.0, round(floor + 0.39, 3)), "role": "operator", "lying": True}],
        "lights": [{"at": (0.5 * L, 0.0, 0.30)}],
        # the side seam from BOTH joining faces to the first window each way: a strake stops at the first glass it
        # meets, and laid from the back alone it left the front face with no seam for the next part's to run into
        "rings": [0.12, L - 0.12], "strakes": [(90, 0.0, L), (90, L, 0.0), (180, 0.0, L)],
        "panels": [{"pts": [(0.5 * L + 0.55, -0.40), (0.5 * L + 0.85, -0.40), (0.5 * L + 0.85, -0.22), (0.5 * L + 0.55, -0.22)]}],
        "kit": {"style": "cabin", "lockers": False}, "tag": "Capsules", "wants_mover": True,
    })
    return s


# ---------------------------------------------------------------------------------------- F, I, J: the inline cockpits

# The Su-7 kind of canopy, in canopy units (inline_cockpit.py's numbers, the trials the owner was shown as F1 to F3):
# x from the canopy's own origin, heights above the body's top line. k scales its heights and widths, kx its lengths.
CANOPY_SCALE = {1.0: 0.9, 2.0: 1.0, 3.0: 1.3}
CAN = {"length": 3.40, "fairing": (0.10, 1.45), "bow_x": 2.20, "base_x": 3.05, "hump_h": 0.42, "hump_w": (0.16, 0.36), "sill": 0.01, "gap": 0.075,
       "rear": ((0.85, -0.05), (1.15, 0.80)), "bow": ((2.04, -0.05), (1.90, 0.80)), "front_x": 2.92, "post": ((1.90, 0.135), (3.00, 0.105))}


def inline_cockpit(letter, D):
    """
    A pilot's place in the run of the body, the canopy standing on top: for an aircraft whose nose is
    something else (a radome, an intake, a gun). At 1 m it is a whole body (F, trial F3); at 2 m and
    3 m it is a top half for a frame's upper bay (I and J, trials F1 and F2), so the lower bay stays
    free for gear or fuel. The owner asked for these on 2026-11-27 ("can you make a 1m cockpit? also
    for the 2m and 3m cockpit can you make it only the top half of the cylidner to work with the other
    modular bays").

    The panes are the trial's, as the builder's kinds of window. Every edge of them is a plane seen
    edge-on from the side or from above, so: the canopy is one side-view window cut through both
    sides; the windscreen's centre panel is drawn from above; its two quarter panels are side-view
    windows that begin outside the centre panel's posts. The canopy opens sideways, hinged along
    its right rail, as the Kite's does (hinged at the back it would swing its frame into the hump
    behind it), and that is the way out.
    """
    R, half = 0.5 * D, D > 1.5
    c = CAN
    if half:
        Lh = half_len(D)
        kx = (LENGTH[D] - 2 * RING - 0.06) / (c["base_x"] - c["fairing"][0])
        # No bigger across than its length's scale allows, or it comes out squat: 1.15 of it at 3 m, as the trial drew.
        # At 2 m the trial's 1.15 left 0.70 m between the canopy's rails inside, and a kitten's helmet needs 0.76
        # (egress_test.py): 1.30 there, which gives 0.80 and 4.6 cm more height over the pilot.
        k = min(CANOPY_SCALE[D], (1.30 if D < 2.5 else 1.15) * kx)
        x0 = RING + 0.03 - kx * c["fairing"][0] - HALF_X0   # the canopy between the frame's rings, in the half's own x
        L = Lh
    else:
        k = kx = CANOPY_SCALE[D]
        L, x0 = round(c["length"] * k, 2), 0.0

    # More of the mesh over the top, where the canopy stands (cockpit_geo.theta_at). On a 2 m body the hump is 35
    # degrees to a side and on a 3 m one 28: spaced evenly, the game mesh had 8 and 7 points across it, 13 and 17 cm
    # apart, and stood centimetres off the bake source, so the frames baked onto the wrong places (the owner,
    # 2026-11-27: "the window frame on J Shell and I Shell look very strange"). Now 5 and 6 cm. At 1 m the even
    # spacing is 8 cm on a hump as wide, and F is left as it was.
    TOP = {2.0: {"top_boost": (2.5, 35.0, 55.0)}, 3.0: {"top_boost": (3.0, 28.0, 45.0)}}.get(D, {})

    def shape(x):
        u = (x - x0) / kx
        f = S.ramp(u, *c["fairing"])
        if u > c["bow_x"]:
            f *= max(0.0, 1.0 - min(1.0, (u - c["bow_x"]) / (c["base_x"] - c["bow_x"])) ** 1.5)
        return {"w": R, "zt": R, "zb": -R, "zc": 0.0, "nt": 2.0, "nb": 2.0,
                "bh": k * c["hump_h"] * f, "bw": k * (c["hump_w"][0] + c["hump_w"][1] * math.sqrt(f)), **TOP}

    def width_at(x, z):
        """Half the body's width at station x and height z, on its upper half (the hump's side or the cylinder's)."""
        q = shape(x)
        lo, hi = 0.0, 0.5 * math.pi
        for _ in range(60):
            th = 0.5 * (lo + hi)
            y = q["w"] * math.sin(th)
            zz = q["zt"] * math.cos(th) + q["bh"] * (1.0 - min(y / max(q["bw"], 1e-6), 1.0) ** 2) ** 2
            lo, hi = (th, hi) if zz > z else (lo, th)
        return q["w"] * math.sin(0.5 * (lo + hi))

    X = lambda u: round(x0 + kx * u, 4)                     # canopy units -> the part's own
    Z = lambda v: round(R + k * v, 4)
    on = lambda line, v: line[0][0] + (line[1][0] - line[0][0]) * (v - line[0][1]) / (line[1][1] - line[0][1])     # a frame line's x at height v
    sill, gap, top = c["sill"], c["gap"], 0.80
    rear, bow = c["rear"], c["bow"]
    post = lambda u: c["post"][0][1] + (c["post"][1][1] - c["post"][0][1]) * (u - c["post"][0][0]) / (c["post"][1][0] - c["post"][0][0])
    crest = c["hump_h"]
    cu = on(bow, crest) + gap                               # where the centre panel begins, on the hump's crest
    edge = sill - 0.045                                     # the canopy's own lower edge, under its glass
    name, title, display = (f"Inline{D:g}", f"inline cockpit, {D:g} m" + (", top half" if half else ""), f"MB-{D:g} Inline Cockpit")
    s = common(letter, D, L, title, name, display,
               (f"A pilot's place for the upper bay of a {D:g} m frame, the canopy on top." if half else
                "A pilot's place in the run of a 1 m body, the canopy on top. Joins a 1 m body at both ends."))
    floor = FLAT + DECK if half else -0.36
    # the seat point: 0.80 over the floor as in the cockpits; 0.77 in the 2 m half, whose canopy is the smallest
    # (at 0.80 the head rest stood 33 mm through its inside)
    eye = (X(0.5 * (c["fairing"][1] + c["bow_x"])), 0.0, round(floor + (0.77 if D == 2.0 else 0.80), 3))
    ha, hb = on(bow, edge) + 0.5 * gap, on(rear, edge) - 0.06
    hinge = tuple((X(u), -width_at(X(u), Z(edge)) - 0.012, Z(edge)) for u in (ha, hb))      # front end first, on the right rail
    bands = band_of(D, L) if half else ()
    side_only = math.degrees(math.asin(min(1.0, k * (c["hump_w"][0] + c["hump_w"][1]) / R))) + 6.0      # round from the top, where the hump has ended

    def scheme(x, th):
        if any(a < x < b for a, b in bands) and th > side_only:      # the halves' stripe, on the body's sides only: over the top is the canopy
            return "stripe"
        if X(c["base_x"] - 0.03) < x and th < 14.0:
            return "dark"                                   # the anti-glare panel ahead of the windscreen. It began 0.40 m back
            #                                                 along the windscreen and painted the posts between its panes dark.
        return "paint2" if th > BELLY[D] else "paint"

    s.update({
        "shape": shape, "scheme": scheme, "bands": [x for b in bands for x in b] + [round(X(c["base_x"] - 0.03), 5)],      # every paint line a section of the bake source
        "m_bake": max(60, int(round(L / 0.04))), "m_game": max(16, int(round(L / (0.14 if D < 1.5 else 0.10)))),
        **({"n_game": {2.0: 64, 3.0: 72}[D]} if D > 1.5 else {}),
        "cabin": (max(0.07, X(0.55)), min(L - 0.07, X(c["base_x"] - 0.02))), "floor": floor,
        "windows": [
            {"name": "canopy", "view": "both", "moving": True, "r": 0.045 * k,
             "pts": [(X(on(rear, sill)), Z(sill)), (X(on(bow, sill)), Z(sill)), (X(on(bow, top)), Z(top)), (X(on(rear, top)), Z(top))]},
            {"name": "centre", "view": "top", "r": 0.04 * k, "from": R,
             "pts": [(X(cu), -k * post(cu)), (X(c["front_x"]), -k * post(c["front_x"])), (X(c["front_x"]), k * post(c["front_x"])), (X(cu), k * post(cu))]},
            {"name": "quarter", "view": "left", "r": 0.04 * k, "from": round(k * (post(2.4) + 0.9 * gap), 4),
             "pts": [(X(on(bow, sill) + gap), Z(sill)), (X(c["base_x"] - 0.03), Z(sill)), (X(c["base_x"] - 0.03), Z(top)), (X(on(bow, top) + gap), Z(top))]},
        ],
        "mover": {"name": "Canopy", "view": "both", "pts": [(X(hb), Z(edge)), (X(ha), Z(edge)), (X(on(bow, top) + 0.5 * gap), Z(top + 0.1)), (X(on(rear, top) - 0.06), Z(top + 0.1))],
                  "hinge": hinge, "open_deg": 85.0},     # 65, the Kite's angle, left 0.74 m between the raised canopy and the far rail
        "seats": [{"eye": eye, "role": "pilot"}],
        "lights": [{"at": (eye[0] + 0.3, 0.0, eye[2] - 0.1)}],
        "rings": [] if half else [0.12, L - 0.12],
        "strakes": [(90, 0.0, L), (180, 0.0, L)] if not half else [(side_only + 14.0, 0.0, L)],
        "panels": [],
        "kit": {"panel_x": round(X(c["bow_x"] + 0.42), 3), "style": "fighter", "console_to": round(eye[0] + 0.14, 3), "console_reach": 0.465},
        "tag": "Capsules", "wants_pilot": True, "wants_mover": True,
    })
    if half:
        edge_deg = math.degrees(math.acos(FLAT / R)) - 0.4
        s.update({"trim": [{"co": (0.0, 0.0, FLAT), "no": (0.0, 0.0, -1.0), "name": "seat"}], "round": (-edge_deg, edge_deg),
                  "connectors": [{"key": "_bay", "pos": (0.5 * L, 0.0, FLAT), "rot": (0.0, 0.5 * math.pi, 0.0)}]})
    return s


SPECS = {"K": lambda: frame("K", 2.0), "L": lambda: frame("L", 3.0), "M": crew_m, "N": crew_n,
         "O": lambda: fuel_half("O", 2.0), "P": lambda: fuel_half("P", 3.0),
         "S": lambda: fuel_half("S", 2.0, lower=True), "T": lambda: fuel_half("T", 3.0, lower=True),
         # the gear halves are module_gear.py's (it needs Blender and the trial's kept gear fit; asked for only when one is built)
         "Q": lambda: __import__("module_gear").spec("Q", 2.0), "R": lambda: __import__("module_gear").spec("R", 3.0),
         "H": crew_cabin, "F": lambda: inline_cockpit("F", 1.0), "I": lambda: inline_cockpit("I", 2.0), "J": lambda: inline_cockpit("J", 3.0)}
