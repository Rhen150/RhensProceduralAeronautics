"""
The geometry tools the cockpit builder (build_cockpits.py) stands on. Nothing here knows about a
particular cockpit.

How a cockpit is made, in short: the outside is one solid, lofted from sections and carved by planes
(the flat windscreens and cheeks). The cabin is a second, smaller solid cut out of it, which leaves a
shell with a real wall. Windows are prisms cut through that wall, so every opening has a real edge
(KSA has no cutout transparency on vessel parts). The same steps run at two levels of detail: "bake"
(dense, the source the textures are baked from) and "game" (what the game draws).

Frame, the same as the rest of the mod: +X forward (the nose), +Z up, +Y left, metres. The back face,
where the cockpit joins the craft, is the circle at x = 0.

Tags: every face carries a number (its material index while the model is being built) that says what
it is: outside skin, cabin liner, a window's edge, the floor. Booleans and plane cuts keep that
number on the pieces of a face they cut, which is how, after ten cuts, the builder still knows which
faces go on the outside sheet, which are glass, and where the unwrap may put a seam.
"""
import math

import bmesh
import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

TAGS = []                     # tag number -> {"kind": ..., ...}
WORK = "cockpit work"         # the collection the half-made solids live in while booleans run


def tag(kind, **info):
    d = dict(kind=kind, **info)
    for i, t in enumerate(TAGS):
        if t == d:
            return i
    TAGS.append(d)
    return len(TAGS) - 1


def kind(i):
    return TAGS[i]["kind"] if 0 <= i < len(TAGS) else "?"


# ---------------------------------------------------------------------------------------- sections

def spow(v, e):
    return math.copysign(abs(v) ** e, v)


def section(shape, x, n, inset=0.0):
    """The outline of the body at station x (see _formula_section). A shape that brings its own sections (owner_reshape.CageShape: the owner's hand-made surface) gives them."""
    if hasattr(shape, "section"):
        return shape.section(x, n, inset)
    return _formula_section(shape, x, n, inset)


def _formula_section(shape, x, n, inset=0.0):
    """
    The outline of the body at station x: n points (y, z), starting at the top centre line and going
    round by the left side (+Y). shape(x) gives a dict:
        w        half width
        zt, zb   top and bottom of the body on the centre line
        zc       height of the widest point (default: half way)
        nt, nb   superellipse powers of the top and bottom halves: 2 is an ellipse, more is boxier,
                 less comes to an edge at the side (a chine)
        bh, bw   a bump on top (a bubble canopy): its height and half width; none if bh is 0
    inset shrinks the outline by about that much all round (the cabin inside the wall).
    """
    s = shape(x)
    w = max(s["w"] - inset, 0.0)
    zt, zb = s["zt"] - inset, s["zb"] + inset
    zc = s.get("zc", 0.5 * (s["zt"] + s["zb"]))
    zc = min(max(zc, zb), zt)
    nt, nb = s.get("nt", 2.0), s.get("nb", 2.0)
    bh, bw = s.get("bh", 0.0), max(s.get("bw", 0.0) - inset, 1e-6)
    pts = []
    for j in range(n):
        th = theta_at(s, j, n)
        c, sn = math.cos(th), math.sin(th)
        if abs(sn) < 1e-12:
            sn = 0.0
        if abs(c) < 1e-12:
            c = 0.0
        e = 2.0 / (nt if c >= 0 else nb)
        y = w * spow(sn, e)
        z = zc + ((zt - zc) if c >= 0 else (zc - zb)) * spow(c, e)
        if bh > 0.0 and c > 0 and abs(y) < bw:
            z += bh * (1.0 - (y / bw) ** 2) ** 2
        pts.append((y, z))
    return pts


_THETAS = {}


