"""Minimum gear door shapes (owner, 2026-11-19: "the doors should be located slightly below the lowest
sticking out point with a flat plane laid against it, the minimum door shapes should be the path that
the gear traces through it").

For each animated gear in a review file: the door plane is horizontal, `--gap` below the lowest point
of the stowed gear (the last frame of its retraction). Every frame of the animation, every piece is
sliced by that plane; each piece's slice is filled (its convex hull: a tyre's slice fills its hub, which
the gear has to clear anyway) and stamped on a grid. The union over all frames, grown by `--clear`, is
the smallest opening the gear passes through. It is added to the file as a flat mesh per gear
("<id> DoorOpening", collection "Door openings") and written as outlines to blender/out/doors.json.

Door cuts (owner, 2026-11-19: "make door cut shapes for all of them? use mostly perpendicular and 45
degree shapes and keep them simple but tight (but with good clearance too)"): the opening grown by
`--cut-clear` more, on a coarse grid sized to the gear (about 1/30 of the opening's size, at least 4 cm),
closed (notches, gaps and holes filled), traced, its staircases turned into 45
degree edges through their outer corners, and every 90 degree corner cut back at 45 degrees as far
as it can go without reaching the grown opening. Every step only adds area, so the cut always holds
the whole opening. Then edges are removed greedily, each time the one whose neighbours, extended to
meet, add the least area (owner: "keep the entire hole below 24 edges total ... i would think 12 is a
good target, 24 is max"): the cut is the version with the fewest edges, down to 12, whose area stays
within 20% of the best version with 24 or fewer. Failing all, the 45 degree octagon. One "<id> DoorCut" mesh (blue) per gear, just below the opening, and "cut_loops"
in doors.json. Where the owner has drawn a gear's cut (blender/door_cuts_owner.json, 2026-11-19),
that cut is used as it is.

Gear-mounted doors, `--gear-doors` only (owner, 2026-11-19: asked to mark them, then decided none of
these gears gets doors on the gear, so it is off by default): a part of the opening can be closed by a panel fixed to the gear's main strut if that
panel, carried rigidly with the strut through the whole motion, only ever crosses the door plane
inside the opening and keeps 0.6 x `--gap` from every other piece of the gear (the stowed gear is only `--gap` above the plane). Those cells are a second
mesh per gear ("<id> GearDoor", green), parented to the strut so it moves with it.

    blender -b blender/parts/asm.blend --python tools/door_shapes.py -- [--cell 0.02] [--gap 0.025] [--clear 0.03] [--gear-doors] [--save]
"""
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default):
    return float(ARGS[ARGS.index(name) + 1]) if name in ARGS else default


CELL, GAP, CLEAR = arg("--cell", 0.02), arg("--gap", 0.025), arg("--clear", 0.03)
HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
scene = bpy.context.scene


def pieces(root):
    return [c for c in root.children if c.type == "MESH" and "VOLUME" not in c.name and "Door" not in c.name]


def world_tris(o):
    me = o.evaluated_get(bpy.context.evaluated_depsgraph_get()).data
    me.calc_loop_triangles()
    v = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", v)
    v = v.reshape(-1, 3)
    m = np.array(o.matrix_world)
    v = v @ m[:3, :3].T + m[:3, 3]
    t = np.empty(len(me.loop_triangles) * 3, dtype=np.int64)
    me.loop_triangles.foreach_get("vertices", t)
    return v, t.reshape(-1, 3)


def slice_points(v, tris, z0):
    """Where the triangles cross the plane z = z0: the crossing points of their edges, (n, 2)."""
    d = v[:, 2] - z0
    out = []
    for a, b in ((0, 1), (1, 2), (2, 0)):
        ia, ib = tris[:, a], tris[:, b]
        da, db = d[ia], d[ib]
        cross = (da * db) < 0
        if not cross.any():
            continue
        s = (da[cross] / (da[cross] - db[cross]))[:, None]
        p = v[ia[cross]] + (v[ib[cross]] - v[ia[cross]]) * s
        out.append(p[:, :2])
    return np.concatenate(out) if out else np.empty((0, 2))


