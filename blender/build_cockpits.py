"""
Builds the cockpits (docs/parts/22_cockpits.md) into blender/Cockpits_design.blend, or, with the
environment variable PROCAERO_SET naming a module (docs/parts/23_modules.md, cockpit_set.py), that
module into a file of its own.

What a spec may ask for beyond what the six cockpits use, added for the modules:

    "both_ends": True    the body has a joining face at its front too (a cylinder section, not a nose)
    "trim": [{"co", "no", "name"}]   the body cut off at a plane and closed flat: a half module is a
                         cylinder with everything on the side `no` points to carved away
    "solid": f(spec, lod, G, skin_tag) -> bmesh   a body that is not a loft at all (a frame)
    "cabin": None        no cabin: the part is solid (a fuel half, a frame)
    no "kit"             no interior
    "round": (a0, a1)    the stretch round the body, in degrees from the top toward the left, that
                         the rings are laid over (a half has skin only on its own side)
    "connectors": [...]  the joining points, if not the one at the back face
    "ceiling": z         a lower half's cabin (a gear bay) stops under its deck at this height
    "bay": True          that cabin is a bay, not a cabin: no interior detail laid in it, no cabin in the part's json
    "openings": [{"name", "frame", "pts", "d0", "d1"}]   holes through the wall that no piece is cut from
    "extras": f(spec, lod, skin_tag) -> [{...}]   pieces the part brings itself (module_gear.py: leaves, fittings,
                         mounts, the gear). {"name", "bm"}: tagged as the builder's own, unwrapped and baked;
                         with "hinge" and "open_deg" it is a mover of its own. {"name", "mesh", "external"}:
                         game only, keeps its own texture coordinates, names a material the mod has already.
    "export_extra": f(spec, stage, json name) -> dict   more for the part's json (a gear half's gear and its poses)
    "collider_points": [...]   points the collider's hull must take in (a gear half's wheels)
    "straps", "fittings" relief that is not a seam (a tank half's holding straps, filler, vent, drain)
    "inside_px": n       the density asked of the inside sheet, if less than a cabin's
    "mass_add", "tank"   weight that is not structure or crew; the tank the game is given
    "wants_pilot", "wants_mover"   what the checks should expect of a part that is not a cockpit
    a seat's "lying": True   a couch: the kitten on its back, head aft

    blender -b --python blender/build_cockpits.py -- [A B C D E] [--game-only]

or, in an open Blender over the MCP (the file is emptied, not reset, so the MCP add-on stays on):

    exec(compile(open(p).read(), p, "exec"), {"__name__": "__main__", "ARGS": ["A"]})

Each cockpit is built twice by the same code: a bake source ("bake": dense, every seam, fastener and
frame as geometry) and the game mesh ("game"). The file holds, per cockpit:

    Cockpit <X> game     the pieces the game draws: Shell, Shell_in, Canopy or Hatch (+ _in), Glass,
                         MoverGlass, Interior. "_in" pieces go on the inside texture sheet.
    Cockpit <X> bake     the bake sources, one per game piece, plus the detail laid on them
    Cockpit <X> data     the collider hull and empties: seats (at the kitten's eye point, +X the way
                         it faces), the mover's hinge, lights, the connector

Frame: +X forward, +Z up, +Y left, metres; the joining face is the circle at x = 0.
"""
import math
import os
import random
import sys
import time

import bmesh
import numpy as np
import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

HERE = os.path.dirname(os.path.abspath(sys._getframe().f_code.co_filename)) if "__file__" not in globals() else os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import importlib

import cockpit_geo as G                                   # noqa: E402
import cockpit_kit as K                                   # noqa: E402
import cockpit_specs as S                                 # noqa: E402
import window_wrap as WW                                  # noqa: E402  (it reloads cockpit_geo: before any tag is made)

importlib.reload(WW)
W = WW.W
importlib.reload(G)
importlib.reload(K)
importlib.reload(S)

import cockpit_set as CS                                  # noqa: E402

OUT = os.path.join(HERE, f"{CS.STEM}_design.blend")
SPACING = 5.0                    # metres between cockpits in the review scene (along Y)
GLASS_IN = 0.008                 # the outer pane sits this far under the skin
PANE_GAP = 0.016                 # and the inner pane this far under the outer one
MOVER_CLEAR = 0.0                # how far short of a canopy's, hatch's or panel's edge a laid seam stops: not at all. It ran 30 mm
#                                  short, and its end was wherever the last 2 cm sample fell, so a seam stopped up to 5 cm from the
#                                  panel it was making way for. The owner, 2026-11-27: "some of the seems appear to end abruptly
#                                  instead of cleanly meeting the panels that they're not suppsoed to cross over." A seam now ends
#                                  ON the outline it stops at (lay_outside.lay finds the exact place), in that outline's own seam.
WINDOW_GAP = 0.03                # the least skin left between two windows, each side of the line between them

OUTSIDE = {"skin", "facet", "edge", "rear", "cap", "glass"}
INSIDE = {"liner", "facet_in", "floor", "bulkhead", "kit"}


def log(*a):
    print("[cockpits]", *a, flush=True)


# ---------------------------------------------------------------------------------------- materials

def material(name, colour, rough, metal=0.0, vary=0.06, emit=0.0, scale=6.0, alpha=1.0):
    """
    One surface of the bake source. The colour and roughness wander a little with a noise, so a baked
    panel is not one flat value. The nodes named ALBEDO and ROUGH are what the bake script reads.
    """
    m = bpy.data.materials.get(name)
    if m:
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    co = nt.nodes.new("ShaderNodeTexCoord")
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = scale
    noise.inputs["Detail"].default_value = 6.0
    noise.inputs["Roughness"].default_value = 0.62
    nt.links.new(co.outputs["Object"], noise.inputs["Vector"])
    ramp = nt.nodes.new("ShaderNodeMapRange")
    ramp.inputs["From Min"].default_value = 0.3
    ramp.inputs["From Max"].default_value = 0.7
    ramp.inputs["To Min"].default_value = 1.0 - vary
    ramp.inputs["To Max"].default_value = 1.0 + vary
    nt.links.new(noise.outputs["Fac"], ramp.inputs["Value"])
    alb = nt.nodes.new("ShaderNodeVectorMath")
    alb.name = "ALBEDO"
    alb.operation = "SCALE"
    alb.inputs[0].default_value = colour[:3]
    nt.links.new(ramp.outputs["Result"], alb.inputs["Scale"])
    rg = nt.nodes.new("ShaderNodeMath")
    rg.name = "ROUGH"
    rg.operation = "MULTIPLY"
    rg.use_clamp = True
    rg.inputs[0].default_value = rough
    inv = nt.nodes.new("ShaderNodeMapRange")
    inv.inputs["From Min"].default_value = 0.3
    inv.inputs["From Max"].default_value = 0.7
    inv.inputs["To Min"].default_value = 1.0 + 1.6 * vary
    inv.inputs["To Max"].default_value = 1.0 - 1.6 * vary
    nt.links.new(noise.outputs["Fac"], inv.inputs["Value"])
    nt.links.new(inv.outputs["Result"], rg.inputs[1])
    nt.links.new(alb.outputs["Vector"], bsdf.inputs["Base Color"])
    nt.links.new(rg.outputs["Value"], bsdf.inputs["Roughness"])
    bsdf.inputs["Metallic"].default_value = metal
    if emit > 0:
        bsdf.inputs["Emission Color"].default_value = (*colour[:3], 1.0)
        bsdf.inputs["Emission Strength"].default_value = emit
    if alpha < 1.0:
        bsdf.inputs["Alpha"].default_value = alpha
        bsdf.inputs["Transmission Weight"].default_value = 0.0
        try:
            m.surface_render_method = "BLENDED"
        except Exception:
            pass
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    m["metal"] = metal
    m["emit"] = emit
    m["base"] = list(colour[:3])
    m["rough"] = rough
    m.diffuse_color = (*colour[:3], alpha)
    m.roughness = rough
    m.metallic = metal
    return m


def palette(spec):
    """Every material a cockpit uses, by short name. A cockpit's own colours override the shared ones."""
    p = dict(S.PALETTE)
    p.update(spec.get("palette", {}))
    out = {}
    for key, v in p.items():
        colour, rough = v[0], v[1]
        metal = v[2] if len(v) > 2 else 0.0
        extra = v[3] if len(v) > 3 else {}
        out[key] = material(f"Ck{spec['name']} {key}", colour, rough, metal, **extra)
    return out


# ---------------------------------------------------------------------------------------- the shell

def stations(spec, lod):
    """Where the loft's sections stand: closer together toward the nose, where the body turns fastest."""
    m = spec["m_bake"] if lod == "bake" else spec["m_game"]
    L = spec["L"]
    k = spec.get("nose_cluster", 1.6)
    xs = {round(L * (1.0 - (1.0 - i / m) ** k), 5) for i in range(m + 1)} | {0.0, L}
    # "stations": sections BOTH meshes must have, where the shape turns faster than the even spacing can follow (the two
    # ends of the Harrier's canopy fairing). An even station closer than a third of a game step to one of them gives way.
    for b in spec.get("stations", []):
        near = min(xs, key=lambda x: abs(x - b))
        if 0.0 < near < L and abs(near - b) < L / spec["m_game"] / 3.0:
            xs.discard(near)
        xs.add(round(b, 5))
    if lod == "bake":
        # a paint line across the body has to be an edge of the bake source, or it comes out as a sawtooth
        # Only the loft's OWN stations may give way to a paint line, never another paint line: with the modules'
        # stripe at a third of its first width (33 mm, the bake mesh's sections 123 mm apart) a stripe's second edge
        # threw its first edge out as "the nearest station", and the stripe was baked onto nothing (2026-11-27:
        # 0.00 % of M, N, O, P, Q, R, S and T's sheets were stripe, and every check passed).
        lines = {round(b, 5) for b in spec.get("bands", [])}
        for b in sorted(lines):
            own = [x for x in xs if x not in lines]
            near = min(own, key=lambda x: abs(x - b))
            if 0.0 < near < L and abs(near - b) < 0.6 * L / m:
                xs.discard(near)
            xs.add(b)
        if not lines <= xs:
            raise RuntimeError(f"{spec.get('name', '?')}: paint lines {sorted(lines - xs)} are not sections of the bake mesh")
    return sorted(xs)