def theta_at(s, j, n):
    """
    The angle round from the top of a section's point j of n (j may be a half: the middle of a face).

    Evenly spaced, unless the shape asks for more of the points over its top: "top_boost": (times,
    full to this many degrees from the top, fading to none by this many). A hump (a canopy on a
    cylinder) is narrow against the body it stands on: evenly spaced, a 2 m body's 48 points put
    eight across its hump, 13 cm apart, and the game mesh stood centimetres off the bake source
    there. The same for every station of a part, or its rings would not match.
    """
    boost = s.get("top_boost")
    if not boost:
        return 2.0 * math.pi * j / n
    key = (tuple(boost), n)
    if key not in _THETAS:
        times, a, b = boost[0], math.radians(boost[1]), math.radians(boost[2])
        dens = lambda th: 1.0 + (times - 1.0) * (1.0 if th <= a else 0.0 if th >= b else (b - th) / (b - a))
        steps = 7200
        cum = [0.0]
        for i in range(steps):                              # the left half, from the top to the bottom
            cum.append(cum[-1] + dens((i + 0.5) * math.pi / steps))
        table, i = [], 0
        for h in range(n + 1):                              # every half step of the left half: h / (2 n) of the way round
            want = cum[-1] * h / n
            while i < steps and cum[i + 1] < want:
                i += 1
            f = 0.0 if cum[i + 1] <= cum[i] else (want - cum[i]) / (cum[i + 1] - cum[i])
            table.append(min(math.pi, (i + f) * math.pi / steps))
        table[-1] = math.pi
        _THETAS[key] = table
    table = _THETAS[key]
    h = int(round(2 * j)) % (2 * n)
    return table[h] if h <= n else 2.0 * math.pi - table[2 * n - h]


def outward(bm):
    """Every face of a closed solid turned to face out. (Recalculating alone sometimes left a whole solid inside out.)"""
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    if bm.calc_volume(signed=True) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces[:])


def loft(shape, xs, n, inset=0.0, face_tag=None, rear_tag=0, front_tag=0):
    """
    A closed solid through the sections at the stations xs (rising). A last section thinner than a
    millimetre becomes a point. face_tag(x_mid, theta_mid) -> tag for each skin face.
    """
    bm = bmesh.new()
    rings = []
    for x in xs:
        pts = section(shape, x, n, inset)
        if max(abs(p[0]) for p in pts) < 1e-3 and (max(p[1] for p in pts) - min(p[1] for p in pts)) < 2e-3:
            rings.append([bm.verts.new((x, 0.0, pts[0][1]))])
        else:
            rings.append([bm.verts.new((x, y, z)) for y, z in pts])
    for i in range(len(rings) - 1):
        r0, r1 = rings[i], rings[i + 1]
        xm = 0.5 * (xs[i] + xs[i + 1])
        sm = shape(xm)
        for j in range(n):
            k = (j + 1) % n
            t = face_tag(xm, theta_at(sm, j + 0.5, n)) if face_tag else 0
            if len(r0) == 1 and len(r1) == 1:
                continue
            if len(r1) == 1:
                f = bm.faces.new((r0[j], r1[0], r0[k]))
            elif len(r0) == 1:
                f = bm.faces.new((r0[0], r1[j], r1[k]))
            else:
                f = bm.faces.new((r0[j], r1[j], r1[k], r0[k]))
            f.material_index = t
            f.smooth = True
    if len(rings[0]) > 1:
        bm.faces.new(list(reversed(rings[0]))).material_index = rear_tag
    if len(rings[-1]) > 1:
        bm.faces.new(rings[-1]).material_index = front_tag
    outward(bm)
    return bm


