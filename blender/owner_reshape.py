"""
Rhen's hand-made shapes, seats and the windows that go with them, laid over the cockpits' specs (2026-11-28).

What Rhen did, in order: the game's seated kitten stood through most canopies (docs/parts/22_cockpits.md, "the kittens
seated in the cockpits"); Rhen asked for a low-poly cage of each fuselage that subdivides to it (blender/cockpit_cage.py),
reshaped seven of them round the kittens' heads in blender/Cockpits_cages_v1.blend, placed every kitten where Rhen
wanted it, asked for lower windows ("it won't work without the windows being cut much lower to allow kittens a decent
view"), saw the window trials of blender/cockpit_windows.py, and set the goal: "set up the cockpits until they're baked
and textured like the previous set, then set them up in KSA to replace the old ones."

blender/cages/owner_cages_v1.json is Rhen's file as Rhen left it (read from Rhen's open Blender, 2026-11-28 21:5x; a copy of
the whole file is blender/cages/Cockpits_cages_owner_snapshot.blend). This module reads it and changes each spec:

  * THE SHAPE. For a cockpit Rhen reshaped (RESHAPED), `shape` becomes a CageShape: Rhen's cage subdivided three levels,
    and a section at station x is where rays from the body's centre line, at the angles the builder asks for, leave
    that surface. cockpit_geo.section() hands a CageShape the job. Where a ray finds no cage (under a top half's strip)
    and at a joining face (x = 0, and x = L on a part with two) the spec's own formula is used, so a joint stays the
    exact circle the modules are made to.
  * THE SEATS. Every seat point is where Rhen's kitten for it stands: its model origin plus 0.63 m along its up (the
    game's rule, cockpit_kittens.py). A seat and its mirror twin take the lower of the two, so a cockpit stays
    symmetrical. The floor comes down to 0.71 m under the lowest upright seat point (the cushion's underside is 0.705
    under it), and cockpit_kit lets a seat's frame stop on a floor that is higher than its usual 0.75.
  * THE WINDOWS, second set (v2, 2026-11-29). The first set (v1: cockpit_windows.py's trial, baked and installed the
    night before) Rhen turned down from the game: "some of them look bad (panels not aligning, some windows too high
    etc.)". Looked at on the built and baked parts (cockpit_window_review.py) it had these faults, and v2 mends them:

      - the Heron's windscreen stood where it was drawn for eyes 26 cm higher: its pilots looked at the post under
        it. It wears the Mi-8 pattern Rhen PICKED on 2026-11-26 again, laid lower by as much as the eyes came down
        (`lower_pattern`): its pilots see from 30 under level to 66 over ahead, and 23 under at 45 degrees. The
        Pelican's eyes moved 4 cm: left alone.
      - the Albatross had three panes of mine a side, each with a sill and a head of its own, the side pane ending
        at the pilot's ear, and the black anti-glare paint's lower edge running through the glass. Rhen's pick for it,
        the B-1B pattern, was tried 35 cm lower first and does not work there (trial a: the panes land a metre
        ahead of pilots who sit 0.66 m under the roof, and they see nothing abeam). So `albatross_band`: one band of
        three panes a side between ONE sill line and ONE head line, the posts all raked alike, the side pane beside
        the pilot's head; the rear seats' window and the hatch's on the same two lines; the black paint down to the
        belly's black over the band's length, beginning 14 cm behind the band.
      - a canopy pane's rear frame leaned forward inside a canopy seam that stood upright. Upright now, as the first
        cockpits' were, parallel to the seam.
      - the dark anti-glare panel ahead of each windscreen still lay where the OLD windscreen ended: it began inside
        the new glass (Kestrel, Harrier) or 15 cm ahead of it (Kite). It begins 4 cm ahead of the new windscreen's
        foot now (`glare_panel`), and the paint line is a section of the bake mesh.
      - an access panel lay behind the Albatross's new side window. A panel that comes within 6 cm of a window or a
        canopy's seam is left out (`clear_panels`).
      - the Albatross's two side windows (the rear seats' and the hatch's) were two sizes at two heights: one size,
        one height, now.
      - an inline cockpit's windscreen ran to within 6 cm of the front joining face: it stops 0.30 m short, and has
        an anti-glare panel ahead of it as before.
      - ears stood in the glass: Rhen fitted the kittens inside the OUTER skin, and the glass lies 8 to 24 mm under it.
        A seat goes down, by no more than 6 cm, until the head is 34 mm inside the skin (`head_room`). Rhen's own
        placing is kept wherever it clears.
"""
import json
import math
import os

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
# The newest of Rhen's cage files. v1 is Rhen's own hand work. v2 is v1 with the Kite's and the 2 m inline cockpit's cages made
# again by cockpit_cage_smooth.py, on Rhen's word that those two meshes wanted work (2026-11-29).
SOURCE = next(p_ for p_ in (os.path.join(HERE, "cages", f"owner_cages_v{n_}.json") for n_ in (2, 1)) if os.path.exists(p_) or p_.endswith("v1.json"))
STEM = {"A": "Kestrel", "B": "Harrier", "C": "Albatross", "D": "Heron", "E": "Pelican", "G": "Kite", "F": "Inline1", "I": "Inline2", "J": "Inline3"}
RESHAPED = set("ABCGFIJ")
SEAT_DROP = 0.63                                          # the kitten's model origin under its seat point
EYE = (0.14, 0.125)                                       # its eyes ahead of and above the seat point
UNDER_SEAT = 0.71                                         # the floor under the lowest upright seat point
HEAD_CLEAR = 0.034                                        # a head this far inside the outer skin: the glass's 8 + 16 mm (build_cockpits GLASS_IN, PANE_GAP) and 10 mm of air
# The Albatross's pilots have their ears beside the WALL over the band of panes, not under glass, and its wall is 50 mm:
# at 34 mm from the outer skin the left pilot's ear tip stood 5 mm into the liner of the built part (cockpit_kittens.py
# -- --study on the staged set, 2026-11-29). There the head wants more, and the seat may go
# further down for it.
HEAD_CLEAR_AT = {"C": 0.046}        # 60 asked for 9 cm of drop; 46 clears the built liner by a few millimetres for 7
HEAD_DROP_MAX = {"C": 0.08}
HEAD_POINTS = os.path.join(HERE, "cages", "kitten_head_points.npy")      # the game kitten's head, in its seat's frame (forward, left, up from the seat point); not in git
_DATA = None
NOTES = {}                                                # letter -> what was changed, for the log and the docs


