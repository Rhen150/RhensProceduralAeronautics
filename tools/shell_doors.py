"""Doors for the owner's hand-made gear fairings (owner, 2026-11-20: "can you experiment with making
doors for the new shells i made? try using as few doors as possible and use concealed curve hinges
like sedan rear hatch doors. try to reduce internal collisions though if you can."; then "a minimum of
2x doors per gear"; then the goal "get the concealed hinge looking right on bifold symmetrical doors").

Runs inside the open Blender (blender/parts/asm.blend) over the Blender MCP:
    exec(compile(open(p).read(), p, "exec"), {"__name__": "__main__", "ARGS": ["asm_nose", "asm_twist", "asm_bogie"]})
The owner's shells are left as they are (hidden); everything made here goes in the collection
"Door experiment", rebuilt from scratch per gear on each run. The hinges are linked copies of the
owner's "Concealed Sedan Rear Hatch Hinge" (editing it edits them all).

Per shell:
 1. Opening: the gear, sampled over the whole fold on the timeline, against the shell; where it
    crosses the surface.
 2. Doors: a symmetrical pair. The opening (seen from below) is a rounded rectangle along the shell,
    centred on its middle line and as wide as the widest crossing either side; it is split on the
    middle line, each half hinged along its outer edge. Cut from a thin skin of the shell, which
    keeps the rest with a panel gap.
 3. Hinge line: both doors on pivots the same depth inside their edges, opening the same angle (a
    mirror pair): the depth and angle whose two doors (swinging while the gear is stowed, open while
    it moves and stands) clear the gear and the shell best, then the smallest angle.
 4. Hinges: the owner's hinge (a pivot barrel, a spoke out to a strap on an arc round the pivot, its
    end on the door): scaled so the arc reaches from the pivot to the door's inner face about a
    quarter of the door's width in from the edge, turned so the strap's end meets the door, mirrored
    so the spoke stays clear of the shell's edge as the door swings (the strap, on its circle round
    the pivot, slides past the edge); hidden inside the shell when closed. Two per door at the same
    places along both doors, where they sweep clear of the gear.
 5. Animation: open while the gear is down or moving (its strut stands in the opening when down, as in
    KSP's gear bays), closed while stowed.
"""
import math
import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

if "ARGS" not in globals():
    ARGS = []
SHELLS = {
    "asm_nose": "asm_nose (animated) NewFairing",
    "asm_twist": "asm_nose (animated) NewFairing.001",
    "asm_trail": "asm_nose (animated) NewFairing.002",
    "asm_bogie": "asm_nose (animated) NewFairing.003",
    "asm_bogie6": "asm_nose (animated) NewFairing.004",
    "asm_c5_main": "asm_nose (animated) NewFairing.005",
    "asm_c5_nose": "asm_nose (animated) NewFairing.006",
    "asm_nose_l": "asm_nose (animated) NewFairing.007",
}
# "gear" or "gear:n", n the pairs of doors along the shell (one pair by default; a long bay can take
# a front and a back pair, each pair smaller and so hanging less far when open).
# "gear:nw" also takes the doors the shell's full width, up its sides to the cut, so each hinges along
# the level line where its side meets the fixed shell (for a bay whose underside bulges: hinged on
# the underside, the edge rises and falls along the door, a poor fit for a straight hinge line).
# "x" keeps the doors along X even when the bay is longer across.
PAIRS = {a.split(":")[0]: int(a.split(":")[1].rstrip("wx")) for a in ARGS if ":" in a}
WRAP = {a.split(":")[0] for a in ARGS if ":" in a and "w" in a.split(":")[1]}
KEEP_X = {a.split(":")[0] for a in ARGS if ":" in a and "x" in a.split(":")[1]}
WANT = [a.split(":")[0] for a in ARGS if a.split(":")[0] in SHELLS] or ["asm_nose", "asm_twist", "asm_bogie"]
COL = "Door experiment"
HINGE = "Concealed Sedan Rear Hatch Hinge"     # the owner's hinge model (2026-11-20)
R0, A_END = 0.9735, math.atan2(0.046, 0.9735)   # its strap's arc radius and door-end angle (model units)
# Timeline of the built gear (blender/build_models.py): down to 48, retracting to ~100, stowed to
# ~165, extending to ~222, then down (compressed, steered).
F_STOWED0, F_STOWED1, F_END = 102, 164, 356
CLOSE = (106, 126)     # doors close after the gear is up
OPEN = (142, 162)      # and open before it comes down
SKIN = 0.008           # door and shell skin thickness (m)
GAP = 0.004            # panel gap
MARGIN = 0.04          # door edge past the outermost crossing
CORNER = 0.07          # door corner radius (seen from below)
CLEAR = 0.006          # clear gap wanted between moving parts
HINGE_SHARE = 0.25     # the hinge's arc reaches this share of the door's width in from its edge


