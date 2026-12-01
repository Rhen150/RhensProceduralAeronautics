"""
A hand-reshaped cage made smooth again, and made to clear its kittens' heads (2026-11-29).

    blender -b --factory-startup --python blender/cockpit_cage_smooth.py -- G I

Rhen, looking at the rebuilt cockpits in Blender: "the jump jet (i think Kite Shell) and Inline2 Shell need some
work on the meshes. the jump jet cockpit has ears sticking out and i did a bad job on the mesh for the 2m." Seen under
a glossy light Rhen's two cages have a crease behind the Kite's canopy and, on the 2 m inline cockpit, a lumpy hump with
a dip behind it; and the Kite's kitten, which sits on the cabin's liner and can go no lower, has its ear tips in the
glass.

WHAT THIS DOES, for each letter given. It keeps what Rhen was doing (a hump as big and as wide as Rhen made it) and takes
out what Rhen was not:

  1. Rhen's surface and the spec's own formula are both read as a radius round the body's centre line, at every 2 cm of
     station and every degree round: r(x, angle).
  2. The canopy is DESIGNED again as one smooth shape of a simple kind, sized from Rhen's: its top line is Rhen's top line,
     smoothed along the body (0.14 m) and faded to nothing at a joining face, so the part still meets its neighbours
     exactly. The Kite's is the body's whole top half drawn as one superellipse up to that line (no bump standing on
     the body, so no crease where a bump begins and ends). The 2 m inline cockpit's is a dome on the cylinder, as wide
     as Rhen's hump. (Tried first and dropped: smoothing the difference between Rhen's surface and the formula, and adding
     a swelling where the head wanted room. It left the 2 m's hump wavy and gave the Kite two bumps over the ears.)
  3. Head room: every point of the game kitten's head, where Rhen seated it, must be CLEAR (46 mm: the glass's 24 and
     a centimetre and more to spare) inside the skin. One number says how square the canopy's shoulders are (the
     Kite) or how flat the dome's top is (the 2 m): it is fitted to Rhen's shape, and raised, and after that the top
     line lifted by centimetres, until the head is clear.
  4. A new, regular cage is made as cockpit_cage.py makes one (rings of points, the nose a square of quads) and pushed
     out until its SUBDIVIDED surface passes through that smooth target.

Written: blender/cages/owner_cages_v2.json (Rhen's file with these cages replaced; owner_reshape.py reads the newest),
and blender/cages/Cages_v2_smoothed.blend: each new cage, Rhen's own beside it (hidden), and the kittens, for Rhen to
look at and go on from. The figures printed: how far the new surface is from the target, from Rhen's, and the head's
clearance.
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cockpit_cage as CC                                 # noqa: E402
import cockpit_geo as G                                   # noqa: E402
import cockpit_specs as S                                 # noqa: E402
import owner_reshape as O                                 # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SRC = os.path.join(HERE, "cages", "owner_cages_v1.json")
DST = os.path.join(HERE, "cages", "owner_cages_v2.json")
CLEAR = 0.046
DX, NA = 0.02, 360
SET = {"G": dict(around=16, stations=14), "I": dict(around=16, stations=12)}
KIND = {"G": "top", "I": "dome"}                           # how each canopy is designed: see smooth_once


def plain_spec(X):
    """The spec as the formula has it, without Rhen's shape laid over it."""
    return S._modules.SPECS[X]() if X in S._modules.SPECS else getattr(S, "spec_" + X.lower())()