def skin_tag(spec, inside=False):
    breaks = spec.get("skin_breaks", [])

    def f(x, th):
        q = int(th / (math.pi / 2)) % 4
        s = sum(1 for b in breaks if x > b)
        if inside:
            return G.tag("liner", q=q, s=s)
        deg = math.degrees(th if th <= math.pi else 2.0 * math.pi - th)
        return G.tag("skin", q=q, s=s, mat=spec["scheme"](x, deg))
    return f


def facet_frame(face):
    """A drawing board lying in a flat face, its axis along the face's normal, its ex as near +X (or +Y) as it can be."""
    n = face.normal.copy()
    ref = Vector((1, 0, 0)) if abs(n.x) < 0.9 else Vector((0, 1, 0))
    ey = n.cross(ref).normalized()
    ex = ey.cross(n).normalized()
    return G.Frame(face.calc_center_median(), ex, ey)


def build_shell(spec, lod):
    """
    The cockpit's structure at one level of detail. Returns a dict of objects:
    shell (fixed), mover (canopy or hatch, or None), glass, mover_glass, outer (the uncut outside, kept for detail and the collider).
    """
    n = spec["n_bake"] if lod == "bake" else spec["n_game"]
    # Corner steps. The game mesh had 3 to the bake source's 8: across a corner of 0.10 m that is 3.4 mm between the
    # hole the game mesh has and the hole the frame was modelled round, and the frame's texels took the glass's colour
    # there. 5 leaves 1.2 mm. (A pattern's panes: see pattern(), which was far worse.)
    seg = 8 if lod == "bake" else 5
    wall = spec["wall"]
    xs = stations(spec, lod)
    shape = spec["shape"]
    nm = f"{spec['name']} {lod}"
    planes = resolve_planes(spec)

    if "solid" in spec:                                     # a body that is not a loft: its own solid, tagged as a loft's faces are
        bm = spec["solid"](spec, lod, G, skin_tag(spec))
    else:
        bm = G.loft(shape, xs, n, face_tag=skin_tag(spec), rear_tag=G.tag("rear"),
                    front_tag=G.tag("rear", end="front") if spec.get("both_ends") else G.tag("skin", q=0, s=99))
    for tr in spec.get("trim", []):                         # a half module: the body cut off at a plane, the cut closed flat
        G.cut_plane(bm, tr["co"], tr["no"], G.tag("rear", end=tr["name"]))
    for pl in planes:
        G.cut_plane(bm, pl["co"], pl["no"], G.tag("facet", name=pl["name"]))
    outer = G.to_obj(bm, nm + " outer", free=False)

    # the windows that are a flat facet moved in from its own edges
    cutters = {"fixed": [], "mover": []}
    bm.faces.ensure_lookup_table()
    for pl in planes:
        if not pl.get("glass"):
            continue
        faces = [f for f in bm.faces if G.TAGS[f.material_index] == {"kind": "facet", "name": pl["name"]}]
        if not faces:
            log("  no facet left for", pl["name"])
            continue
        f = max(faces, key=lambda q: q.calc_area())
        fr = facet_frame(f)
        flat = [fr.flat(v.co) for v in f.verts]
        for k, sub in enumerate(pl.get("panes", [None])):
            poly = G.inset_convex(flat, pl.get("inset", 0.07))
            if sub:                                         # a pane is the facet between two lines across it
                poly = clip_pane(poly, sub, pl.get("mullion", 0.05))
            poly = G.simplify(poly, 0.004)
            if len(poly) < 3 or abs(G.area2(poly)) < 0.01:
                continue
            poly = G.rounded(poly, pl.get("r", 0.05), seg)
            name = f"{pl['name']}{k}"
            cutters["mover" if pl.get("moving") else "fixed"].append(G.prism(poly, fr, -(2.2 * wall + 0.02), 0.06, name))
    bm.free()

    # the windows drawn in a view
    for w in spec.get("windows", []):
        for fr, pts, d0, d1, suffix in views(w, seg):
            pts = G.rounded(pts, w.get("r", 0.05), seg)
            name = w["name"] + suffix
            cutters["mover" if w.get("moving") else "fixed"].append(G.prism(pts, fr, d0, d1, name, cap_tag=G.tag("cap", cutter=name)))

    # the cabin: a smaller solid, cut out of the big one (a part with no cabin stays solid)
    shell = G.copy_obj(outer, nm + " shell")
    if spec.get("cabin"):
        x0, x1 = spec["cabin"]
        cx = [x for x in xs if x0 < x < x1]
        cx = [x0] + cx + [x1]
        inner = G.loft(shape, cx, n, inset=wall, face_tag=skin_tag(spec, True),
                       rear_tag=G.tag("bulkhead", end="rear"), front_tag=G.tag("bulkhead", end="front"))
        for pl in planes:
            no = Vector(pl["no"]).normalized()
            G.cut_plane(inner, Vector(pl["co"]) - no * wall, no, G.tag("facet_in", name=pl["name"]))
        G.cut_plane(inner, (0, 0, spec["floor"]), (0, 0, -1), G.tag("floor"))
        if spec.get("ceiling") is not None:                 # a lower half's cabin stops under its deck
            G.cut_plane(inner, (0, 0, spec["ceiling"]), (0, 0, 1), G.tag("liner", q=0, s=98))
        inner_ob = G.to_obj(inner, nm + " inner")
        G.boolean(shell, inner_ob, "DIFFERENCE")
        G.drop(inner_ob)

    # One cutter at a time. Joined into one object, cutters that overlap made a shell the next
    # boolean could not read: a door cut that left nothing, with no error.
    glass = {}
    t_out, t_in = G.tag("glass", side="out"), G.tag("glass", side="in")
    for which in ("fixed", "mover"):
        panes = bmesh.new()
        for c in cutters[which]:
            cut = G.to_obj(c, nm + " cutter")
            G.boolean(shell, cut, "DIFFERENCE")
            # the pane: the piece of the outside surface the cutter takes, set a little under the skin
            g = G.copy_obj(outer, nm + " pane")
            G.boolean(g, cut, "INTERSECT")
            gb = G.to_bm(g)
            bmesh.ops.delete(gb, geom=[f for f in gb.faces if G.kind(f.material_index) not in ("skin", "facet")], context="FACES")
            bmesh.ops.remove_doubles(gb, verts=gb.verts[:], dist=2e-5)
            gb.normal_update()
            for v in gb.verts:
                v.co -= v.normal * GLASS_IN
            for f in gb.faces:
                f.material_index = t_out
            r = bmesh.ops.duplicate(gb, geom=gb.verts[:] + gb.edges[:] + gb.faces[:])
            nv = [e for e in r["geom"] if isinstance(e, bmesh.types.BMVert)]
            nf = [e for e in r["geom"] if isinstance(e, bmesh.types.BMFace)]
            for v in nv:
                v.co -= v.normal * PANE_GAP
            bmesh.ops.reverse_faces(gb, faces=nf)
            for f in nf:
                f.material_index = t_in
            gb.to_mesh(g.data)
            gb.free()
            panes.from_mesh(g.data)
            G.drop(cut, g)
        if len(panes.faces):
            glass[which] = G.to_obj(panes, nm + " glass " + which)
            G.pad(glass[which])
        else:
            panes.free()
            glass[which] = None

    mover = None
    mv = spec.get("mover")
    if mv:
        fr, pts, d0, d1, _ = views(mv)[0]
        pts = G.rounded(pts, mv.get("r", 0.0), seg)
        cut = G.to_obj(G.prism(pts, fr, d0, d1, "mover", chunk=0.45), nm + " mover cutter")
        mover = G.copy_obj(shell, nm + " mover")
        whole = G.closed(shell.data)[1]
        G.boolean(mover, cut, "INTERSECT")
        G.boolean(shell, cut, "DIFFERENCE", expect=whole - G.closed(mover.data)[1])
        G.drop(cut)
        G.tidy(mover)
    for op in spec.get("openings", []):                     # an opening no piece is cut from (a gear bay's: its leaves are made on their own)
        cut = G.to_obj(G.prism(op["pts"], op["frame"], op["d0"], op["d1"], op["name"], chunk=0.45), nm + " opening cutter")
        G.boolean(shell, cut, "DIFFERENCE")
        G.drop(cut)
    G.tidy(shell)
    return {"shell": shell, "mover": mover, "glass": glass["fixed"], "mover_glass": glass["mover"], "outer": outer}


