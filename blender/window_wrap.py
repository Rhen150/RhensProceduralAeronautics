"""
Window patterns (window_patterns.py) laid on the plain outer fuselage of a cockpit: the look only.
Nothing is cut, there is no cabin, no unwrap, no bake. The fuselage is the bare loft of the cockpit's
sections; the panes are thin dark patches lying 3 mm off it.

    blender -b --factory-startup --python blender/window_wrap.py -- <out dir> [C D E]     # pictures and numbers, headless
    exec(compile(open(p).read(), p, "exec"), {"__name__": "window_wrap_live"})             # into the open Blender
    exec(compile(open(p).read(), p, "exec"), {"__name__": "window_wrap_labels"})           # only the labels, made again

Each trial has a short code for talking about it: the cockpit's letter and its number in TRIALS
(C1, C2, C3, D1 ...). The codes follow the order of that list, so add new trials at the end of a
cockpit's run or the codes the owner has been using move.

THE WRAP. The owner's rule (2026-11-26): the pattern wraps "mostly horizontal with the ground plane
rather than wrapped around the bridge of the nose's normal", without too much distortion.

The first windscreens were wrapped the wrong way: their rows ran round the body like hoops (lines of
constant station), so the band lay on the sloping nose like a collar, its ends climbing over the
roof. A real flight deck's glazing is a visor: its rows are level and it turns about an upright axis.

So the flat sheet is wrapped about an upright axis through a point C inside the nose:

    u (across the sheet)  ->  the bearing round the axis:   a column of the sheet is an upright plane through the axis
    w (up the sheet)      ->  the elevation seen from C:    a row of the sheet is a cone about the axis, level at C's own height

and a point of the sheet is where the ray from C at that bearing and elevation leaves the body. With
C about as far behind the windscreen as the body is half wide, and at the band's own height, the
rows come out level to within a few degrees and the posts stand upright seen from the side, while
roof panes still fall on the roof and chin panes on the chin (a plain level-plane wrap cannot reach
either).

Keeping the distortion down. Bearing and elevation are not taken in proportion to u and w, which
would stretch panes wherever the skin is far from C or slanted to the ray. Instead:

    u is measured as true length along one reference row    (the row at w_ref)
    w is measured as true length up one reference column    (the column at bearing phi_ref)

so a pane on the reference row and column is its drawn size, and sizes drift from that only as the
body's shape changes across the pattern. The drift is measured for every pane (`measure`): how long
a drawn centimetre across and up has become, how far the two have sheared from square, and how far
the rows are from level. "tilt" leans the axis back, which trades a little level for less stretch on
a nose too shallow for an upright axis.
"""
import importlib
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import delaunay_2d_cdt

HERE = os.path.dirname(os.path.abspath(sys._getframe().f_code.co_filename)) if "__file__" not in globals() else os.path.dirname(os.path.abspath(__file__))
if not os.path.isdir(HERE) or not os.path.exists(os.path.join(HERE, "window_patterns.py")):
    HERE = os.path.join(os.environ.get("PROCAERO_REPO", os.getcwd()), "blender")
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cockpit_geo as G                                   # noqa: E402
import cockpit_specs as S                                 # noqa: E402
import window_patterns as W                               # noqa: E402

for _m in (G, S, W):
    importlib.reload(_m)

COLLECTION = "Window pattern trials (on the plain fuselage)"
LIFT = 0.003                 # the panes lie this far off the skin
STEP = 0.022                 # mesh size of a pane, metres