def data():
    global _DATA
    if _DATA is None:
        _DATA = json.load(open(SOURCE, encoding="utf-8"))
    return _DATA


# ---------------------------------------------------------------------------------------- the shape

class CageShape:
    """A spec's `shape`, taken from Rhen's cage. Called with x it gives the dict the builder reads; section() gives the outline."""

    def __init__(self, stem, spec, boost=True, _shared=None):
        self.stem, self.orig, self.boost = stem, spec["shape"], boost
        self.L = spec["L"]
        self.both_ends = bool(spec.get("both_ends"))
        self.half = bool(spec.get("trim"))
        self._s = _shared if _shared is not None else {"cuts": {}, "sections": {}}

    @property
    def even(self):
        """The same surface with its points spaced evenly round (the collider's)."""
        return CageShape(self.stem, {"shape": self.orig, "L": self.L, "both_ends": self.both_ends, "trim": self.half}, boost=False, _shared=self._s)

    def _mesh(self):
        if "v" in self._s:
            return
        import bpy
        c = data()["cages"][f"{self.stem} cage"]
        me = bpy.data.meshes.new(f"{self.stem} Rhen cage")
        me.from_pydata([tuple(p) for p in c["co"]], [], [tuple(f) for f in c["faces"]])
        ob = bpy.data.objects.new(me.name, me)
        bpy.context.scene.collection.objects.link(ob)
        mod = ob.modifiers.new("Subdivision", "SUBSURF")
        mod.levels = 3
        if c.get("boundary_smooth"):
            mod.boundary_smooth = c["boundary_smooth"]
        dg = bpy.context.evaluated_depsgraph_get()
        dg.update()
        ev = ob.evaluated_get(dg).to_mesh()
        ev.calc_loop_triangles()
        v = np.array([tuple(q.co) for q in ev.vertices])
        t = np.array([tuple(lt.vertices) for lt in ev.loop_triangles], dtype=np.int64)
        ob.evaluated_get(dg).to_mesh_clear()
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.meshes.remove(me)
        self._s["v"], self._s["t"] = v, t
        self._s["xmax"] = float(v[:, 0].max())
        from mathutils import Vector
        from mathutils.bvhtree import BVHTree
        self._s["tree"] = BVHTree.FromPolygons([Vector(p) for p in v], [tuple(int(i) for i in q) for q in t])

    def cut(self, x):
        """The surface cut at station x: (k, 2, 2) segments in (y, z)."""
        key = round(x, 6)
        got = self._s["cuts"].get(key)
        if got is not None:
            return got
        self._mesh()
        v, t = self._s["v"], self._s["t"]
        d = v[:, 0] - x
        dt = d[t]
        cross = (dt.min(axis=1) < 0) & (dt.max(axis=1) > 0)
        segs = []
        for tri, dd in zip(t[cross], dt[cross]):
            pts = []
            for k in range(3):
                i, j = tri[k], tri[(k + 1) % 3]
                di, dj = dd[k], dd[(k + 1) % 3]
                if (di < 0) != (dj < 0):
                    u = di / (di - dj)
                    p = v[i] + u * (v[j] - v[i])
                    pts.append((p[1], p[2]))
            if len(pts) == 2:
                segs.append(pts)
        got = np.array(segs, dtype=float).reshape(-1, 2, 2)
        self._s["cuts"][key] = got
        return got

    def __call__(self, x):
        s = dict(self.orig(min(max(x, 0.0), self.L)))
        segs = self.cut(x)
        if len(segs):
            ys, zs = segs[..., 0], segs[..., 1]
            s["w"] = float(np.abs(ys).max())
            if not self.half:
                s["zt"], s["zb"] = float(zs.max()), float(zs.min())
            else:
                s["zt"] = max(s["zt"], float(zs.max()))
        elif x > 0.5 * self.L:
            s["w"] = 0.0
        s["zc"] = min(max(s.get("zc", 0.5 * (s["zt"] + s["zb"])), s["zb"]), s["zt"])
        s["bh"] = 0.0
        if not self.boost:
            s.pop("top_boost", None)
        return s

    def section(self, x, n, inset=0.0):
        import cockpit_geo as G
        key = (round(x, 6), n, round(inset, 6), self.boost)
        got = self._s["sections"].get(key)
        if got is not None:
            return list(got)
        formula = G._formula_section(self.orig if self.boost else (lambda q: {k: v for k, v in self.orig(q).items() if k != "top_boost"}), x, n, inset)
        if x <= 1e-6 or (self.both_ends and x >= self.L - 1e-6):
            self._s["sections"][key] = formula
            return list(formula)
        segs = self.cut(x)
        s = self(x)
        if not len(segs):
            out = [(0.0, s["zt"])] * n if x > 0.5 * self.L else formula
            self._s["sections"][key] = out
            return list(out)
        c = np.array([0.0, s["zc"] if not self.half else self.orig(x).get("zc", 0.0)])
        P, Q = segs[:, 0, :], segs[:, 1, :]
        E = Q - P
        out = []
        for j in range(n):
            th = G.theta_at(s, j, n)
            d = np.array([math.sin(th), math.cos(th)])
            den = d[0] * E[:, 1] - d[1] * E[:, 0]
            ok = np.abs(den) > 1e-12
            w = P - c
            with np.errstate(divide="ignore", invalid="ignore"):
                t = (w[:, 0] * E[:, 1] - w[:, 1] * E[:, 0]) / den
                u = (w[:, 0] * d[1] - w[:, 1] * d[0]) / den
            good = ok & (u >= -1e-9) & (u <= 1 + 1e-9) & (t > 1e-9)
            if not good.any():
                out.append(formula[j])
                continue
            k = int(np.argmax(np.where(good, t, -np.inf)))
            p = c + t[k] * d
            if inset:
                e = E[k] / max(np.linalg.norm(E[k]), 1e-12)
                nrm = np.array([e[1], -e[0]])
                if nrm.dot(p - c) < 0:
                    nrm = -nrm
                p = p - inset * nrm
            out.append((float(p[0]), float(p[1])))
        self._s["sections"][key] = out
        return list(out)

    # for laying windows
    def top(self, x, y=0.0):
        from mathutils import Vector
        self._mesh()
        h = self._s["tree"].ray_cast(Vector((x, y, 9.0)), Vector((0, 0, -1)), 20.0)
        return h[0].z if h[0] is not None else None

    def half_width(self, x, z):
        from mathutils import Vector
        self._mesh()
        h = self._s["tree"].ray_cast(Vector((x, 9.0, z)), Vector((0, -1, 0)), 20.0)
        return h[0].y if h[0] is not None else None

    def zmax(self):
        self._mesh()
        return float(self._s["v"][:, 2].max())