def hull(p):
    p = np.unique(np.round(p, 5), axis=0)
    if len(p) < 3:
        return p
    p = p[np.lexsort((p[:, 1], p[:, 0]))]

    def half(pts):
        h = []
        for q in pts:
            while len(h) >= 2 and np.cross(h[-1] - h[-2], q - h[-2]) <= 0:
                h.pop()
            h.append(q)
        return h[:-1]
    return np.array(half(p) + half(p[::-1]))


def stamp(grid, origin, poly):
    """Marks the grid cells whose centres lie inside a convex polygon (counter-clockwise)."""
    if len(poly) < 3:
        for q in poly:
            i, j = ((q - origin) / CELL).astype(int)
            if 0 <= i < grid.shape[0] and 0 <= j < grid.shape[1]:
                grid[i, j] = True
        return
    lo = np.floor((poly.min(0) - origin) / CELL).astype(int)
    hi = np.ceil((poly.max(0) - origin) / CELL).astype(int) + 1
    lo, hi = np.maximum(lo, 0), np.minimum(hi, grid.shape)
    if (hi <= lo).any():
        return
    xs = origin[0] + (np.arange(lo[0], hi[0]) + 0.5) * CELL
    ys = origin[1] + (np.arange(lo[1], hi[1]) + 0.5) * CELL
    X, Y = np.meshgrid(xs, ys, indexing="ij")
    inside = np.ones(X.shape, dtype=bool)
    n = len(poly)
    for k in range(n):
        a, b = poly[k], poly[(k + 1) % n]
        inside &= (b[0] - a[0]) * (Y - a[1]) - (b[1] - a[1]) * (X - a[0]) >= -1e-9
    grid[lo[0]:hi[0], lo[1]:hi[1]] |= inside


def door_for(root):
    objs = pieces(root)
    f0, f1 = scene.frame_start, scene.frame_end
    # The stowed frame: where the gear's lowest point is highest (fully up).
    frames = list(range(f0, f1 + 1))
    lows = {}
    for f in frames[::3]:
        scene.frame_set(f)
        lows[f] = min(world_tris(o)[0][:, 2].min() for o in objs)
    stowed = max(lows, key=lows.get)
    z0 = lows[stowed] - GAP
    # The extent of everything over the motion, for the grid.
    pts, slices = [], []
    for f in frames:
        scene.frame_set(f)
        for o in objs:
            v, t = world_tris(o)
            p = slice_points(v, t, z0)
            if len(p):
                slices.append(hull(p))
                pts.append(p)
    if not slices:
        return None
    allp = np.concatenate(pts)
    origin = allp.min(0) - CLEAR - 2 * CELL
    shape = np.ceil((allp.max(0) + CLEAR + 2 * CELL - origin) / CELL).astype(int)
    grid = np.zeros(shape, dtype=bool)
    for h in slices:
        stamp(grid, origin, h)
    # Clearance: grow by CLEAR (a disc of cells).
    r = int(math.ceil(CLEAR / CELL))
    grown = grid.copy()
    for di in range(-r, r + 1):
        for dj in range(-r, r + 1):
            if di * di + dj * dj <= r * r:
                grown |= np.roll(np.roll(grid, di, 0), dj, 1)
    return z0, origin, grown, stowed