def cut_plane(bm, co, no, tagid):
    """Carve away everything on the side of the plane its normal points to, and close the cut flat."""
    geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
    r = bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6, plane_co=Vector(co), plane_no=Vector(no).normalized(), clear_outer=True)
    edges = [e for e in r["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
    edges = [e for e in edges if e.is_valid and len(e.link_faces) < 2]
    if not edges:
        return []
    f = bmesh.ops.edgeloop_fill(bm, edges=edges, mat_nr=tagid, use_smooth=False)
    outward(bm)
    return f["faces"]


# ---------------------------------------------------------------------------------------- outlines

def rounded(pts, r, seg):
    """A polygon (list of (a, b)) with its corners rounded to radius r (less where an edge is short)."""
    n = len(pts)
    out = []
    for i in range(n):
        p0, p1, p2 = Vector(pts[i - 1]), Vector(pts[i]), Vector(pts[(i + 1) % n])
        d0, d1 = (p0 - p1), (p2 - p1)
        l0, l1 = d0.length, d1.length
        if l0 < 1e-9 or l1 < 1e-9:
            continue
        d0 /= l0
        d1 /= l1
        ang = d0.angle(d1)
        if r <= 0 or seg < 1 or ang > math.pi - 0.02:
            out.append(tuple(p1))
            continue
        t = min(r / math.tan(ang / 2.0), 0.45 * l0, 0.45 * l1)
        rr = t * math.tan(ang / 2.0)
        a, b = p1 + d0 * t, p1 + d1 * t
        centre = p1 + (d0 + d1).normalized() * (rr / math.sin(ang / 2.0))
        va, vb = a - centre, b - centre
        sweep = va.angle_signed(vb)
        for k in range(seg + 1):
            q = Matrix.Rotation(-sweep * k / seg, 2) @ va
            out.append(tuple(centre + q))
    return out


def area2(pts):
    return 0.5 * sum(pts[i - 1][0] * pts[i][1] - pts[i][0] * pts[i - 1][1] for i in range(len(pts)))


def ccw(pts):
    return list(pts) if area2(pts) > 0 else list(reversed(pts))


def inset_convex(pts, d):
    """A convex polygon moved in by d on every side (clipped half plane by half plane). [] if nothing is left."""
    pts = ccw(pts)
    poly = list(pts)
    n = len(pts)
    for i in range(n):
        a, b = Vector(pts[i]), Vector(pts[(i + 1) % n])
        e = b - a
        if e.length < 1e-7:
            continue
        nrm = Vector((-e.y, e.x)).normalized()              # points inside for a counter-clockwise polygon
        a2 = a + nrm * d
        new = []
        for k in range(len(poly)):
            p, q = Vector(poly[k]), Vector(poly[(k + 1) % len(poly)])
            sp, sq = (p - a2).dot(nrm), (q - a2).dot(nrm)
            if sp >= 0:
                new.append(tuple(p))
            if (sp >= 0) != (sq >= 0):
                t = sp / (sp - sq)
                new.append(tuple(p + (q - p) * t))
        poly = new
        if len(poly) < 3:
            return []
    return poly


def simplify(pts, tol):
    """Drop points that stand less than tol off the line between their neighbours (closed polygon)."""
    pts = list(pts)
    changed = True
    while changed and len(pts) > 3:
        changed = False
        for i in range(len(pts)):
            a, b, c = Vector(pts[i - 1]), Vector(pts[i]), Vector(pts[(i + 1) % len(pts)])
            ac = c - a
            if ac.length < 1e-9:
                d = (b - a).length
            else:
                d = abs((b - a).cross(ac)) / ac.length
            if d < tol or (b - a).length < tol:
                del pts[i]
                changed = True
                break
    return pts


def offset_outline(pts, d):
    """A closed outline moved out by d (in by a negative d): each point along the mean of its two edges' normals."""
    pts = ccw(pts)
    n = len(pts)
    out = []
    for i in range(n):
        p0, p1, p2 = Vector(pts[i - 1]), Vector(pts[i]), Vector(pts[(i + 1) % n])
        e0, e1 = (p1 - p0), (p2 - p1)
        if e0.length < 1e-9 or e1.length < 1e-9:
            continue
        n0 = Vector((e0.y, -e0.x)).normalized()
        n1 = Vector((e1.y, -e1.x)).normalized()
        m = n0 + n1
        if m.length < 1e-6:
            m = n0
        m.normalize()
        out.append(tuple(p1 + m * (d / max(m.dot(n0), 0.5))))
    return out


def dense(pts, step):
    """A closed outline with points every `step` at most, the first repeated at the end."""
    out = []
    for i in range(len(pts)):
        a, b = Vector(pts[i]), Vector(pts[(i + 1) % len(pts)])
        k = max(1, int((b - a).length / step))
        out += [a.lerp(b, j / k) for j in range(k)]
    out.append(out[0])
    return out


def perimeter_groups(pts, chunk):
    """For each edge i (pts[i] -> pts[i+1]) of a closed outline, which stretch of about `chunk` metres it is in."""
    lens = [(Vector(pts[(i + 1) % len(pts)]) - Vector(pts[i])).length for i in range(len(pts))]
    total = sum(lens)
    parts = max(2, round(total / chunk))            # two at least: one stretch all the way round is a ring, and a ring does not unwrap
    out, run = [], 0.0
    for l in lens:
        out.append(min(int((run + 0.5 * l) / total * parts), parts - 1))
        run += l
    return out


class Frame:
    """A flat drawing board in space: a point (a, b) on it, pushed d along its axis, is origin + a ex + b ey + d ez."""

    def __init__(self, origin, ex, ey):
        self.o, self.ex, self.ey = Vector(origin), Vector(ex).normalized(), Vector(ey).normalized()
        self.ez = self.ex.cross(self.ey).normalized()

    def at(self, a, b, d=0.0):
        return self.o + self.ex * a + self.ey * b + self.ez * d

    def flat(self, p):
        v = Vector(p) - self.o
        return (v.dot(self.ex), v.dot(self.ey))


SIDE_L = Frame((0, 0, 0), (-1, 0, 0), (0, 0, 1))        # drawn in (-x, z), pushed toward +Y (left)
SIDE_R = Frame((0, 0, 0), (1, 0, 0), (0, 0, 1))         # drawn in (x, z), pushed toward -Y (right)
TOP = Frame((0, 0, 0), (1, 0, 0), (0, 1, 0))            # drawn in (x, y), pushed up


def side(pts, left=True):
    """An outline drawn in the side view as (x, z) points, for the left or the right side's frame."""
    return [(-x, z) for x, z in pts] if left else [(x, z) for x, z in pts]


def prism(outline, frame, d0, d1, cutter, chunk=0.5, cap_tag=None):
    """
    A solid with the outline as its section, from depth d0 to d1 along the frame's axis. Its side
    faces are tagged "edge" with the cutter's name and a stretch number, so the wall of an opening
    unwraps as a few straight strips.
    """
    outline = ccw(outline)
    groups = perimeter_groups(outline, chunk)
    bm = bmesh.new()
    lo = [bm.verts.new(frame.at(a, b, d0)) for a, b in outline]
    hi = [bm.verts.new(frame.at(a, b, d1)) for a, b in outline]
    n = len(outline)
    cap = cap_tag if cap_tag is not None else tag("cap", cutter=cutter)
    for i in range(n):
        k = (i + 1) % n
        f = bm.faces.new((lo[i], lo[k], hi[k], hi[i]))
        f.material_index = tag("edge", cutter=cutter, part=groups[i])
    bm.faces.new(list(reversed(lo))).material_index = cap
    bm.faces.new(hi).material_index = cap
    outward(bm)
    return bm


# ---------------------------------------------------------------------------------------- objects and booleans

def work():
    c = bpy.data.collections.get(WORK)
    if c is None:
        c = bpy.data.collections.new(WORK)
        bpy.context.scene.collection.children.link(c)
    return c


def pad(ob):
    """
    Enough material slots that every tag number is a real slot, each with a material of its own. A
    boolean keeps a face's slot only if the slot exists, and it maps slots by their material: with
    one material in every slot, every face came out in the same slot.
    """
    mats = ob.data.materials
    while len(mats) < len(TAGS) + 4:
        name = f"cockpit tag {len(mats):04d}"
        mats.append(bpy.data.materials.get(name) or bpy.data.materials.new(name))


def to_obj(bm, name, free=True, coll=None):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    if free:
        bm.free()
    ob = bpy.data.objects.new(name, me)
    (coll or work()).objects.link(ob)
    return ob


def to_bm(ob):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    return bm


def copy_obj(ob, name):
    c = bpy.data.objects.new(name, ob.data.copy())
    work().objects.link(c)
    return c


def drop(*obs):
    for ob in obs:
        me = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        if me.users == 0:
            bpy.data.meshes.remove(me)


def closed(me):
    bm = bmesh.new()
    bm.from_mesh(me)
    bad = sum(1 for e in bm.edges if len(e.link_faces) != 2)
    vol = bm.calc_volume(signed=True)
    bm.free()
    return bad, vol


def bounds(me):
    lo = [min(v.co[i] for v in me.vertices) for i in range(3)]
    hi = [max(v.co[i] for v in me.vertices) for i in range(3)]
    return lo, hi


def boolean(a, b, op, must_close=True, expect=None):
    """
    a becomes (a op b). op: DIFFERENCE or INTERSECT. Tries the exact solver, then the manifold one,
    and believes neither: the result must be closed, must lie inside a's own box, and must have a
    volume the operation can give (a cut cannot take away more than the cutter holds). expect: the
    volume the result must have, where the caller knows it (what is left after a piece is taken out
    is the whole less the piece). The exact solver once returned a door cut with nothing left.
    """
    pad(a)
    pad(b)
    before, vb = closed(a.data)[1], closed(b.data)[1]
    if before <= 0 or vb <= 0:
        raise RuntimeError(f"boolean {op}: {a.name} ({before:.4f}) or {b.name} ({vb:.4f}) is not a solid facing out")
    alo, ahi = bounds(a.data)
    last = []
    for solver in ("EXACT", "MANIFOLD"):
        m = a.modifiers.new("cut", "BOOLEAN")
        m.operation, m.object = op, b
        try:
            m.solver = solver
            m.material_mode = "INDEX"
        except Exception:
            a.modifiers.remove(m)
            continue
        dg = bpy.context.evaluated_depsgraph_get()
        dg.update()
        me = bpy.data.meshes.new_from_object(a.evaluated_get(dg))
        a.modifiers.remove(m)
        bad, vol = closed(me)
        ok = len(me.polygons) > 0 and (bad == 0 or not must_close)
        if ok:
            lo, hi = bounds(me)
            ok = all(lo[i] >= alo[i] - 1e-4 and hi[i] <= ahi[i] + 1e-4 for i in range(3))
        eps = 1e-6 + 1e-4 * before
        if op == "DIFFERENCE":
            ok = ok and before - vb - eps <= vol <= before + eps
        else:
            ok = ok and 0 < vol <= min(before, vb) + eps
        if expect is not None:
            ok = ok and abs(vol - expect) <= 1e-5 + 2e-3 * max(expect, before)
        if ok:
            old = a.data
            a.data = me
            bpy.data.meshes.remove(old)
            return a
        last.append((solver, bad, round(vol, 5), round(before, 5), round(vb, 5), len(me.polygons)))
        bpy.data.meshes.remove(me)
    raise RuntimeError(f"boolean {op} of {a.name} with {b.name} failed: {last}")


def tidy(ob, weld=2e-5, flat=0.5):
    """After booleans: weld doubles, drop splinters, merge the coplanar crumbs a cut leaves (same tag only)."""
    bm = to_bm(ob)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=weld)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges[:], dist=1e-5)
    if flat > 0:
        ang = math.radians(flat)
        es = [e for e in bm.edges if len(e.link_faces) == 2 and e.link_faces[0].material_index == e.link_faces[1].material_index
              and e.link_faces[0].normal.angle(e.link_faces[1].normal, 9.0) < ang
              and (len(e.link_faces[0].verts) != 4 or len(e.link_faces[1].verts) != 4)]
        if es:
            bmesh.ops.dissolve_edges(bm, edges=es, use_verts=False)
        vs = [v for v in bm.verts if len(v.link_edges) == 2]
        vs = [v for v in vs if (v.link_edges[0].other_vert(v).co - v.co).angle(v.co - v.link_edges[1].other_vert(v).co, 9.0) < math.radians(0.3)]
        if vs:
            bmesh.ops.dissolve_verts(bm, verts=vs)
    # outward(), not a bare recalculation: that left cockpit C's whole shell inside out (skin facing
    # in, cabin walls facing out). Cycles draws both sides, so every picture looked right; the game
    # does not, and would have drawn a see-through nose.
    outward(bm)
    if bm.calc_volume(signed=True) <= 0:
        raise RuntimeError(f"{ob.name}: not a solid facing out after the tidy-up")
    bm.to_mesh(ob.data)
    bm.free()
    return ob