# ---------------------------------------------------------------------------------------- the seats

def kitten_seats(stem):
    """{seat key: (x, y, z) of its seat point, in the part's own coordinates} for the kittens shown in Rhen's file."""
    d = data()
    off = np.array(d["cages"][f"{stem} cage"]["world"])[:3, 3]
    out = {}
    for name, k in d["kittens"].items():
        mine = name.startswith(stem + " kitten ") or (stem == "Kestrel" and name.startswith("Kitten "))
        if not mine or not k["visible"]:
            continue
        key = "Seat" + name.split("Seat")[1].split(",")[0]
        M = np.array(k["world"])
        up = M[:3, 2] / np.linalg.norm(M[:3, 2])
        p = M[:3, 3] + SEAT_DROP * up - off
        out[key] = tuple(float(round(c, 4)) for c in p)
    return out


def set_seats(spec, stem):
    got = kitten_seats(stem)
    seats = spec["seats"]
    new = []
    for i, s in enumerate(seats):
        p = got.get(f"Seat{i + 1}")
        new.append(list(p) if p else list(s["eye"]))
    for i, s in enumerate(seats):                        # a seat and its mirror twin: the lower of the two
        for j, t in enumerate(seats):
            if j > i and abs(s["eye"][0] - t["eye"][0]) < 0.02 and abs(s["eye"][1] + t["eye"][1]) < 0.02 and abs(s["eye"][1]) > 0.02:
                z = min(new[i][2], new[j][2])
                x = 0.5 * (new[i][0] + new[j][0])
                yy = 0.5 * (abs(new[i][1]) + abs(new[j][1]))
                new[i] = [x, math.copysign(yy, s["eye"][1]), z]
                new[j] = [x, math.copysign(yy, t["eye"][1]), z]
            elif j > i:
                pass
    for i, s in enumerate(seats):
        if abs(s["eye"][1]) < 0.02:
            new[i][1] = 0.0                             # on the centre line it was, on the centre line it stays
        s["eye"] = tuple(round(c, 4) for c in new[i])
    upright = [s["eye"][2] for s in seats if not s.get("lying")]
    if upright and "floor" in spec and not spec.get("ceiling") and spec.get("cabin"):
        spec["floor"] = round(min(spec["floor"], min(upright) - UNDER_SEAT), 4)