def to_mesh(name, z0, origin, grid, col, colour=(0.95, 0.35, 0.1), matname="DoorOpening"):
    """The filled cells' outline (with any holes) as one flat, filled mesh; returns the outline loops (metres)."""
    cells = bmesh.new()
    verts = {}

    def vert(i, j):
        if (i, j) not in verts:
            verts[(i, j)] = cells.verts.new((origin[0] + i * CELL, origin[1] + j * CELL, z0))
        return verts[(i, j)]
    for i, j in zip(*np.nonzero(grid)):
        cells.faces.new((vert(i, j), vert(i + 1, j), vert(i + 1, j + 1), vert(i, j + 1)))
    # Keep only the boundary, drop the in-line vertices of the staircase's straight runs.
    bm = bmesh.new()
    nv = {}
    def nvert(v):
        if v not in nv:
            nv[v] = bm.verts.new(v.co)
        return nv[v]
    for e in cells.edges:
        if e.is_boundary:
            bm.edges.new((nvert(e.verts[0]), nvert(e.verts[1])))
    cells.free()
    straight = [v for v in bm.verts if len(v.link_edges) == 2 and
                abs((v.link_edges[0].other_vert(v).co - v.co).normalized().dot((v.link_edges[1].other_vert(v).co - v.co).normalized()) + 1) < 1e-6]
    bmesh.ops.dissolve_verts(bm, verts=straight)
    bm.edges.index_update()
    loops, seen = [], set()
    for e in bm.edges:
        if e.index in seen:
            continue
        loop, v, cur = [], e.verts[0], e
        while cur is not None and cur.index not in seen:
            seen.add(cur.index)
            loop.append([round(v.co.x, 4), round(v.co.y, 4)])
            v = cur.other_vert(v)
            cur = next((x for x in v.link_edges if x.index not in seen), None)
        loops.append(loop)
    bmesh.ops.triangle_fill(bm, use_beauty=True, use_dissolve=True, edges=list(bm.edges))
    bm.edges.index_update()
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    col.objects.link(ob)
    mat = bpy.data.materials.get(matname) or bpy.data.materials.new(matname)
    mat.diffuse_color = (*colour, 0.55)
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*colour, 1.0)
    mat.node_tree.nodes["Principled BSDF"].inputs["Alpha"].default_value = 0.55
    mat.blend_method = "BLEND" if hasattr(mat, "blend_method") else None
    me.materials.append(mat)
    return ob, loops


CUT_CLEAR = arg("--cut-clear", 0.02)
_owner = os.path.join(HERE, "blender", "door_cuts_owner.json")
OWNER_CUTS = json.load(open(_owner, encoding="utf-8")).get("gears", {}) if os.path.exists(_owner) else {}


def grow(m, r):
    """Dilation by a disc of r cells (no wrap-around)."""
    if r <= 0:
        return m.copy()
    pad = np.pad(m, r)
    out = np.zeros_like(pad)
    for di in range(-r, r + 1):
        for dj in range(-r, r + 1):
            if di * di + dj * dj <= r * r:
                out |= np.roll(np.roll(pad, di, 0), dj, 1)
    return out[r:-r, r:-r]


def fill_holes(m):
    """Empty cells not reachable from the border become filled."""
    free = ~m
    reach = np.zeros_like(m)
    reach[0, :], reach[-1, :], reach[:, 0], reach[:, -1] = free[0, :], free[-1, :], free[:, 0], free[:, -1]
    while True:
        nxt = reach.copy()
        nxt[1:, :] |= reach[:-1, :]
        nxt[:-1, :] |= reach[1:, :]
        nxt[:, 1:] |= reach[:, :-1]
        nxt[:, :-1] |= reach[:, 1:]
        nxt &= free
        if (nxt == reach).all():
            return ~reach
        reach = nxt


def components(m):
    lab = np.zeros(m.shape, dtype=int)
    n = 0
    for start in zip(*np.nonzero(m)):
        if lab[start]:
            continue
        n += 1
        stack = [start]
        lab[start] = n
        while stack:
            i, j = stack.pop()
            for a, b in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
                if 0 <= a < m.shape[0] and 0 <= b < m.shape[1] and m[a, b] and not lab[a, b]:
                    lab[a, b] = n
                    stack.append((a, b))
    return [lab == k for k in range(1, n + 1)]


def trace(m):
    """The outline of one 4-connected blob without holes, counter-clockwise, on cell corners (i, j)."""
    nxt = {}
    H, W = m.shape
    def filled(i, j):
        return 0 <= i < H and 0 <= j < W and m[i, j]
    for i, j in zip(*np.nonzero(m)):
        if not filled(i, j - 1): nxt.setdefault((i, j), []).append((i + 1, j))
        if not filled(i + 1, j): nxt.setdefault((i + 1, j), []).append((i + 1, j + 1))
        if not filled(i, j + 1): nxt.setdefault((i + 1, j + 1), []).append((i, j + 1))
        if not filled(i - 1, j): nxt.setdefault((i, j + 1), []).append((i, j))
    start = min(nxt)
    loop, cur, prev_dir = [start], start, (1, 0)
    while True:
        outs = nxt[cur]
        if len(outs) > 1:
            # A pinch point: take the leftmost turn.
            def turn(o):
                d = (o[0] - cur[0], o[1] - cur[1])
                return -(prev_dir[0] * d[1] - prev_dir[1] * d[0])
            outs.sort(key=turn)
        o = outs.pop(0)
        prev_dir = (o[0] - cur[0], o[1] - cur[1])
        cur = o
        if cur == start:
            break
        loop.append(cur)
    return [np.array(v, dtype=float) for v in loop]


