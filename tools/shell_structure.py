"""Internal structure for the owner's hand-made gear fairings and their doors, and working hinge
hardware (owner, 2026-11-21: "can you work on making the internal framing and structure? also work
on improving the hinges so they physically work and attach to both the panel and the internal frame
correctly.").

Runs inside the open Blender over the Blender MCP, after tools/shell_doors.py has made the doors:
    exec(compile(open(p, encoding="utf-8").read(), p, "exec"), {"__name__": "__main__", "ARGS": ["asm_nose"]})
Reads what shell_doors.py left in "Door experiment" (the shell with its opening, the door panels on
their pivots, the hinge copies) and the owner's shell; makes everything in the collection "Shell
structure", rebuilt per gear on each run. Run it with the doors shut (frame 1 of the shared timeline,
tools/retime_gears.py). The owner's shells are not changed.

Fixed structure (under the fixed skin, clear of everything the gear sweeps on the timeline and of the
hinges' swing):
  rings        channel-section frames round the inside of the skin, across the shell every 8 depths
  stringers    lighter channels along the shell, on the two diagonal planes through its middle
  surround     an angle round the door opening, just outside the cut (the coaming the doors shut on)
  hinge ribs   a pair of short frames either side of each hinge, square to the hinge line, from the
               opening up the wall: they carry the hinge
  hinge lugs   a plate on the inner side of each hinge rib's web, from the skin out round the hinge
               pin: bolted to the web
  hinge pins   through both lugs and the hinge's barrel, a head one end and a nut the other
  mounts       a pad on each of the gear's own airframe fittings and a box beam from it to the skin
On each door (moving with it):
  stiffeners   a channel round the door inside its edge, and ribs across it at the hinge ribs' stations
  hinge feet   a plate under each hinge strap's end, lying on the door's inner face between the two
               door ribs, four bolts
So the load path is door skin -> foot -> strap -> barrel -> pin -> lugs -> hinge ribs -> skin/rings.
"""
import json
import math
import os
import sys
import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

if "ARGS" not in globals():
    ARGS = []
# this file's own path (it is run by exec: the name it was compiled under)
HERE_FILE = globals().get("__file__") or sys._getframe().f_code.co_filename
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
WANT = [a for a in ARGS if a in SHELLS] or list(SHELLS)
COL = "Shell structure"
DOORS = "Door experiment"
SKIN = 0.008            # as tools/shell_doors.py
STEP = 0.025            # spacing of a member's stations along its line (m)
CLEAR = 0.012           # a member's clearance from the gear
SEAL = 0.003            # thickness of the rubber lands under the panel gaps
F_STOWED = (40, 470)    # the gear is stowed up to the first and from the second (tools/retime_gears.py)
F_END = 510
CACHE = bpy.app.driver_namespace.setdefault("shell_structure", {})


# ---- scene helpers ---------------------------------------------------------------------------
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


def world_bm(o, evaluated=False):
    bm = bmesh.new()
    if evaluated:
        ev = o.evaluated_get(bpy.context.evaluated_depsgraph_get())
        me = ev.to_mesh()
        bm.from_mesh(me)
        ev.to_mesh_clear()
    else:
        bm.from_mesh(o.data)
    bm.transform(o.matrix_world)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def facing(faces, n):
    """Open floater faces turned to face along n (there is no inside to tell their sense by)."""
    for f in faces:
        f.normal_update()
        if f.normal.dot(n) < 0:
            f.normal_flip()


def emit(name, bm, col, parent=None, recalc=True):
    if recalc:
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    o = bpy.data.objects.new(name, me)
    col.objects.link(o)
    if parent is not None:
        o.parent = parent
        o.matrix_parent_inverse = parent.matrix_world.inverted()
    return o


def dense(me, cuts=3):
    """A mesh's vertices with its edges and faces filled in (a thin member cannot slip between them)."""
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=cuts, use_grid_fill=True)
    out = np.array([v.co for v in bm.verts])
    bm.free()
    return out


def kd_of(pts):
    kd = KDTree(len(pts))
    for i, p in enumerate(pts):
        kd.insert(p, i)
    kd.balance()
    return kd


def thin(pts, cell):
    """One point per cell of a grid."""
    if not len(pts):
        return pts
    key = np.round(pts / cell).astype(np.int64)
    _, idx = np.unique(key, axis=0, return_index=True)
    return pts[idx]