def head_room(spec, cs, X):
    """Seats down, a centimetre at a time and no more than six, until the kitten's head is HEAD_CLEAR inside the outer skin."""
    if not os.path.exists(HEAD_POINTS):
        NOTES.setdefault(X, []).append("head room not checked: no kitten points")
        return
    from mathutils import Vector
    pts = np.load(HEAD_POINTS)
    cs._mesh()
    tree = cs._s["tree"]
    seats = spec["seats"]
    drops = []
    for s in seats:
        if s.get("lying"):
            drops.append(0.0)
            continue
        yaw = math.radians(s.get("yaw", 0.0))
        c, sn = math.cos(yaw), math.sin(yaw)
        base = np.array(s["eye"])
        world = np.stack((base[0] + c * pts[:, 0] - sn * pts[:, 1], base[1] + sn * pts[:, 0] + c * pts[:, 1], base[2] + pts[:, 2]), axis=1)
        eye = Vector((base[0] + c * EYE[0], base[1] + sn * EYE[0], base[2] + EYE[1]))
        # no lower than the kitten can sit: its underside (0.63 under the seat point) on the cabin's liner, where the
        # cabin is 0.24 m wide. The Kite's kitten sits there already: its ears stay in the glass until the canopy is higher.
        sec = cs.section(float(base[0]), 240, spec["wall"])
        low = min((z for y, z in sec if abs(y) >= 0.12), default=-9.0)
        room = max(0.0, float(base[2]) - SEAT_DROP - low)
        want, most = HEAD_CLEAR_AT.get(X, HEAD_CLEAR), HEAD_DROP_MAX.get(X, 0.06)
        d = 0.0
        while d < min(most + 1e-4, room + 1e-6):
            worst = 9.0
            for q in world[::3]:
                w = Vector((q[0], q[1], q[2] - d))
                e = Vector((eye.x, eye.y, eye.z - d))
                dv = w - e
                L = dv.length
                h = tree.ray_cast(e, dv / L, L) if L > 1e-6 else (None,)
                if h[0] is not None:
                    worst = -1.0
                    break
                worst = min(worst, tree.find_nearest(w)[3])
            if worst >= want:
                break
            d += 0.01
        d = max(0.0, min(d, most, math.floor(room * 100.0) / 100.0))
        if worst < want:
            NOTES.setdefault(X, []).append(f"a head still {'through' if worst < 0 else f'{1000 * worst:.0f} mm from'} the outer skin with the seat {round(100 * d)} cm down (it wants {1000 * want:.0f}); no more room under the kitten, or the most a seat may go down")
        drops.append(round(d, 3))
    for i, s in enumerate(seats):                        # a seat and its mirror twin: the same
        for j, t in enumerate(seats):
            if j != i and abs(s["eye"][0] - t["eye"][0]) < 0.02 and abs(s["eye"][1] + t["eye"][1]) < 0.02:
                drops[i] = max(drops[i], drops[j])
    for s, d in zip(seats, drops):
        if d > 0.0:
            s["eye"] = (s["eye"][0], s["eye"][1], round(s["eye"][2] - d, 4))
    if any(drops):
        NOTES.setdefault(X, []).append(f"seats down for head room, cm: {[round(100 * d) for d in drops]}")
        upright = [s["eye"][2] for s in seats if not s.get("lying")]
        if upright and "floor" in spec and not spec.get("ceiling") and spec.get("cabin"):
            spec["floor"] = round(min(spec["floor"], min(upright) - UNDER_SEAT), 4)


def eyes_of(spec):
    out = []
    for s in spec["seats"]:
        yaw = math.radians(s.get("yaw", 0.0))
        x, y, z = s["eye"]
        out.append((x + EYE[0] * math.cos(yaw), y + EYE[0] * math.sin(yaw), z + EYE[1]))
    return out


# ---------------------------------------------------------------------------------------- the windows