def true_normal(v, least=1e-7):
    """A vertex's normal from its faces by AREA, the needle-thin ones left out. None if it has no other face."""
    n = Vector()
    for f in v.link_faces:
        a = f.calc_area()
        if a > least:
            n += f.normal * a
    return n.normalized() if n.length > 1e-12 else None


def wild_normals(bm, over=50.0):
    """
    The vertices whose own normal (what a renderer shades by and what a bake cage is pushed along) is more than `over`
    degrees from the true one. A needle of a triangle with a corner of nearly 180 degrees at a vertex has no direction
    worth the name, and a vertex normal is weighted by corner angle: that one needle outvotes every real face. On the
    Heron and the Pelican 10 and 12 skin vertices stood 90 to 147 degrees off, the bake cage folded through the skin
    there and every frame near them baked ragged (2026-11-27).
    """
    bm.normal_update()
    out = []
    for v in bm.verts:
        t = true_normal(v)
        if t is None or len(v.link_faces) < 2:
            continue
        # only where the faces about the vertex agree with one another (smooth skin): on a crease (a window's rim) a
        # normal between its faces is what it should be
        real = [f for f in v.link_faces if f.calc_area() > 1e-7]
        if all(f.normal.angle(t, 3.2) < math.radians(30) for f in real) and v.normal.angle(t, 3.2) > math.radians(over):
            out.append(v)
    return out


