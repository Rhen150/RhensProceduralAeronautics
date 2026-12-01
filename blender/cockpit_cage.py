"""
A low-poly, all-quad cage of a cockpit's outside shape that, subdivided, comes close to the real skin: for the owner to
reshape by hand (2026-11-28: "can you make lowpoly versions that get a close approximation when subdivided?", so that
he can widen the canopies round the kittens' ears himself; "start with just 1 so we can see if that's practical"; then,
having reshaped the Kestrel's: "set up the rest of the cockpits in this way for me to adjust").

    blender -b --factory-startup --python blender/cockpit_cage.py -- B C D E G F I J [--try] [--around 16] [--stations 12] [--force]

WHAT THERE WAS BEFORE. Nothing of the kind: a cockpit's outside is a formula (its spec's `shape(x)`, a superellipse a
station with a bump on top for a canopy), lofted dense for the bake source and coarse for the game mesh. There was no
cage behind either.

WHAT THIS MAKES. One file a cockpit, blender/<Name>_cage_v1.blend, holding one mesh to work on, `<Name> cage`:
  * rings of points at stations along the body, closer together over the top (a canopy's bump is narrow against the
    body it stands on), with a point exactly on each side (where a chined body has its edge);
  * a nose closed by a square grid of quads (no triangles, no pole); a joining face left open;
  * for a top half (the 2 m and 3 m inline cockpits) only the half's own skin, a strip from one cut edge to the other;
  * a Subdivision Surface modifier, and mirror editing across Y switched on.
The cage's points do NOT lie on the skin. Subdividing pulls a surface inside its cage, so every point is pushed out
until the SUBDIVIDED surface passes through the place on the real skin that the point stands for (twenty rounds of:
move each point by what its subdivided position is short of its target). Then the subdivided surface is measured
against the real skin (a loft of the same formula, 360 round by 3 mm stations) and the distances printed.

With it, for reference and not selectable: the part as built (its game pieces as wire, the interior solid) and its
kittens, seated as built (hidden, red) and lowered by the seat study's drop (shown, orange). The file holds the game's
kitten mesh: it stays out of git (.gitignore has blender/*.blend).

AN EXISTING FILE IS NEVER WRITTEN OVER (without --force): once the owner has opened one it holds his work.
The Kestrel's (A) is his since 2026-11-28; it was made by this script's first form (`side=False` below keeps A as it was).

--try: several densities, the figures only, nothing saved.

NOT DONE: reading a reshaped cage back into the builder, which still takes its shape from the spec's formula; and the
windows, which are cut where the spec says and will have to come down for a lowered kitten to see out (the owner,
2026-11-28: "the windows being lower probably goes for most of them, we'll need to check new patterns for that").
"""
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cockpit_geo as G                                   # noqa: E402
import cockpit_specs as S                                 # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def opt(name, default, kind=float):
    return kind(argv[argv.index(name) + 1]) if name in argv else default


def point(shape, x, th):
    """The skin's point at station x and section angle th (cockpit_geo.section's own rule, for any angle)."""
    s = shape(x)
    w, zt, zb = max(s["w"], 0.0), s["zt"], s["zb"]
    zc = min(max(s.get("zc", 0.5 * (zt + zb)), zb), zt)
    c, sn = math.cos(th), math.sin(th)
    c = 0.0 if abs(c) < 1e-12 else c
    sn = 0.0 if abs(sn) < 1e-12 else sn
    e = 2.0 / (s.get("nt", 2.0) if c >= 0 else s.get("nb", 2.0))
    y = w * G.spow(sn, e)
    z = zc + ((zt - zc) if c >= 0 else (zc - zb)) * G.spow(c, e)
    bh, bw = s.get("bh", 0.0), max(s.get("bw", 0.0), 1e-6)
    if bh > 0.0 and c > 0 and abs(y) < bw:
        z += bh * (1.0 - (y / bw) ** 2) ** 2
    return Vector((x, y, z))