def canopy(spec, cs, down=25.0, ahead=5.0, reach=0.90, r=0.06, hinge="rear", open_deg=None):
    """
    cockpit_windows.canopy() as the builder's windows: a canopy pane a seat and a windscreen, all side-view cuts
    through both sides and over the top, the canopy (the mover) cut round the canopy panes. hinge "rear": at the top
    of the canopy's rear edge (A, B); "right": along its right-hand lower edge (G and the inline cockpits).
    """
    eyes = sorted((e for e, s in zip(eyes_of(spec), spec["seats"]) if s["role"] == "pilot" or len(spec["seats"]) <= 2), key=lambda e: e[0])
    front = eyes[-1]
    fx, fz = front[0], front[2]
    w = cs.half_width(fx, fz - 0.2) or 0.45
    z_s = fz - w * math.tan(math.radians(down))
    sill = lambda x: z_s - 0.07 * (x - fx)
    Z = round(cs.zmax() + 0.5, 3)
    cab0, cab1 = spec["cabin"]
    cuts = [max(eyes[0][0] - 0.62, cab0 + 0.08)] + [0.5 * (a[0] + b[0]) for a, b in zip(eyes, eyes[1:])] + [fx + 0.30]
    wins = []
    for i in range(len(eyes)):
        x_r = cuts[i] + (0.035 if i > 0 else 0.0)
        x_b = cuts[i + 1] - (0.035 if i < len(eyes) - 1 else 0.0)
        lean = 0.0                                        # upright, as the canopy's own seam is: leaning (v1) it ran askew inside that seam
        wins.append({"name": "canopy" if len(eyes) == 1 else ("rear", "front")[i] if len(eyes) == 2 else f"canopy{i + 1}", "view": "both", "moving": True, "r": r,
                     "pts": [(round(x_r, 4), round(sill(x_r), 4)), (round(x_b, 4), round(sill(x_b), 4)), (round(x_b, 4), Z), (round(x_r + lean * (Z - sill(x_r)), 4), Z)]})
    x0 = fx + 0.30 + 0.07
    # short of the nose's tip; on a part with a joining face ahead, well short of that face: glass to within 6 cm of
    # it (v1) met whatever was joined on with a pane's edge
    # (0.30 m short; on a part too short for that, as near as 0.12 m, so that the windscreen is half a metre long)
    L = spec["L"]
    x_end = min(max(L - 0.30, min(L - 0.12, x0 + 0.50)) if spec.get("both_ends") else L - 0.06, float(cs._s["xmax"]) - 0.06)
    x_f = fx + reach
    while x_f < x_end and (cs.top(x_f) or -9) > fz - math.tan(math.radians(ahead)) * (x_f - fx):
        x_f += 0.02
    x_f = min(x_f, x_end)
    while x_f > x0 + 0.25 and ((cs.top(x_f) or -9) - sill(x_f)) < 0.08:
        x_f -= 0.02
    rise = max(0.08, (cs.top(x_f) or 0.0) - sill(x_f))
    foot = max(x_f - 0.25, x0 + 0.12)
    wins.append({"name": "windscreen", "view": "both", "r": r,
                 "pts": [(round(x0, 4), round(sill(x0), 4)), (round(foot, 4), round(sill(foot), 4)), (round(foot + (x_f - foot) * (Z - sill(foot)) / rise, 4), Z), (round(x0, 4), Z)]})
    if x_f + 0.08 > cab1:                                 # the cabin reaches past the windscreen, or the glass looks into the solid nose
        spec["cabin"] = (cab0, round(min(x_f + 0.08, x_end), 4))
    # the canopy, cut round its panes
    xm_r, xm_f = cuts[0] - 0.08, fx + 0.30 + 0.035
    below = 0.10 if hinge == "rear" else 0.045
    low = lambda x: sill(x) - below
    mv = dict(spec.get("mover", {}))
    mv.update({"view": "both", "pts": [(round(xm_r, 4), round(low(xm_r), 4)), (round(xm_f, 4), round(low(xm_f), 4)), (round(xm_f, 4), Z + 0.1), (round(xm_r, 4), Z + 0.1)]})
    if hinge == "rear":
        zt = cs.top(xm_r)
        mv["hinge"] = ((round(xm_r, 4), -0.2, round(zt, 4)), (round(xm_r, 4), 0.2, round(zt, 4)))
    else:
        ha, hb = xm_f - 0.05, xm_r + 0.06
        mv["hinge"] = tuple((round(x, 4), round(-(cs.half_width(x, low(x)) or 0.4) - 0.012, 4), round(low(x), 4)) for x in (ha, hb))
    if open_deg:
        mv["open_deg"] = open_deg
    mv.pop("from", None)
    spec["mover"] = mv
    return wins, sill, low, x_f