def patch_frame(spec, x, th):
    """
    A drawing board lying on the body at station x and angle th (degrees round from the top): its
    axis is the body's outward normal there, b runs aft along the surface and a runs round the body
    (to the left at the top). Windows drawn on it are cut straight through the wall, so the glass
    follows the body's curve.
    """
    n = 1440
    j = int(round((th % 360.0) / 360.0 * n)) % n

    def pt(xx, jj):
        y, z = G.section(spec["shape"], xx, n)[jj % n]
        return Vector((xx, y, z))
    p = pt(x, j)
    tx = pt(x + 0.01, j) - pt(x - 0.01, j)
    tt = pt(x, j + 2) - pt(x, j - 2)
    nrm = tt.cross(tx).normalized()
    s = spec["shape"](x)
    if nrm.dot(p - Vector((x, 0.0, 0.5 * (s["zt"] + s["zb"])))) < 0:
        nrm = -nrm
    ey = (-tx - nrm * (-tx).dot(nrm)).normalized()
    return G.Frame(p, ey.cross(nrm), ey)


def patches(w):
    spec = w["_spec"]
    x, th = w["at"]
    deep = w.get("deep", spec["wall"] + 0.24)
    out = []
    for sgn in ((1, -1) if w.get("mirror") else (1,)):
        fr = patch_frame(spec, x, th)
        if sgn < 0:                     # the right-hand twin: the board mirrored through the centre plane, its a axis turned round
            m = lambda v: Vector((v.x, -v.y, v.z))
            fr = G.Frame(m(fr.o), -m(fr.ex), m(fr.ey))
        polys = list(w["polys"])
        if w.get("mirror_a"):
            polys += [[(-a, b) for a, b in q] for q in w["polys"]]
        for k, q in enumerate(polys):
            if sgn < 0:
                q = [(-a, b) for a, b in q]
            out.append((fr, G.ccw(q), -deep, 0.25, f"{'L' if sgn > 0 else 'R'}{k}" if (w.get("mirror") or len(polys) > 1) else ""))
    return out


def surface_point(spec, x, th):
    """The point of the body's outside at station x and angle th (degrees round from the top, left positive)."""
    n = 1440
    j = int(round((th % 360.0) / 360.0 * n)) % n
    y, z = G.section(spec["shape"], x, n)[j]
    return Vector((x, y, z))


def inset_edges(poly, ds):
    """A convex counter-clockwise polygon with its edge i (poly[i] to poly[i + 1]) moved in by ds[i]. [] if nothing is left."""
    out = list(poly)
    n = len(poly)
    for i in range(n):
        if ds[i] <= 0.0:
            continue
        a, b = Vector(poly[i]), Vector(poly[(i + 1) % n])
        e = (b - a).normalized()
        nrm = Vector((-e.y, e.x))
        a2 = a + nrm * ds[i]
        new = []
        for k in range(len(out)):
            p, q = Vector(out[k]), Vector(out[(k + 1) % len(out)])
            sp, sq = (p - a2).dot(nrm), (q - a2).dot(nrm)
            if sp >= 0:
                new.append(tuple(p))
            if (sp >= 0) != (sq >= 0):
                t = sp / (sp - sq)
                new.append(tuple(p + (q - p) * t))
        out = new
        if len(out) < 3:
            return []
    return out


def band(w):
    """
    A row of panes with a post between each pair: a windscreen. (Windows drawn one by one on their own
    boards ran into each other where the boards met, and three windscreens came out as one ragged
    hole. Here two neighbours are drawn from the same two points, so they cannot.)

    w["posts"] lists the posts of the left half from the centre line outward, each as two points on
    the body, ((x, th) at the sill, (x, th) at the head): th in degrees round from the top. A first
    post with th 0 at both ends is a post on the centre line; otherwise a centre pane spans from the
    first post to its mirror image. The right half is the mirror of the left.

    A pane is the four-sided piece between two posts next to each other, so its sides lean with the
    posts and it is a trapezoid, not a rectangle. Its board passes through its four corners, and on
    that board each side that has a neighbour is moved in by half of w["strut"]: the post left
    standing between two panes is that wide at the corners (a little more at mid height, where the
    body bulges out of the board; a little less on the inside, as the panes are cut along their own
    boards' normals and those lean apart).
    """
    spec = w["_spec"]
    half = 0.5 * w.get("strut", 0.08)
    deep = w.get("deep", spec["wall"] + 0.24)
    left = [tuple(tuple(q) for q in post) for post in w["posts"]]
    centre_post = abs(left[0][0][1]) < 1e-6 and abs(left[0][1][1]) < 1e-6
    mirrored = [((s[0], -s[1]), (h[0], -h[1])) for s, h in reversed(left[1:] if centre_post else left)]
    posts = mirrored + left
    out = []
    for k in range(len(posts) - 1):
        (s0, h0), (s1, h1) = posts[k], posts[k + 1]
        P = [surface_point(spec, *q) for q in (s0, s1, h1, h0)]
        o = (P[0] + P[1] + P[2] + P[3]) / 4.0
        n = (P[2] - P[0]).cross(P[3] - P[1]).normalized()
        sh = spec["shape"](o.x)
        if n.dot(o - Vector((o.x, 0.0, 0.5 * (sh["zt"] + sh["zb"])))) < 0:
            n = -n
        aft = Vector((-1.0, 0.0, 0.0))
        ey = aft - n * aft.dot(n)
        if ey.length < 0.05:                                # a pane square on to the nose: up is the board's b axis instead
            ey = Vector((0.0, 0.0, 1.0)) - n * n.z
        ey.normalize()
        fr = G.Frame(o, ey.cross(n), ey)
        flat = [fr.flat(p) for p in P]
        if G.area2(flat) < 0:
            flat.reverse()          # sill, post k + 1, head, post k becomes head, post k + 1, sill, post k: the posts keep their places
        ins = [0.0, half if k + 1 < len(posts) - 1 else 0.0, 0.0, half if k > 0 else 0.0]
        poly = inset_edges(flat, ins)
        if len(poly) < 3 or G.area2(poly) < 0.01:
            raise RuntimeError(f"{w['name']}: pane {k} leaves no glass between its posts")
        out.append((fr, G.ccw(poly), -deep, 0.25, str(k)))
    return out


GAME_OUTLINE_TOL = 0.0012       # metres on a pane's board: how far the game mesh's pane outline may stand off the bake source's


def thin_loop(pts, tol):
    """A shut outline with every point left out that is within tol of the chord between the points kept (Douglas and Peucker's)."""
    given, pts = pts, [Vector(q) for q in pts]
    n = len(pts)
    if n < 5:
        return list(given)
    a = 0
    b = max(range(n), key=lambda i: (pts[i] - pts[a]).length)

    def keep(i, j, out):
        """The points to keep strictly between i and j (j may run past the end: indexes are taken modulo n)."""
        if j - i < 2:
            return
        p, q = pts[i % n], pts[j % n]
        d = q - p
        ln = d.length
        far, at = 0.0, None
        for k in range(i + 1, j):
            r = pts[k % n] - p
            off = abs(d.x * r.y - d.y * r.x) / ln if ln > 1e-9 else r.length
            if off > far:
                far, at = off, k
        if at is not None and far > tol:
            keep(i, at, out)
            out.append(at % n)
            keep(at, j, out)

    idx = [a]
    keep(a, b, idx)
    idx.append(b)
    keep(b, a + n, idx)
    return [given[i] for i in idx]