def compress(poly):
    """Drops vertices that lie on a straight line between their neighbours."""
    changed = True
    while changed and len(poly) > 3:
        changed = False
        for k in range(len(poly)):
            a, b, c = poly[k - 1], poly[k], poly[(k + 1) % len(poly)]
            d1, d2 = b - a, c - b
            if abs(d1[0] * d2[1] - d1[1] * d2[0]) < 1e-9 and np.dot(d1, d2) > 0:
                del poly[k]
                changed = True
                break
    return poly


def destair(poly):
    """Runs of unit steps that alternate between two directions (a 45 degree staircase) become one
    edge through the run's convex corners (only adds area: the corners it drops are the inner ones)."""
    n = len(poly)
    edges = [poly[(k + 1) % n] - poly[k] for k in range(n)]
    unit = [np.abs(e).sum() == 1 for e in edges]
    keep = [True] * n
    k = 0
    while k < n:
        if not unit[k]:
            k += 1
            continue
        j = k
        while j + 1 < n and unit[j + 1] and not np.array_equal(edges[j + 1], edges[j]) and                 (j + 2 > k + 1 or True) and (j - k < 1 or np.array_equal(edges[j + 1], edges[j - 1])):
            j += 1
        if j - k >= 2:
            for v in range(k + 1, j + 1):
                d1, d2 = edges[v - 1], edges[v]
                if d1[0] * d2[1] - d1[1] * d2[0] < 0:   # a right (inner) turn on a CCW outline
                    keep[v] = False
        k = j + 1
    return compress([poly[v] for v in range(n) if keep[v]])


def chamfer(poly, safe):
    """Each convex 90 degree corner cut back at 45 degrees as far as it goes without touching a safe-mask cell."""
    H, W = safe.shape
    out = []
    n = len(poly)
    for k in range(n):
        P, V, N = poly[k - 1], poly[k], poly[(k + 1) % n]
        d1, d2 = V - P, N - V
        L1, L2 = np.abs(d1).max(), np.abs(d2).max()
        axis = (d1[0] == 0 or d1[1] == 0) and (d2[0] == 0 or d2[1] == 0)
        convex = d1[0] * d2[1] - d1[1] * d2[0] > 0
        if not (axis and convex):
            out.append(V)
            continue
        u1, u2 = d1 / L1, d2 / L2
        kmax = int(min(L1, L2) // 2)
        best = 0
        for kk in range(1, kmax + 1):
            ok = True
            for pp in range(kk):
                for qq in range(kk - pp):
                    c0 = V - (pp + 1) * u1 + qq * u2
                    c1 = V - pp * u1 + (qq + 1) * u2
                    i, j = int(min(c0[0], c1[0])), int(min(c0[1], c1[1]))
                    if 0 <= i < H and 0 <= j < W and safe[i, j]:
                        ok = False
                        break
                if not ok:
                    break
            if not ok:
                break
            best = kk
        if best:
            out.extend([V - best * u1, V + best * u2])
        else:
            out.append(V)
    return compress(out)


def octagon(safe):
    """The tightest 45 degree octagon round the safe cells (grid corner coordinates, CCW)."""
    ii, jj = np.nonzero(safe)
    x0, x1, y0, y1 = ii.min(), ii.max() + 1, jj.min(), jj.max() + 1
    # Diagonal extents over the cells' corners.
    cs = [(ii, jj), (ii + 1, jj), (ii, jj + 1), (ii + 1, jj + 1)]
    s0 = min((a + b).min() for a, b in cs); s1 = max((a + b).max() for a, b in cs)
    d0 = min((a - b).min() for a, b in cs); d1 = max((a - b).max() for a, b in cs)
    pts = [(s0 - y0, y0), (d1 + y0, y0), (x1, x1 - d1), (x1, s1 - x1), (s1 - y1, y1), (d0 + y1, y1), (x0, x0 - d0), (x0, s0 - x0)]
    return compress([np.array(p, dtype=float) for p in pts])


def area_of(loop):
    return 0.5 * abs(sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(loop, loop[1:] + loop[:1])))