def albatross_windows(spec, cs):
    """cockpit_windows.albatross(): three panes a side round an upright axis at the front pilots' eyes, and a side window each for the rear pair."""
    eyes = eyes_of(spec)
    ex, ez = max(e[0] for e in eyes), max(eyes, key=lambda e: e[0])[2]
    R = 0.9
    wins = []
    for name, b0, b1, lo, hi in (("front", 3.0, 30.0, ez - 0.05, ez + 0.40), ("quarter", 34.5, 66.0, ez - 0.14, ez + 0.38), ("side", 70.5, 108.0, ez - 0.22, ez + 0.32)):
        for sgn, tag in ((1.0, "L"), (-1.0, "R")):
            u0, u1 = sorted((sgn * R * math.radians(b0), sgn * R * math.radians(b1)))
            wins.append({"name": f"{name}{tag}", "visor": {"axis_x": round(ex, 4), "R": R}, "r": 0.07,
                         "pts": [(round(u0, 4), round(lo, 4)), (round(u1, 4), round(lo, 4)), (round(u1, 4), round(hi, 4)), (round(u0, 4), round(hi, 4))]})
    rear = min(eyes, key=lambda e: e[0])
    hatch_front = max(p[0] for p in spec["mover"]["pts"])
    x0 = max(rear[0] - 0.32, hatch_front + spec["mover"].get("r", 0.1) + 0.10)
    wins.append({"name": "aft", "view": "left", "r": 0.11, "from": 0.2,
                 "pts": [(round(x0, 4), round(rear[2] - 0.20, 4)), (round(rear[0] + 0.34, 4), round(rear[2] - 0.20, 4)),
                         (round(rear[0] + 0.34, 4), round(rear[2] + 0.30, 4)), (round(x0, 4), round(rear[2] + 0.30, 4))]})
    keep = [w for w in spec["windows"] if w["name"] == "port"]    # the hatch's own window
    return wins + keep


def glare_panel(spec, X, x_f):
    """The dark panel ahead of the windscreen: from 4 cm ahead of the new windscreen's end on the crown to where the old one stopped."""
    old = {"A": (2.90, 3.74, 22.5), "B": (3.90, 4.80, 22.5), "G": (3.04, 3.20, 30.0)}.get(X)
    orig = spec["scheme"]
    if old:
        o0, d1, th_d = old
    else:                                                 # an inline cockpit: from the old windscreen's base to the part's end, 14 degrees to a side
        o0 = spec["bands"][-1] if spec.get("bands") else None      # module_specs.inline_cockpit puts it last
        d1, th_d = spec["L"] + 1.0, 14.0
    d0 = round(x_f + 0.04, 4)
    on = d0 < min(d1, spec["L"]) - 0.12

    def scheme(x, th):
        r = orig(x, th)
        if r == "dark":
            r = orig(x, 60.0)                             # what the skin there wears without the old panel
        if on and d0 < x < d1 and th < th_d:
            return "dark"
        return r
    spec["scheme"] = scheme
    bands = [b for b in spec.get("bands", []) if o0 is None or abs(b - o0) > 1e-6]
    spec["bands"] = bands + ([d0] if on else [])
    NOTES.setdefault(X, []).append(f"anti-glare panel from x {d0}" if on else "no room for an anti-glare panel")


def clear_rings(spec, X, x0, x_f):
    """
    A ring seam (a line round the body) that crosses the windscreen stopped dead at the glass, a loose end (the
    Kestrel's at 3.30, the Harrier's at 4.30: laid out for the old, shorter windscreens). It moves to 4 cm ahead of
    the new windscreen, where the anti-glare panel begins, and a long seam that ended on it ends there too.
    """
    new = round(x_f + 0.04, 4)
    moved = {}
    rings = []
    for r in spec.get("rings", []):
        if x0 - 0.03 < r < x_f + 0.03:
            if new < spec["L"] - 0.2 and all(abs(new - q) > 0.15 for q in spec.get("rings", []) if q != r):
                moved[r] = new
                rings.append(new)
            else:
                moved[r] = None
        else:
            rings.append(r)
    if moved:
        spec["rings"] = rings
        spec["strakes"] = [(a, b, moved.get(c, c)) for a, b, c in spec.get("strakes", []) if moved.get(c, c) is not None]
        NOTES.setdefault(X, []).append(f"ring seams moved off the windscreen: {moved}")


def clear_side_seam(spec, X, cs, low):
    """
    The long seam along the body's side (a "strake" at 90 degrees) ran within a finger of the canopy's lower seam on the
    Kestrel and ON it on the Kite, and on into the Kite's ground window: two lines where one is meant (seen on the
    baked parts, 2026-11-29). Where the two come within 8 cm of each other it ends on the last ring behind the canopy.
    """
    mv = spec.get("mover")
    if not mv:
        return
    x_r, x_f = min(q[0] for q in mv["pts"]), max(q[0] for q in mv["pts"])
    out = []
    for a, b, c in spec.get("strakes", []):
        if a == 90 and c > x_r and any(abs(low(x) - cs(x)["zc"]) < 0.08 for x in (x_r + (x_f - x_r) * i / 12.0 for i in range(13))):
            behind = [r for r in spec.get("rings", []) if b < r < x_r - 0.05]
            if behind:
                out.append((a, b, max(behind)))
            NOTES.setdefault(X, []).append(f"the side seam ends at x {max(behind) if behind else None}: it ran along the canopy's seam")
        else:
            out.append((a, b, c))
    spec["strakes"] = out