def triangulate(ob):
    """
    The game mesh as triangles. Many-sided faces are cut for the best-shaped triangles ("BEAUTY"): ear clipping fanned
    every face round a window out of one corner, in needles 30 cm long. What needles are left (a vertex lying on
    another triangle's edge) are dissolved, to a tenth of a millimetre; -> how many vertices still have a wild normal.
    """
    bm = to_bm(ob)
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method="FIXED", ngon_method="BEAUTY")
    for _ in range(4):
        bmesh.ops.dissolve_degenerate(bm, edges=bm.edges[:], dist=1e-4)
        # dissolving a sliver can leave a quad behind: cut again, so the game mesh is triangles and nothing else
        more = [f for f in bm.faces if len(f.verts) > 3]
        if more:
            bmesh.ops.triangulate(bm, faces=more, quad_method="FIXED", ngon_method="BEAUTY")
        if not wild_normals(bm):
            break
    # A needle that is left has a vertex lying on its own longest edge (within 0.3 mm), which no dissolve takes: turn that
    # edge between the needle and its neighbour, and both come out as proper triangles.
    for _ in range(6):
        turned = 0
        for f in bm.faces[:]:
            if not f.is_valid or len(f.verts) != 3:
                continue
            e = max(f.edges, key=lambda x: x.calc_length())
            ln = e.calc_length()
            if ln < 1e-9 or 2.0 * f.calc_area() / ln > 3e-4 or len(e.link_faces) != 2:
                continue
            g = e.link_faces[0] if e.link_faces[1] is f else e.link_faces[1]
            if g.calc_area() < 1e-7:
                continue
            # The needle's third vertex lies ON the edge, so the two triangles the turn makes are exactly the
            # neighbour's own surface cut in two: right across a crease or between two materials as well. Both are
            # the neighbour's (its tag, its material, its shading); the needle had no surface to speak of.
            keep = (g.material_index, g.smooth, [(lay, g[lay]) for lay in bm.faces.layers.int.values()])
            try:
                ne = bmesh.utils.edge_rotate(e, True)
            except ValueError:
                ne = None
            if ne is not None:
                turned += 1
                for nf in ne.link_faces:
                    nf.material_index, nf.smooth = keep[0], keep[1]
                    for lay, val in keep[2]:
                        nf[lay] = val
        if not turned:
            break
    # a needle whose long edge is an open edge is a flap with no surface: it goes, and the hole it leaves has no width
    # (or a speck of under a fifth of a square millimetre with a corner no other face shares)
    flaps = [f for f in bm.faces if len(f.verts) == 3 and (
        (lambda e: e.calc_length() > 1e-9 and 2.0 * f.calc_area() / e.calc_length() < 5e-5 and len(e.link_faces) == 1)(max(f.edges, key=lambda x: x.calc_length()))
        or (f.calc_area() < 2e-7 and any(len(v.link_faces) == 1 for v in f.verts)))]
    if flaps:
        bmesh.ops.delete(bm, geom=flaps, context="FACES")
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges[:], dist=1e-5)
    more = [f for f in bm.faces if len(f.verts) > 3]
    if more:
        bmesh.ops.triangulate(bm, faces=more, quad_method="FIXED", ngon_method="BEAUTY")
    wild = len(wild_normals(bm))
    bm.to_mesh(ob.data)
    bm.free()
    return wild