def gear_clouds(gids):
    """Per gear, the points its pieces pass through: over the whole timeline, and while stowed."""
    sc = bpy.context.scene
    need = [g for g in gids if g not in CACHE]
    if need:
        keep = sc.frame_current
        local, acc_all, acc_st = {}, {g: [] for g in need}, {g: [] for g in need}
        for g in need:
            pieces = [c for c in bpy.data.objects[g + " (animated)"].children_recursive if c.type == 'MESH']
            local[g] = []
            for c in pieces:
                co = np.empty(len(c.data.vertices) * 3)
                c.data.vertices.foreach_get("co", co)
                co = co.reshape(-1, 3)
                local[g].append((c, co[::max(1, len(co) // 400)]))
        for f in range(1, F_END + 1, 4):
            sc.frame_set(f)
            for g in need:
                for c, co in local[g]:
                    m = np.array(c.matrix_world)
                    w = co @ m[:3, :3].T + m[:3, 3]
                    acc_all[g].append(w)
                    if f <= F_STOWED[0] or f >= F_STOWED[1]:
                        acc_st[g].append(w)
        sc.frame_set(keep)
        for g in need:
            CACHE[g] = (thin(np.vstack(acc_all[g]), 0.012), thin(np.vstack(acc_st[g]), 0.012))
    return {g: CACHE[g] for g in gids}


# ---- curves on the shell ---------------------------------------------------------------------
def chains(edges):
    """Edges (pairs of hashable ends) joined into polylines; closed ones flagged."""
    adj = {}
    for a, b in edges:
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    seen, out = set(), []
    starts = [v for v, n in adj.items() if len(n) == 1] + list(adj)
    for s in starts:
        if s in seen:
            continue
        line, prev, cur = [s], None, s
        seen.add(s)
        while True:
            nxt = [n for n in adj[cur] if n != prev and n not in seen]
            if not nxt:
                break
            prev, cur = cur, nxt[0]
            seen.add(cur)
            line.append(cur)
        closed = len(line) > 2 and line[0] in adj[line[-1]]
        out.append((line, closed))
    return out


def section_curves(surf, co, no):
    """Where a plane cuts the shell's surface: polylines of points."""
    bm = surf.copy()
    r = bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-6, plane_co=co, plane_no=no)
    es = [e for e in r["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
    co_of = {v.index: v.co.copy() for e in es for v in e.verts}
    bm.verts.index_update()
    co_of = {v.index: v.co.copy() for e in es for v in e.verts}
    out = [(np.array([co_of[i] for i in line]), closed) for line, closed in chains([(e.verts[0].index, e.verts[1].index) for e in es])]
    bm.free()
    return out


def rim_loops(bm, stree):
    """The outer-skin edge loops of a cut skin (the shell's opening, a door's outline): the edges
    between a face on the shell's surface and a face of the cut's wall."""
    def on(p):
        return stree.find_nearest(p, 0.0015)[0] is not None
    von = {v.index: on(v.co) for v in bm.verts}
    def outer(f):
        return all(von[v.index] for v in f.verts) and on(f.calc_center_median())
    fo = {f.index: outer(f) for f in bm.faces}
    es = []
    for e in bm.edges:
        if von[e.verts[0].index] and von[e.verts[1].index] and len(e.link_faces) == 2:
            a, b = (fo[f.index] for f in e.link_faces)
            if a != b:
                es.append((e.verts[0].index, e.verts[1].index))
    bm.verts.ensure_lookup_table()
    return [(np.array([bm.verts[i].co for i in line]), closed) for line, closed in chains(es) if len(line) > 8]


def resample(P, step, closed):
    if closed:
        P = np.vstack([P, P[:1]])
    d = np.r_[0, np.cumsum(np.linalg.norm(np.diff(P, axis=0), axis=1))]
    n = max(4, int(round(d[-1] / step)))
    t = np.linspace(0, d[-1], n + 1)
    Q = np.stack([np.interp(t, d, P[:, i]) for i in range(3)], axis=1)
    return Q[:-1] if closed else Q


def snap(P, stree):
    """Points put on the surface, with its inward normal there."""
    Q, N = [], []
    for p in P:
        loc, nrm, _, _ = stree.find_nearest(Vector(p))
        Q.append(loc)
        N.append(-nrm)
    return np.array(Q), np.array(N)


def tangents(P, closed):
    if closed:
        T = np.roll(P, -2, axis=0) - np.roll(P, 2, axis=0)
    else:
        T = np.gradient(P, axis=0)
    return T / np.maximum(np.linalg.norm(T, axis=1, keepdims=True), 1e-9)


def unit(A):
    return A / np.maximum(np.linalg.norm(A, axis=1, keepdims=True), 1e-9)


def runs(mask, closed, least):
    """Stretches of True, as index lists; a closed line's stretch may run through its start."""
    n = len(mask)
    if all(mask):
        return [(list(range(n)), closed)]
    out, i0 = [], 0
    if closed:
        i0 = next(i for i in range(n) if not mask[i])
    cur = []
    for k in range(n + 1):
        i = (i0 + k) % n
        if k < n and mask[i]:
            cur.append(i)
        else:
            if len(cur) >= least:
                out.append((cur, False))
            cur = []
        if not closed and k == n - 1:
            if len(cur) >= least:
                out.append((cur, False))
            break
    return out


# ---- solids ------------------------------------------------------------------------------------
def channel(h, wf, t, side=1.0):
    """A channel section standing on the skin: web h deep, flanges wf wide to one side. (b, n).
    The web leans over its foot flange and the top flange is half the foot's width (owner,
    2026-11-22: the frames are baked into the skin's normal map, and of the tyre grooves "the highpoly
    will need some taper so the groove walls don't get hidden"). A bake ray comes straight down on
    the skin: an upright web under a top flange as wide as the foot showed it one flat strip. Leaning,
    the web's outer face, the top flange and the lip of the foot flange each take pixels."""
    s = side
    d, wt = min(0.3 * h, 0.25 * wf), 0.5 * wf
    return [(-s * t / 2, 0), (s * wf, 0), (s * wf, t), (s * t / 2, t), (s * (d + t / 2), h - t), (s * (d + wt), h - t), (s * (d + wt), h), (s * (d - t / 2), h)]


def angle(w, h, t):
    """An angle lying on the skin: its flat w wide (from b = 0), its upstand h high at b = 0, leaning
    over the flat (see channel)."""
    d = min(0.3 * h, 0.3 * w)
    return [(0, 0), (w, 0), (w, t), (t, t), (t + d, h), (d, h)]


LANES = {}
SWEEP = {}              # "tree": the shell surface the members stand on
CHUNK = 2.5             # longest strip of a member's unwrap (m): longer ones would set the atlas's scale


def sweep(bm, P, N, B, sec, closed, off=SKIN + 0.0004):
    """A member: the section `sec` ((b, n) pairs) carried along P. It writes its own unwrap in the
    UV map "Strip", in metres: the section's outline unrolled across, the run's length along, so a
    curved frame is a straight strip in the atlas (unwrapped by angle it came out as a thin hoop, and
    hoops pack at a quarter full). Each run takes the next lane up; the end caps lie beside it."""
    uvl = bm.loops.layers.uv.get("Strip") or bm.loops.layers.uv.new("Strip")
    # Each corner of the section stands on the skin under it: the skin is found again along the
    # member's own normal from where the corner lies across the member (b), so on a tapering shell a
    # flange follows the skin while the web stays in its plane. (Laid out flat from the web's line, a
    # 47 mm flange came 23 mm out through the skin of the six-wheel bogie's fairing.)
    tree = SWEEP.get("tree")
    rings = []
    for p, n, b in zip(P, N, B):
        ring = []
        for sb, sn in sec:
            q = Vector(p + b * sb)
            nv = Vector(n)
            if tree is not None and abs(sb) > 0.002:
                hit = tree.ray_cast(q - nv * 0.07, nv, 0.14)
                if hit[0] is not None and hit[1].dot(nv) < 0:      # the skin's outside, met from outside
                    q = hit[0]
                else:
                    loc, nrm, _, _ = tree.find_nearest(q)
                    if nrm.dot(q - loc) > 0:                       # still outside: onto the skin
                        q = loc
            ring.append(bm.verts.new(q + nv * (off + sn)))
        rings.append(ring)
    k = len(sec)
    m = len(rings)
    Q = np.vstack([P, P[:1]]) if closed else np.asarray(P)
    S = np.r_[0, np.cumsum(np.linalg.norm(np.diff(Q, axis=0), axis=1))]
    V = [0.0]
    for j in range(k):
        V.append(V[-1] + math.hypot(sec[(j + 1) % k][0] - sec[j][0], sec[(j + 1) % k][1] - sec[j][1]))
    v0 = LANES.get(id(bm), 0.0)
    lane = V[-1] + 0.01
    LANES[id(bm)] = v0 + lane * (int(S[-1] / CHUNK) + 1)      # a long run is cut into lanes CHUNK long
    for i in range(m if closed else m - 1):
        a, c = rings[i], rings[(i + 1) % m]
        for j in range(k):
            f = bm.faces.new((a[j], a[(j + 1) % k], c[(j + 1) % k], c[j]))
            ln = int(S[i] / CHUNK)
            for lp, uv in zip(f.loops, ((S[i], V[j]), (S[i], V[j + 1]), (S[i + 1], V[j + 1]), (S[i + 1], V[j]))):
                lp[uvl].uv = (uv[0] - ln * CHUNK, v0 + ln * lane + uv[1])
    if not closed:
        lo_b = min(x for x, _ in sec)
        lo_n = min(y for _, y in sec)
        for cap, order, u0 in ((rings[0], range(k), -0.01), (rings[-1], range(k - 1, -1, -1), -0.02)):
            f = bm.faces.new([cap[j] for j in order])
            w = max(x for x, _ in sec) - lo_b
            for lp, j in zip(f.loops, order):
                lp[uvl].uv = (u0 * 1.0 - (w if u0 < -0.015 else 0.0) - (sec[j][0] - lo_b), v0 + sec[j][1] - lo_n)


def hull2(pts):
    pts = sorted(set((round(x, 6), round(y, 6)) for x, y in pts))
    def half(seq):
        h = []
        for p in seq:
            while len(h) >= 2 and (h[-1][0] - h[-2][0]) * (p[1] - h[-2][1]) - (h[-1][1] - h[-2][1]) * (p[0] - h[-2][0]) <= 0:
                h.pop()
            h.append(p)
        return h
    lo, hi = half(pts), half(pts[::-1])
    return lo[:-1] + hi[:-1]


def plate(bm, o, e1, e2, e3, outline, t):
    """A flat plate: outline in (e1, e2) from o, t thick, centred on o along e3."""
    lo = [bm.verts.new(o + e1 * x + e2 * y - e3 * (t / 2)) for x, y in outline]
    hi = [bm.verts.new(o + e1 * x + e2 * y + e3 * (t / 2)) for x, y in outline]
    bm.faces.new(lo[::-1])
    bm.faces.new(hi)
    n = len(outline)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((lo[i], lo[j], hi[j], hi[i]))


def cylinder(bm, a, b, r, seg=12):
    """Round (or seg-sided) bar from a to b."""
    ax = (b - a).normalized()
    e1 = ax.orthogonal().normalized()
    e2 = ax.cross(e1)
    plate(bm, (a + b) / 2, e1, e2, ax, [(r * math.cos(2 * math.pi * i / seg), r * math.sin(2 * math.pi * i / seg)) for i in range(seg)], (b - a).length)


def dome(bm, c, n, r, hgt):
    """A rivet's head as a floater: a low dome standing a hair off the surface (bakes into the maps)."""
    e1 = n.orthogonal().normalized()
    e2 = n.cross(e1)
    c = c + n * 0.0002
    rings = []
    for rr, hh in ((r, 0.0), (0.62 * r, 0.75 * hgt)):
        rings.append([bm.verts.new(c + (e1 * math.cos(a) + e2 * math.sin(a)) * rr + n * hh) for a in np.linspace(0, 2 * math.pi, 8, endpoint=False)])
    top = bm.verts.new(c + n * hgt)
    fs = []
    for i in range(8):
        j = (i + 1) % 8
        fs.append(bm.faces.new((rings[0][i], rings[0][j], rings[1][j], rings[1][i])))
        fs.append(bm.faces.new((rings[1][i], rings[1][j], top)))
    facing(fs, n)


def flush(bm, c, n, r):
    """A flush fastener's head as a floater: a disc dished a fraction of a millimetre, so the maps
    get a thin ring and no bump (owner, 2026-11-21: domed rivets outside "look too retro" for
    something that may go to space; the outside is flush, raised heads only on the frames inside)."""
    e1 = n.orthogonal().normalized()
    e2 = n.cross(e1)
    rings = []
    for rr, hh in ((r, 0.0010), (0.82 * r, 0.0004)):
        rings.append([bm.verts.new(c + (e1 * math.cos(a) + e2 * math.sin(a)) * rr + n * hh) for a in np.linspace(0, 2 * math.pi, 10, endpoint=False)])
    mid = bm.verts.new(c + n * 0.0004)
    fs = []
    for i in range(10):
        j = (i + 1) % 10
        fs.append(bm.faces.new((rings[0][i], rings[0][j], rings[1][j], rings[1][i])))
        fs.append(bm.faces.new((rings[1][i], rings[1][j], mid)))
    facing(fs, n)


def along(P, pitch, closed):
    """Indices along a line about `pitch` apart, half a pitch in from an open line's ends."""
    Q = np.vstack([P, P[:1]]) if closed else P
    d = np.r_[0, np.cumsum(np.linalg.norm(np.diff(Q, axis=0), axis=1))]
    n = int(d[-1] / pitch)
    if n < 1:
        return []
    want = (np.arange(n) + 0.5) * d[-1] / n
    return sorted(set(int(np.argmin(np.abs(d[:len(P)] - w))) for w in want))


def groove(bm, P, No, B, w, closed):
    """A skin seam as a floater: a shallow vee strip a hair off the outer surface."""
    rows = []
    for p, n, b in zip(P, No, B):
        rows.append([bm.verts.new(Vector(p + b * (-w / 2) + n * 0.0013)), bm.verts.new(Vector(p + n * 0.0003)), bm.verts.new(Vector(p + b * (w / 2) + n * 0.0013))])
    m = len(rows)
    for i in range(m if closed else m - 1):
        a, c = rows[i], rows[(i + 1) % m]
        facing([bm.faces.new((a[0], a[1], c[1], c[0])), bm.faces.new((a[1], a[2], c[2], c[1]))], Vector(No[i]))


def shell_surface(shell, fbm):
    """The owner's shell surface where the doors were cut (world): the owner may have moved the
    shell since, and the doors stay with the gear. The cut takes the underside off the fixed skin,
    so the two are lined up by their tops (a shell is moved straight up to work on it); by their
    middles if that does not put skin on surface. Returns the surface, its tree, how far it had been
    moved, and a note if lined up by middles."""
    surf = world_bm(shell, evaluated=True)
    stree = BVHTree.FromBMesh(surf)
    fv = np.array([v.co for v in fbm.verts])
    sv = np.array([v.co for v in surf.verts])

    def fit(sh):
        return sum(1 for v in fv[::25] if stree.find_nearest(Vector(v) - sh, 0.0015)[0] is not None)
    shift, how = Vector((0, 0, fv[:, 2].max() - sv[:, 2].max())), None
    if fit(shift) < 0.3 * len(fv[::25]):
        shift = Vector((fv.min(axis=0) + fv.max(axis=0)) / 2 - (sv.min(axis=0) + sv.max(axis=0)) / 2)
        how = "by middles"
    if shift.length > 0.002:
        surf.transform(Matrix.Translation(shift))
        stree = BVHTree.FromBMesh(surf)
    return surf, stree, shift.length, how


# ---- one gear ----------------------------------------------------------------------------------
def build(gid, clouds):
    sc = bpy.context.scene
    col = collection()
    tag = f"{gid} structure"
    wipe(tag)
    wipe(f"{gid} detail")
    for o in [o for o in bpy.data.objects if o.name.startswith(f"{gid} door") and " structure" in o.name]:
        wipe(o.name)
    wipe_brackets = [o.name for o in bpy.data.objects if o.name.startswith(f"{gid} door") and "hinge bracket" in o.name]
    note = {"gear": gid}
    LANES.clear()
    shell = bpy.data.objects[SHELLS[gid]]
    fixed = bpy.data.objects.get(f"{gid} door: shell with opening")
    if fixed is None:
        note["error"] = "no doors yet (tools/shell_doors.py)"
        return note
    doors = {}
    for o in bpy.data.objects:
        if o.name.startswith(f"{gid} door ") and o.name.endswith(" panel"):
            k = o.name[len(gid) + 6:-6]
            doors[k] = dict(panel=o, pivot=bpy.data.objects[f"{gid} door {k} pivot"], line=bpy.data.objects[f"{gid} door {k} hinge line"],
                            hinges=sorted([h for h in bpy.data.objects if h.name.startswith(f"{gid} door {k} hinge ") and "bracket" not in h.name and h.type == 'MESH'], key=lambda h: h.name))
    if any(abs(d["pivot"].rotation_euler.z) > 1e-4 for d in doors.values()):
        note["error"] = "doors are not shut at this frame"
        return note

    # The shell's surface where the doors were cut: the fixed skin's own outer faces tell where it is
    # (the owner may have moved the shell since: the doors stay with the gear).
    fbm = world_bm(fixed)
    ftree = BVHTree.FromBMesh(fbm)
    surf, stree, moved, how = shell_surface(shell, fbm)
    sv = np.array([v.co for v in surf.verts])
    if moved > 0.002:
        note["shell_moved_m"] = round(moved, 2)
    if how:
        note["shell_fit"] = how
    SWEEP["tree"] = stree
    lo, hi = sv.min(axis=0), sv.max(axis=0)
    mid = (lo + hi) / 2
    half = max(hi[1] - lo[1], hi[2] - lo[2]) / 2

    h = float(np.clip(0.05 * half, 0.025, 0.09))       # frame depth
    wf, t = 0.6 * h, max(0.0025, 0.08 * h)
    gear_all, gear_st = clouds[gid]
    kd_gear = kd_of(gear_all)
    kd_stowed = kd_of(gear_st)

    # Hinges: pin point, axis, size; the planes of its two ribs.
    hinges = []
    swing = []
    for k, d in doors.items():
        P = d["line"].matrix_world.translation.copy()
        u = d["line"].matrix_world.to_3x3().col[2].normalized()
        fc = [c for c in fcurves(d["pivot"]) if c.data_path == "rotation_euler" and c.array_index == 2]
        ang = max((kp.co[1] for kp in fc[0].keyframe_points), key=abs) if fc else math.radians(70)
        d.update(P=P, u=u, ang=ang)
        hv = dense(d["hinges"][0].data) if d["hinges"] else np.zeros((0, 3))
        if len(hv):
            # with the strap goes the foot under its pad (built below: model x 0.64 to 1.34, z within
            # 0.10, on the door's inner face and its bolts 0.12 off it): the fixed members by the
            # opening keep clear of it too (a foot stood in the surround of the C-5 main's door C)
            hv = np.vstack([hv, [(x, y, z) for x in np.linspace(0.64, 1.34, 8) for z in np.linspace(-0.10, 0.10, 4) for y in (0.0, -0.06, -0.12)]])
        for ho in d["hinges"]:
            M = ho.matrix_world.copy()
            s = M.col[0].to_3d().length
            hinges.append(dict(door=k, obj=ho, M=M, s=s, base=M.translation.copy(), u=u))
            w = hv @ np.array(M)[:3, :3].T + np.array(M)[:3, 3]
            for j in range(0, 9):
                R = np.array(Matrix.Translation(P) @ Matrix.Rotation(ang * j / 8, 4, u) @ Matrix.Translation(-P))
                swing.append(w @ R[:3, :3].T + R[:3, 3])
    kd_swing = kd_of(thin(np.vstack(swing), 0.006)) if swing else None
    # Where the door skins pass as they open (a curved hinge edge does not leave its line cleanly:
    # the fixed members by the opening are cut back where a door's edge comes through).
    dsw = []
    for k, d in doors.items():
        w = dense(d["panel"].data, cuts=1) @ np.array(d["panel"].matrix_world)[:3, :3].T + np.array(d["panel"].matrix_world)[:3, 3]
        for j in range(1, 9):
            R = np.array(Matrix.Translation(d["P"]) @ Matrix.Rotation(d["ang"] * j / 8, 4, d["u"]) @ Matrix.Translation(-d["P"]))
            dsw.append(thin(w @ R[:3, :3].T + R[:3, 3], 0.008))
    kd_doors = kd_of(thin(np.vstack(dsw), 0.008)) if dsw else None

    # The opening's edge on the fixed skin, and each door's outline.
    rim = rim_loops(fbm, stree)
    rim_pts = np.vstack([resample(P, 0.01, c) for P, c in rim]) if rim else np.zeros((1, 3))
    kd_rim = kd_of(rim_pts)
    note["opening_loops"] = len(rim)

    def on_fixed(p):
        return ftree.find_nearest(Vector(p), 0.002)[0] is not None

    def clear_fixed(p, n, depth, kd_hinge=True, margin=CLEAR, halfw=0.0):
        c = Vector(p + n * (SKIN + depth / 2))
        r = 0.6 * depth + margin
        if kd_gear.find(c)[2] < r:
            return False
        if kd_doors is not None and kd_doors.find(c)[2] < max(0.8 * depth, halfw) + 0.003:
            return False
        return not (kd_hinge and kd_swing is not None and kd_swing.find(c)[2] < 0.6 * depth + 0.004)

    ws = max(0.03, 1.2 * wf)                  # the surround's width on the skin
    members = {}

    def member(kind):
        return members.setdefault(kind, bmesh.new())

    # Bake detail (floaters: on the bake source only). Sized to read at the atlas's few pixels per
    # centimetre, so larger than life on the small fairings: a head 0.55 of a flange across, 9 to 22 mm.
    rr = float(np.clip(0.55 * wf, 0.009, 0.022)) / 2
    rpitch = 9 * rr
    rh = min(0.4 * rr, 0.0012)
    details = {}

    def detail(kind):
        return details.setdefault(kind, bmesh.new())

    def fasten(kind_out, kind_in, P, N, B, closed, boff, gauge, both=False, scale=1.0):
        """Rivet rows for a member laid along P: heads on the skin's outside over its flange, and
        the shop heads on the flange inside."""
        for i in along(P, 1.6 * rpitch * scale, closed):          # outside: flush, one sparse row
            loc, nrm, _, _ = stree.find_nearest(Vector(P[i] + B[i] * boff))
            flush(detail(kind_out), loc, nrm, rr * scale)
        for i in along(P, rpitch * scale, closed):                # inside: the raised heads on the flange
            loc, nrm, _, _ = stree.find_nearest(Vector(P[i] + B[i] * boff))
            dome(detail(kind_in), loc - nrm * (SKIN + 0.0004 + gauge), -nrm, 0.8 * rr * scale, rh)

    # Rings: across the shell, every 8 depths (0.3 to 0.6 m), not where a hinge rib stands.
    pitch = float(np.clip(8 * h, 0.3, 0.6))
    n_st = max(2, int(round((hi[0] - lo[0] - 2 * 0.2) / pitch)))
    stations = [lo[0] + 0.2 + (hi[0] - lo[0] - 0.4) * i / n_st for i in range(n_st + 1)]
    hx = [hg["base"].x for hg in hinges]
    xno = Vector((1, 0, 0))
    count = 0
    for x in stations:
        if any(abs(x - q) < 0.4 * hg["s"] + wf + 0.02 for q, hg in zip(hx, hinges)):
            x += 0.4 * max(hg["s"] for hg in hinges) + wf + 0.03
        for poly, closed in section_curves(surf, Vector((x, mid[1], mid[2])), xno):
            if len(poly) < 4:
                continue
            P, N = snap(resample(poly, STEP, closed), stree)
            N = unit(N - np.outer(N @ np.array(xno), xno))
            mask = [on_fixed(p) and kd_rim.find(Vector(p))[2] > ws + 0.006 and clear_fixed(p, n, h) for p, n in zip(P, N)]
            for idx, cl in runs(mask, closed, 4):
                Bx = np.tile(np.array(xno), (len(idx), 1))
                sweep(member("rings"), P[idx], N[idx], Bx, channel(h, wf, t), cl)
                fasten("skin fasteners", "frame rivets", P[idx], N[idx], Bx, cl, 0.55 * wf, t, both=True)
                count += 1
            # a skin seam at every ring station, right round the fixed skin
            ok = [on_fixed(p) and kd_rim.find(Vector(p))[2] > 0.01 for p in P]
            for idx, cl in runs(ok, closed, 4):
                groove(detail("seams"), P[idx], -N[idx], np.tile(np.array(xno), (len(idx), 1)), 1.1 * rr, cl)      # 5 mm at least: under two pixels wide a seam bakes as dashes
    note["ring_pieces"] = count

    # Stringers: along the shell on its two diagonal planes, half the rings' depth.
    hs = 0.5 * h
    count = 0
    for th in (45, 135):
        no = Vector((0, math.cos(math.radians(th)), math.sin(math.radians(th))))
        for poly, closed in section_curves(surf, Vector(mid), no):
            if len(poly) < 4:
                continue
            P, N = snap(resample(poly, STEP, closed), stree)
            N = unit(N - np.outer(N @ np.array(no), no))
            T = tangents(P, closed)
            # along the shell only: not round its nose and tail, where the line turns across
            mask = [abs(tt[0]) > 0.75 and on_fixed(p) and kd_rim.find(Vector(p))[2] > ws + 0.006 and clear_fixed(p, n, hs) for p, n, tt in zip(P, N, T)]
            for idx, cl in runs(mask, closed, 6):
                Bn = np.tile(np.array(no), (len(idx), 1))
                sweep(member("stringers"), P[idx], N[idx], Bn, channel(hs, 0.6 * hs, t), cl)
                fasten("skin fasteners", "frame rivets", P[idx], N[idx], Bn, cl, 0.55 * 0.6 * hs, t, scale=0.8)
                count += 1
    note["stringer_pieces"] = count

    # The surround: an angle on the fixed skin round the opening, its upstand at the cut.
    def along_rim(P0, closed, into, off):
        """A rim line moved `off` along the surface to the side `into` says is the right one."""
        P, N = snap(resample(P0, STEP, closed), stree)
        T = tangents(P, closed)
        B = unit(np.cross(N, T))
        votes = sum(1 if into(p + b * 0.012) else -1 for p, b in zip(P[::3], B[::3]))
        if votes < 0:
            B = -B
        Q, N = snap(P + B * off, stree)
        T = tangents(Q, closed)
        N = unit(N - T * np.sum(N * T, axis=1, keepdims=True))
        B2 = unit(np.cross(N, T))
        if np.sum(B2 * B) < 0:
            B2 = -B2
        return Q, N, B2

    count = 0
    for P0, closed in rim:
        Q, N, B = along_rim(P0, closed, on_fixed, 0.003)
        mask = [clear_fixed(q + b * (ws / 2), n, 0.6 * h, margin=0.004, halfw=0.55 * ws) for q, n, b in zip(Q, N, B)]
        for idx, cl in runs(mask, closed, 4):
            sweep(member("surround"), Q[idx], N[idx], B[idx], angle(ws, 0.6 * h, t), cl)
            fasten("skin fasteners", "frame rivets", Q[idx], N[idx], B[idx], cl, 0.6 * ws, t)
            count += 1
        # The seal under the gap between the doors and the fixed skin (owner, 2026-11-21: "there are
        # some gaps between the doors ... we will need to fill the gap in somehow": the 4 mm panel gaps
        # showed daylight): a rubber land on the fixed skin's inner face, reaching 2 cm in under the
        # doors' edges; notched where a hinge strap swings through.
        mask = [kd_swing is None or min(kd_swing.find(Vector(q - b * w_ - n * (SKIN + SEAL / 2)))[2] for w_ in (0.0, 0.0115, 0.023)) > 0.015 for q, n, b in zip(Q, N, B)]
        for idx, cl in runs(mask, closed, 3):
            sweep(member("door seal"), Q[idx], N[idx], B[idx], [(-0.023, 0), (0.0, 0), (0.0, SEAL), (-0.023, SEAL)], cl)
    note["surround_pieces"] = count

    # Gear mounts (owner, 2026-11-21: "dont forget there are attachment points for the hydraulics and
    # hinges", then "asm_bogie (animated) / AirframeFitting and pieces like that are floating with no
    # structure": the first version looked for fitting faces looking straight up and missed the
    # tilted ones). The faces by which the gear bolts on are the generator's own list
    # (tools/gear_mount_faces.json, GearAssembly.MountFaces: trunnion blocks, the actuator's anchor,
    # the brace's fitting), in the gear's frame. Each gets a pad plate on the face and a box beam to
    # the skin: for a level face, across the shell from skin to skin where that is clear of the gear
    # both ways; else along the face's own normal, else straight up, else the one clear way sideways.
    hb, wb = 1.2 * h, 0.8 * h
    root = bpy.data.objects[gid + " (animated)"]
    table = json.load(open(os.path.join(os.path.dirname(os.path.abspath(HERE_FILE)), "gear_mount_faces.json"), encoding="utf-8"))["gears"].get(gid, [])
    R3 = root.matrix_world.to_3x3()
    faces = [(root.matrix_world @ Vector(f["at"]), (R3 @ Vector(f["n"])).normalized(), f["piece"]) for f in table]
    unsupported = []

    def way(c0, dr):
        """The beam's line from over a pad to the skin that way, if it is clear of the gear."""
        hit = stree.ray_cast(c0, dr)
        if hit[0] is None or hit[1].dot(dr) < 0.2:      # no skin that way, or its outside (the pad is out of the shell)
            return None
        end = hit[0] - dr * (SKIN + 0.0005)
        ln = (end - c0).length
        n = max(2, int(ln / 0.02))
        for i in range(n + 1):
            q = c0 + (end - c0) * (i / n)
            if (q - c0).length > 0.6 * hb and kd_gear.find(q)[2] < 0.45 * hb:
                return None
        return end, hit[0], hit[1]

    def inside(o, e3, side):
        """A square plate's corners all inside the shell."""
        e1 = e3.orthogonal().normalized()
        e2 = e3.cross(e1)
        for sa, sb in ((1, 1), (1, -1), (-1, 1), (-1, -1)):
            w = o + e1 * (sa * side / 2) + e2 * (sb * side / 2)
            loc, nrm, _, _ = stree.find_nearest(w)
            if nrm.dot(w - loc) > -SKIN:
                return False
        return True

    def square(o, e3, side, thick):
        e1 = e3.orthogonal().normalized()
        plate(member("mounts"), o, e1, e3.cross(e1), e3, [(-side / 2, -side / 2), (side / 2, -side / 2), (side / 2, side / 2), (-side / 2, side / 2)], thick)

    X, Y, Z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))
    for q, n, piece in faces:
        side = max(0.06, 1.6 * wb)
        loc, nrm, _, dist = stree.find_nearest(q)
        near = stree.ray_cast(q, n)
        if nrm.dot(q - loc) > 0 or dist < SKIN + 2 * t or (near[0] is not None and near[3] < hb + 2 * t + SKIN):
            # The face is at the skin (right under it, or the fitting comes through the owner's
            # shell there): it bolts to the skin through a doubler plate laid on the skin's inner
            # face, corner by corner, four flush fasteners through from outside.
            if nrm.dot(q - loc) > 0.03:
                unsupported.append(piece + " (well outside the shell)")
                continue
            dw = 2.0 * side
            f1 = nrm.orthogonal().normalized()
            f2 = nrm.cross(f1)
            bmm = member("mounts")
            lo_v, hi_v = [], []
            for sa, sb in ((1, 1), (-1, 1), (-1, -1), (1, -1)):
                l2, n2, _, _ = stree.find_nearest(loc + f1 * (sa * dw / 2) + f2 * (sb * dw / 2))
                lo_v.append(bmm.verts.new(l2 - n2 * (SKIN + 0.0005)))
                hi_v.append(bmm.verts.new(l2 - n2 * (SKIN + 0.0005 + t)))
                l3, n3, _, _ = stree.find_nearest(loc + f1 * (sa * 0.36 * dw) + f2 * (sb * 0.36 * dw))
                flush(detail("skin fasteners"), l3, n3, rr)
            bmm.faces.new(lo_v)
            bmm.faces.new(hi_v[::-1])
            for i4 in range(4):
                j4 = (i4 + 1) % 4
                bmm.faces.new((lo_v[i4], hi_v[i4], hi_v[j4], lo_v[j4]))
            continue
        if inside(q + n * t, n, side):
            square(q + n * (t / 2), n, side, t)
        level = n.z > 0.98
        c0 = q + n * (t + hb / 2)
        ends = {k: way(c0, d) for k, d in (("+y", Y), ("-y", -Y), ("n", n), ("+z", Z), ("+x", X), ("-x", -X))}
        if level and ends["+y"] and ends["-y"]:
            use = ["+y", "-y"]
        elif ends["n"]:
            use = ["n"]
        elif ends["+z"]:
            use = ["+z"]
        else:
            use = [k for k in ("+y", "-y", "+x", "-x") if ends[k]][:1]
        if not use:
            unsupported.append(piece)
            continue
        for k in use:
            end, on_skin, nrm = ends[k]
            dr = (end - c0).normalized()
            start = c0 - dr * (hb / 2) if k in ("n", "+z") and (dr - n).length < 0.3 else c0 - dr * (side / 2 if len(use) == 1 else 0.0)
            e1 = dr.orthogonal().normalized()
            if abs(dr.z) < 0.9:
                e1 = dr.cross(Z).normalized()          # the box's depth upright
            # the beam stops where the first of its four edges meets the skin (the skin is seldom square to it)
            e2 = dr.cross(e1)
            reach = (end - start).length
            for sa, sb in ((1, 1), (1, -1), (-1, 1), (-1, -1)):
                hit = stree.ray_cast(start + e1 * (sa * wb / 2) + e2 * (sb * hb / 2), dr)
                if hit[0] is not None:
                    reach = min(reach, hit[3] - SKIN - 0.0005)
            if reach < 0.01:
                unsupported.append(piece + " (no room)")
                continue
            end = start + dr * reach
            plate(member("mounts"), (start + end) / 2, e1, e2, dr, [(-wb / 2, -hb / 2), (wb / 2, -hb / 2), (wb / 2, hb / 2), (-wb / 2, hb / 2)], reach)
            # the beam's end: a foot plate lying on the skin's inner face (its corners put on the
            # skin one by one), four flush fasteners through from outside
            fw = 1.7 * max(wb, hb)
            f1 = nrm.orthogonal().normalized()
            f2 = nrm.cross(f1)
            bmm = member("mounts")
            lo_v, hi_v = [], []
            for sa, sb in ((1, 1), (-1, 1), (-1, -1), (1, -1)):
                loc, n2, _, _ = stree.find_nearest(on_skin + f1 * (sa * fw / 2) + f2 * (sb * fw / 2))
                lo_v.append(bmm.verts.new(loc - n2 * (SKIN + 0.0005)))
                hi_v.append(bmm.verts.new(loc - n2 * (SKIN + 0.0005 + t)))
            bmm.faces.new(lo_v)
            bmm.faces.new(hi_v[::-1])
            for i4 in range(4):
                j4 = (i4 + 1) % 4
                bmm.faces.new((lo_v[i4], hi_v[i4], hi_v[j4], lo_v[j4]))
            for sa, sb in ((1, 1), (1, -1), (-1, 1), (-1, -1)):
                loc, n2, _, _ = stree.find_nearest(on_skin + f1 * (sa * 0.36 * fw) + f2 * (sb * 0.36 * fw))
                flush(detail("skin fasteners"), loc, n2, rr)
    note["gear_mounts"] = len(faces)
    note["gear_mounts_unsupported"] = unsupported
    # which of the gear's fittings come through the owner's shell (for the owner: the shell's shape)
    poking = {}
    for c in root.children_recursive:
        if c.type == 'MESH' and "Airframe" in c.name:
            far = 0.0
            for v in c.data.vertices:
                w = c.matrix_world @ v.co
                loc, nrm, _, dist = stree.find_nearest(w)
                if nrm.dot(w - loc) > 0:
                    far = max(far, dist)
            if far > 0.003:
                poking[c.name.split(" / ")[-1]] = round(far * 1000)
    if poking:
        note["fittings_through_shell_mm"] = poking

    # Hinge ribs, lugs and pins.
    lugless = 0
    rib_planes = {}
    for i, hg in enumerate(hinges):
        s, base, u = hg["s"], hg["base"], hg["u"]
        tl = max(0.003, 0.04 * s)                  # lug thickness
        dl = 0.13 * s + tl / 2                     # lug centre from the hinge's middle, along the pin
        dw = dl + tl / 2 + t / 2                   # rib web centre
        rb = 0.1 * s                               # the lug's boss round the pin (the barrel's radius)
        reach = max(0.22, 6 * h)
        rib_planes[i] = []
        for sgn in (1.0, -1.0):
            co = base + u * (sgn * dw)
            rib_planes[i].append(co)
            got = False
            for poly, closed in section_curves(surf, co, u):
                if len(poly) < 4:
                    continue
                P, N = snap(resample(poly, STEP / 2, closed), stree)
                N = unit(N - np.outer(N @ np.array(u), u))
                mask = [(Vector(p) - base).length < reach and on_fixed(p) and kd_rim.find(Vector(p))[2] > 0.004
                        and clear_fixed(p, n, h, kd_hinge=False, margin=0.006) for p, n in zip(P, N)]
                for idx, cl in runs(mask, closed, 4):
                    Bu = np.tile(np.array(u), (len(idx), 1))
                    sweep(member("hinge ribs"), P[idx], N[idx], Bu, channel(h, wf, t, side=sgn), cl)
                    fasten("skin fasteners", "frame rivets", P[idx], N[idx], Bu, cl, sgn * 0.55 * wf, t)
                    got = True
            lugless += 0 if got else 1
            # the lug: in the plane square to the pin, from the skin out round the pin
            lc = base + u * (sgn * dl)
            loc, nrm, _, _ = stree.find_nearest(lc)
            e2 = (lc - loc)
            e2 -= e2.dot(u) * u
            depth = e2.length
            e2.normalize()
            e1 = u.cross(e2)
            pts = [(rb * math.cos(a), rb * math.sin(a)) for a in np.linspace(0, 2 * math.pi, 16, endpoint=False)]
            foot = max(2.2 * rb, 0.6 * depth)
            pts += [(-foot, -(depth - SKIN - 0.0005)), (foot, -(depth - SKIN - 0.0005))]
            plate(member("hinge lugs"), lc, e1, e2, u, hull2(pts), tl)
            # two bolts through the lug and the rib's web beside the pin, heads on the hinge's side
            for sx in (1.0, -1.0):
                bc = lc + e1 * (sx * 0.5 * (rb + foot)) - e2 * (0.55 * max(depth - SKIN, 0.0))
                cylinder(member("hinge bolts"), bc - u * (sgn * (tl / 2 + 0.03 * s)), bc + u * (sgn * (tl / 2 + t + 0.03 * s)), 0.035 * s, seg=6)
        # the pin: through both lugs and the barrel; a head and a nut
        end = dl + tl / 2
        rp = 0.045 * s
        cylinder(member("hinge pins"), base - u * (end + 0.02 * s), base + u * (end + 0.02 * s), rp)
        cylinder(member("hinge pins"), base + u * end, base + u * (end + 0.035 * s), 1.7 * rp, seg=6)
        cylinder(member("hinge pins"), base - u * (end + 0.04 * s), base - u * end, 1.7 * rp, seg=6)
    note["hinges"] = len(hinges)
    note["hinge_ribs_missing"] = lugless

    fixed_objs = []
    for kind, bm in members.items():
        fixed_objs.append(emit(f"{tag}: {kind}", bm, col))
        bm.free()
    for kind, bm in details.items():
        emit(f"{gid} detail: {kind}", bm, col, recalc=False)
        bm.free()
    details.clear()

    allf = bmesh.new()
    for o in fixed_objs:
        if not o.name.endswith(("hinge pins", "door seal")):   # the pin is the barrel's own axle; the doors shut on the seal
            allf.from_mesh(o.data)
    tree_f = BVHTree.FromBMesh(allf)

    # ---- the doors' own structure -------------------------------------------------------------
    hd = 0.6 * h
    wd = 0.6 * hd
    door_parts = {}
    drims = {}
    for k, d in doors.items():
        b_ = world_bm(d["panel"])
        drims[k] = rim_loops(b_, stree)
        b_.free()
    for k, d in doors.items():
        dbm = world_bm(d["panel"])
        dtree = BVHTree.FromBMesh(dbm)
        drim = drims[k]
        # The seal under the gaps to the doors after this one (its pair's other door, the next pair):
        # a rubber land on this door's inner face reaching 2 cm in under the other door's edge.
        later = [resample(P, 0.01, c) for k2 in drims if k2 > k for P, c in drims[k2]]
        kd_later = kd_of(np.vstack(later)) if later else None
        bm_l = bmesh.new()
        kd_drim = kd_of(np.vstack([resample(P, 0.01, c) for P, c in drim])) if drim else None
        mine = [hg for hg in hinges if hg["door"] == k]
        strap = [dense(hg["obj"].data) @ np.array(hg["M"])[:3, :3].T + np.array(hg["M"])[:3, 3] for hg in mine]
        kd_strap = kd_of(np.vstack(strap)) if strap else None

        def on_door(p):
            return dtree.find_nearest(Vector(p), 0.002)[0] is not None

        def clear_door(p, n, depth, straps=True):
            c = Vector(p + n * (SKIN + depth / 2))
            if kd_stowed.find(c)[2] < 0.6 * depth + 0.006:
                return False
            for j in range(1, 9):         # and of the fixed structure all the way open
                R = Matrix.Translation(d["P"]) @ Matrix.Rotation(d["ang"] * j / 8, 4, d["u"]) @ Matrix.Translation(-d["P"])
                if tree_f.find_nearest(R @ c, 0.6 * depth + 0.003)[0] is not None:
                    return False
            return not (straps and kd_strap is not None and kd_strap.find(c)[2] < 0.7 * depth + 0.004)

        bm_s = bmesh.new()
        inset = wd + 0.012
        for P0, closed in drim:
            Q, N, B = along_rim(P0, closed, on_door, inset)
            mask = [on_door(q) and clear_door(q, n, hd) for q, n in zip(Q, N)]
            for idx, cl in runs(mask, closed, 4):
                sweep(bm_s, Q[idx], N[idx], B[idx], channel(hd, wd, t), cl)
                fasten(f"door {k} skin fasteners", f"door {k} frame rivets", Q[idx], N[idx], B[idx], cl, 0.55 * wd, t, scale=0.8)
        # ribs across the door in its hinge ribs' planes
        for i, hg in enumerate(hinges):
            if hg["door"] != k:
                continue
            for co, sgn in zip(rib_planes[i], (1.0, -1.0)):
                for poly, closed in section_curves(surf, co, hg["u"]):
                    if len(poly) < 4:
                        continue
                    P, N = snap(resample(poly, STEP / 2, closed), stree)
                    N = unit(N - np.outer(N @ np.array(hg["u"]), hg["u"]))
                    mask = [on_door(p) and (kd_drim is None or kd_drim.find(Vector(p))[2] > inset + wd + 0.004) and clear_door(p, n, hd, straps=False) for p, n in zip(P, N)]
                    for idx, cl in runs(mask, closed, 4):
                        Bd = np.tile(np.array(hg["u"]), (len(idx), 1))
                        sweep(bm_s, P[idx], N[idx], Bd, channel(hd, wd, t, side=sgn), cl)
                        fasten(f"door {k} skin fasteners", f"door {k} frame rivets", P[idx], N[idx], Bd, cl, sgn * 0.55 * wd, t, scale=0.8)
        # The feet. The owner's hinge ends in a pad (model x 0.674 to 0.954, its door face y = 0, as
        # wide as the strap): the foot is a plate on the door's inner face under the pad and on past
        # it into the door, two bolts through the pad and plate, four through the plate beyond it.
        bm_f = bmesh.new()
        for hg in mine:
            M, s = hg["M"], hg["s"]
            tf = max(0.003, 0.04 * s)
            lo_v, hi_v = [], []
            for x, z in ((0.64, -0.10), (1.34, -0.10), (1.34, 0.10), (0.64, 0.10)):
                loc, nrm, _, _ = stree.find_nearest(M @ Vector((x, 0.0, z)))
                inner = loc - nrm * (SKIN + 0.0005)
                lo_v.append(bm_f.verts.new(inner))
                hi_v.append(bm_f.verts.new(inner - nrm * tf))
            bm_f.faces.new(lo_v[::-1])
            bm_f.faces.new(hi_v)
            for a in range(4):
                b = (a + 1) % 4
                bm_f.faces.new((lo_v[a], lo_v[b], hi_v[b], hi_v[a]))
            for x, z in ((1.06, -0.055), (1.06, 0.055), (1.24, -0.055), (1.24, 0.055)):
                loc, nrm, _, _ = stree.find_nearest(M @ Vector((x, 0.0, z)))
                a0 = loc - nrm * (SKIN + tf)
                cylinder(bm_f, a0, a0 - nrm * (0.03 * s), 0.035 * s, seg=6)
            yv = (M.to_3x3() @ Vector((0, -1, 0))).normalized()       # off the pad's inner face
            for x, z in ((0.78, -0.045), (0.78, 0.045)):
                a0 = M @ Vector((x, -0.092, z))
                cylinder(bm_f, a0, a0 + yv * (0.03 * s), 0.035 * s, seg=6)
        if kd_later is not None:
            for P0, closed in drim:
                Q, N, B = along_rim(P0, closed, lambda q: dtree.find_nearest(Vector(q), 0.002)[0] is not None, 0.003)
                mask = [kd_later.find(Vector(q - b * 0.003))[2] < 0.011 for q, b in zip(Q, B)]
                for idx, cl in runs(mask, closed, 3):
                    sweep(bm_l, Q[idx], N[idx], B[idx], [(-0.03, 0), (0.0, 0), (0.0, SEAL), (-0.03, SEAL)], cl)
        if len(bm_l.verts):
            emit(f"{gid} door {k} structure: door seal", bm_l, col, parent=d["pivot"])
        bm_l.free()
        o1 = emit(f"{gid} door {k} structure: stiffeners", bm_s, col, parent=d["pivot"])
        o2 = emit(f"{gid} door {k} structure: hinge feet", bm_f, col, parent=d["pivot"])
        door_parts[k] = [o1, o2]
        for kind, bm in details.items():
            emit(f"{gid} detail: {kind}", bm, col, parent=d["pivot"], recalc=False)
            bm.free()
        details.clear()
        bm_s.free(); bm_f.free(); dbm.free()

    for n in wipe_brackets:
        wipe(n)

    # ---- checks -----------------------------------------------------------------------------------
    bpy.context.view_layer.update()
    fv2 = np.array([v.co for v in allf.verts]) if len(allf.verts) else np.zeros((0, 3))
    note["fixed_structure_hits_gear"] = int(sum(1 for p in fv2[::5] if kd_gear.find(Vector(p))[2] < 0.004))
    hits_swing, hits_gear_open = 0, 0
    for k, d in doors.items():
        mv = [np.array([v.co for v in o.data.vertices]) for o in door_parts[k] + [d["panel"]] + d["hinges"]]
        ws_ = [m @ np.array(o.matrix_world)[:3, :3].T + np.array(o.matrix_world)[:3, 3] for m, o in zip(mv, door_parts[k] + [d["panel"]] + d["hinges"]) if len(m)]
        w = np.vstack(ws_)[::4]
        for j in range(1, 9):
            R = np.array(Matrix.Translation(d["P"]) @ Matrix.Rotation(d["ang"] * j / 8, 4, d["u"]) @ Matrix.Translation(-d["P"]))
            q = w @ R[:3, :3].T + R[:3, 3]
            hits_swing += sum(1 for p in q if tree_f.find_nearest(Vector(p), 0.002)[0] is not None)
            if j == 8:
                st = np.vstack(ws_[:2])[::3] @ R[:3, :3].T + R[:3, 3] if len(ws_) >= 2 else np.zeros((0, 3))
                hits_gear_open += sum(1 for p in st if kd_gear.find(Vector(p))[2] < 0.004)
    note["door_side_hits_fixed_structure_in_swing"] = int(hits_swing)
    note["door_structure_hits_gear_when_open"] = int(hits_gear_open)
    note["sizes_mm"] = dict(frame_depth=round(h * 1000), flange=round(wf * 1000), gauge=round(t * 1000, 1), ring_pitch=round(pitch * 1000))
    allf.free(); fbm.free(); surf.free()
    return note


def fcurves(obj):
    ad = obj.animation_data
    if not ad or not ad.action:
        return []
    act = ad.action
    if hasattr(act, "fcurves"):
        return list(act.fcurves)
    out = []
    for layer in act.layers:
        for strip in layer.strips:
            cb = strip.channelbag(ad.action_slot)
            if cb:
                out += list(cb.fcurves)
    return out


if __name__ == "__main__":
    RESULT = [build(g, gear_clouds(WANT)) for g in WANT]
    print(RESULT)