# cockpit, pattern, scale (the sheet's metres to the body's), centre C as (x, z), tilt of the axis back from
# upright (degrees), anchor (station x on the top centre line, the sheet's w that lies there), the reference
# column's bearing (degrees) and the reference row's w.
TRIALS = [
    {"cockpit": "C", "pattern": "06_Shuttle",  "scale": 1.10, "centre": (3.60, 0.30), "tilt": 0.0, "anchor": (4.74, 0.00), "phi_ref": 35.0, "w_ref": 0.15},
    {"cockpit": "C", "pattern": "07_B1B",      "scale": 1.10, "centre": (3.60, 0.30), "tilt": 0.0, "anchor": (4.74, 0.00), "phi_ref": 35.0, "w_ref": 0.10},
    {"cockpit": "C", "pattern": "04_CRJ",      "scale": 1.00, "centre": (3.60, 0.30), "tilt": 0.0, "anchor": (4.74, 0.00), "phi_ref": 35.0, "w_ref": 0.15},
    {"cockpit": "D", "pattern": "11_UH60",     "scale": 1.45, "centre": (1.90, 0.40), "tilt": 0.0, "anchor": (2.96, 0.02), "phi_ref": 35.0, "w_ref": 0.25},
    # D2 as the owner picked it was centre (1.90, 0.30), anchor (2.80, 0.06), phi_ref 25, w_ref 0.30: its lower
    # panes sat on the nose front, up to 1.85 times their drawn width. These settings (found by a scan, same
    # scale) keep every pane within 0.81 to 1.19 and the rows within 3.3 degrees of level; cockpit_specs uses them.
    {"cockpit": "D", "pattern": "12_Mi8",      "scale": 1.15, "centre": (1.60, 0.40), "tilt": 0.0, "anchor": (2.65, 0.06), "phi_ref": 30.0, "w_ref": 0.0},
    {"cockpit": "D", "pattern": "02_A320",     "scale": 1.30, "centre": (1.90, 0.40), "tilt": 0.0, "anchor": (2.96, 0.00), "phi_ref": 35.0, "w_ref": 0.18},
    {"cockpit": "E", "pattern": "09_C130",     "scale": 1.50, "centre": (2.90, 0.60), "tilt": 0.0, "anchor": (4.02, 0.00), "phi_ref": 35.0, "w_ref": 0.18},
    {"cockpit": "E", "pattern": "10_Il76",     "scale": 1.20, "centre": (3.20, 0.40), "tilt": 0.0, "anchor": (3.95, 0.28), "phi_ref": 25.0, "w_ref": 0.42},
    {"cockpit": "E", "pattern": "01_B737",     "scale": 1.45, "centre": (2.90, 0.60), "tilt": 0.0, "anchor": (4.16, 0.00), "phi_ref": 35.0, "w_ref": 0.12},
    # Landing windows (2026-11-26): the picked patterns with panes added below them (window_patterns.LANDING), on the
    # wraps the cockpits are built with. D4, D5, E4, E5, E6. Their new panes are drawn in amber.
    {"cockpit": "D", "pattern": "12_Mi8_feet", "scale": 1.15, "centre": (1.60, 0.40), "tilt": 0.0, "anchor": (2.65, 0.06), "phi_ref": 30.0, "w_ref": 0.0},
    {"cockpit": "D", "pattern": "12_Mi8_knee", "scale": 1.15, "centre": (1.60, 0.40), "tilt": 0.0, "anchor": (2.65, 0.06), "phi_ref": 30.0, "w_ref": 0.0},
    {"cockpit": "E", "pattern": "01_B737_low1", "scale": 1.45, "centre": (2.90, 0.60), "tilt": 0.0, "anchor": (4.16, 0.00), "phi_ref": 35.0, "w_ref": 0.12},
    {"cockpit": "E", "pattern": "01_B737_low2", "scale": 1.45, "centre": (2.90, 0.60), "tilt": 0.0, "anchor": (4.16, 0.00), "phi_ref": 35.0, "w_ref": 0.12},
    {"cockpit": "E", "pattern": "01_B737_low3", "scale": 1.45, "centre": (2.90, 0.60), "tilt": 0.0, "anchor": (4.16, 0.00), "phi_ref": 35.0, "w_ref": 0.12},
]


def log(*a):
    print("[wrap]", *a)
    sys.stdout.flush()


def fuselage(spec, m=200, n=192):
    """The cockpit's bare outside: a loft of its sections, close-set toward the nose. A bmesh."""
    L = spec["L"]
    k = spec.get("nose_cluster", 1.9)
    xs = sorted({round(L * (1.0 - (1.0 - i / m) ** k), 5) for i in range(m + 1)} | {0.0, L})
    return G.loft(spec["shape"], xs, n)