def poly_area(P):
    return 0.5 * sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(P, P[1:] + P[:1]))


def inside(P, pts):
    """Even-odd test of many points (n, 2) against polygon P."""
    x, y = pts[:, 0], pts[:, 1]
    res = np.zeros(len(pts), dtype=bool)
    n = len(P)
    for k in range(n):
        (x0, y0), (x1, y1) = P[k], P[(k + 1) % n]
        crosses = (y0 > y) != (y1 > y)
        xi = x0 + (y - y0) * (x1 - x0) / np.where(y1 - y0 == 0, 1e-12, y1 - y0)
        res ^= crosses & (x < xi)
    return res


def simple(P):
    """No two non-adjacent edges cross."""
    n = len(P)
    def cross(a, b, c):
        return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
    for i in range(n):
        a, b = P[i], P[(i + 1) % n]
        for j in range(i + 2, n):
            if i == 0 and j == n - 1:
                continue
            c, d = P[j], P[(j + 1) % n]
            d1, d2, d3, d4 = cross(a, b, c), cross(a, b, d), cross(c, d, a), cross(c, d, b)
            if ((d1 > 1e-9 and d2 < -1e-9) or (d1 < -1e-9 and d2 > 1e-9)) and ((d3 > 1e-9 and d4 < -1e-9) or (d3 < -1e-9 and d4 > 1e-9)):
                return False
    return True


def simplify_steps(loops, keep_pts):
    """Greedy simplification: each step replaces w consecutive edges (w = 1 to 4) by extending the
    edges either side of them until they meet, choosing the move that adds the least area per edge
    removed. A move must only add area, keep every opening cell inside and keep the outline simple;
    the new corner's edges keep their 90/45 degree directions. Yields (edges, loops) after each step."""
    loops = [list(l) for l in loops]
    yield sum(len(l) for l in loops), [list(l) for l in loops]
    while True:
        cands = []
        for li, P in enumerate(loops):
            n = len(P)
            A0 = poly_area(P)
            for w in (1, 2, 3, 4):
                if n - w < 4:
                    continue
                for k in range(n):
                    p0, p1 = P[k - 1], P[k]
                    q0, q1 = P[(k + w) % n], P[(k + w + 1) % n]
                    a, b = p1 - p0, q1 - q0
                    den = a[0] * b[1] - a[1] * b[0]
                    if abs(den) < 1e-9:
                        continue
                    d = q0 - p0
                    t = (d[0] * b[1] - d[1] * b[0]) / den
                    X = p0 + t * a
                    drop = {(k + i) % n for i in range(w + 1)}
                    newP, placed = [], False
                    for v in range(n):
                        if v in drop:
                            if not placed:
                                # Insert X where the dropped run starts (keeps the order round the outline).
                                newP.append(X)
                                placed = True
                        else:
                            newP.append(P[v])
                    if (k + w) % n < k:
                        # The run wrapped past the end: X belongs at the start.
                        newP = [X] + [P[v] for v in range(n) if v not in drop]
                    dA = poly_area(newP) - A0
                    if dA < -1e-9:
                        continue
                    cands.append((dA / w, li, newP))
        cands.sort(key=lambda c: c[0])
        done = False
        for _, li, newP in cands[:40]:
            newP = compress(newP)
            if len(newP) < 4 or not simple(newP) or not inside(newP, keep_pts).all():
                continue
            loops[li] = newP
            done = True
            break
        if not done:
            return
        yield sum(len(l) for l in loops), [list(l) for l in loops]