def spread(count, a, b, dens):
    """count + 1 angles from a to b, spaced by the density dens(angle): closer where it is higher."""
    steps = 3600
    cum = [0.0]
    for i in range(steps):
        cum.append(cum[-1] + dens(a + (i + 0.5) * (b - a) / steps))
    out, i = [], 0
    for h in range(count + 1):
        want = cum[-1] * h / count
        while i < steps - 1 and cum[i + 1] < want:
            i += 1
        f = 0.0 if cum[i + 1] <= cum[i] else (want - cum[i]) / (cum[i + 1] - cum[i])
        out.append(a + (i + f) * (b - a) / steps)
    out[0], out[-1] = a, b
    return out


def angles(n, top=2.2, side=True):
    """
    n section angles round a whole body, the first straight up, then round by the left (+Y); mirrored left and right;
    `top` times as close over the top as under the belly. side: a point exactly on each side (90 degrees), with five
    eighths of a side's points above it. (The Kestrel's cage, the first, was made without: side=False.)
    """
    half = n // 2
    dens = lambda t: 1.0 + (top - 1.0) * 0.5 * (1.0 + math.cos(t))            # t from 0 (top) to pi (bottom)
    if side:
        up = int(round(half * 5 / 8))
        out = spread(up, 0.0, 0.5 * math.pi, dens)[:-1] + spread(half - up, 0.5 * math.pi, math.pi, dens)
    else:
        out = spread(half, 0.0, math.pi, dens)
    return out + [2.0 * math.pi - t for t in reversed(out[1:-1])]