def collection():
    col = bpy.data.collections.get(COL)
    if col is None:
        col = bpy.data.collections.new(COL)
        bpy.context.scene.collection.children.link(col)
    return col


def wipe(prefix):
    for o in [o for o in bpy.data.objects if o.name.startswith(prefix)]:
        data = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if isinstance(data, bpy.types.Mesh) and data.users == 0:
            bpy.data.meshes.remove(data)


def evaluated_world(o):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = o.evaluated_get(dg)
    me = ev.to_mesh()
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.transform(o.matrix_world)
    ev.to_mesh_clear()
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def gear_points(root, frames, per_piece=500):
    """World points on every mesh under the gear's root, per frame."""
    sc = bpy.context.scene
    pieces = [c for c in root.children_recursive if c.type == 'MESH']
    local = {}
    for c in pieces:
        co = np.empty(len(c.data.vertices) * 3, dtype=np.float64)
        c.data.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        local[c.name] = co[::max(1, len(co) // per_piece)]
    out = {}
    for f in frames:
        sc.frame_set(f)
        pts = []
        for c in pieces:
            m = np.array(c.matrix_world)
            pts.append(local[c.name] @ m[:3, :3].T + m[:3, 3])
        out[f] = np.vstack(pts)
    return out


def rounded_rect(c, u, v, ha, hb, r, seg=8):
    r = min(r, ha, hb)
    pts = []
    for cx, cy, a0 in [(ha - r, hb - r, 0), (-(ha - r), hb - r, 90), (-(ha - r), -(hb - r), 180), (ha - r, -(hb - r), 270)]:
        for k in range(seg + 1):
            a = math.radians(a0 + 90 * k / seg)
            pts.append(c + u * (cx + r * math.cos(a)) + v * (cy + r * math.sin(a)))
    return pts


def half_rect(c, u, v, ha, hb, r, side, seam, seg=8, round_lo=True, round_hi=True):
    """One door of the pair: from the middle line (seam clear of it) out to this side's edge; the
    outer corners rounded (only at the opening's own ends when it is split along its length), the
    middle's square. Counter-clockwise seen from above."""
    b0, b1 = side * seam, side * hb
    r = min(r, ha, abs(b1 - b0) / 2)
    cy = b1 - side * r
    pts = [(-ha, b0), (ha, b0)]
    if round_hi:
        pts += [(ha - r + r * math.cos(math.radians(90 * k / seg)), cy + side * r * math.sin(math.radians(90 * k / seg))) for k in range(seg + 1)]
    else:
        pts += [(ha, b1)]
    if round_lo:
        pts += [(-(ha - r) + r * math.cos(math.radians(90 + 90 * k / seg)), cy + side * r * math.sin(math.radians(90 + 90 * k / seg))) for k in range(seg + 1)]
    else:
        pts += [(-ha, b1)]
    out = [c + u * a_ + v * b_ for a_, b_ in pts]
    area = sum(out[i][0] * out[(i + 1) % len(out)][1] - out[(i + 1) % len(out)][0] * out[i][1] for i in range(len(out)))
    return out if area > 0 else out[::-1]


def prism(name, outline, z0, z1):
    bm = bmesh.new()
    lo = [bm.verts.new((p[0], p[1], z0)) for p in outline]
    hi = [bm.verts.new((p[0], p[1], z1)) for p in outline]
    bm.faces.new(lo[::-1])
    bm.faces.new(hi)
    n = len(outline)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((lo[i], lo[j], hi[j], hi[i]))
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return o


def drop(o):
    me = o.data
    bpy.data.objects.remove(o, do_unlink=True)
    if me is not None and me.users == 0:
        bpy.data.meshes.remove(me)


def mesh_object(name, bm, col):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    o = bpy.data.objects.new(name, me)
    col.objects.link(o)
    return o


def bake(o, kind, **kw):
    """Apply one modifier to the object's own mesh."""
    m = o.modifiers.new("tmp", kind)
    for k, v in kw.items():
        setattr(m, k, v)
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
    o.modifiers.remove(m)
    old = o.data
    o.data = me
    bpy.data.meshes.remove(old)


def skin_of(bm_surface, name, col):
    """The shell's surface as a closed skin SKIN thick, inward."""
    o = mesh_object(name, bm_surface, col)
    bake(o, 'SOLIDIFY', thickness=SKIN, offset=-1.0, use_even_offset=True)
    return o


def pieces_x(o):
    """The mesh's connected pieces, largest first, each as its X span."""
    bm = bmesh.new(); bm.from_mesh(o.data); bm.faces.ensure_lookup_table()
    seen = set(); out = []
    for f in bm.faces:
        if f.index in seen:
            continue
        st = [f]; seen.add(f.index); xs = []
        while st:
            g = st.pop()
            xs += [w.co.x for w in g.verts]
            for e in g.edges:
                for h in e.link_faces:
                    if h.index not in seen:
                        seen.add(h.index); st.append(h)
        out.append((len(xs), min(xs), max(xs)))
    bm.free()
    return [(a, b) for _, a, b in sorted(out, reverse=True)]


def rot_about(p, u, ang):
    return Matrix.Translation(p) @ Matrix.Rotation(ang, 4, u) @ Matrix.Translation(-p)


def moved(pts, M):
    m = np.array(M)
    return pts @ m[:3, :3].T + m[:3, 3]


def near(tree, pts, r):
    """How many points come within r of the mesh."""
    n = 0
    for p in pts:
        if tree.find_nearest(Vector(p), r)[0] is not None:
            n += 1
    return n


def outside(tree, pts):
    """How many points are outside the closed surface (on its nearest face's outer side)."""
    n = 0
    for p in pts:
        loc, nrm, idx, d = tree.find_nearest(Vector(p))
        if loc is not None and nrm.dot(Vector(p) - loc) > 0.001:
            n += 1
    return n


def build(gid):
    shell = bpy.data.objects[SHELLS[gid]]
    root = bpy.data.objects[gid + " (animated)"]
    col = collection()
    tag = f"{gid} door"
    wipe(tag)
    sc = bpy.context.scene
    f_keep = sc.frame_current
    note = {"gear": gid}

    # ---- 1. Opening.
    surf = evaluated_world(shell)
    stree = BVHTree.FromBMesh(surf)
    frames = list(range(1, F_END + 1, 3))
    G = gear_points(root, frames)
    cross = []
    for f, P in G.items():
        for p in P:
            loc, nrm, idx, d = stree.find_nearest(Vector(p))
            # Where the gear comes out through the shell's top (its mounting to the airframe above) is
            # not a place for a door: only crossings through the sides and the underside count.
            if loc is not None and nrm.dot(Vector(p) - loc) > 0 and d < 0.3 and nrm.z < 0.5:
                cross.append(tuple(loc))
    if not cross:
        note["crossings"] = 0
        return note
    C = np.array(cross)
    # The doors are laid out along X. A bay longer across (Y) than along is worked on turned a quarter
    # turn about Z (its Y along X), and everything made is turned back at the end.
    W = Matrix.Identity(4)
    if gid not in KEEP_X and np.ptp(C[:, 1]) > 1.2 * np.ptp(C[:, 0]):
        W = Matrix.Rotation(-math.pi / 2, 4, 'Z')
        surf.transform(W)
        stree = BVHTree.FromBMesh(surf)
        Wr = np.array(W)[:3, :3]
        G = {f: P @ Wr.T for f, P in G.items()}
        C = C @ Wr.T
        note["turned"] = True
    SV = np.array([tuple(x.co) for x in surf.verts])
    lo, hi = SV.min(axis=0), SV.max(axis=0)

    # ---- 2. The pair of doors, symmetrical about the shell's middle line (along X).
    u, v = Vector((1, 0, 0)), Vector((0, 1, 0))
    yc = (lo[1] + hi[1]) / 2
    x0, x1 = C[:, 0].min() - MARGIN, C[:, 0].max() + MARGIN
    hb = min(np.abs(C[:, 1] - yc).max() + MARGIN, (hi[1] - lo[1]) / 2 + 0.05)
    if gid in WRAP:
        hb = (hi[1] - lo[1]) / 2 + 0.05
    ha = (x1 - x0) / 2
    c = Vector(((x0 + x1) / 2, yc, 0))
    zlo, ztop = lo[2] - 0.2, hi[2]
    zcut = min(C[:, 2].max() + MARGIN, ztop - 0.06)
    # Cut the opening. If that leaves a loose piece of shell past either end of it (the end of a
    # tapered pod dips below the cut and comes away whole), take the opening through that end so the
    # loose piece goes with the doors, and cut again. A loose piece along the side (the opening's edge
    # a few millimetres inside the shell's widest line leaves a sliver of the side wall) is taken by
    # widening the opening past the side.
    for _ in range(4):
        fixed = skin_of(surf, f"{tag}: shell with opening", col)
        cut = prism(f"{tag} cutter", rounded_rect(c, u, v, ha + GAP, hb + GAP, CORNER + GAP), zlo, zcut + GAP)
        bake(fixed, 'BOOLEAN', object=cut, operation='DIFFERENCE', solver='EXACT')
        drop(cut)
        loose = pieces_x(fixed)[1:]
        grow = False
        for xa, xb in loose:
            if xa >= x1 - 0.02:
                x1 = xb + MARGIN; grow = True
            elif xb <= x0 + 0.02:
                x0 = xa - MARGIN; grow = True
            elif hb < (hi[1] - lo[1]) / 2 + 0.05:
                hb = (hi[1] - lo[1]) / 2 + 0.05; grow = True
        if not grow:
            break
        drop(fixed)
        ha = (x1 - x0) / 2
        c = Vector(((x0 + x1) / 2, yc, 0))
    note["loose_pieces"] = len(loose)
    doors = []
    # The opening split along its length into n equal pairs, a panel gap between them.
    n_pairs = PAIRS.get(gid, 1)
    hp = (2 * ha - (n_pairs - 1) * GAP) / (2 * n_pairs)
    names = "ABCDEFGH"
    for i in range(n_pairs):
        cp = Vector((x0 + hp + i * (2 * hp + GAP), yc, 0))
        for j, side in enumerate((1.0, -1.0)):
            k = names[2 * i + j]
            d = skin_of(surf, f"{tag} {k} panel", col)
            cut = prism(f"{tag} {k} cutter", half_rect(cp, u, v, hp, hb, CORNER, side, GAP / 2, round_lo=(i == 0), round_hi=(i == n_pairs - 1)), zlo, zcut)
            bake(d, 'BOOLEAN', object=cut, operation='INTERSECT', solver='EXACT')
            drop(cut)
            doors.append((k, side, d))
    note.update(pairs=n_pairs, door_m=(round(2 * hp, 2), round(hb, 2)), cut_height=round(zcut, 3))

    fbm = bmesh.new(); fbm.from_mesh(fixed.data); ftree = BVHTree.FromBMesh(fbm)
    centre = Vector(SV.mean(axis=0))
    stowed = np.vstack([G[f] for f in frames if F_STOWED0 <= f <= F_STOWED1])
    moving = np.vstack([G[f] for f in frames if not (F_STOWED0 <= f <= F_STOWED1)])
    rng = np.random.default_rng(1)
    stowed_s = stowed[rng.choice(len(stowed), min(len(stowed), 6000), replace=False)]
    moving_s = moving[rng.choice(len(moving), min(len(moving), 12000), replace=False)]

    # ---- 3. Hinge lines: per door, its hinge edge E (on the shell's surface), N the shell's inward
    # normal there and V along the surface away from the door (both square to the hinge axis u). The
    # pivot sits under the fixed skin: N * depth in, V * a past the edge (as a car boot's hinge sits
    # under the body, past the lid's edge).
    H = {}
    for k, side, d in doors:
        dbm = bmesh.new(); dbm.from_mesh(d.data)
        dv = np.array([tuple(x.co) for x in dbm.verts])
        # The hinge edge: along the door, in 24 slices, its outer-skin point furthest to this side; the
        # hinge axis is the straight line that best follows them (the shell's width changes along it).
        outer = np.array([p for p in dv if stree.find_nearest(Vector(p), 0.002)[0] is not None])
        xs = outer[:, 0]
        pts = []
        for i in range(24):
            lo_x = xs.min() + (xs.max() - xs.min()) * i / 24
            sel = outer[(xs >= lo_x) & (xs < lo_x + (xs.max() - xs.min()) / 24 + 1e-9)]
            if len(sel):
                # out to this side and up, weighted the same: a door that wraps up a straight side wall
                # meets the fixed shell at its top edge, which the side alone cannot pick out
                pts.append(sel[np.argmax(sel[:, 1] * side + sel[:, 2])])
        pts = np.array(pts)
        Ec = pts.mean(axis=0)
        ax = np.linalg.svd(pts - Ec)[2][0]
        hu = Vector(ax if ax[0] > 0 else -ax).normalized()
        E = Vector(Ec)
        loc, nrm, idx, dd = stree.find_nearest(E)
        N = -nrm
        N -= N.dot(hu) * hu
        N.normalize()
        V = E - Vector(dv.mean(axis=0))
        V -= V.dot(hu) * hu
        V -= V.dot(N) * N
        V.normalize()
        # The line moved out to the edge's widest point: every bit of the door is then on the door's
        # side of the axis, so none of it swings back into the fixed skin as it opens.
        E = E + V * float(((pts - Ec) @ np.array(V)).max())
        tree = BVHTree.FromBMesh(dbm)
        # The stowed gear's points already within CLEAR of the closed door are left out of its swing
        # check: the shell fits the stowed gear that snugly, and the door's skin is there already.
        st = np.array([p for p in stowed_s if tree.find_nearest(Vector(p), CLEAR)[0] is None])
        H[k] = dict(side=side, door=d, bm=dbm, tree=tree, dv=dv, V=V, E=E, N=N, u=hu, stowed=st, edge_dev=float(np.abs((pts - Ec) - np.outer((pts - Ec) @ ax, ax)).max()))

    def door_cost(h, P, ang):
        hu = h["u"]
        g_open = near(h["tree"], moved(moving_s, rot_about(P, hu, -ang)), CLEAR)
        g_swing = sum(near(h["tree"], moved(h["stowed"][::3], rot_about(P, hu, -ang * j / 5)), CLEAR) for j in range(1, 6))
        s_hit = sum(near(ftree, moved(h["dv"][::7], rot_about(P, hu, ang * j / 5)), GAP * 0.5) for j in range(1, 6))
        return g_open, g_swing, s_hit

    def sense(h, P):
        mid = Vector(h["dv"].mean(axis=0))
        return 1.0 if ((rot_about(P, h["u"], math.radians(10)) @ mid) - centre).length > (mid - centre).length else -1.0

    # The pivot's depth under the skin and its distance past the edge scale with the door's width.
    per_ba = []
    for b in [hb * f_ for f_ in (0.03, 0.05, 0.08, 0.12, 0.18, 0.25)]:
        for a in [hb * f_ for f_ in (0.0, 0.05, 0.1, 0.15, 0.22, 0.3)]:
            Ps = {k: h["E"] + h["N"] * b + h["V"] * a for k, h in H.items()}
            sg = {k: sense(h, Ps[k]) for k, h in H.items()}
            best_deg = None
            for deg in range(70, 176, 5):
                costs = {k: door_cost(h, Ps[k], sg[k] * math.radians(deg)) for k, h in H.items()}
                tot = sum(cst[0] + cst[1] + 3 * cst[2] for cst in costs.values())
                score = tot + 0.05 * deg
                if best_deg is None or score < best_deg[0]:
                    best_deg = (score, tot, b, a, deg, Ps, sg, costs)
                if tot == 0:
                    break
            per_ba.append(best_deg)
    per_ba.sort(key=lambda x: x[0])

    # ---- 4. Hinges.
    src = bpy.data.objects.get(HINGE)
    hv = np.array([tuple(x.co) for x in src.data.vertices]) if src else None

    def hinge_matrix(h, P, a_u, reach, mirror):
        V, N, u = h["V"], h["N"], h["u"]
        base = P + u * (a_u - P.dot(u))
        # the door's inner face `reach` in from the hinge line
        q = base - V * reach
        loc = h["tree"].ray_cast(q, -N)[0] or h["tree"].find_nearest(q)[0]
        w = loc - base
        w -= w.dot(u) * u
        R, phiD = w.length, math.atan2(w.dot(N), w.dot(V))
        beta = phiD - mirror * A_END
        X = V * math.cos(beta) + N * math.sin(beta)
        Y0 = -V * math.sin(beta) + N * math.cos(beta)
        s = R / R0
        M = Matrix((X * s, Y0 * (s * mirror), X.cross(Y0) * s)).transposed().to_4x4()
        M.translation = base
        return M

    def hinge_cost(h, P, ang, M):
        u = h["u"]
        pts = moved(hv, M)
        sh = sum(near(ftree, moved(pts, rot_about(P, u, ang * j / 6)), 0.003) for j in range(0, 7))
        hid = outside(stree, pts)
        g = 0
        for j in range(0, 6):
            for q in moved(pts, rot_about(P, u, ang * j / 5)):
                if len(h["stowed"]) and np.min(np.linalg.norm(h["stowed"] - q, axis=1)) < 0.015:
                    g += 1
        for q in moved(pts, rot_about(P, u, ang)):
            if np.min(np.linalg.norm(moving_s - q, axis=1)) < 0.015:
                g += 1
        return sh, hid, g

    arms = {k: [] for k in H}
    if src is None:
        note["hinges"] = f"no object named {HINGE}"
    else:
        # The pivot and the hinges are chosen together: for each of the doors' best few pivots, one size
        # and shape for the pair's hinges (the reach, a share of the door's width, and the mirror) and two
        # places along the doors (the same share of the way along both); then the pivot whose doors and
        # hinges together hit least (hidden when closed first), the hinge size nearest a quarter.
        def span(h):
            t_ = h["dv"] @ np.array(h["u"])
            return t_.min() + CORNER, t_.max() - CORNER
        TS = (0.1, 0.2, 0.3, 0.4, 0.45, 0.55, 0.6, 0.7, 0.8, 0.9)
        def choose_hinges(Ps, sg, deg):
            trials = []
            for share in (HINGE_SHARE, 0.18, 0.12):
                reach = share * hb
                for mirror in (1.0, -1.0):
                    at = []
                    for t in TS:
                        cs = [hinge_cost(h, Ps[k], sg[k] * math.radians(deg), hinge_matrix(h, Ps[k], span(h)[0] + (span(h)[1] - span(h)[0]) * t, reach, mirror)) for k, h in H.items()]
                        at.append(((sum(c_[1] for c_ in cs), sum(c_[0] for c_ in cs), sum(c_[2] for c_ in cs)), t))
                    fwd = min((x for x in at if x[1] < 0.5), key=lambda x: (x[0], -abs(x[1] - 0.5)))
                    aft = min((x for x in at if x[1] > 0.5), key=lambda x: (x[0], -abs(x[1] - 0.5)))
                    tot = tuple(fwd[0][i] + aft[0][i] for i in range(3))
                    trials.append((tot, abs(share - HINGE_SHARE), share, mirror, fwd, aft))
            trials.sort(key=lambda t_: (t_[0], t_[1]))
            return trials[0]
        overall = None
        for cand in per_ba[:8]:
            _, dtot, b, a, deg, Ps, sg, costs = cand
            ht = choose_hinges(Ps, sg, deg)
            (hid, shh, gh), dshare = ht[0], ht[1]
            score = 20 * hid + 3 * shh + dtot + 0.5 * gh + 20 * dshare + 0.05 * deg
            if overall is None or score < overall[0]:
                overall = (score, cand, ht)
            if score - 0.05 * deg == 0:
                break
        _, (_, dtot, b, a, deg, Ps, sg, costs), (tot, _, share, mirror, fwd, aft) = overall
        reach = share * hb
        note.update(pivot_depth_m=round(b, 3), pivot_out_m=round(a, 3), open_deg=deg,
                    door_hits={k: dict(zip(("gear_open", "gear_swing", "shell"), v_)) for k, v_ in costs.items()},
                    hinge_share=share, hinge_mirror=mirror, hinge_hidden_misses=tot[0], hinge_shell_hits=tot[1], hinge_gear_hits=tot[2], hinge_at=(fwd[1], aft[1]),
                    edge_off_line_m={k: round(h["edge_dev"], 3) for k, h in H.items()})
        for k, h in H.items():
            for j, t in enumerate((fwd[1], aft[1])):
                a_u = span(h)[0] + (span(h)[1] - span(h)[0]) * t
                o = bpy.data.objects.new(f"{tag} {k} hinge {j}", src.data)
                M = hinge_matrix(h, Ps[k], a_u, reach, mirror)
                o.matrix_world = M
                col.objects.link(o)
                arms[k].append(o)
                # The fixed bracket holding the pivot: a block from the barrel out to the shell's inner
                # skin, as wide as the hinge along its axis and as deep as the barrel.
                base = M.translation.copy()
                # to the nearest point of the fixed shell's inner skin, stopping 1 mm short of it
                top = ftree.find_nearest(base)[0]
                top = top - (top - base).normalized() * 0.001
                sc_ = M.to_scale()[0]
                L = max(0.005, (top - base).length)
                zb = (top - base).normalized(); xb = h["u"].copy(); yb = zb.cross(xb)
                Mb = Matrix((xb, yb, zb)).transposed().to_4x4()
                Mb.translation = base + zb * (L / 2)
                bmb = bmesh.new()
                bmesh.ops.create_cube(bmb, size=1.0)
                bmesh.ops.scale(bmb, vec=(0.2 * sc_, 0.2 * sc_, L), verts=bmb.verts)
                bmb.transform(Mb)
                # shortened until none of its corners comes through the skin (the skin may be tilted to it)
                for _ in range(20):
                    if outside(stree, np.array([tuple(x.co) for x in bmb.verts])) == 0:
                        break
                    far = [x for x in bmb.verts if (x.co - base).dot(zb) > L / 2]
                    for x in far:
                        x.co -= zb * 0.002
                    L -= 0.002
                mesh_object(f"{tag} {k} hinge bracket {j}", bmb, col)
                bmb.free()
    # ---- 5. Animation: a fixed "hinge line" empty per door whose Z is the hinge axis, and under it a
    # pivot empty carrying the door and its hinges that turns about its own Z only. Keying the pivot's
    # full world rotation instead let the XYZ Euler angles jump between equivalent sets, so the doors
    # tumbled through extra turns between keys.
    for k, h in H.items():
        P = Ps[k]
        z = h["u"].normalized(); x = (h["V"] - z * h["V"].dot(z)).normalized(); y = z.cross(x)
        Mp = Matrix((x, y, z)).transposed().to_4x4()
        Mp.translation = P
        line = bpy.data.objects.new(f"{tag} {k} hinge line", None)
        line.empty_display_type = 'SINGLE_ARROW'
        line.empty_display_size = 0.05
        line.matrix_world = Mp
        col.objects.link(line)
        piv = bpy.data.objects.new(f"{tag} {k} pivot", None)
        piv.empty_display_type = 'ARROWS'
        piv.empty_display_size = 0.05
        col.objects.link(piv)
        piv.parent = line
        piv.matrix_parent_inverse = Matrix.Identity(4)
        piv.matrix_basis = Matrix.Identity(4)
        bpy.context.view_layer.update()
        for o in [h["door"]] + arms[k]:
            mw = o.matrix_world.copy()
            o.parent = piv
            o.matrix_parent_inverse = piv.matrix_world.inverted()
            o.matrix_world = mw
        piv.rotation_mode = 'XYZ'
        open_a = sg[k] * math.radians(deg)
        for f, a_ in ((1, open_a), (CLOSE[0], open_a), (CLOSE[1], 0.0), (OPEN[0], 0.0), (OPEN[1], open_a), (F_END, open_a)):
            piv.rotation_euler = (0.0, 0.0, a_)
            piv.keyframe_insert("rotation_euler", index=2, frame=f)
        h["bm"].free()
    if W != Matrix.Identity(4):
        bpy.context.view_layer.update()
        Wi = W.inverted()
        for o in [o for o in col.objects if o.name.startswith(tag) and o.parent is None]:
            o.matrix_world = Wi @ o.matrix_world
    sc.frame_set(f_keep)
    surf.free(); fbm.free()
    return note


results = [build(g) for g in WANT]
print(results)