class Wrap:
    """The flat sheet (u, w) -> the body, as the header describes."""

    def __init__(self, spec, bvh, centre, tilt, anchor, phi_ref, w_ref):
        b = math.radians(tilt)
        self.bvh, self.spec = bvh, spec
        self.c = Vector((centre[0], 0.0, centre[1]))
        self.a = Vector((-math.sin(b), 0.0, math.cos(b)))             # the axis: up, leaned back by the tilt
        self.ef = Vector((math.cos(b), 0.0, math.sin(b)))             # square to it, forward
        self.ey = Vector((0.0, 1.0, 0.0))
        xa, wa = anchor
        top = Vector((xa, 0.0, spec["shape"](xa)["zt"]))              # the anchor: on the top centre line at station xa
        v = top - self.c
        eps_a = math.atan2(v.dot(self.a), v.dot(self.ef))
        # up the reference column: true length from the anchor's elevation
        eps = np.radians(np.arange(-86.0, 89.01, 0.25))
        pr = math.radians(phi_ref)
        col = [self.cast(pr, e) for e in eps]
        if any(h is None for h in col):
            raise RuntimeError("the centre is not inside the body: a ray up the reference column met nothing")
        P = np.array([h[0] for h in col])
        M = np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.diff(P, axis=0), axis=1))])
        M -= np.interp(eps_a, eps, M)
        self._eps, self._M, self.wa = eps, M, wa
        # along the reference row: true length from the centre line
        e0 = self.elevation(w_ref)
        phi = np.radians(np.arange(0.0, 178.01, 0.25))
        row = [self.cast(p, e0) for p in phi]
        if any(h is None for h in row):
            raise RuntimeError("a ray along the reference row met nothing")
        Q = np.array([h[0] for h in row])
        self._phi, self._Lr = phi, np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.diff(Q, axis=0), axis=1))])

    def cast(self, phi, eps):
        d = (self.ef * math.cos(phi) + self.ey * math.sin(phi)) * math.cos(eps) + self.a * math.sin(eps)
        loc, nrm, _, _ = self.bvh.ray_cast(self.c, d)
        if loc is None:
            return None
        return loc, (nrm if nrm.dot(d) > 0 else -nrm)

    def elevation(self, w):
        return float(np.interp(w - self.wa, self._M, self._eps))

    def bearing(self, u):
        return math.copysign(float(np.interp(abs(u), self._Lr, self._phi)), u)

    def at(self, u, w):
        return self.cast(self.bearing(u), self.elevation(w))

    def roof(self, w_join):
        """
        The mapping for a pane on the roof, apart from the windscreen (a pattern cell marked "roof").
        Wrapped with the visor it would be pinched to a wedge: up there every bearing runs together at
        the axis. It is laid along the roof instead: from where the visor puts (0, w_join) on the top
        centre line, w is true length aft along that line and u is true length sideways round the
        body at that station.
        """
        shape, L = self.spec["shape"], self.spec["L"]
        xs = np.linspace(0.0, L, 1201)
        top = np.array([[x, shape(x)["zt"]] for x in xs])
        run = np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.diff(top, axis=0), axis=1))])
        s0 = float(np.interp(self.at(0.0, w_join)[0].x, xs, run))

        def f(u, w):
            x = float(np.interp(s0 - (w - w_join), run, xs))
            sec = np.array(G.section(shape, x, 720)[:361])              # the left half, from the top
            arc = np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.diff(sec, axis=0), axis=1))])
            y, z = float(np.interp(abs(u), arc, sec[:, 0])), float(np.interp(abs(u), arc, sec[:, 1]))
            p = Vector((x, math.copysign(y, u), z))
            loc, nrm, _, _ = self.bvh.find_nearest(p)
            sh = shape(x)
            return loc, (nrm if nrm.dot(loc - Vector((x, 0.0, 0.5 * (sh["zt"] + sh["zb"])))) > 0 else -nrm)
        return f

    def mapper(self, cell, outline):
        """The mapping a pane is laid with: the visor's, or the roof's for a cell marked "roof"."""
        if cell.get("roof"):
            return self.roof(min(w for _, w in outline))
        return self.at