def split_by(ob, pick, name):
    """A new object holding the faces whose tag satisfies pick(tag dict); they are taken out of ob."""
    bm = to_bm(ob)
    take = [f for f in bm.faces if pick(TAGS[f.material_index] if f.material_index < len(TAGS) else {"kind": "?"})]
    other = bm.copy()
    bmesh.ops.delete(bm, geom=take, context="FACES")
    bm.to_mesh(ob.data)
    bm.free()
    keep = [f for f in other.faces if not pick(TAGS[f.material_index] if f.material_index < len(TAGS) else {"kind": "?"})]
    bmesh.ops.delete(other, geom=keep, context="FACES")
    new = to_obj(other, name)
    pad(new)
    return new


def join(obs, name, coll=None):
    bm = bmesh.new()
    for ob in obs:
        tmp = ob.data.copy()
        tmp.transform(ob.matrix_world)
        bm.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)
    out = to_obj(bm, name, coll=coll)
    pad(out)
    return out


# ---------------------------------------------------------------------------------------- surfaces and detail laid on them

class Surface:
    """A solid to lay detail on: rays find where a drawn line lands on it."""

    def __init__(self, ob, kinds=None):
        self.bm = to_bm(ob)
        self.bm.faces.ensure_lookup_table()
        self.bm.normal_update()
        self.tree = BVHTree.FromBMesh(self.bm)
        self.kinds = kinds

    def free(self):
        self.bm.free()

    def cast(self, origin, direction, reach=30.0):
        """The first face of an allowed kind the ray meets: (point, normal, kind) or None."""
        o, d = Vector(origin), Vector(direction).normalized()
        for _ in range(6):
            loc, nor, idx, dist = self.tree.ray_cast(o, d, reach)
            if loc is None:
                return None
            f = self.bm.faces[idx]
            k = kind(f.material_index)
            if self.kinds is None or k in self.kinds:
                n = f.normal.copy()
                return loc, n, k
            return None
        return None

    def radial(self, x, theta, zc=0.0, far=8.0, inward=True):
        """Where the ray at station x and angle theta (0 = up, toward +Y) meets the solid. inward: from outside in."""
        d = Vector((0.0, math.sin(theta), math.cos(theta)))
        c = Vector((x, 0.0, zc))
        return self.cast(c + d * far, -d) if inward else self.cast(c, d)