def door_cut(grid, origin, area, target=12, max_edges=24, slack=1.2):
    """The simplified door cut(s) round an opening, world-space outlines (owner, 2026-11-19: 12 edges a
    good target, 24 the most). From the detailed 90/45 degree outline, edges are removed greedily; the
    cut is the version with the fewest edges (not under the target) whose area is within `slack` of
    the best version at or under max_edges; failing everything, the 45 degree octagon."""
    safe_fine = grow(grid, int(round(CUT_CLEAR / CELL)))
    f = max(2, int(round(math.sqrt(area) / 40.0 / CELL)))
    H, W = (np.array(safe_fine.shape) + f - 1) // f
    pad = np.zeros((H * f, W * f), dtype=bool)
    pad[:safe_fine.shape[0], :safe_fine.shape[1]] = safe_fine
    safe = np.pad(pad.reshape(H, f, W, f).any(axis=(1, 3)), 12)
    to_world = lambda v: [round(float(origin[0] + (v[0] - 12) * f * CELL), 4), round(float(origin[1] + (v[1] - 12) * f * CELL), 4)]
    closed = fill_holes(~grow(~grow(safe, 3), 3))
    start = [chamfer(destair(compress(trace(blob))), safe) for blob in components(closed)]
    # The opening's own cells (centres, in this grid) must stay inside the cut.
    ii, jj = np.nonzero(safe & ~grow(~safe, 1) | (safe & grow(~safe, 1)))
    keep = np.stack([ii + 0.5, jj + 0.5], axis=1).astype(float)
    steps = [(n, ls, sum(area_of([list(v) for v in l]) for l in ls)) for n, ls in simplify_steps(start, keep)]
    if "--debug-cut" in ARGS:
        cell2 = (f * CELL) ** 2
        print("  steps:", [(n, round(a * cell2, 2)) for n, _, a in steps if n <= 40])
    ok = [st for st in steps if st[0] <= max_edges]
    if not ok:
        loops = [[to_world(v) for v in octagon(safe)]]
        return loops, f * CELL
    ref = min(st[2] for st in ok if st[0] == max(o[0] for o in ok))
    good = [st for st in ok if st[0] >= target and st[2] <= slack * ref] or [ok[0]]
    pick = min(good, key=lambda st: st[0])
    return [[to_world(v) for v in l] for l in pick[1]], f * CELL


def cut_mesh(name, z, loops, col):
    me = bpy.data.meshes.new(name)
    verts, faces = [], []
    for lp in loops:
        faces.append(list(range(len(verts), len(verts) + len(lp))))
        verts.extend((x, y, z) for x, y in lp)
    me.from_pydata(verts, [], faces)
    ob = bpy.data.objects.new(name, me)
    col.objects.link(ob)
    mat = bpy.data.materials.get("DoorCut") or bpy.data.materials.new("DoorCut")
    mat.diffuse_color = (0.15, 0.4, 0.95, 0.5)
    me.materials.append(mat)
    return ob


MAIN = ("OleoCylinder", "TrailLeg", "KnuckleHousing")