def measure(panes):
    """
    What the wrap did to the drawing, pane by pane: the length a drawn metre across (u) and up (w)
    has become, how far the two are from square (degrees), and how far a row is from level (degrees).
    """
    d = 0.004
    rows = []
    for k, (pane, at, roof) in enumerate(panes):
        cu, cw = sum(p[0] for p in pane) / len(pane), sum(p[1] for p in pane) / len(pane)
        pts = [(cu, cw)] + [(cu + 0.6 * (p[0] - cu), cw + 0.6 * (p[1] - cw)) for p in pane[::max(1, len(pane) // 8)]]
        su, sw, sh, lv = [], [], [], []
        for u, w in pts:
            h = [at(u - d, w), at(u + d, w), at(u, w - d), at(u, w + d)]
            if any(q is None for q in h):
                continue
            du, dw = (h[1][0] - h[0][0]) / (2 * d), (h[3][0] - h[2][0]) / (2 * d)
            su.append(du.length)
            sw.append(dw.length)
            sh.append(abs(90.0 - math.degrees(du.angle(dw))))
            lv.append(abs(math.degrees(math.asin(max(-1.0, min(1.0, du.normalized().z))))))
        if su:
            rows.append({"pane": k, "at u": round(cu, 2), "across": round(float(np.mean(su)), 2), "up": round(float(np.mean(sw)), 2),
                         "off square": round(float(np.mean(sh)), 1), "off level": round(float(np.mean(lv)), 1), "roof": roof})
    return rows


def summary(rows):
    f = lambda key, fn: round(fn(r[key] for r in rows), 2)
    return {"across": (f("across", min), f("across", max)), "up": (f("up", min), f("up", max)),
            "off square, worst": f("off square", max),
            # a roof pane is laid along the roof, so "level" does not apply to it
            "off level, worst": round(max(r["off level"] for r in rows if not r["roof"]), 2),
            "off level, mean": round(sum(r["off level"] for r in rows if not r["roof"]) / sum(1 for r in rows if not r["roof"]), 1)}


_GAME = {}


def game_trees(X):
    """
    The built cockpit's cabin as the game has it (Interior and the cabin walls, from Cockpits_game_baked.blend),
    as ray-cast trees in the cockpit's own frame: what stands between a pilot's eyes and a window. [] if the file
    is not there.
    """
    if X in _GAME:
        return _GAME[X]
    src = os.path.join(HERE, "Cockpits_game_baked.blend")
    trees = []
    if os.path.exists(src):
        want = [f"Cockpit {X} game: Interior", f"Cockpit {X} game: Shell_in"]
        with bpy.data.libraries.load(src, link=False) as (frm, to):
            to.objects = [n for n in frm.objects if n in want]
        for o in to.objects:
            bm = bmesh.new()
            bm.from_mesh(o.data)
            trees.append(BVHTree.FromBMesh(bm))
            bm.free()
            me = o.data
            bpy.data.objects.remove(o, do_unlink=True)
            if me.users == 0:
                bpy.data.meshes.remove(me)
    _GAME[X] = trees
    return trees


def sight(trial, spec, new):
    """
    What the first pilot sees through the new panes on his own side: from the kitten's eyes (0.125 above
    the seat point), a line to each of a spread of points on each pane, stopped by anything of the built
    cabin that stands in it (the wall within 0.3 m of the pane does not count: that is where the hole
    goes). Angles in degrees: down from level, and round from straight ahead toward his side.
    """
    seat = spec["seats"][0]["eye"]
    eye = Vector(seat) + Vector((0.0, 0.0, 0.125))
    side = 1.0 if seat[1] >= 0 else -1.0
    trees = game_trees(trial["cockpit"])
    seen, total, els, azs = 0, 0, [], []
    for outline, at in new:
        cu, cw = sum(p[0] for p in outline) / len(outline), sum(p[1] for p in outline) / len(outline)
        if cu * side <= 0:
            continue
        pts = [(cu, cw)] + [(cu + t * (p[0] - cu), cw + t * (p[1] - cw)) for p in outline[::max(1, len(outline) // 14)] for t in (0.5, 0.9)]
        for u, w in pts:
            h = at(u, w)
            if h is None:
                continue
            d = h[0] - eye
            dist = d.length
            d.normalize()
            total += 1
            if any(t.ray_cast(eye, d, max(dist - 0.30, 0.05))[0] is not None for t in trees):
                continue
            seen += 1
            els.append(-math.degrees(math.asin(d.z)))
            azs.append(math.degrees(math.atan2(d.y * side, d.x)))
    if not seen:
        return {"share of the new glass in sight %": 0, "checked against the built cabin": bool(trees)}
    return {"share of the new glass in sight %": round(100.0 * seen / total), "looking down, deg": (round(min(els)), round(max(els))),
            "round from ahead, deg": (round(min(azs)), round(max(azs))), "checked against the built cabin": bool(trees)}


def pane_mesh(bm, at, outline, tagid=0):
    """One pane as a fine mesh lying just off the body. Returns how many of its points found no skin."""
    dense = []
    n = len(outline)
    for i in range(n):
        a, b = Vector(outline[i]), Vector(outline[(i + 1) % n])
        k = max(1, int(math.ceil((b - a).length / STEP)))
        dense += [a.lerp(b, j / k) for j in range(k)]
    us, ws = [p.x for p in dense], [p.y for p in dense]
    inner = []
    j = 0
    y = min(ws) + 0.6 * STEP
    while y < max(ws):
        x = min(us) + (0.6 + 0.5 * (j % 2)) * STEP
        while x < max(us):
            p = (x, y)
            if W._inside(p, [tuple(q) for q in dense]) and min(W._seg_dist(p, tuple(dense[i - 1]), tuple(dense[i])) for i in range(len(dense))) > 0.5 * STEP:
                inner.append(Vector(p))
            x += STEP
        y += STEP * 0.866
        j += 1
    verts = dense + inner
    out = delaunay_2d_cdt(verts, [], [list(range(len(dense)))], 1, 1e-6)
    vs, faces = out[0], out[2]
    made, missed = [], 0
    for v in vs:
        h = at(v.x, v.y)
        if h is None:
            missed += 1
            made.append(None)
        else:
            made.append(bm.verts.new(h[0] + h[1] * LIFT))
    for f in faces:
        if all(made[i] is not None for i in f):
            try:
                face = bm.faces.new([made[i] for i in f])
                face.smooth = True
                face.material_index = tagid
            except ValueError:
                pass
    return missed


def material(name, colour, rough, metal=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*colour, 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    m.diffuse_color = (*colour, 1.0)
    return m


def build_trial(trial, coll, location):
    spec = S.SPECS[trial["cockpit"]]()
    pat = W.find(trial["pattern"])
    s = trial["scale"]
    name = f'WrapTrial {trial["cockpit"]} {trial["pattern"]}'
    body = fuselage(spec)
    bvh = BVHTree.FromBMesh(body)
    wrap = Wrap(spec, bvh, trial["centre"], trial["tilt"], (trial["anchor"][0], trial["anchor"][1] * s), trial["phi_ref"], trial["w_ref"] * s)
    panes, new = [], []
    for p, cell in W.pane_cells(pat, seg=8):
        outline = [(u * s, w * s) for u, w in p]
        panes.append((outline, wrap.mapper(cell, outline), bool(cell.get("roof"))))
        new.append(bool(cell.get("new")))
    gb = bmesh.new()
    missed = sum(pane_mesh(gb, at, p, 1 if fresh else 0) for (p, at, _), fresh in zip(panes, new))
    rows = measure(panes)

    me = bpy.data.meshes.new(name + " fuselage")
    body.to_mesh(me)
    body.free()
    for p in me.polygons:
        p.use_smooth = True
        p.material_index = 0
    me.materials.append(material("WrapTrial paint", (0.62, 0.64, 0.66), 0.45))
    fus = bpy.data.objects.new(name + " fuselage", me)
    fus.location = location
    coll.objects.link(fus)
    gm = bpy.data.meshes.new(name + " pattern")
    gb.to_mesh(gm)
    gb.free()
    gm.materials.append(material("WrapTrial glass", (0.012, 0.018, 0.024), 0.08))
    gm.materials.append(material("WrapTrial new glass", (0.55, 0.26, 0.02), 0.18))      # a pane added to a picked pattern
    gl = bpy.data.objects.new(name + " pattern", gm)
    gl.parent = fus
    coll.objects.link(gl)
    for k, v in trial.items():
        gl[k] = list(v) if isinstance(v, tuple) else v
    xs = [v.co.x for v in gm.vertices]
    zs = [v.co.z for v in gm.vertices]
    rep = {"panes": len(panes), "points that found no skin": missed, "x": (round(min(xs), 2), round(max(xs), 2)), "z": (round(min(zs), 2), round(max(zs), 2)), **summary(rows)}
    if any(new):
        fresh = [(p, at) for (p, at, _), f in zip(panes, new) if f]
        rep["new panes"] = len(fresh)
        rep["new panes, z"] = (round(min(at(u, w)[0].z for p, at in fresh for u, w in p), 2), round(max(at(u, w)[0].z for p, at in fresh for u, w in p), 2))
        rep["new panes, x"] = (round(min(at(u, w)[0].x for p, at in fresh for u, w in p), 2), round(max(at(u, w)[0].x for p, at in fresh for u, w in p), 2))
        rep["pilot's view"] = sight(trial, spec, fresh)
    return fus, gl, rep, rows


def codes():
    """A short name for each trial, for talking about them: the cockpit's letter and a number in the order of TRIALS (C1, C2, ...)."""
    out, n = [], {}
    for t in TRIALS:
        n[t["cockpit"]] = n.get(t["cockpit"], 0) + 1
        out.append(f'{t["cockpit"]}{n[t["cockpit"]]}')
    return out


def add_labels(coll, fus, code, trial):
    """A large code and a line saying which pattern it is, flat on the ground beside a trial. Replaces that trial's old labels."""
    base = fus.name.replace(" fuselage", "")
    for o in [o for o in coll.objects if o.type == "FONT" and o.name.startswith(base + " ")]:
        data = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if data.users == 0:
            bpy.data.curves.remove(data)
    ink = material("WrapTrial label", (0.02, 0.02, 0.025), 0.6)
    made = []
    for suffix, body, size, dx in ((" code", code, 1.15, 0.0), (" label", trial["pattern"].replace("_", " "), 0.34, 2.5)):
        cu = bpy.data.curves.new(base + suffix, "FONT")
        cu.body = body
        cu.size = size
        cu.materials.append(ink)
        ob = bpy.data.objects.new(base + suffix, cu)
        ob.location = (fus.location.x + dx, fus.location.y - 2.95, 0.0)
        coll.objects.link(ob)
        made.append(ob)
    fus["code"] = code
    return made


def relabel():
    """The labels of the trials standing in the open scene made again, the trials themselves left exactly as they are."""
    coll = bpy.data.collections[COLLECTION]
    out = {}
    for code, t in zip(codes(), TRIALS):
        fus = bpy.data.objects.get(f'WrapTrial {t["cockpit"]} {t["pattern"]} fuselage')
        if fus is not None:
            add_labels(coll, fus, code, t)
            out[code] = t["pattern"]
    return out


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


def add_trials(only, origin_x=18.0, step_x=8.0):
    """The trials with these codes put into the open scene at their places in the rows, the others left exactly as they are."""
    coll = bpy.data.collections.get(COLLECTION) or collection()
    out, col = {}, {}
    for code, t in zip(codes(), TRIALS):
        X = t["cockpit"]
        j = col.get(X, 0)
        col[X] = j + 1
        if code not in only:
            continue
        base = f'WrapTrial {X} {t["pattern"]} '
        for o in [o for o in coll.objects if o.name.startswith(base)]:
            data = o.data
            bpy.data.objects.remove(o, do_unlink=True)
            if data is not None and data.users == 0:
                (bpy.data.meshes if isinstance(data, bpy.types.Mesh) else bpy.data.curves).remove(data)
        fus, gl, rep, rows = build_trial(t, coll, (origin_x + step_x * j, 5.0 * "ABCDE".index(X), 0.0))
        add_labels(coll, fus, code, t)
        out[code] = rep
        log(code, rep)
    return out


def build_all(which="CDE", origin_x=18.0, step_x=8.0):
    """Every trial in the open scene, in rows beside its cockpit (C, D, E stand at y = 10, 15, 20). Replaces the last lot."""
    coll = collection()
    out, col = {}, {}
    for code, t in zip(codes(), TRIALS):
        X = t["cockpit"]
        if X not in which:
            continue
        j = col.get(X, 0)
        col[X] = j + 1
        loc = (origin_x + step_x * j, 5.0 * "ABCDE".index(X), 0.0)
        fus, gl, rep, rows = build_trial(t, coll, loc)
        add_labels(coll, fus, code, t)
        out[f'{code}: {X} {t["pattern"]}'] = rep
        log(X, t["pattern"], rep)
    return out


# ---------------------------------------------------------------------------------------- pictures (headless)

def look(cam, target, direction, dist):
    d = Vector(direction).normalized()
    cam.location = Vector(target) + d * dist
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()


VIEWS = (("quarter", (1.0, 0.75, 0.42)), ("side", (0.0, 1.0, 0.05)), ("front", (1.0, 0.0, 0.10)), ("top", (0.12, 0.0, 1.0)))
LOW_VIEWS = (("quarter", (1.0, 0.75, 0.42)), ("side", (0.0, 1.0, 0.05)), ("front", (1.0, 0.0, 0.10)), ("under", (1.0, 0.9, -0.55)))


def render_all(out_dir, which, only=None, views=VIEWS):
    """Pictures of the trials on cockpits `which` (of the codes in `only`, if given), four views each, and wrap_report.json."""
    os.makedirs(out_dir, exist_ok=True)
    sc = bpy.context.scene
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 20
    sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = 1000, 640
    sc.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("wrap")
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
    for code, t in zip(codes(), TRIALS):
        X = t["cockpit"]
        if X not in which or (only and code not in only):
            continue
        for o in list(coll.objects):
            o.hide_render = True
        fus, gl, rep, rows = build_trial(t, coll, (0.0, 0.0, 0.0))
        result[f'{X} {t["pattern"]}'] = {"code": code, "views": [v for v, _ in views], "summary": rep, "panes": rows}
        log(X, t["pattern"], rep)
        xs = [v.co.x for v in gl.data.vertices]
        zs = [v.co.z for v in gl.data.vertices]
        tgt = (0.5 * (min(xs) + max(xs)) - 0.25, 0.0, 0.5 * (min(zs) + max(zs)))
        far = 4.6 * S.SPECS[X]()["D"] + 3.0
        for vname, d in views:
            look(cam, tgt, d, far)
            sc.render.filepath = os.path.join(out_dir, f'{X}_{t["pattern"]}_{vname}.png')
            bpy.ops.render.render(write_still=True)
    import json
    with open(os.path.join(out_dir, "wrap_report.json"), "w", encoding="utf-8") as f:
        json.dump(result, f, indent=1)
    return result


if __name__ == "window_wrap_live":
    RESULT = build_all()
elif __name__ == "window_wrap_labels":
    RESULT = relabel()
elif __name__ == "window_wrap_add":                       # ADD = ["D4", "D5", ...] in the globals handed to exec
    RESULT = add_trials(globals().get("ADD", []))
elif __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = argv[0] if argv else os.path.join(HERE, "renders", "window_wrap")
    which = "".join(a for a in argv[1:] if len(a) == 1 and a in "ABCDE") or "CDE"
    only = [a for a in argv[1:] if len(a) == 2 and a[0] in "ABCDE" and a[1].isdigit()]       # codes: D4 E5 ...
    render_all(out, "".join(sorted({c[0] for c in only})) if only else which, only or None, LOW_VIEWS if "--low" in argv else VIEWS)