def runs(hits):
    """A list of hits with gaps (None) -> the unbroken stretches of it, each a list of (point, normal)."""
    out, cur = [], []
    for h in hits:
        if h is None:
            if len(cur) > 1:
                out.append(cur)
            cur = []
        else:
            cur.append((h[0], h[1]))
    if len(cur) > 1:
        out.append(cur)
    return out


def resample(run, step):
    """Points every `step` metres along a run of (point, normal)."""
    out, carry = [run[0]], 0.0
    for (p0, n0), (p1, n1) in zip(run, run[1:]):
        l = (p1 - p0).length
        pos = step - carry
        while pos <= l:
            t = pos / l
            out.append((p0.lerp(p1, t), n0.lerp(n1, t).normalized()))
            pos += step
        carry = (carry + l) % step if l > 0 else carry
    return out


def sweep(bm, run, profile, tagid, shut=False, flip=False):
    """
    A strip along a run of (point, normal): profile is a list of (across, height) in metres, across
    measured along (tangent x normal). Used for frames, seams, ribs and beads. shut joins the end to the start.
    """
    n = len(run)
    if n < 2:
        return
    rows = []
    for i, (p, nr) in enumerate(run):
        a = run[i - 1][0] if (i > 0 or shut) else p
        b = run[(i + 1) % n][0] if (i < n - 1 or shut) else p
        t = (b - a)
        if t.length < 1e-9:
            t = Vector((1, 0, 0))
        t.normalize()
        bn = t.cross(nr)
        if bn.length < 1e-9:
            bn = Vector((0, 1, 0))
        bn.normalize()
        rows.append([bm.verts.new(p + bn * s + nr * h) for s, h in profile])
    m = len(profile)
    # Which way round the faces go is settled by looking: a strip must face the way its surface does.
    # On the cabin's walls the surface faces inward, the same winding faced the wall, and every frame
    # baked black (a ray that meets a face from behind takes its shade from inside the wall).
    a, b, c = rows[0][0].co, rows[1][0].co, rows[0][m - 1].co
    flip = ((b - a).cross(c - a)).dot(run[0][1]) < 0
    for i in range(n if shut else n - 1):
        r0, r1 = rows[i], rows[(i + 1) % n]
        for k in range(m - 1):
            vs = (r0[k], r1[k], r1[k + 1], r0[k + 1])
            f = bm.faces.new(tuple(reversed(vs)) if flip else vs)
            f.material_index = tagid
            f.smooth = True