def clear_panels(spec, X):
    """Access panels that come within 6 cm of a side-view window or of the canopy's seam are left out."""
    boxes = []
    for w in list(spec.get("windows", [])) + ([spec["mover"]] if spec.get("mover") else []):
        if "pts" in w and "visor" not in w and w.get("view") != "top":
            xs, zs = [p[0] for p in w["pts"]], [p[1] for p in w["pts"]]
            boxes.append((min(xs) - 0.06, max(xs) + 0.06, min(zs) - 0.06, max(zs) + 0.06, w.get("name", "?")))
    keep = []
    for pn in spec.get("panels", []):
        xs, zs = [p[0] for p in pn["pts"]], [p[1] for p in pn["pts"]]
        hit = [b[4] for b in boxes if min(xs) < b[1] and max(xs) > b[0] and min(zs) < b[3] and max(zs) > b[2]]
        if hit:
            NOTES.setdefault(X, []).append(f"access panel at x {min(xs)} to {max(xs)} left out: it met {hit}")
        else:
            keep.append(pn)
    spec["panels"] = keep


def lower_pattern(spec, X, eye_was):
    """
    The windscreen pattern Rhen picked, laid lower by as much as the pilots' eyes came down: the visor's centre
    comes down by that much, and the anchor on the top centre line stands that much higher on the sheet (the sheet's
    metres are the body's divided by "scale").
    """
    eye_now = max(eyes_of(spec), key=lambda e: e[0])[2]
    dz = round(eye_was - eye_now, 4)
    for w in spec["windows"]:
        if "pattern" in w:
            w["centre"] = (w["centre"][0], round(w["centre"][1] - dz, 4))
            w["anchor"] = (w["anchor"][0], round(w["anchor"][1] + dz / w["scale"], 4))
            w.update(PATTERN_TRIM.get(X, {}))
    NOTES.setdefault(X, []).append(f"windscreen pattern {dz} m lower")
    return dz


PATTERN_TRIM = {"D": {"centre": (1.60, 0.07), "anchor": (2.65, 0.347)}}       # the Heron: 7 cm lower again than the eyes came down, so the side panes' sills are under the pilots' eyes (trial e, 2026-11-29; 10 cm aft as well, trial d, RAISED the panes: the crown is higher there)