def strip_angles(n, edge, top=3.0):
    """n section angles (odd) across a top half, from its right cut edge (-edge) over the top (0) to its left (+edge)."""
    assert n % 2 == 1, "a half's strip needs a point on the centre line: an odd count"
    dens = lambda t: 1.0 + (top - 1.0) * 0.5 * (1.0 + math.cos(math.pi * min(abs(t) / edge, 1.0)))
    left = spread(n // 2, 0.0, edge, dens)
    return [-t for t in reversed(left[1:])] + left


def stations(spec, m, keep=()):
    """
    About m stations from the joining face to a ring short of the nose's tip (or to the front joining face of a body
    with two): evenly, and the stations in `keep` as they are (an even one within 0.6 of a step of a kept one gives
    way to it).
    """
    L = spec["L"]
    last = L if spec.get("both_ends") else L - 0.055 * L
    step = last / (m - 1)
    xs = [last * i / (m - 1) for i in range(m)]
    keep = [k for k in keep if 0.0 < k < last]
    xs = [x for i, x in enumerate(xs) if i in (0, m - 1) or all(abs(x - k) > 0.6 * step for k in keep)]
    return sorted(set(xs) | set(keep))


def bump_ends(spec):
    """
    Where a canopy's bump begins and ends, with a ring a little to each side of each. The bump leaves the skin at an
    angle there (a crease across the body), and a subdivided surface rounds a crease off unless rings stand close on
    both sides of it: evenly spaced rings left the surface 17 to 24 mm off the skin just ahead of the Kestrel's
    windscreen, at every density tried.
    """
    shape, L = spec["shape"], spec["L"]
    gap = 0.07 * max(1.0, spec["D"]) ** 0.5
    out, was = [], False
    steps = 2000
    for i in range(steps + 1):
        x = L * i / steps
        now = shape(x).get("bh", 0.0) > 1e-4
        if now != was and 0 < i:
            out += [round(x - gap, 3), round(x, 3), round(x + gap, 3)]
        was = now
    return tuple(out)


def cage(spec, n, m, keep=(), side=True, pt=None, width=None):
    """-> (bmesh, [the skin point each cage point stands for])."""
    # pt(x, angle) and width(x): a surface that is not the spec's formula (cockpit_cage_smooth.py: the owner's own
    # shape, smoothed). The angle is then the plain angle round from the top, about that surface's own centre line.
    shape, L = spec["shape"], spec["L"]
    P = pt if pt is not None else (lambda x, th: point(shape, x, th))
    Wd = width if width is not None else (lambda x: shape(x)["w"])
    half = "round" in spec and bool(spec.get("trim"))                         # a top half: a strip, not a ring
    if half:
        edge = math.radians(max(abs(a) for a in spec["round"]))
        ths = strip_angles(n + 1 if n % 2 == 0 else n, edge)
    else:
        assert n % 8 == 0, "round a whole body: a multiple of eight (the top centre line must fall on a point of the nose's square)"
        ths = angles(n, side=side)
    n = len(ths)
    xs = stations(spec, m, keep)
    bm = bmesh.new()
    want = []
    rings = []
    for x in xs:
        ring = []
        for th in ths:
            p = P(x, th)
            ring.append(bm.verts.new(p))
            want.append(p.copy())
        rings.append(ring)
    for r0, r1 in zip(rings, rings[1:]):
        for j in range(n - 1 if half else n):
            k = (j + 1) % n
            bm.faces.new((r0[j], r1[j], r1[k], r0[k]))
    if not half and not spec.get("both_ends"):
        # THE NOSE: the last ring is the rim of a square of k by k quads. A point of the square a share r of the way
        # from its middle to its rim stands where the body is r times as wide as at the last ring, at the angle of the
        # rim point it lies toward.
        k = n // 4
        last, x_last = rings[-1], xs[-1]
        w_last = Wd(x_last)

        def station_of(r):
            lo, hi = x_last, L
            for _ in range(50):
                mid = 0.5 * (lo + hi)
                if Wd(mid) > r * w_last:
                    lo = mid
                else:
                    hi = mid
            return 0.5 * (lo + hi)

        # the rim, walked round the square from the middle of its top side (ring point 0), toward +Y
        rim = {}
        mid_ = k // 2
        path = [(mid_ + i, k) for i in range(0, mid_ + 1)]                    # top side: middle -> the (+Y, top) corner
        path += [(k, k - i) for i in range(1, k + 1)]                         # +Y side, downward
        path += [(k - i, 0) for i in range(1, k + 1)]                         # bottom side, toward -Y
        path += [(0, i) for i in range(1, k + 1)]                             # -Y side, upward
        path += [(i, k) for i in range(1, mid_)]                              # top side, back to the middle
        assert len(path) == n, (len(path), n)
        grid = {}
        for j, ab in enumerate(path):
            grid[ab] = last[j]
            rim[ab] = ths[j]
        for a in range(1, k):
            for b in range(1, k):
                u, v = 2.0 * a / k - 1.0, 2.0 * b / k - 1.0                   # u toward +Y, v up
                r = max(abs(u), abs(v))
                if r < 1e-9:
                    p = Vector((L, 0.0, P(L, 0.0).z))
                else:
                    # the rim point this one lies toward, and its angle (between two rim points: the angle between theirs)
                    su, sv = u / r, v / r
                    fa, fb = (su + 1.0) * 0.5 * k, (sv + 1.0) * 0.5 * k
                    a0, b0 = min(int(math.floor(fa + 1e-9)), k), min(int(math.floor(fb + 1e-9)), k)
                    if abs(sv) >= 1.0 - 1e-9:                                 # on the top or the bottom side: between two columns
                        a1, t = min(a0 + 1, k), fa - a0
                        q0, q1 = rim[(a0, k if sv > 0 else 0)], rim[(a1, k if sv > 0 else 0)]
                    else:
                        b1, t = min(b0 + 1, k), fb - b0
                        q0, q1 = rim[(k if su > 0 else 0, b0)], rim[(k if su > 0 else 0, b1)]
                    d = (q1 - q0 + math.pi) % (2.0 * math.pi) - math.pi
                    p = P(station_of(r), q0 + d * t)
                grid[(a, b)] = bm.verts.new(p)
                want.append(p.copy())
        for a in range(k):
            for b in range(k):
                bm.faces.new((grid[(a, b)], grid[(a + 1, b)], grid[(a + 1, b + 1)], grid[(a, b + 1)]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    if half:                                                                  # an open strip has no inside to tell by: its top must face up
        top = max(bm.faces, key=lambda f: f.calc_center_median().z)
        if top.normal.z < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    for f in bm.faces:
        f.smooth = True
    bm.verts.ensure_lookup_table()
    return bm, want, half


def truth(spec):
    """The real skin, dense, as a tree to measure against."""
    L = spec["L"]
    xs = [L * i / 1500 for i in range(1501)]
    bm = G.loft(spec["shape"], xs, 360)
    bm.faces.ensure_lookup_table()
    ends = [f for f in bm.faces if len(f.verts) > 4]
    bmesh.ops.delete(bm, geom=ends, context="FACES")                          # a joining face is not skin
    tree = BVHTree.FromBMesh(bm)
    bm.free()
    return tree


def fit(name, bm, want, half=False, level=3, rounds=20):
    """Push the cage's points out until the subdivided surface passes through the skin points they stand for; -> the object."""
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    mod = ob.modifiers.new("Subdivision", "SUBSURF")
    mod.levels = mod.render_levels = level
    if half:
        mod.boundary_smooth = "PRESERVE_CORNERS"                              # a strip's four corners stay corners
    nv = len(me.vertices)
    want = np.array([tuple(p) for p in want])
    for _ in range(rounds):
        dg = bpy.context.evaluated_depsgraph_get()
        dg.update()
        ev = ob.evaluated_get(dg).to_mesh()
        co = np.empty(len(ev.vertices) * 3)
        ev.vertices.foreach_get("co", co)
        lim = co.reshape(-1, 3)[:nv]                                          # a subdivided mesh keeps the cage's points first
        ob.evaluated_get(dg).to_mesh_clear()
        cur = np.empty(nv * 3)
        me.vertices.foreach_get("co", cur)
        cur = cur.reshape(-1, 3) + (want - lim)
        me.vertices.foreach_set("co", cur.ravel())
        me.update()
    return ob


def measure(ob, tree, level=4):
    """How far the subdivided surface stands from the real skin: -> dict, in millimetres."""
    mod = ob.modifiers["Subdivision"]
    was = mod.levels
    mod.levels = level
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    ev = ob.evaluated_get(dg).to_mesh()
    d, worst = [], (0.0, None)
    for v in ev.vertices:
        hit = tree.find_nearest(v.co)
        d.append(hit[3])
        if hit[3] > worst[0]:
            worst = (hit[3], tuple(round(c, 3) for c in v.co))
    ob.evaluated_get(dg).to_mesh_clear()
    mod.levels = was
    d = np.array(d) * 1000.0
    me = ob.data
    return {"points": len(me.vertices), "quads": sum(1 for p in me.polygons if len(p.vertices) == 4), "other faces": sum(1 for p in me.polygons if len(p.vertices) != 4),
            "mean mm": round(float(d.mean()), 2), "95 % under mm": round(float(np.percentile(d, 95)), 2), "worst mm": round(float(d.max()), 2), "worst at": worst[1]}


# A's cage is as it was first made (and is the owner's now): its rings by hand, no point on the side.
# The others: the lightest of --try's densities that stays within about 10 mm of the skin (2026-11-28). B's fairing
# eases in over 0.75 to 1.08 and falls away over 3.885 to 4.05 (its spec's "stations"): rings on both, or the
# surface stood 50 mm off ahead of the windscreen.
SET = {"A": {"keep": (0.64, 0.70, 0.78, 3.02, 3.10, 3.16), "side": False},
       "B": {"keep": (0.75, 0.91, 1.08, 3.80, 3.885, 3.94, 3.995, 4.05, 4.12), "stations": 16},
       "C": {"around": 24, "stations": 12}, "D": {"around": 24, "stations": 16}, "E": {"around": 24, "stations": 16},
       "G": {"around": 16, "stations": 12}, "F": {"around": 16, "stations": 16},
       "I": {"around": 16, "stations": 12}, "J": {"around": 24, "stations": 12}}
if "--keep" in argv:
    for k_ in SET.values():
        k_["keep"] = tuple(float(v) for v in argv[argv.index("--keep") + 1].split(","))


def settings(X, spec):
    s = dict(SET.get(X, {}))
    s.setdefault("keep", bump_ends(spec))
    s.setdefault("side", True)
    # 16 round by 12 stations (and the kept ones): the lightest that stays within about 5 mm of the Kestrel's skin.
    # 24 round halves the mean (0.5 mm) for half as many points again; a cage to be moved by hand wants few points.
    s["around"] = opt("--around", s.get("around", 16), int)
    s["stations"] = opt("--stations", s.get("stations", 12), int)
    return s


def scene_for(X, spec, ob, res, out):
    """The cage's file: the part as built and its kittens for reference, the view set, saved."""
    name = spec.get("id", X)
    ob.modifiers["Subdivision"].levels = 2
    ob.modifiers["Subdivision"].render_levels = 3
    mat = bpy.data.materials.new("cage")
    mat.diffuse_color = (0.55, 0.75, 0.95, 0.38)                              # see-through in the viewport: the kitten is inside
    ob.data.materials.append(mat)
    ob.show_wire = True
    ob.data.use_mirror_y = True                                               # in Edit Mode a point moved on one side moves its twin (the body's left and right are +Y and -Y)
    ob["what this is"] = (f"{name}: a cage of {res['quads']} quads. Subdivided, it stands a mean {res['mean mm']} mm and at worst {res['worst mm']} mm "
                          f"from the skin as built. Made by blender/cockpit_cage.py; the builder does not read it back yet.")
    scene = bpy.context.scene
    ref = bpy.data.collections.new(f"{name} as built (reference, not selectable)")
    scene.collection.children.link(ref)
    design = os.path.join(HERE, "Cockpits_design.blend" if X in "ABCDEG" else f"Module_{X}_design.blend")
    with bpy.data.libraries.load(design, link=False) as (src, dst):
        dst.objects = [o for o in src.objects if o.startswith(f"Cockpit {X} game:")]
    for o in dst.objects:
        ref.objects.link(o)
        o.hide_select = True
        o.display_type = "SOLID" if o.name.endswith("Interior") else "WIRE"
    ref.hide_render = True
    # THE KITTENS: the game's own, seated by the game's rule (cockpit_kittens.py), once where the seat is and once
    # lowered by the seat study's drop. Plain colours: the game's textures are not put in this file.
    import cockpit_kittens as K
    study = os.path.join(HERE, "renders", "cockpits_kittens", "seat_study.json")
    drops = json.load(open(study, encoding="utf-8")).get(X, {}).get("seats", {}) if os.path.exists(study) else {}
    coats, eye, k_fwd, k_up = K.kittens()
    from_kitten = Matrix((k_fwd, k_up.cross(k_fwd), k_up)).transposed().to_4x4().inverted()
    cats = bpy.data.collections.new("Kittens")
    scene.collection.children.link(cats)

    def plain(label, colour):
        mt = bpy.data.materials.new(label)
        mt.diffuse_color = colour
        return mt

    built, low = plain("kitten, seat as built", (0.85, 0.22, 0.18, 1.0)), plain("kitten, seat lowered", (0.92, 0.55, 0.20, 1.0))
    seats = K.DATA["cockpits" if X in K.DATA["cockpits"] else "modules"][X].get("seats", [])
    for st in seats:
        f, u = Vector(st["forward"]).normalized(), Vector(st["up"]).normalized()
        to_seat = Matrix((f, u.cross(f), u)).transposed().to_4x4()
        d = drops.get(st["key"], {}).get("best", {}).get("drop", 0.0)
        # a kitten that needs no lowering is shown as built, in the lowered one's colour; otherwise both, the as-built one hidden
        for label, drop, mt, hidden in ((f"Kitten {st['key']}, seat as built", 0.0, built if d > 0.0 else low, d > 0.0),
                                        (f"Kitten {st['key']}, seat down {round(100 * d)} cm", d, low, False)):
            if drop == 0.0 and not label.endswith("as built"):
                continue
            me = coats[0].copy()
            me.materials.clear()
            me.materials.append(mt)
            for poly in me.polygons:
                poly.material_index = 0
            k = bpy.data.objects.new(label, me)
            cats.objects.link(k)
            k.matrix_world = Matrix.Translation(Vector(st["pos"]) - u * (K.SEAT_DROP + drop)) @ to_seat @ from_kitten
            # selectable: the owner moves a kitten to try a seat height (2026-11-28: "can you make all of the kittens selectable?")
            if hidden:
                k.hide_set(True)
    for me in coats:
        bpy.data.meshes.remove(me)
    bpy.data.orphans_purge(do_recursive=True)
    # how the file opens: solid view, looking at the cabin from ahead of the left side
    for screen in bpy.data.screens:
        for area in screen.areas:
            for space in area.spaces:
                if space.type != "VIEW_3D":
                    continue
                try:
                    space.shading.type = "SOLID"
                    space.shading.color_type = "MATERIAL"
                    space.shading.show_backface_culling = False
                    r3d = space.region_3d
                    r3d.view_perspective = "PERSP"
                    r3d.view_location = Vector((seats[0]["pos"][0], 0.0, seats[0]["pos"][2] - 0.2)) if seats else Vector((0.5 * spec["L"], 0.0, 0.0))
                    r3d.view_rotation = (Vector((0.85, 0.75, 0.38))).to_track_quat("Z", "Y")
                    r3d.view_distance = 3.2 * spec["D"] + 1.0
                except Exception as e:
                    print("[cage] view not set:", e, flush=True)
    scene["cage"] = json.dumps({X: res})
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out))
    print("[cage] saved", out, flush=True)


def main():
    letters = [a for a in argv if len(a) == 1 and a.isalpha()] or ["A"]
    for X in letters:
        spec = S.SPECS[X]()
        name = spec.get("id", X)
        out = os.path.join(HERE, f"{name}_cage_v1.blend")
        if "--try" not in argv and os.path.exists(out) and "--force" not in argv:
            print(f"[cage] {X}: {out} exists and is left alone (it may hold the owner's work). --force to write over it.", flush=True)
            continue
        bpy.ops.wm.read_factory_settings(use_empty=False)
        for o in list(bpy.data.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        tree = truth(spec)
        st = settings(X, spec)
        if "--try" in argv:
            for n, m in ((16, 10), (16, 12), (16, 16), (24, 12), (24, 16), (32, 16)):
                bm, want, half = cage(spec, n, m, st["keep"], st["side"])
                ob = fit(f"{name} cage {n}x{m}", bm, want, half)
                print(f"[cage] {X} {name} {n} round, {m} stations (kept {st['keep']}):", measure(ob, tree), flush=True)
                bpy.data.objects.remove(ob, do_unlink=True)
            continue
        bm, want, half = cage(spec, st["around"], st["stations"], st["keep"], st["side"])
        ob = fit(f"{name} cage", bm, want, half)
        res = measure(ob, tree)
        print(f"[cage] {X} {name} {st['around']} round, {st['stations']} stations (kept {st['keep']}):", res, flush=True)
        scene_for(X, spec, ob, res, out)


if __name__ == "__main__":          # cockpit_cage_smooth.py imports this file
    main()