def pattern(w, seg=8):
    """
    A windscreen drawn as a flat pattern (window_patterns.py: panes of different shapes that share
    their edges, after a real aircraft) and wrapped onto the nose like a visor (window_wrap.Wrap:
    level rows, upright posts, lengths true along one row and one column). The owner turned the
    band() windscreens down as "a series of rectangles extended radially" and picked these from
    trials on the plain body (docs/parts/22_cockpits.md).

    w: "pattern" (a key in window_patterns.PATTERNS) and the wrap's settings as window_wrap.TRIALS
    gives them: "scale", "centre", "tilt", "anchor", "phi_ref", "w_ref".

    One prism a pane. A pane's outline is curved in space, so it gets a board of its own: through the
    middle of its outline, facing the way the skin faces on average over the pane. The outline is
    laid flat on that board along the board's axis and the prism cuts along the same axis, so on the
    outside of the skin the hole is exactly the wrapped outline and the post between two panes is
    the pattern's own, whatever the two boards do. (On the inside of the wall it is a little off,
    as neighbours cut along axes that lean apart.) The outline comes already rounded: give the
    window "r": 0.

    seg: corner steps. 6 and over is the bake source's and the detail's outline, with a point every
    4 cm along each edge so an edge follows the body; under that is the game mesh's: THE SAME outline on
    the same board, with every point left out that lies within GAME_OUTLINE_TOL of the line between the
    points kept. (It used to be drawn again with a point every 22 cm and three steps a corner, on a
    board fitted to those few points. On a nose that curves, a 22 cm chord stands 7 to 15 mm off the
    edge it replaces, and the posts are 40 mm: the game mesh's posts were not where the frames had been
    modelled, so the bake put glass on the posts and frame on the glass. The owner, 2026-11-27, of the
    Heron: "2 pairs of windows merging in spots into one window".)
    """
    cache = w.setdefault("_panes", {})
    if seg in cache:
        return cache[seg]
    spec = w["_spec"]
    if "_bare" not in spec:                                 # the body before anything is cut, for the wrap's rays
        spec["_bare"] = WW.fuselage(spec)
        spec["_bare_bvh"] = BVHTree.FromBMesh(spec["_bare"])
    s = w["scale"]
    if "_wrap" not in w:
        w["_wrap"] = WW.Wrap(spec, spec["_bare_bvh"], w["centre"], w.get("tilt", 0.0), (w["anchor"][0], w["anchor"][1] * s),
                             w["phi_ref"], w["w_ref"] * s)
    wrap = w["_wrap"]
    pat = W.find(w["pattern"])      # the twelve patterns and the landing-window variants of them
    step = 0.04
    aft = Vector((-1.0, 0.0, 0.0))
    out = []
    for k, (shape, cell) in enumerate(W.pane_cells(pat, seg=8)):
        outline = [(u * s, v * s) for u, v in shape]
        at = wrap.mapper(cell, outline)
        edge = []
        for i in range(len(outline)):
            a, b = Vector(outline[i]), Vector(outline[(i + 1) % len(outline)])
            n = max(1, int(math.ceil((b - a).length / step)))
            edge += [a.lerp(b, j / n) for j in range(n)]
        mid = sum(edge, Vector((0.0, 0.0))) / len(edge)
        within = [mid] + [mid.lerp(p, t) for p in edge[::max(1, len(edge) // 16)] for t in (0.45, 0.8)]
        hits = [at(p.x, p.y) for p in edge + within]
        if any(h is None for h in hits):
            raise RuntimeError(f"cockpit {spec['name']} {w['name']}: pane {k} of {w['pattern']} runs off the body")
        P = [h[0] for h in hits[:len(edge)]]
        o = sum(P, Vector()) / len(P)
        nrm = sum((h[1] for h in hits), Vector()).normalized()
        ey = aft - nrm * aft.dot(nrm)
        if ey.length < 0.05:                                # a pane square on to the nose: up is the board's b axis instead
            ey = Vector((0.0, 0.0, 1.0)) - nrm * nrm.z
        ey.normalize()
        fr = G.Frame(o, ey.cross(nrm), ey)
        flat = [fr.flat(p) for p in P]
        if seg < 6:
            flat = thin_loop(flat, GAME_OUTLINE_TOL)
        if abs(G.area2(flat)) < 0.004:
            raise RuntimeError(f"cockpit {spec['name']} {w['name']}: pane {k} of {w['pattern']} has no area on its board")
        # how far the skin inside the pane stands off the board: the prism must reach past it both ways
        off = [(h[0] - o).dot(fr.ez) for h in hits]
        d0, d1 = min(off) - (1.5 * spec["wall"] + 0.08), max(0.25, max(off) + 0.12)
        if d0 < -0.95:
            raise RuntimeError(f"cockpit {spec['name']} {w['name']}: pane {k} of {w['pattern']} is wrapped too far round for one board ({d0:.2f} m deep)")
        out.append((fr, G.ccw(flat), d0, d1, str(k)))
    cache[seg] = out
    return out


def visor(w, seg=8):
    """
    A pane drawn round an upright axis (owner_reshape.albatross_windows, 2026-11-28): "pts" in (R * bearing, height),
    the bearing measured from straight ahead toward the left, about the axis x = w["visor"]["axis_x"] on the centre
    line. Its sills and heads are level planes and its posts upright planes through the axis. A point of the outline
    is where the level ray from the axis at that bearing and height leaves the skin; then, as a pattern's pane, the
    outline is laid on a board of its own through its middle, facing the way the skin does there.
    """
    cache = w.setdefault("_panes", {})
    if seg in cache:
        return cache[seg]
    spec = w["_spec"]
    if "_bare" not in spec:
        spec["_bare"] = WW.fuselage(spec)
        spec["_bare_bvh"] = BVHTree.FromBMesh(spec["_bare"])
    bvh = spec["_bare_bvh"]
    ax, R = w["visor"]["axis_x"], w["visor"]["R"]
    outline = G.rounded(G.ccw(w["pts"]), w.get("r", 0.05), 8)
    edge = []
    for i in range(len(outline)):
        a, b = Vector(outline[i]), Vector(outline[(i + 1) % len(outline)])
        n = max(1, int(math.ceil((b - a).length / 0.04)))
        edge += [a.lerp(b, j / n) for j in range(n)]
    mid = sum(edge, Vector((0.0, 0.0))) / len(edge)
    within = [mid] + [mid.lerp(p, t) for p in edge[::max(1, len(edge) // 16)] for t in (0.45, 0.8)]

    def at(u, z):
        ph = u / R
        h = bvh.ray_cast(Vector((ax, 0.0, z)), Vector((math.cos(ph), math.sin(ph), 0.0)), 20.0)
        return None if h[0] is None else (h[0], h[1])
    hits = [at(p.x, p.y) for p in edge + within]
    if any(h is None for h in hits):
        raise RuntimeError(f"cockpit {spec['name']} {w['name']}: the pane runs off the body")
    P = [h[0] for h in hits[:len(edge)]]
    o = sum(P, Vector()) / len(P)
    nrm = sum((h[1] for h in hits), Vector()).normalized()
    up = Vector((0.0, 0.0, 1.0))
    ey = up - nrm * up.dot(nrm)
    ey.normalize()
    fr = G.Frame(o, ey.cross(nrm), ey)
    flat = [fr.flat(p) for p in P]
    if seg < 6:
        flat = thin_loop(flat, GAME_OUTLINE_TOL)
    off = [(h[0] - o).dot(fr.ez) for h in hits]
    d0, d1 = min(off) - (1.5 * spec["wall"] + 0.08), max(0.25, max(off) + 0.12)
    out = [(fr, G.ccw(flat), d0, d1, "")]
    cache[seg] = out
    return out


def views(w, seg=8):
    """
    A window or mover drawn in a view -> the prisms it stands for: (frame, outline, depth from, depth to, suffix).
    view: "both" (side view, cut through both sides), "left" (side view, the left side and its mirror
    on the right), "left1" / "right1" (one side only), "top" (drawn in x, y, cut downward from above).
    """
    if "pattern" in w:
        return pattern(w, seg)
    if "visor" in w:
        return visor(w, seg)
    if "posts" in w:
        return band(w)
    if "at" in w:
        return patches(w)
    v = w.get("view", "left")
    near = w.get("from", 0.05)
    if v == "both":
        return [(G.SIDE_L, G.ccw(G.side(w["pts"], True)), -4.0, 4.0, "")]
    if v == "top":
        return [(G.TOP, G.ccw(w["pts"]), near, 4.0, "")]
    out = []
    if v in ("left", "left1"):
        out.append((G.SIDE_L, G.ccw(G.side(w["pts"], True)), near, 4.0, "L" if v == "left" else ""))
    if v in ("left", "right1"):
        out.append((G.SIDE_R, G.ccw(G.side(w["pts"], False)), near, 4.0, "R" if v == "left" else ""))
    return out


def resolve_planes(spec):
    """
    A plane is given by the way it faces ("az": round from straight ahead toward the left; "sl":
    tipped from straight up, 90 is upright) and how deep it cuts ("depth"), measured from where a
    plane facing that way first touches the body. So the flat it leaves sits where the body itself
    faces that way, and a small depth always gives a small flat. (Measured from a chosen point
    instead, a plane tipped 36 degrees on a nearly level nose took a 1.6 m slice.) Makes the
    right-hand twin of a mirrored plane.
    """
    out = []
    body = None
    for pl in spec.get("planes", []):
        if "co" in pl:
            out.append(pl)
            continue
        if body is None:                      # points all over the uncut body, to find where a plane first touches it
            body = [Vector((x, y, z)) for x in (spec["L"] * i / 160.0 for i in range(161)) for y, z in G.section(spec["shape"], x, 240)]
        for sgn in ((1, -1) if pl.get("mirror") else (1,)):
            az, sl = math.radians(pl["az"]), math.radians(pl["sl"])
            no = Vector((math.sin(sl) * math.cos(az), math.sin(sl) * math.sin(az) * sgn, math.cos(sl)))
            touch = max(body, key=lambda p: p.dot(no))
            q = dict(pl)
            q["co"] = touch - no * pl["depth"]
            q["no"] = no
            q["name"] = pl["name"] + (("L" if sgn > 0 else "R") if pl.get("mirror") else "")
            out.append(q)
    return out


def clip_pane(poly, sub, gap):
    """The part of a convex outline between two lines: sub = ((a0, b0), (a1, b1), side) ... a list of half planes."""
    out = list(poly)
    for (pa, pb) in sub:
        a, b = Vector(pa), Vector(pb)
        e = (b - a).normalized()
        nrm = Vector((-e.y, e.x))
        a2 = a + nrm * (gap * 0.5)
        new = []
        for k in range(len(out)):
            p, q = Vector(out[k]), Vector(out[(k + 1) % len(out)])
            sp, sq = (p - a2).dot(nrm), (q - a2).dot(nrm)
            if sp >= 0:
                new.append(tuple(p))
            if (sp >= 0) != (sq >= 0):
                t = sp / (sp - sq)
                new.append(tuple(p + (q - p) * t))
        out = new
        if len(out) < 3:
            return []
    return out


# ---------------------------------------------------------------------------------------- detail on the bake source

def lay_outside(spec, parts, mats_bm):
    """Seams, fastener rows, frames round the glass: geometry a hair off the skin, on the bake source only."""
    bm = bmesh.new()
    surf = G.Surface(parts["outer"], kinds={"skin", "facet"})
    hole = {}                                             # where the glass is, so nothing is laid over it
    seam_t, rivet_t = G.tag("detail", mat="seam"), G.tag("detail", mat="fastener")
    w = spec.get("seam_w", 0.010)
    groove = [(-0.5 * w, 0.0014), (-0.18 * w, 0.0003), (0.18 * w, 0.0003), (0.5 * w, 0.0014)]
    zc = spec.get("axis_z", 0.0)

    def on_glass(p):
        return any(inside2(gl, p) for gl in spec["_glass_tests"])

    def loops(hits, step):
        """
        The unbroken stretches of a line of hits, each resampled and marked shut or open. A line that
        comes back to its own start (a hatch's outline, a panel's, a window's frame, a ring) is one
        shut loop. Laid as an open strip its two ends met at the start, each squared off its own
        way, and crossed: a tick on every hatch and window (the owner, 2026-11-26). If a loop has
        gaps, the stretch that runs through the start is one run, not two.
        """
        def whole(r):
            # G.resample steps along a run and drops what is left over after the last whole step: up to 2 cm of
            # every open seam, which is why a seam stopped short of the ring or the panel it ran up to. The
            # run's own last point is put back (in place of the last step's, if that is nearly on it).
            out = G.resample(r, step)
            end = (r[-1][0], r[-1][1])
            if (out[-1][0] - end[0]).length > 1e-4:
                if len(out) > 2 and (out[-1][0] - end[0]).length < 0.35 * step:
                    out[-1] = end
                else:
                    out.append(end)
            return out

        closed = len(hits) > 3 and hits[0] is not None and hits[-1] is not None and (hits[0][0] - hits[-1][0]).length < 1e-5
        if not closed:
            return [(whole(r), False) for r in G.runs(hits)]
        body = hits[:-1]
        if all(h is not None for h in body):
            body = [(h[0], h[1]) for h in body]
            run = G.resample(body + [body[0]], step)
            if len(run) > 3 and (run[-1][0] - run[0][0]).length < 0.5 * step:
                run = run[:-1]
            return [(run, True)]
        k = next(i for i, h in enumerate(body) if h is None)
        return [(whole(r), False) for r in G.runs(body[k:] + body[:k])]

    def lay(hits, rivets=0.0, rivet_off=0.022, seam=True, clear="all"):
        # clear: what the line stops at. "all": the canopy or hatch and every access panel (rings and strakes: a hatch
        # or a panel is one clean piece, no line runs across it). "mover": the canopy or hatch only (a panel's own
        # outline). None: nothing (the hatch's own outline).
        tests = []
        if clear and spec.get("_on_mover"):
            tests.append(spec["_on_mover"])
        if clear == "all":
            tests += spec.get("_on_panel", [])
        blocked = lambda q: on_glass(q) or any(t(q) for t in tests)

        def edge(keep, drop):
            """Where the line from a sample that stays to the next one that does not crosses into what it must stop at."""
            lo, hi = 0.0, 1.0
            for _ in range(14):
                mid = 0.5 * (lo + hi)
                lo, hi = (mid, hi) if not blocked(keep[0].lerp(drop[0], mid)) else (lo, mid)
            return (keep[0].lerp(drop[0], lo), keep[1].lerp(drop[1], lo).normalized())

        off = [h is None or blocked(h[0]) for h in hits]
        cut = []
        for i, h in enumerate(hits):
            if off[i]:
                cut.append(None)
                continue
            if i > 0 and off[i - 1] and hits[i - 1] is not None:
                cut.append(edge(h, hits[i - 1]))            # the seam starts exactly on the edge it comes out from under
            cut.append(h)
            if i + 1 < len(hits) and off[i + 1] and hits[i + 1] is not None:
                cut.append(edge(h, hits[i + 1]))            # and ends exactly on the edge it runs up to
        hits = cut
        for run, shut in loops(hits, 0.02):
            if len(run) < 3:
                continue
            if not shut and sum((run[i + 1][0] - run[i][0]).length for i in range(len(run) - 1)) < 0.15:
                continue                                    # a stub left between a ring and a panel, or a panel and a hatch: not a seam
            LINES.append(([q[0].copy() for q in run], shut))
            if seam:
                G.sweep(bm, run, groove, seam_t, shut=shut)
            if rivets > 0:
                for sgn in (-1, 1):
                    pts = G.resample(run, rivets)
                    for i in range(1, len(pts) - 1):
                        p, nr = pts[i]
                        t = (pts[i + 1][0] - pts[i - 1][0]).normalized()
                        dome_at = p + t.cross(nr).normalized() * (sgn * rivet_off)
                        G.dome(bm, dome_at, nr, spec.get("rivet_r", 0.0045), 0.0012, 0.0006, rivet_t)

    LINES = []                                            # every seam laid: (its points, is it a shut loop), for the check of loose ends
    a0, a1 = spec.get("round", (0.0, 360.0))               # a half has skin only round its own side: a ring is laid over that much
    steps = max(8, int(round(2.0 * (a1 - a0))))
    for x in spec.get("rings", []):
        lay([surf.radial(x, math.radians(a0 + (a1 - a0) * j / steps), zc(x) if callable(zc) else zc) for j in range(steps + 1)], rivets=spec.get("rivet_step", 0.06))
    for (th, xa, xb) in spec.get("strakes", []):
        for sgn in ((1, -1) if 1e-3 < abs(th) % 180.0 else (1,)):      # th is in degrees: taken modulo pi, a belly line (180) was laid twice
            n = max(2, int(abs(xb - xa) / 0.02))        # xb may be aft of xa: a strake laid from the front face back
            line = [surf.radial(xa + (xb - xa) * i / n, math.radians(th) * sgn, zc(xa + (xb - xa) * i / n) if callable(zc) else zc) for i in range(n + 1)]
            # A strake runs from the joining face to a ring (give xb as that ring's station) or to the first window it
            # meets, whichever comes first. It passes under a hatch or a panel and goes on; it does not go on past glass.
            first = next((i for i, h in enumerate(line) if h is not None and on_glass(h[0])), None)
            if first is not None:
                line = line[:first + 1]
            lay(line, rivets=spec.get("rivet_step", 0.06))
    for pn in spec.get("panels", []):                     # an access panel drawn in the side view, laid on one or both sides
        for left in ((True, False) if pn.get("both", True) else (True,)):
            pts = G.rounded(G.ccw(G.side(pn["pts"], left)), pn.get("r", 0.03), 6)
            fr = G.SIDE_L if left else G.SIDE_R
            dense = []
            for i in range(len(pts)):
                a, b = Vector(pts[i]), Vector(pts[(i + 1) % len(pts)])
                k = max(1, int((b - a).length / 0.015))
                dense += [a.lerp(b, j / k) for j in range(k)]
            dense.append(dense[0])
            lay([surf.cast(fr.at(p.x, p.y, 6.0), -fr.ez) for p in dense], rivets=pn.get("rivets", 0.05), rivet_off=-0.016, clear="mover")
    # a raised frame with a row of fasteners round every window, and the line where the canopy or hatch meets the shell
    frame_t = G.tag("detail", mat="frame")
    FRAME_IN, FRAME_OUT = 0.005, 0.043                    # a window's frame strip: from here to here outside the edge of its glass

    def frame_fit(w, vs):
        """
        The frame strip for one window: (how far its middle is outside the glass edge, its profile,
        its fasteners' radius, the narrowest post in metres or None).

        A window with no neighbour gets the full strip, 38 mm wide. Panes that share posts (a
        pattern, a row of posts, or two windows drawn close together, as the jump jet's canopy and
        the ground window under its rail) cannot: two full strips need 86 mm and a post is 50 to 90,
        so the strips ran into each other and their fastener rows sat on top of one another. The
        owner, 2026-11-27, on the Heron: "the framing around the windows is too thin and there's
        not enough space for the framing details, i think the framing details could be a bit
        thinner to fix that." So the posts of the set are measured on the skin (from each point of
        a pane's edge to the nearest other pane), and each strip ends 4 mm short of the middle of
        the usual post (the median): two strips side by side with a groove of 8 mm between them.
        Sized from the narrowest post instead (39 to 43 mm, where the wrap squeezes the pattern)
        the strips came out 10 to 13 mm wide with fasteners under two texels: too thin to bake.
        So where a post is narrower than usual the two strips run together into one member, and
        the strip is only narrowed further if the two fastener rows would touch at the narrowest
        post. One size for the whole set, so a windscreen's frames match.
        """
        out, posts = FRAME_OUT, []
        rivet_r = spec.get("rivet_r", 0.0045)
        mine = [rim for owner, rim in RIMS if owner is w]
        if len(RIMS) > 1:
            for a in mine:                                  # each of this window's panes against every other pane on the body
                others = [rim for owner, rim in RIMS if rim is not a]
                kd = KDTree(max(1, sum(len(b) for b in others)))
                for b in others:
                    for p in b:
                        kd.insert(p, 0)
                kd.balance()
                posts += [d for d in (kd.find(p)[2] for p in a) if d < 0.12]      # only the points that face a neighbour
            if posts:
                posts.sort()
                usual, least = posts[len(posts) // 2], posts[0]
                out = min(FRAME_OUT, 0.5 * usual - 0.004)
                out = min(out, least - 2 * rivet_r - 0.002 - FRAME_IN)            # the two fastener rows clear each other
        if out - FRAME_IN < 0.012:
            raise RuntimeError(f"cockpit {spec['name']} {w['name']}: posts of {1000 * posts[0]:.0f} mm leave no room for a frame strip")
        half = 0.5 * (out - FRAME_IN)
        slope = min(0.006, 0.32 * half)
        prof = [(-half, 0.0007), (-half + slope, 0.0028), (half - slope, 0.0028), (half, 0.0007)]
        return 0.5 * (FRAME_IN + out), prof, min(rivet_r, 0.66 * (half - slope)), ((posts[0], posts[len(posts) // 2]) if posts else None)

    def last_on(on, off, ray):
        """Between a point of an outline whose ray meets the skin and the next one whose ray misses: the last that meets it."""
        lo, hi, best = 0.0, 1.0, ray(on)
        for _ in range(16):
            mid = 0.5 * (lo + hi)
            h = ray(on.lerp(off, mid))
            if h is not None:
                lo, best = mid, h
            else:
                hi = mid
        return best

    def outline_hits(fr, pts, d0, d1):
        """The outline laid on the skin from each side its prism reaches."""
        out = []
        for sgn, ok in ((1, d1 > 0.2), (-1, d0 < -1.0)):   # a board lying on the body reaches 0.25 out and a wall's depth in: its front only
            if not ok:
                continue
            def ray(p, sgn=sgn):
                h = surf.cast(fr.at(p.x, p.y, 6.0 * sgn), -fr.ez * sgn)
                # A prism that begins well off the centre line (an inline cockpit's quarter panel, drawn from the side,
                # begins outside the centre panel's post) has no edge nearer the middle than that: the outline, seen
                # from the side, runs on up the hump to its crest, and what it meets up there is not this pane's edge.
                if h is not None and sgn > 0 and d0 > 0.1 and (h[0] - fr.o).dot(fr.ez) < d0 - 1e-4:
                    return None
                return h
            walk = G.dense(pts, 0.012)
            hits = [ray(p) for p in walk]
            # Where the outline runs off the body (a canopy's, drawn in the side view, over the top of it), follow it to
            # the very last point that is still on the skin: the crest. The trace from the left and the one from the
            # right then end at the same place and the line goes over the top unbroken. Stopping at the last 12 mm
            # sample left a gap of 3 to 10 cm across the top of every canopy's seam and frame.
            line = []
            for i, h in enumerate(hits):
                if h is not None and i > 0 and hits[i - 1] is None:
                    line.append(last_on(walk[i], walk[i - 1], ray))
                line.append(h)
                if h is not None and i + 1 < len(hits) and hits[i + 1] is None:
                    line.append(last_on(walk[i], walk[i + 1], ray))
            out.append(line)
        return out

    def cap_hits(fr, edge, d0, mid):
        """
        The edge of a pane that no line of its outline draws: where its prism BEGINS. A prism that begins off the
        centre line (an inline cockpit's quarter panel: a side view that starts outside the centre panel's post)
        cuts the skin along its near end as well, and that cut is the pane's edge along the post. The frame strip
        followed the drawn outline only, so the post had a frame on the centre panel's side and bare paint on the
        quarter panel's (the owner, 2026-11-27: "the window frame on J Shell and I Shell look very strange").
        -> the line on the skin `mid` outside that edge, as outline_hits gives its lines; nothing for any other prism.
        """
        if d0 <= 0.1:
            return []
        want = d0 - mid
        flat = [Vector((q[0], q[1])) for q in edge]
        a0, a1 = min(q.x for q in flat), max(q.x for q in flat)
        line = []
        n = max(2, int((a1 - a0) / 0.012))
        for i in range(n + 1):
            a = a0 + (a1 - a0) * i / n
            cuts = []
            for j in range(len(flat)):
                p, q = flat[j], flat[(j + 1) % len(flat)]
                if (p.x - a) * (q.x - a) < 0.0:
                    cuts.append(p.y + (q.y - p.y) * (a - p.x) / (q.x - p.x))
            if len(cuts) < 2:
                line.append(None)
                continue
            lo, hi = min(cuts), max(cuts)

            def depth(b):
                h = surf.cast(fr.at(a, b, 6.0), -fr.ez)
                return (None, -1e9) if h is None else (h, (h[0] - fr.o).dot(fr.ez))
            (hl, dl), (hh, dh) = depth(lo), depth(hi)
            if (dl - want) * (dh - want) > 0.0:
                line.append(None)                           # the skin does not cross the prism's near end in this column
                continue
            best = None
            for _ in range(22):
                m_ = 0.5 * (lo + hi)
                hm, dm = depth(m_)
                if (dm - want) * (dl - want) > 0.0:
                    lo, dl = m_, dm
                else:
                    hi, dh = m_, dm
                if hm is not None:
                    best = hm
            line.append(best if best is not None and abs((best[0] - fr.o).dot(fr.ez) - want) < 0.004 else None)
        return [line]

    RIMS = []                                             # (window, the edge of one of its panes on the skin) for every pane
    for w in spec.get("windows", []):
        for fr, pts, d0, d1, _ in views(w):
            hits = [surf.cast(fr.at(p.x, p.y, 6.0), -fr.ez) for p in G.dense(G.rounded(pts, w.get("r", 0.05), 8), 0.012)]
            RIMS.append((w, [h[0] for h in hits if h is not None and not (d0 > 0.1 and (h[0] - fr.o).dot(fr.ez) < d0 - 1e-4)]))
    for w in spec.get("windows", []):
        vs = views(w)
        mid, band, rivet_r, post = frame_fit(w, vs)
        if post is not None:
            print(f"[cockpits] {spec['name']} {w['name']}: posts {1000 * post[0]:.0f} mm at the narrowest, {1000 * post[1]:.0f} mm usually; "
                  f"frame strip {1000 * (band[-1][0] - band[0][0]):.0f} mm wide (it was 38), "
                  f"fasteners {2000 * rivet_r:.1f} mm across")
        for fr, pts, d0, d1, _ in vs:
            edge = G.rounded(pts, w.get("r", 0.05), 8)
            for hits in outline_hits(fr, G.offset_outline(edge, mid), d0, d1) + cap_hits(fr, edge, d0, mid):
                for run, shut in loops(hits, 0.015):
                    if len(run) < 4:
                        continue
                    G.sweep(bm, run, band, frame_t, shut=shut)
                    for p, nr in G.resample(run, 0.055)[1:-1]:
                        G.dome(bm, p + nr * 0.0024, nr, rivet_r, 0.0012, 0.0006, rivet_t, sides=6)
    mv = spec.get("mover")
    if mv:
        fr, pts, d0, d1, _ = views(mv)[0]
        for hits in outline_hits(fr, G.rounded(pts, mv.get("r", 0.0), 8), d0, d1):
            lay(hits, rivets=0.0, clear=None)
    # Relief that is not a seam (a tank half's: the straps that hold it, its filler, vent and drain). Each wears a
    # palette entry of its own, so the paint map knows it from the skin under it.
    #   straps:   {"x": station, "w": width, "h": height, "mat": entry}        a band round the body, as far as its skin goes
    #   fittings: {"x", "deg" (round from the top), "r", "h", "mat", "bolts"}  a low round boss, a ring of fasteners round it
    for st in spec.get("straps", []):
        n_ = max(8, int(round(2.0 * (a1 - a0))))
        run = [surf.radial(st["x"], math.radians(a0 + (a1 - a0) * j / n_), zc(st["x"]) if callable(zc) else zc) for j in range(n_ + 1)]
        run = [(h[0], h[1]) for h in run if h is not None]
        w_, h_ = st.get("w", 0.05), st.get("h", 0.004)
        G.sweep(bm, run, [(-0.5 * w_, 0.0), (-0.5 * w_ + 0.004, h_), (0.5 * w_ - 0.004, h_), (0.5 * w_, 0.0)], G.tag("detail", mat=st.get("mat", "bare")))
        for sgn in (-1, 1):                                 # a fastener every 12 cm along each edge of it
            for p, nr in G.resample(run, 0.12)[1:-1]:
                G.dome(bm, p + Vector((sgn * (0.5 * w_ - 0.012), 0.0, 0.0)) + nr * h_, nr, 0.004, 0.0012, 0.0004, rivet_t, sides=6)
    for ft in spec.get("fittings", []):
        hit = surf.radial(ft["x"], math.radians(ft["deg"]), zc(ft["x"]) if callable(zc) else zc)
        if hit is None:
            continue
        p, nr = hit[0], hit[1]
        r_, h_ = ft["r"], ft.get("h", 0.005)
        G.dome(bm, p, nr, 1.35 * r_, 0.5 * h_, 0.0, G.tag("detail", mat="frame"), sides=28)       # its seat on the skin
        G.dome(bm, p, nr, r_, h_, 0.5 * h_, G.tag("detail", mat=ft.get("mat", "bare")), sides=28)  # the cap
        t_ = nr.orthogonal().normalized()
        b_ = nr.cross(t_)
        for k in range(ft.get("bolts", 0)):
            a_ = 2.0 * math.pi * k / ft["bolts"]
            G.dome(bm, p + (t_ * math.cos(a_) + b_ * math.sin(a_)) * 1.18 * r_ + nr * 0.5 * h_, nr, 0.0035, 0.0012, 0.0004, rivet_t, sides=6)
    for op in spec.get("openings", []):
        for hits in outline_hits(op["frame"], [Vector(p) for p in op["pts"]], op["d0"], op["d1"]):
            lay(hits, rivets=0.0, clear=None)
    # Loose ends: every end of an open seam must lie on something: another seam (a ring, a hatch's or panel's outline),
    # the edge of a pane, or the edge of the part (the joining face). One that lies on nothing is a line that stops in
    # the middle of the skin, which reads as a mistake. Counted and printed; the build's report carries the number.
    marks = [(q, k) for k, (pts, shut) in enumerate(LINES) for q in pts] + [(q, -1) for _, rim in RIMS for q in rim]
    kd = KDTree(max(1, len(marks)))
    for j, (q, k) in enumerate(marks):
        kd.insert(q, j)
    kd.balance()
    loose = []
    for k, (pts, shut) in enumerate(LINES):
        if shut:
            continue
        for q in (pts[0], pts[-1]):
            if q.x < 0.03 or (spec.get("both_ends") and q.x > spec["L"] - 0.03):
                continue                                    # at a joining face
            if any(abs((q - Vector(tr["co"])).dot(Vector(tr["no"]).normalized())) < 0.03 for tr in spec.get("trim", [])):
                continue                                    # at the edge a half module is cut off at
            near = min((d for _, j, d in kd.find_range(q, 0.25) if marks[j][1] != k), default=0.25)
            if near > 0.022:
                loose.append((round(q.x, 2), round(q.y, 2), round(q.z, 2), round(1000 * near)))
    spec["_loose_ends"] = loose
    print(f"[cockpits] {spec['name']} seams: {len(LINES)} laid, {len(loose)} loose ends (x, y, z, mm to the nearest other line or pane): {loose}")
    surf.free()
    return bm


def inside2(test, p):
    """test = (frame, polygon, d0, d1): is the point inside that prism?"""
    fr, poly, d0, d1 = test
    v = p - fr.o
    d = v.dot(fr.ez)
    if d < d0 or d > d1:
        return False
    a, b = v.dot(fr.ex), v.dot(fr.ey)
    hit = False
    n = len(poly)
    for i in range(n):
        (x0, y0), (x1, y1) = poly[i], poly[(i + 1) % n]
        if (y0 > b) != (y1 > b) and a < (x1 - x0) * (b - y0) / (y1 - y0) + x0:
            hit = not hit
    return hit


def check_windows(spec, outer):
    """
    No window may come within WINDOW_GAP of another: each one's outline, moved out by that much and
    laid on the skin, must stay clear of every other window's prism. Raises if one does not.
    """
    surf = G.Surface(outer, kinds={"skin", "facet"})
    items = []
    for w in spec.get("windows", []):
        for fr, pts, d0, d1, sfx in views(w):
            # A window that says where its prism begins ("from") is taken at its word: two panes one behind
            # the other in a view (an inline cockpit's quarter panel, drawn from the side, and its centre panel) are then
            # judged by where they are. One that does not is taken to reach the centre line, as before.
            items.append((w["name"] + sfx, fr, G.rounded(pts, w.get("r", 0.05), 4), d0 if "from" in w and d0 > 0.0 else min(d0, 0.0), d1))
    bad = set()
    for name, fr, pts, d0, d1 in items:
        ring = G.offset_outline(pts, WINDOW_GAP)
        for sgn, ok in ((1, d1 > 0.2), (-1, d0 < -1.0)):
            if not ok:
                continue
            for p in G.dense(ring, 0.03):
                h = surf.cast(fr.at(p.x, p.y, 6.0 * sgn), -fr.ez * sgn)
                if h is None:
                    continue
                for other, fr2, pts2, e0, e1 in items:
                    if other != name and inside2((fr2, pts2, e0, e1), h[0]):
                        bad.add(tuple(sorted((name, other))))
    surf.free()
    if bad:
        raise RuntimeError(f"cockpit {spec['name']}: windows closer than {WINDOW_GAP} m: " + ", ".join(f"{a} and {b}" for a, b in sorted(bad)))


# ---------------------------------------------------------------------------------------- putting a cockpit together

def collection(name, parent=None):
    c = bpy.data.collections.get(name)
    if c is None:
        c = bpy.data.collections.new(name)
        (parent or bpy.context.scene.collection).children.link(c)
    return c


def finish(ob, name, coll, root, spec, mats, lod, paint=True):
    """A built piece becomes a scene object: real materials in place of tags, the tag kept as a face attribute, shading set."""
    me = ob.data
    me.name = name
    ob.name = name
    bm = G.to_bm(ob)
    lay_tag = bm.faces.layers.int.new("tag")
    order, slot = [], {}
    for f in bm.faces:
        t = G.TAGS[f.material_index] if f.material_index < len(G.TAGS) else {"kind": "?"}
        f[lay_tag] = f.material_index
        key = S.paint(spec, t, f.calc_center_median(), f.normal)
        if key not in mats:
            key = "paint"
        if key not in slot:
            slot[key] = len(order)
            order.append(key)
        f.material_index = slot[key]
        f.smooth = True
    me.materials.clear()                 # before the faces are written: clear() puts every face in slot 0
    for key in order:
        me.materials.append(mats[key])
    bm.to_mesh(me)
    bm.free()
    me.set_sharp_from_angle(angle=math.radians(spec.get("sharp", 32.0)))
    for c in list(ob.users_collection):
        c.objects.unlink(ob)
    coll.objects.link(ob)
    ob.parent = root
    ob["cockpit"] = spec["name"]
    ob["lod"] = lod
    return ob


def facing(spec, pieces, lod):
    """Refuses a build whose skin does not face out or whose cabin walls do not face in (by area, away from the axis)."""
    for piece, ob in pieces.items():
        want = {"Shell": ("skin", 1.0), "Shell_in": ("liner", -1.0)}.get(piece)
        if not want:
            continue
        out = inn = 0.0
        me = ob.data
        for p in me.polygons:
            if G.kind(p.material_index) != want[0]:
                continue
            radial = Vector((0.0, p.center.y, p.center.z - spec["floor"] * 0.0))
            if radial.length < 0.15:
                continue
            d = p.normal.dot(radial.normalized())
            if d > 0.2:
                out += p.area
            elif d < -0.2:
                inn += p.area
        good, wrong = (out, inn) if want[1] > 0 else (inn, out)
        if wrong > 0.1 * max(good, 1e-9):
            raise RuntimeError(f"cockpit {spec['name']} {lod} {piece}: {wrong:.1f} m2 of it faces the wrong way ({good:.1f} m2 the right way)")


def build(spec):
    t0 = time.time()
    X = spec["name"]
    mats = palette(spec)
    top = collection(f"Cockpit {X}")
    cg, cb, cd = collection(f"Cockpit {X} game", top), collection(f"Cockpit {X} bake", top), collection(f"Cockpit {X} data", top)
    root = bpy.data.objects.new(f"Cockpit {X}", None)
    root.empty_display_size = 0.3
    root.location = (0.0, SPACING * CS.LETTERS.index(X), 0.0)
    top.objects.link(root)
    root["title"] = spec["title"]

    # The body's three lines must keep their order all the way to the tip: top over widest point over
    # belly. Where they cross, the sections there are inside out and the nose has a crease in it.
    for i in range(2000):
        x = spec["L"] * i / 2000.0
        sh = spec["shape"](x)
        zc = sh.get("zc", 0.5 * (sh["zt"] + sh["zb"]))
        if not (sh["zt"] >= zc - 1e-9 and zc >= sh["zb"] - 1e-9):
            raise RuntimeError(f"cockpit {X}: at x = {x:.3f} the body's top, widest point and belly are out of order "
                               f"({sh['zt']:.3f}, {zc:.3f}, {sh['zb']:.3f})")

    # where the glass is, for the detail to keep clear of
    for w in spec.get("windows", []):
        w["_spec"] = spec
    spec["_glass_tests"] = []
    for w in spec.get("windows", []):
        for fr, pts, d0, d1, _ in views(w):
            spec["_glass_tests"].append((fr, pts, min(d0, 0.0), d1))

    # where the canopy or hatch is, a little over its own outline, for the seams to stop short of
    spec["_on_mover"] = None
    mv = spec.get("mover")
    if mv:
        fr, pts, d0, d1, _ = views(mv)[0]
        test = (fr, G.offset_outline(G.rounded(pts, mv.get("r", 0.0), 8), MOVER_CLEAR), d0, d1)
        spec["_on_mover"] = lambda p, t=test: inside2(t, p)
    if spec.get("openings"):
        tests = [(op["frame"], G.offset_outline([tuple(p) for p in op["pts"]], MOVER_CLEAR), op["d0"], op["d1"]) for op in spec["openings"]]
        first = spec["_on_mover"]
        spec["_on_mover"] = lambda p, ts=tests, f0=first: any(inside2(t, p) for t in ts) or bool(f0 and f0(p))

    # where the access panels are, a little over their outlines, for the rings and strakes to stop short of
    spec["_on_panel"] = []
    for pn in spec.get("panels", []):
        for left in ((True, False) if pn.get("both", True) else (True,)):
            pts = G.offset_outline(G.rounded(G.ccw(G.side(pn["pts"], left)), pn.get("r", 0.03), 6), MOVER_CLEAR)
            test = (G.SIDE_L if left else G.SIDE_R, pts, 0.05, 4.0)
            spec["_on_panel"].append(lambda p, t=test: inside2(t, p))

    report = {}
    for lod, coll in (("game", cg), ("bake", cb)):
        if lod == "bake" and GAME_ONLY:
            continue
        parts = build_shell(spec, lod)
        check_windows(spec, parts["outer"])
        pieces = {}
        mname = spec.get("mover", {}).get("name", "Mover")
        for key, piece in (("shell", "Shell"), ("mover", mname)):
            ob = parts[key]
            if ob is None:
                continue
            inner = G.split_by(ob, lambda t: t["kind"] in INSIDE, "in")
            pieces[piece] = ob
            pieces[piece + "_in"] = inner
        if parts["glass"]:
            pieces["Glass"] = parts["glass"]
        if parts["mover_glass"]:
            pieces[mname + "Glass"] = parts["mover_glass"]
        kit = K.build(spec, lod) if "kit" in spec else None
        if kit is not None:
            if lod == "game":
                report["kit points through a wall, worst m"] = K.poke_report(spec, kit)
            pieces["Interior"] = G.to_obj(kit, "kit")
        # Pieces a part brings of its own (module_gear.py: a gear bay's leaves, fittings and mounts, and the gear).
        # One with a "bm" is tagged as the builder's own pieces are and goes the same way from here; one with a
        # "mesh" keeps its own texture coordinates and names a material that exists already ("external").
        outside_pieces, hinges, extra_names = [], [], set()
        for e in (spec["extras"](spec, lod, skin_tag(spec)) if "extras" in spec else []):
            if "bm" in e:
                extra_names.add(e["name"])
                extra_names.add(e["name"] + "_in")
                ob = G.to_obj(e["bm"], f"{spec['name']} {lod} {e['name']}")
                if e["name"].endswith("_in"):
                    pieces[e["name"]] = ob
                else:
                    pieces[e["name"] + "_in"] = G.split_by(ob, lambda t: t["kind"] in INSIDE, "in")
                    pieces[e["name"]] = ob
                if "hinge" in e:
                    hinges.append((e["name"], e["hinge"], e["open_deg"]))
            else:
                outside_pieces.append(e)
        spec["_extra_hinges"] = hinges
        if lod == "bake":
            det = lay_outside(spec, parts, mats)
            if len(det.faces):
                pieces["Detail"] = G.to_obj(det, "detail")
            else:
                det.free()
            det_in = K.lay_inside(spec, pieces) if spec.get("cabin") and not spec.get("bay") else None
            if det_in is not None and len(det_in.faces):
                pieces["Detail_in"] = G.to_obj(det_in, "detail in")
        else:
            # the collider: a hull of about a hundred points (the stock capsules' have 74 to 130), from a coarse loft
            L = spec["L"]
            # evenly spaced round, whatever the shape asks for its skin: with more of its 12 points over the top
            # ("top_boost") the hull had none near the body's widest line and stood 61 mm narrow (J)
            even = getattr(spec["shape"], "even", None) or (lambda x: {k_: v_ for k_, v_ in spec["shape"](x).items() if k_ != "top_boost"})
            hull = G.loft(even, [L * (1.0 - (1.0 - i / 9.0) ** 1.5) for i in range(10)], 12)
            for tr in spec.get("trim", []):
                G.cut_plane(hull, tr["co"], tr["no"], 0)
            # The crest of the body, every 8th of a metre: ten stations miss the top of a canopy's hump that lies between
            # two of them (inline cockpit J, once its hump was meshed finely enough to stand at its true height: 61 mm
            # of it outside the hull, the check's limit being 60).
            for i in range(int(L / 0.125) + 1):
                y_, z_ = G.section(spec["shape"], min(L, i * 0.125), 4)[0]
                q = Vector((min(L, i * 0.125), 0.0, z_))
                if z_ > 1e-3 and all((q - Vector(tr["co"])).dot(Vector(tr["no"])) <= 0.0 for tr in spec.get("trim", [])):      # not where a half is cut away
                    hull.verts.new(q)
            for q in spec.get("collider_points", []):       # what stands outside the body and has to rest on the ground (a gear half's wheels)
                hull.verts.new(q)
            r = bmesh.ops.convex_hull(hull, input=hull.verts[:])
            junk = list({e for e in r["geom_interior"] + r["geom_unused"] if isinstance(e, bmesh.types.BMVert)})
            if junk:
                bmesh.ops.delete(hull, geom=junk, context="VERTS")
            col = G.to_obj(hull, f"Cockpit {X} collider", coll=cd)
            col.parent = root
            col.display_type = "WIRE"
            col.hide_render = True
        G.drop(parts["outer"])
        facing(spec, pieces, lod)
        tris = {}
        for piece, ob in pieces.items():
            if len(ob.data.polygons) == 0:
                G.drop(ob)
                continue
            if lod == "game":
                wild = G.triangulate(ob)
                if wild:
                    print(f"[cockpits] {spec['name']} {ob.name}: {wild} vertices with a normal over 50 degrees off their faces (needle triangles)", flush=True)
            finish(ob, f"Cockpit {X} {lod}: {piece}", coll, root, spec, mats, lod)
            if piece in extra_names:
                # knuckles, straps, frames: small shut and open pieces with no seams of the builder's kind. Unwrapped
                # by angle they came out as specks (a rod with no seam flattens to a line): projected, as the kit is.
                ob["smart_uv"] = True
            if spec.get("inside_px"):
                ob["inside_px"] = float(spec["inside_px"])
            tris[piece] = sum(len(p.vertices) - 2 for p in ob.data.polygons)
        for e in outside_pieces:                            # game only: not unwrapped, not baked
            pts, tri, uv = e["mesh"]
            me = bpy.data.meshes.new(f"Cockpit {X} {lod}: {e['name']}")
            me.from_pydata([tuple(map(float, p)) for p in pts], [], [tuple(map(int, t)) for t in tri])
            me.uv_layers.new(name="Bake").data.foreach_set("uv", np.asarray(uv, dtype=np.float32).reshape(-1))
            me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
            me.update()
            me.set_sharp_from_angle(angle=math.radians(40.0))
            ob = bpy.data.objects.new(me.name, me)
            coll.objects.link(ob)
            ob.parent = root
            ob["cockpit"], ob["lod"], ob["external"] = X, lod, e["external"]
            ob["sheet"], ob["sheet_res"], ob["px_per_m"], ob["baked"] = "ext:" + e["external"], 0, 0.0, True
            tris[e["name"]] = len(me.polygons)
        report[lod] = tris
    if not GAME_ONLY:
        cb.hide_viewport = False
    data_empties(spec, cd, root)
    report["seconds"] = round(time.time() - t0, 1)
    return report


def data_empties(spec, coll, root):
    def empty(name, loc, kind="PLAIN_AXES", size=0.15, rot=None):
        e = bpy.data.objects.new(f"Cockpit {spec['name']} {name}", None)
        e.empty_display_type = kind
        e.empty_display_size = size
        e.location = loc
        if rot:
            e.rotation_euler = rot
        e.parent = root
        coll.objects.link(e)
        return e
    for i, s in enumerate(spec["seats"]):
        e = empty(f"seat {i + 1} {s['role']}", s["eye"], "ARROWS", 0.25, (0, math.radians(-90.0) if s.get("lying") else 0.0, math.radians(s.get("yaw", 0.0))))
        e["role"] = s["role"]
    mv = spec.get("mover")
    if mv:
        a, b = mv["hinge"]
        e = empty("hinge", a, "SINGLE_ARROW", 0.4)
        e.rotation_euler = (Vector(b) - Vector(a)).to_track_quat("Z", "Y").to_euler()
        e["hinge_b"] = list(b)
        e["open_deg"] = mv.get("open_deg", 45.0)
    for name, (a, b), deg in spec.get("_extra_hinges", []):  # a part's own movers: one hinge each, named for its piece
        e = empty(f"hinge {name}", a, "SINGLE_ARROW", 0.4)
        e.rotation_euler = (Vector(b) - Vector(a)).to_track_quat("Z", "Y").to_euler()
        e["hinge_b"], e["open_deg"], e["mover"] = list(b), deg, name
    # The joining points. A connector points along its own +X: turned half round about Z it faces aft (the back face).
    joins = spec.get("connectors") or ([{"key": "_stack_back", "pos": (0.0, 0.0, 0.0), "rot": (0.0, 0.0, math.pi)}]
                                       + ([{"key": "_stack_front", "pos": (spec["L"], 0.0, 0.0), "rot": (0.0, 0.0, 0.0)}] if spec.get("both_ends") else []))
    for i, j in enumerate(joins):
        c = empty("connector" + (f" {i + 1}" if i else ""), j["pos"], "SINGLE_ARROW", 0.5 * j.get("diameter", spec["D"]))
        c.rotation_euler = j["rot"]
        c["key"], c["rot"], c["diameter"] = j["key"], list(j["rot"]), j.get("diameter", spec["D"])
        if j.get("fluid"):
            c["fluid"] = True
    for i, l in enumerate(spec.get("lights", [])):
        e = empty(f"light {i + 1}", l["at"], "SPHERE", 0.05)
        e["range"] = l.get("range", 1.5)
        e["intensity"] = l.get("intensity", 0.05)


def clear_file():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for c in list(bpy.data.collections):
        bpy.data.collections.remove(c)
    for block in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.cameras, bpy.data.lights):
        for d in list(block):
            if d.users == 0:
                block.remove(d)


def main(args):
    global GAME_ONLY
    GAME_ONLY = "--game-only" in args
    which = [a for a in args if a in CS.LETTERS and len(a) == 1] or list(CS.LETTERS)
    if bpy.data.filepath and os.path.normcase(bpy.data.filepath) == os.path.normcase(OUT) and len(which) < len(CS.LETTERS):
        # a rebuild of some cockpits in the design file itself: only theirs are replaced
        for X in which:
            top = bpy.data.collections.get(f"Cockpit {X}")
            if top:
                for c in list(top.children_recursive) + [top]:
                    for o in list(c.objects):
                        me = o.data if o.type == "MESH" else None
                        bpy.data.objects.remove(o, do_unlink=True)
                        if me and me.users == 0:
                            bpy.data.meshes.remove(me)
                    bpy.data.collections.remove(c)
            for m in [m for m in bpy.data.materials if m.name.startswith(f"Ck{X} ")]:
                bpy.data.materials.remove(m)
    else:
        clear_file()
    G.TAGS.clear()
    out = {}
    for X in which:
        spec = S.SPECS[X]()
        out[X] = build(spec)
        log(X, out[X])
    w = bpy.data.collections.get(G.WORK)
    if w:
        for o in list(w.objects):
            G.drop(o)
        bpy.data.collections.remove(w)
    import json
    bpy.context.scene["cockpit_tags"] = json.dumps(G.TAGS)      # what each face's "tag" number means, for the unwrap and the bake
    if "--no-save" not in args:
        bpy.ops.wm.save_as_mainfile(filepath=OUT)
    return out


GAME_ONLY = False
if __name__ == "__main__":
    argv = globals().get("ARGS")
    if argv is None:
        argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    RESULT = main(argv)
    print("cockpits:", RESULT)