def albatross_band(spec, cs, X):
    """
    A flight deck's glazing as one band round the nose: three panes a side and a post on the centre line. Every pane
    is a cut seen from the side ("left": the left side and its mirror), so in the side view the sill is one straight
    line and the head another, parallel to it, falling 2 degrees toward the nose; the posts are raked alike. The
    front panes close over the nose's crown, where the crown comes down through the head line.

    The sill is 0.20 m under the front pilots' eyes (they sit 0.45 m from the wall: 24 degrees under level abeam), the
    head 0.30 over them. The band begins 0.50 m behind the eyes, beside the head, and ends where a pilot sees level
    ahead over the nose, which stands higher than Rhen's eyes for more than a metre.
    """
    eyes = eyes_of(spec)
    front = max(eyes, key=lambda e: e[0])
    rear = min(eyes, key=lambda e: e[0])
    ex, ez = front[0], front[2]
    S = lambda x: ez - 0.20 - 0.035 * (x - ex)
    H = lambda x: S(x) + 0.50
    rake = -0.30                                            # a post's top stands this much aft of its foot, a metre of height
    post = 0.075
    x0 = ex - 0.50
    # the front end: where the skin beside the centre line is down at the front pilots' eye height, and a little more
    x_f = ex + 0.9
    while x_f < spec["L"] - 0.45 and (cs.top(x_f, 0.30) or -9) > ez - 0.02:
        x_f += 0.02
    x_f = round(x_f + 0.10, 3)
    third = (x_f - x0 - 2 * post) / 3.0
    wins = []
    a = x0
    for name in ("side", "quarter", "front"):
        b = a + third
        back = lambda x, z: x + rake * (z - S(x))
        pts = [(round(a, 4), round(S(a), 4)), (round(b, 4), round(S(b), 4)), (round(back(b, H(b)), 4), round(H(b), 4)), (round(back(a, H(a)), 4), round(H(a), 4))]
        if name == "front":                                 # its front end upright, rounded more: the band's nose
            pts = [(round(a, 4), round(S(a), 4)), (round(b, 4), round(S(b), 4)), (round(b, 4), round(H(b), 4)), (round(back(a, H(a)), 4), round(H(a), 4))]
        wins.append({"name": name, "view": "left", "r": 0.08, "from": 0.045, "pts": pts})
        a = b + post
    # the rear seats' window and the hatch's, on the band's own two lines
    hatch = spec["mover"]["pts"]
    hx = 0.5 * (min(q[0] for q in hatch) + max(q[0] for q in hatch))
    ax = max(rear[0] - 0.06, max(q[0] for q in hatch) + spec["mover"].get("r", 0.1) + 0.14 + 0.21)
    for name, cx, view, extra in (("aft", ax, "left", {}), ("port", hx, "left1", {"moving": True})):
        z0, z1 = S(cx) + 0.04, H(cx) - 0.04
        wins.append(dict({"name": name, "view": view, "r": 0.11, "from": 0.2,
                          "pts": [(round(cx - 0.21, 4), round(z0, 4)), (round(cx + 0.21, 4), round(z0, 4)), (round(cx + 0.21, 4), round(z1, 4)), (round(cx - 0.21, 4), round(z1, 4))]}, **extra))
    spec["windows"] = wins
    cab0, cab1 = spec["cabin"]
    spec["cabin"] = (cab0, round(max(cab1, x_f + 0.06), 4))
    # the black paint: over the band's whole height (down to the belly's black), from 14 cm behind the band
    d0 = round(x0 + rake * 0.5 - 0.14, 3)
    orig = spec["scheme"]

    def scheme(x, th):
        r = orig(x, th)
        if r == "paint" and d0 < x < 5.15 and th <= 90.0:
            return "dark"
        return r
    spec["scheme"] = scheme
    spec["bands"] = [b_ for b_ in spec.get("bands", []) if abs(b_ - 3.42) > 1e-6] + [d0]
    # the seams: the ring at 3.20 crossed the side pane's corner, the top seam ran on between the front panes and stopped,
    # the side seam ran into the rear seats' window. A ring on the black paint's edge; the top seam to there; the side
    # seam to the ring behind the hatch.
    spec["rings"] = [d0 if abs(r_ - 3.20) < 1e-6 else r_ for r_ in spec.get("rings", [])]
    spec["strakes"] = [(0, 0.0, d0), (90, 0.0, 1.30)]
    NOTES.setdefault(X, []).append(f"band of panes from x {round(x0, 2)} to {x_f}, sill {round(S(ex), 3)} and head {round(H(ex), 3)} at the pilots; black paint from x {d0}")


# ---------------------------------------------------------------------------------------- the specs

def apply(X, spec):
    stem = STEM.get(X)
    if stem is None or not os.path.exists(SOURCE):
        return spec
    NOTES[X] = []
    was = max(eyes_of(spec), key=lambda e: e[0])[2]       # the pilots' eyes as the old windows were drawn for
    set_seats(spec, stem)
    if X not in RESHAPED:
        if X == "D":
            lower_pattern(spec, X, was)
        clear_panels(spec, X)
        spec["owner_reshape"] = "seats" + (", windscreen lower" if X == "D" else "")
        return spec
    cs = CageShape(stem, spec)
    spec["shape"] = cs
    head_room(spec, cs, X)
    if X == "C":
        albatross_band(spec, cs, X)
    else:
        # The Kite and the 1 m inline cockpit opened sideways, hinged along the right rail. With the rail down at the
        # body's widest line that canopy swung its lower edge into the body (egress_test --design: 18 and 13 triangles
        # cut, the Kite's way out 0.39 m), so they open at the back as the Kestrel does, which passes.
        opts = {"A": dict(hinge="rear"), "B": dict(hinge="rear"), "G": dict(hinge="rear", open_deg=85.0),
                "F": dict(hinge="rear", open_deg=85.0), "I": dict(hinge="right", down=15.0), "J": dict(hinge="right", down=15.0)}[X]
        wins, sill, low, x_f = canopy(spec, cs, **opts)
        if X == "G":                                       # the Kite's ground windows: under the canopy's new lower edge, as far under it as before
            knee = next(w for w in spec["windows"] if w["name"] == "knee")
            rail_old = lambda x: 0.26 - 0.145 * (x - 1.10)
            shift = lambda x: (low(x) - 0.085) - (rail_old(x) - 0.09)       # 8.5 cm under the canopy's seam: at 4.5 its frame lay against that seam
            knee = dict(knee, pts=[(x, round(z + shift(x), 4)) for x, z in knee["pts"]])
            wins.append(knee)
        spec["windows"] = wins
        glare_panel(spec, X, x_f)
        clear_rings(spec, X, min(p_[0] for w_ in wins if w_["name"] != "knee" for p_ in w_["pts"]), x_f)
        clear_side_seam(spec, X, cs, low)
    clear_panels(spec, X)
    spec["owner_reshape"] = "shape, seats, windows v2"
    return spec


def wrap(X, make):
    def made():
        return apply(X, make())
    made.__name__ = getattr(make, "__name__", "spec") + "_owner"
    return made