def gear_door(root, z0, origin, grid, stowed, step=3, coarse=3):
    """The opening's cells a panel on the main strut could close (see the module notes)."""
    objs = pieces(root)
    strut = next((o for o in objs if o.name.split(" / ")[-1] in MAIN), None)
    if strut is None:
        return None, None
    others = [o for o in objs if o is not strut]
    from mathutils import Matrix, Vector
    from mathutils.bvhtree import BVHTree
    frames = list(range(scene.frame_start, scene.frame_end + 1, step))
    scene.frame_set(stowed)
    inv = strut.matrix_world.inverted()
    # Candidates: coarse cells whose centre is in the opening.
    ci, cj = np.nonzero(grid[::coarse, ::coarse])
    cand = [(i, j) for i, j in zip(ci, cj) if grid[min(i * coarse + coarse // 2, grid.shape[0] - 1), min(j * coarse + coarse // 2, grid.shape[1] - 1)]]
    local = [inv @ Vector((origin[0] + (i * coarse + coarse / 2) * CELL, origin[1] + (j * coarse + coarse / 2) * CELL, z0)) for i, j in cand]
    ok = np.ones(len(cand), dtype=bool)
    prev = None

    def inside(x, y):
        i, j = int((x - origin[0]) / CELL), int((y - origin[1]) / CELL)
        return 0 <= i < grid.shape[0] and 0 <= j < grid.shape[1] and grid[i, j]
    for f in frames:
        scene.frame_set(f)
        vs, ts, off = [], [], 0
        for o in others:
            v, t = world_tris(o)
            vs.append(v)
            ts.append(t + off)
            off += len(v)
        tree = BVHTree.FromPolygons(np.concatenate(vs).tolist(), np.concatenate(ts).tolist())
        m = strut.matrix_world.copy()
        cur = [m @ p for p in local]
        for k, q in enumerate(cur):
            if not ok[k]:
                continue
            # Never through another piece of the gear...
            if tree.find_nearest(q, 0.6 * GAP)[0] is not None:
                ok[k] = False
                continue
            # ...and through the door plane only inside the opening.
            if prev is not None:
                a = prev[k]
                if (a.z - z0) * (q.z - z0) < 0:
                    s_ = (z0 - a.z) / (q.z - a.z)
                    if not inside(a.x + (q.x - a.x) * s_, a.y + (q.y - a.y) * s_):
                        ok[k] = False
        prev = cur
    mask = np.zeros_like(grid)
    for (i, j), good in zip(cand, ok):
        if good:
            mask[i * coarse:(i + 1) * coarse, j * coarse:(j + 1) * coarse] = True
    return mask & grid, strut


col = bpy.data.collections.get("Door openings") or bpy.data.collections.new("Door openings")
if col.name not in scene.collection.children:
    scene.collection.children.link(col)
for o in list(col.objects):
    bpy.data.objects.remove(o, do_unlink=True)
result = {}
for root in [o for o in bpy.data.objects if o.type == "EMPTY" and o.name.endswith("(animated)")]:
    gid = root.name.replace(" (animated)", "")
    d = door_for(root)
    if d is None:
        continue
    z0, origin, grid, stowed = d
    ob, loops = to_mesh(f"{gid} DoorOpening", z0, origin, grid, col)
    gd, strut = gear_door(root, z0, origin, grid, stowed) if "--gear-doors" in ARGS else (None, None)
    gear_area, gear_loops = 0.0, []
    if gd is not None and gd.any():
        gob, gear_loops = to_mesh(f"{gid} GearDoor", z0 + 0.003, origin, gd, col, (0.2, 0.8, 0.3), "GearDoor")
        # Carried by the strut: parented with the stowed pose as its rest.
        scene.frame_set(stowed)
        gob.parent = strut
        gob.matrix_parent_inverse = strut.matrix_world.inverted()
        gear_area = float(gd.sum() * CELL * CELL)
    area = grid.sum() * CELL * CELL
    # The owner's own cuts (blender/door_cuts_owner.json, saved from the file) win over the generated ones.
    if gid in OWNER_CUTS:
        # Stored in the gear's own frame: carried to where the gear stands in this file.
        rx, ry = root.matrix_world.translation.x, root.matrix_world.translation.y
        cut_loops, cut_cell = [[[x + rx, y + ry] for x, y in lp] for lp in OWNER_CUTS[gid]["loops"]], 0.0
    else:
        cut_loops, cut_cell = door_cut(grid, origin, area)
    cut_mesh(f"{gid} DoorCut", z0 - 0.004, cut_loops, col)
    cut_area = sum(area_of(lp) for lp in cut_loops)
    span = (np.ptp(np.array(np.nonzero(grid)), axis=1) + 1) * CELL
    result[gid] = {"plane_z": round(z0, 4), "stowed_frame": stowed, "area_m2": round(float(area), 3),
                   "size_m": [round(float(s), 3) for s in span], "loops": loops,
                   "cut_loops": cut_loops, "cut_area_m2": round(cut_area, 3), "cut_grid_m": round(cut_cell, 3),
                   "gear_door": {"strut": strut.name.split(" / ")[-1] if strut else None, "area_m2": round(gear_area, 3), "loops": gear_loops}}
    print(f"{gid}: plane z {z0:.3f} m, opening {span[0]:.2f} x {span[1]:.2f} m, {area:.2f} m2, {len(loops)} outline loop(s); "
          f"door cut {cut_area:.2f} m2 in {len(cut_loops)} piece(s), {sum(len(l) for l in cut_loops)} corners, grid {cut_cell * 100:.0f} cm")
with open(os.path.join(HERE, "blender", "out", "doors.json"), "w", encoding="utf-8") as f:
    json.dump(result, f, indent=1)
scene.frame_set(scene.frame_start)
if "--save" in ARGS:
    bpy.ops.wm.save_mainfile()
    print("saved", bpy.data.filepath)