def dome(bm, p, n, radius, height, off, tagid, sides=8):
    """A fastener head: a low cone standing `off` above the surface (bake source only)."""
    t = n.orthogonal().normalized()
    b = n.cross(t)
    ring = [bm.verts.new(p + n * off + (t * math.cos(2 * math.pi * k / sides) + b * math.sin(2 * math.pi * k / sides)) * radius) for k in range(sides)]
    inner = [bm.verts.new(p + n * (off + height) + (t * math.cos(2 * math.pi * k / sides) + b * math.sin(2 * math.pi * k / sides)) * radius * 0.55) for k in range(sides)]
    for k in range(sides):
        j = (k + 1) % sides
        bm.faces.new((ring[k], ring[j], inner[j], inner[k])).material_index = tagid
    top = bm.faces.new(inner)
    top.material_index = tagid
    top.normal_update()
    if top.normal.dot(n) < 0:                             # as above: a head must face the way its surface does
        bmesh.ops.reverse_faces(bm, faces=[top] + [f for v in ring for f in v.link_faces if f is not top])


def box(bm, size, matrix, tagid, bevel=0.0, segments=2):
    """
    A box of the given size, centred, then placed by the matrix. bevel rounds every edge.
    Built on its own and copied in: bevelling in place handed back only the new corner faces, and the
    six big faces kept tag 0, which made most of the bake source's interior bare metal.
    """
    tb = bmesh.new()
    bmesh.ops.create_cube(tb, size=1.0, matrix=Matrix.Diagonal((size[0], size[1], size[2], 1.0)))
    if bevel > 0:
        bmesh.ops.bevel(tb, geom=tb.edges[:], offset=bevel, segments=segments, affect="EDGES", profile=0.5, clamp_overlap=True)
    tb.verts.index_update()
    vs = [bm.verts.new(matrix @ v.co) for v in tb.verts]
    faces = []
    for f in tb.faces:
        try:
            nf = bm.faces.new([vs[v.index] for v in f.verts])
        except ValueError:
            continue
        nf.material_index = tagid
        faces.append(nf)
    tb.free()
    return vs, faces


def cylinder(bm, r0, r1, depth, matrix, tagid, sides=16, caps=True):
    """A cone or cylinder along its own Z, centred, placed by the matrix."""
    r = bmesh.ops.create_cone(bm, cap_ends=caps, cap_tris=False, segments=sides, radius1=r0, radius2=r1, depth=depth, matrix=matrix)
    faces = list({f for v in r["verts"] for f in v.link_faces})
    for f in faces:
        f.material_index = tagid
        f.smooth = len(f.verts) == 4
    return r["verts"], faces


def place(loc, rot=(0, 0, 0)):
    """A matrix from a position and XYZ Euler angles in degrees."""
    from mathutils import Euler
    return Matrix.Translation(loc) @ Euler([math.radians(a) for a in rot], "XYZ").to_matrix().to_4x4()


def mirror_y(bm, verts):
    """A mirrored copy (through the y = 0 plane) of the faces on these vertices. Returns the new vertices."""
    faces = list({f for v in verts for f in v.link_faces})
    r = bmesh.ops.duplicate(bm, geom=list(verts) + faces)
    new = [g for g in r["geom"] if isinstance(g, bmesh.types.BMVert)]
    nf = [g for g in r["geom"] if isinstance(g, bmesh.types.BMFace)]
    bmesh.ops.scale(bm, vec=(1, -1, 1), verts=new)
    bmesh.ops.reverse_faces(bm, faces=nf)
    return new