def gauss(a, sx, st, periodic=True):
    """a[x, angle] smoothed: sx cells along (edges held), st cells round (wrapping)."""
    out = a
    if sx > 0:
        k = np.exp(-0.5 * (np.arange(-int(3 * sx), int(3 * sx) + 1) / sx) ** 2)
        k /= k.sum()
        pad = len(k) // 2
        p = np.pad(out, ((pad, pad), (0, 0)), mode="edge")
        out = np.apply_along_axis(lambda c: np.convolve(c, k, mode="valid"), 0, p)
    if st > 0:
        k = np.exp(-0.5 * (np.arange(-int(3 * st), int(3 * st) + 1) / st) ** 2)
        k /= k.sum()
        acc = np.zeros_like(out)
        for i, w in enumerate(k):
            acc += w * np.roll(out, i - len(k) // 2, axis=1)
        out = acc
    return out


def smooth(X):
    """Until the head is clear of the FITTED cage's surface: a cage of few points rounds a swelling off, so the target asks for more."""
    ask = CLEAR
    for attempt in range(5):
        got = smooth_once(X, ask)
        low = min(got[4].values()) / 1000.0 if got[4] else 1.0
        if low >= O.HEAD_CLEAR + 0.004:
            return got
        bpy.data.objects.remove(got[1], do_unlink=True)
        ask += (O.HEAD_CLEAR + 0.008 - low)
        print(f"[smooth] {X}: the fitted cage left {1000 * low:.0f} mm; asking the target for {1000 * ask:.0f}", flush=True)
    return smooth_once(X, ask)


def smooth_once(X, CLEAR):
    spec = plain_spec(X)
    stem = O.STEM[X]
    L = spec["L"]
    half = bool(spec.get("trim"))
    both = bool(spec.get("both_ends"))
    O.SOURCE = SRC                                          # Rhen's own cage, whatever has been written since
    O._DATA = None
    cs = O.CageShape(stem, spec).even
    plain = lambda q: {k: v for k, v in spec["shape"](q).items() if k != "top_boost"}
    xs = np.arange(0.0, L + 1e-9, DX)
    if xs[-1] < L - 1e-6:
        xs = np.append(xs, L)
    th = np.arange(NA) * 2.0 * math.pi / NA
    cz = np.zeros(len(xs))
    r_own = np.zeros((len(xs), NA))
    r_for = np.zeros((len(xs), NA))
    for i, x in enumerate(xs):
        s = cs(float(x))
        c = spec["shape"](float(x)).get("zc", 0.0) if half else s["zc"]
        cz[i] = c
        pts = np.array(cs.section(float(x), NA))
        r_own[i] = np.hypot(pts[:, 0], pts[:, 1] - c)
        f = np.array(G._formula_section(plain, float(x), 1440))
        ang = np.mod(np.arctan2(f[:, 0], f[:, 1] - c), 2.0 * math.pi)
        rad = np.hypot(f[:, 0], f[:, 1] - c)
        o = np.argsort(ang)
        r_for[i] = np.interp(th, ang[o], rad[o], period=2.0 * math.pi)
    delta = r_own - r_for
    ramp = lambda v, a_, b_: np.clip((v - a_) / (b_ - a_), 0.0, 1.0) ** 2 * (3.0 - 2.0 * np.clip((v - a_) / (b_ - a_), 0.0, 1.0))
    win = ramp(xs, 0.04, 0.26) * (ramp(L - xs, 0.04, 0.26) if both else 1.0)        # nothing of Rhen's at a joining face
    g1 = lambda v, sig: gauss(v[:, None], sig / DX, 0)[:, 0]
    # the head, as (station index, half width, height) of every point
    head = np.load(O.HEAD_POINTS)
    seats = O.kitten_seats(stem)
    yaw = {f"Seat{i + 1}": math.radians(s_.get("yaw", 0.0)) for i, s_ in enumerate(spec["seats"])}
    heads = []
    for key, p_ in seats.items():
        a_ = yaw.get(key, 0.0)
        ca, sa = math.cos(a_), math.sin(a_)
        heads.append(np.stack((p_[0] + ca * head[:, 0] - sa * head[:, 1], p_[1] + sa * head[:, 0] + ca * head[:, 1], p_[2] + head[:, 2]), axis=1))
    H_ = np.concatenate(heads)
    hi = np.clip(np.rint(H_[:, 0] / DX).astype(int), 0, len(xs) - 1)
    crest = cz + r_own[:, 0]                                                # Rhen's top line
    par = np.linspace(0.0, math.pi, 721)                                    # round the left half, top to bottom

    def polar(i, y, z):
        """The outline (y >= 0, top to bottom) as a radius at every angle of `th`, mirrored."""
        ang = np.arctan2(y, z - cz[i])
        ang[0], ang[-1] = 0.0, math.pi
        o_ = np.argsort(ang)
        half_r = np.interp(np.minimum(th, 2.0 * math.pi - th), ang[o_], np.hypot(y, z - cz[i])[o_])
        return half_r

    if KIND[X] == "top":
        # THE KITE: the body's top half, from its widest line up, is one superellipse to a raised top line. No bump
        # standing on the body, so no crease where a bump would begin and end. H(x): how far the top line is raised
        # (Rhen's, smoothed); n: how square the top's shoulders are (2 is an ellipse), fitted to Rhen's width and then
        # raised until the head is clear.
        base = np.array([spec["shape"](float(x))["zt"] for x in xs])
        Hh = g1(np.maximum(crest - base, 0.0) * win, 0.14) * win
        wn = np.clip(Hh / max(Hh.max(), 1e-6), 0.0, 1.0) ** 0.6

        def build(n_c, lift):
            out = np.zeros_like(r_own)
            for i, x in enumerate(xs):
                q = spec["shape"](float(x))
                zc_ = cz[i]
                nt = q.get("nt", 2.0) + (n_c - q.get("nt", 2.0)) * wn[i]
                cc, ss = np.cos(par), np.sin(par)
                e = np.where(cc >= 0, 2.0 / nt, 2.0 / q.get("nb", 2.0))
                y = q["w"] * np.abs(ss) ** e
                z = zc_ + np.where(cc >= 0, (base[i] + Hh[i] + lift * wn[i] - zc_), (zc_ - q["zb"])) * np.sign(cc) * np.abs(cc) ** e
                out[i] = polar(i, y, z)
            return out
        knobs = [(n_c, 0.0) for n_c in (2.0, 2.25, 2.5, 2.75, 3.0, 3.25, 3.5, 3.75, 4.0)] + [(4.0, l_) for l_ in (0.01, 0.02, 0.03, 0.04, 0.06, 0.08)]
    else:
        # THE 2 m INLINE COCKPIT: a dome on the cylinder, z = cylinder + h(x) * (1 - |y / b(x)|^p)^2. h(x) and b(x) are Rhen's
        # hump's height and half width, smoothed along the body; p is how flat the dome's top is (2 is the old bell,
        # which is what was too narrow for a kitten's ears), fitted to Rhen's and then raised until the head is clear.
        R = np.array([spec["shape"](float(x))["w"] for x in xs])
        hh = g1(np.maximum(crest - (cz + R), 0.0) * win, 0.14) * win
        wid = np.zeros(len(xs))
        for i in range(len(xs)):
            up = r_own[i, :NA // 4] - R[i]                                   # Rhen's hump, from the top round to the side
            if up[0] > 0.03:
                j = int(np.argmax(up < 0.12 * up[0])) or len(up) - 1
                wid[i] = R[i] * math.sin(th[j])
        on = wid > 0
        wid[~on] = np.interp(xs[~on], xs[on], wid[on]) if on.any() else 0.5
        bb = np.maximum(g1(wid, 0.18), 0.30)

        def build(p_, lift, wide=0.0):
            out = np.zeros_like(r_own)
            for i, x in enumerate(xs):
                y = R[i] * np.sin(par)
                z = cz[i] + R[i] * np.cos(par)
                bw = min(bb[i] + wide, 0.97 * R[i])
                t = np.clip(np.abs(y) / bw, 0.0, 1.0)
                z = z + np.where(np.cos(par) > 0, (hh[i] + lift * (hh[i] / max(hh.max(), 1e-6)) ** 0.6) * (1.0 - t ** p_) ** 2, 0.0)
                out[i] = polar(i, y, z)
            return out
        knobs = [(p_, 0.0) for p_ in (2.0, 2.5, 3.0, 3.5, 4.0, 5.0, 6.0)] + [(6.0, l_) for l_ in (0.01, 0.02, 0.03, 0.05, 0.07)]

    def head_clear(rr):
        rho = np.hypot(H_[:, 1], H_[:, 2] - cz[hi])
        aa = np.mod(np.arctan2(H_[:, 1], H_[:, 2] - cz[hi]), 2.0 * math.pi)
        jj = np.rint(aa / (2.0 * math.pi) * NA).astype(int) % NA
        return float((rr[hi, jj] - rho).min())
    region = (crest - (cz + r_for[:, 0]) > -9) & (np.abs(delta).max(axis=1) > 0.02)       # where Rhen worked
    fits = []
    for kb in knobs:
        rr = build(*kb)
        err = float(np.sqrt(np.mean((rr[region][:, :NA // 4] - r_own[region][:, :NA // 4]) ** 2))) if region.any() else 0.0
        fits.append((kb, err, head_clear(rr)))
    ok = [f for f in fits if f[2] >= CLEAR]
    pick = min(ok, key=lambda f: f[1]) if ok else max(fits, key=lambda f: f[2])
    r = build(*pick[0])
    it = fits.index(pick)
    print(f"[smooth] {X} {stem}: Rhen's work moved the skin by up to {1000 * np.abs(delta).max():.0f} mm; the designed shape {KIND[X]} {pick[0]} is "
          f"{1000 * pick[1]:.0f} mm rms from Rhen's over the part Rhen worked, +{1000 * (r - r_own).max():.0f} / {1000 * (r - r_own).min():.0f} mm at most; "
          f"head {1000 * pick[2]:.0f} mm inside the target (asked {1000 * CLEAR:.0f}). Tried: {[(k_, round(1000 * e_), round(1000 * c_)) for k_, e_, c_ in fits]}", flush=True)

    def T(x, a):
        fi = min(max(x / DX, 0.0), len(xs) - 1.0)
        i0 = int(math.floor(fi))
        i1 = min(i0 + 1, len(xs) - 1)
        u = fi - i0
        fj = (a % (2.0 * math.pi)) / (2.0 * math.pi) * NA
        j0 = int(math.floor(fj)) % NA
        j1 = (j0 + 1) % NA
        v = fj - math.floor(fj)
        rr = (1 - u) * ((1 - v) * r[i0, j0] + v * r[i0, j1]) + u * ((1 - v) * r[i1, j0] + v * r[i1, j1])
        c = (1 - u) * cz[i0] + u * cz[i1]
        return Vector((x, rr * math.sin(a), c + rr * math.cos(a)))
    Wd = lambda x: T(x, 0.5 * math.pi).y
    st = SET.get(X, dict(around=16, stations=12))
    keep = ()                                               # a designed canopy has no crease to stand rings on
    bm, want, hf = CC.cage(spec, st["around"], st["stations"], keep, True, pt=T, width=Wd)
    ob = CC.fit(f"{stem} cage", bm, want, hf)
    # the target as a mesh, to measure against
    V = [T(float(x), float(a)) for x in xs for a in th]
    F = []
    for i in range(len(xs) - 1):
        for j in range(NA):
            k = (j + 1) % NA
            F.append((i * NA + j, (i + 1) * NA + j, (i + 1) * NA + k, i * NA + k))
    tree = BVHTree.FromPolygons(V, F)
    res = CC.measure(ob, tree)
    # the head against the new cage's own subdivided surface
    ob.modifiers["Subdivision"].levels = 3
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    ev = ob.evaluated_get(dg).to_mesh()
    ev.calc_loop_triangles()
    surf = BVHTree.FromPolygons([v.co.copy() for v in ev.vertices], [tuple(t.vertices) for t in ev.loop_triangles])
    ob.evaluated_get(dg).to_mesh_clear()
    clear = {}
    for key, w in zip(seats, heads):
        e = Vector(seats[key]) + Vector((0.14 * math.cos(yaw.get(key, 0.0)), 0.14 * math.sin(yaw.get(key, 0.0)), 0.125))
        worst = 9.0
        for q in w[::2]:
            p = Vector(q)
            dv = p - e
            h = surf.ray_cast(e, dv.normalized(), dv.length)
            worst = -1.0 if h[0] is not None else min(worst, surf.find_nearest(p)[3]) if worst >= 0 else worst
        clear[key] = round(1000 * worst)
    print(f"[smooth] {X} {stem}: new cage {res['points']} points, {res['quads']} quads; off the smooth target mean {res['mean mm']} mm, worst {res['worst mm']} mm; "
          f"(at {res['worst at']}); heads inside the skin by, mm: {clear} (wanted {round(1000 * O.HEAD_CLEAR)})", flush=True)
    me = ob.data
    out = {"co": [tuple(round(c_, 6) for c_ in v.co) for v in me.vertices], "faces": [tuple(p.vertices) for p in me.polygons]}
    return stem, ob, out, res, clear


def main():
    letters = [a for a in argv if len(a) == 1] or ["G", "I"]
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    d = json.load(open(SRC, encoding="utf-8"))
    sc = bpy.context.scene
    mat = bpy.data.materials.new("cage v2")
    mat.diffuse_color = (0.55, 0.75, 0.95, 0.38)
    old = bpy.data.materials.new("cage v1 (yours)")
    old.diffuse_color = (0.9, 0.5, 0.3, 0.5)
    y = 0.0
    with bpy.data.libraries.load(os.path.join(HERE, "cages", "Cockpits_cages_owner_snapshot.blend"), link=False) as (a, b):
        b.meshes = [m for m in a.meshes if m.startswith("kitten ")][:1]
    kit = b.meshes[0]
    notes = {}
    for X in letters:
        stem, ob, out, res, clear = smooth(X)
        was = d["cages"][f"{stem} cage"]
        d["cages"][f"{stem} cage"] = dict(was, co=out["co"], faces=out["faces"])
        notes[stem] = {"smoothed": True, "off target mm": res["worst mm"], "head clear mm": clear}
        coll = bpy.data.collections.new(f"{stem} v2")
        sc.collection.children.link(coll)
        for u in list(ob.users_collection):
            u.objects.unlink(ob)
        coll.objects.link(ob)
        ob.name = f"{stem} cage v2 (smoothed)"
        ob.data.materials.append(mat)
        ob.modifiers["Subdivision"].levels = 2
        ob.show_wire = True
        ob.data.use_mirror_y = True
        ob.location.y = y
        m1 = bpy.data.meshes.new(f"{stem} cage v1")
        m1.from_pydata([tuple(p) for p in was["co"]], [], [tuple(f) for f in was["faces"]])
        for p in m1.polygons:
            p.use_smooth = True
        m1.materials.append(old)
        o1 = bpy.data.objects.new(f"{stem} cage v1 (yours)", m1)
        coll.objects.link(o1)
        md = o1.modifiers.new("Subdivision", "SUBSURF")
        md.levels = 2
        if was.get("boundary_smooth"):
            md.boundary_smooth = was["boundary_smooth"]
        o1.location.y = y
        o1.hide_set(True) if o1.name in bpy.context.view_layer.objects else None
        W = np.array(was["world"])
        for name, k in d["kittens"].items():
            if name.startswith(stem + " kitten ") and k["visible"]:
                ko = bpy.data.objects.new(name, kit)
                coll.objects.link(ko)
                M = Matrix(k["world"])
                M.translation = M.translation - Vector(W[:3, 3]) + Vector((0.0, y, 0.0))
                ko.matrix_world = M
        y += 3.2
    d["smoothed"] = notes
    json.dump(d, open(DST, "w", encoding="utf-8"), indent=0)
    for screen in bpy.data.screens:
        for area in screen.areas:
            for space in area.spaces:
                if space.type == "VIEW_3D":
                    try:
                        space.shading.type = "SOLID"
                        space.shading.color_type = "MATERIAL"
                        space.region_3d.view_location = Vector((1.6, 1.4, 0.4))
                        space.region_3d.view_rotation = Vector((0.75, 0.6, 0.4)).to_track_quat("Z", "Y")
                        space.region_3d.view_distance = 8.0
                    except Exception:
                        pass
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "cages", "Cages_v2_smoothed.blend"))
    print("[smooth] written", DST, flush=True)


main()
