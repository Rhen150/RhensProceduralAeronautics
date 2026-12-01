"""
The landing gear halves (modules Q, 2 m, and R, 3 m; docs/parts/23_modules.md), for the cockpits'
builder: the lower half of a body with a bay in it, an opening each side cut to the track the gear
makes through the skin, three leaves over each opening, and two of the mod's own twist gear.

Everything about the gear's size, lean, leg and doors is the trial's, as the owner saw it
(crew_cabins.py, trials H2 and H4; "looks good to me", 2026-11-27): this file only takes those
answers (blender/out/crew_cabins_gear.json, kept by the headless run with its tests) and hands
them to the builder in the builder's terms. It finds nothing new. If the kept answers are not
there, or were made for other numbers, it stops and says to run crew_cabins.py headless first.

WHAT IS THE GEAR HERE. The mod's game-level meshes (src/.../ProcAeroParts_twist.glb, read by
extract_gear_game.py: 22 pieces, 11,336 triangles a gear) on the mod's own baked gear sheet
(GEAR_MATERIAL). Nothing of the gear is baked again: its pieces go into the part with their own
texture coordinates and name that material. The trial's three changes are made to the meshes here,
in Blender, and not in the generator (src/ is another session's and is not touched): the lean and
the scale are a placement; the turned axle is a placement of the wheel's five pieces; the longer leg
moves the points of the leg's tube below the brace's collar, so the sheet is drawn out over that
stretch of tube (by the leg's lengthening over its length, a plain painted tube).

WHAT MOVES, AND WHAT THE GAME IS GIVEN. A KSA mesh holds no animation: a piece that moves is a mesh
of its own that code places each frame, and the code for these halves is not written. So the part is
written standing: gear down, leaves shut about their hinges (as every mover in this pipeline is
written), with what a later piece of code needs beside it in the part's json:

    "movers"   every leaf's hinge line and opening angle (left-handed about a -> b, as the cockpits')
    "gear"     the fit (scale, lean, track, belly height), the tests, and "poses": the name of a file
               (module_<X>_gear_poses.json) with, for every gear piece, a 4x4 for each of the 51 steps
               from down to folded, taking the piece as written (down) to its place at that step,
               in the part's own frame, row by row.

Until that code exists the part stands on its gear with its doors shut round the legs: the leaves are
drawn shut and the gear is drawn down, which is not a state the real thing has. The overview shows it
both ways (doors open, gear down; doors shut, gear folded).
"""
import math
import os

import bmesh
import numpy as np
from mathutils import Matrix, Vector

import cockpit_geo as G
import crew_cabins as CC
import module_specs as M

GEAR_MATERIAL = "ProcAeroParts_asm_twist_Material"          # the mod's baked gear sheet, declared in src/ProcAeroParts.Ksa/ProcAeroPartsAssets.xml
GEAR_SHEET = "ProcAeroParts_asm_twist"                       # its textures' stem, for pictures made outside the game
TRIAL = {2.0: "H2", 3.0: "H4"}
_FIT = {}


def fit(D):
    """The trial's kept answer for this diameter: (trial, what was kept, the fit, the door cut)."""
    if D not in _FIT:
        t = next(t for t in CC.TRIALS if t["code"] == TRIAL[D])
        kept = CC.found(t)
        if not kept:
            raise RuntimeError(f"no kept gear fit for {t['code']} (blender/out/crew_cabins_gear.json): run blender/crew_cabins.py headless first")
        if abs(CC.RING - M.RING) + abs(CC.BEAM - M.BEAM) + abs(t["L"] - M.LENGTH[D]) + abs(CC.WALL[D] - M.WALL[D]) > 1e-9:
            raise RuntimeError("the trial's frame is not the modules' frame: the kept gear fit is for another half")
        f = CC.gear_fit(t, 0.02 * kept["tries"])
        _FIT[D] = (t, kept, f, CC.door_cut(t, f))
    return _FIT[D]


def leaves(D):
    """Every leaf of both sides: (name, side, its outline (x, s) in the trial's frame, hinge s, hinge x from, to, degrees right-handed about +X)."""
    t, kept, f, cut = fit(D)
    slot = cut["slot"]
    wa, wb = (cut["xa"], slot["from"]) if slot and slot["forward"] else ((slot["to"], cut["xb"]) if slot else (cut["xa"], cut["xb"]))
    plan = [("outer", CC.region(cut, wa, wb, cut["mid"], "U")), ("inner", CC.region(cut, wa, wb, "L", cut["mid"]))]
    if slot:
        plan.append(("leg", CC.region(cut, slot["from"], slot["to"], "L", "U")))
    out = []
    for which, outline in plan:
        if outline is None:
            continue
        deg, _, _, hs, h0, h1 = kept["angles"][which]
        pad = min(0.05, 0.2 * (h1 - h0))
        for sg in (1, -1):
            out.append((f"Door{'L' if sg > 0 else 'R'}{which.capitalize()}", sg, outline, hs, h0 + pad, h1 - pad, deg * sg))
    return out


def put4(f, side):
    """The fit's placement of the gear's own frame as a 4x4 (lean, scale, place, and the right gear's mirror)."""
    P = f["put"](np.array([[0.0, 0.0, 0.0], [1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]]), side)
    A = np.eye(4)
    A[:3, 3] = P[0]
    for k in range(3):
        A[:3, k] = P[k + 1] - P[0]
    return A


def gear_pieces(D):
    """Both gears' pieces, down: [(name, points in the half's frame, triangles, texture coordinates a corner, 4x4 for each step)]."""
    t, kept, f, cut = fit(D)
    tw = CC.twist(f["tw"]["longer"], f["tw"]["upright"], game=True)
    steps = tw["steps"]
    shift = np.eye(4)
    shift[0, 3] = -f["x0"]
    out = []
    for side in (1, -1):
        A = shift @ put4(f, side)
        for q in tw["pieces"]:
            pts = f["put"](CC.at_step(q, steps[0]), side)
            pts[:, 0] -= f["x0"]
            down = A @ q["poses"][steps[0]]
            rel = [(A @ q["poses"][s] @ np.linalg.inv(down)) for s in steps]      # from where it is written to where it stands at each step
            tris = q["t"] if side > 0 else q["t"][:, ::-1]
            uv = q["uv"] if side > 0 else q["uv"][:, ::-1]
            out.append((f"Gear{'L' if side > 0 else 'R'}{q['name']}", pts, tris, uv, rel))
    return out


def wheel_points(D):
    """A few points round each tyre, gear down, in the half's frame: the collider's hull takes them in, so the part rests on its wheels."""
    out = []
    box = {}
    for name, pts, _, _, _ in gear_pieces(D):
        side = name[4]
        lo, hi = pts.min(0), pts.max(0)
        box[side] = (np.minimum(box[side][0], lo), np.maximum(box[side][1], hi)) if side in box else (lo, hi)
        if name.endswith("Tyre"):
            lo, hi = pts.min(0), pts.max(0)
            for x in (lo[0], hi[0]):
                for y in (lo[1], hi[1]):
                    out.append((float(x), float(y), float(0.5 * (lo[2] + hi[2]))))
            for y in (lo[1], hi[1]):
                out.append((float(0.5 * (lo[0] + hi[0])), float(y), float(lo[2])))
    for lo, hi in box.values():                             # and each gear's whole box at its middle height: an axle's end stands out past its tyre
        zm = float(0.5 * (lo[2] + hi[2]))
        out += [(float(x), float(y), zm) for x in (lo[0], hi[0]) for y in (lo[1], hi[1])]
    return out


def extras(spec, lod, skin):
    """
    The pieces the builder does not make itself. A list of dicts:
        name, bm                     a piece tagged as the builder's own are (it is unwrapped and baked)
        name, mesh, external         a piece that keeps its own texture coordinates and names a material that exists already
        hinge, open_deg              on a piece that turns
    """
    D = spec["D"]
    R = 0.5 * D
    t, kept, f, cut = fit(D)
    x0 = f["x0"]
    move = Matrix.Translation((-x0, 0.0, 0.0))
    liner, rib, metal = G.tag("kit", mat="liner"), G.tag("kit", mat="rib"), G.tag("detail", mat="bare")
    wear = {CC.mat("inner"): liner, CC.mat("frame"): rib, CC.mat("leg"): metal}

    def tagged(bm, body=None):
        """
        The trial's faces in the builder's tags, every face facing the way it is looked at. The game
        draws one side of a triangle only, and the trial was only ever seen in Blender, which draws
        both: its faces' winding was never tested. So: a shut island (a knuckle, a mount) faces out
        of itself; an open one (a strap lying on the skin, the channel of a frame) is made one-handed
        and then turned to face away from the middle of the leaf's thickness, outward if it lies
        outside that and toward the bay if it lies inside.
        """
        bm.transform(move)
        if body is not None:                                # the leaf's own slab, in place of the trial's two panes and loose walls
            bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index in (CC.mat("gear"), CC.mat("inner"))], context="FACES")
        for face in bm.faces:
            face.material_index = wear.get(face.material_index, liner)
        bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-6)
        mid = R - 0.5 * CC.DOOR
        seen = set()
        for start in bm.faces:
            if start in seen:
                continue
            island, todo = [], [start]
            seen.add(start)
            while todo:
                face = todo.pop()
                island.append(face)
                for e in face.edges:
                    for g in e.link_faces:
                        if g not in seen:
                            seen.add(g)
                            todo.append(g)
            bmesh.ops.recalc_face_normals(bm, faces=island)
            if all(len(e.link_faces) == 2 for face in island for e in face.edges):
                continue
            vote = 0.0
            for face in island:
                c = face.calc_center_median()
                r = Vector((0.0, c.y, c.z))
                if r.length > 1e-6:
                    vote += face.calc_area() * face.normal.dot(r.normalized()) * (1.0 if r.length >= mid else -1.0)
            if vote < 0.0:
                bmesh.ops.reverse_faces(bm, faces=island)
        if body is not None:
            vs = {v: bm.verts.new(v.co) for v in body.verts}
            for face in body.faces:
                bm.faces.new([vs[v] for v in face.verts]).material_index = face.material_index
            body.free()
        return bm

    def slab(outline, sg):
        """A leaf's body as one shut solid: the outline (x, s), 4 mm inside the cut, from the skin to DOOR under it."""
        pts = G.offset_outline([tuple(q) for q in outline], -0.004)
        flat = bmesh.new()
        flat.faces.new([flat.verts.new((x, sv, 0.0)) for x, sv in pts])
        s_lo, s_hi = min(q[1] for q in pts), max(q[1] for q in pts)
        x_lo, x_hi = min(q[0] for q in pts), max(q[0] for q in pts)
        n = max(1, int(math.ceil((s_hi - s_lo) / (R * math.radians(3.0 if lod == "game" else 1.5)))))
        for k in range(1, n):                               # cut along the body, so that the flat outline can follow the skin round
            bmesh.ops.bisect_plane(flat, geom=flat.verts[:] + flat.edges[:] + flat.faces[:], dist=1e-7, plane_co=(0.0, s_lo + (s_hi - s_lo) * k / n, 0.0), plane_no=(0.0, 1.0, 0.0))
        m = max(1, int(math.ceil((x_hi - x_lo) / 0.30)))
        for k in range(1, m):
            bmesh.ops.bisect_plane(flat, geom=flat.verts[:] + flat.edges[:] + flat.faces[:], dist=1e-7, plane_co=(x_lo + (x_hi - x_lo) * k / m, 0.0, 0.0), plane_no=(1.0, 0.0, 0.0))
        bmesh.ops.triangulate(flat, faces=flat.faces[:])
        body = bmesh.new()
        top = {v: body.verts.new(CC.kpt(v.co.x - x0, v.co.y, R, R, sg)) for v in flat.verts}
        bot = {v: body.verts.new(CC.kpt(v.co.x - x0, v.co.y, R - CC.DOOR, R, sg)) for v in flat.verts}
        for face in flat.faces:
            c = face.calc_center_median()
            body.faces.new([top[v] for v in face.verts]).material_index = skin(c.x - x0, math.pi - c.y / R)
            body.faces.new([bot[v] for v in face.verts][::-1]).material_index = liner
        for e in flat.edges:
            if len(e.link_faces) == 1:
                a_, b_ = e.verts
                body.faces.new([top[a_], top[b_], bot[b_], bot[a_]]).material_index = liner
        flat.free()
        bmesh.ops.recalc_face_normals(body, faces=body.faces[:])
        return body

    out = []
    fittings = bmesh.new()
    for name, sg, outline, hs, ha, hb, deg in leaves(D):
        lf, body = CC.leaf(name, t, outline, hs, (ha, hb), sg)
        a, _, _ = lf.hinge
        a = Vector(a) - Vector((x0, 0.0, 0.0))
        b = a + Vector((hb - ha, 0.0, 0.0))
        # the cockpits' rule: a mover turns LEFT-handed about a -> b. deg is right-handed about +X.
        hinge = (b, a) if deg > 0 else (a, b)
        out.append({"name": name, "bm": tagged(lf.bm, slab(outline, sg)), "hinge": tuple(tuple(round(c, 5) for c in p) for p in hinge), "open_deg": abs(deg)})
        vs = {v: fittings.verts.new(v.co) for v in body.verts}
        for face in body.faces:
            fittings.faces.new([vs[v] for v in face.verts])
        body.free()
    for face in fittings.faces:                             # the body's knuckles and their brackets, beside every leaf's hinge
        face.material_index = CC.mat("leg")
    out.append({"name": "Fittings", "bm": tagged(fittings)})

    # What the gear's fixed pieces hang from: plates from the deck down to the leg's bearing, the brace's fitting and
    # the actuator's anchor (the trial's, in the gear's own frame each side of the piece it carries).
    mounts = bmesh.new()
    up = f["tw"]["longer"]
    for sg in (1, -1):
        for (xa, ya, za), (xb, yb) in (((-0.07, 0.213, 1.20), (0.07, 0.243)), ((-0.07, -0.243, 1.20), (0.07, -0.213)),
                                       ((-0.312, -0.045, 1.326), (-0.252, 0.045)),
                                       ((0.372, 0.030, 0.850), (0.458, 0.050)), ((0.372, -0.050, 0.850), (0.458, -0.030))):
            foot = f["put"](np.array([[xa, ya, za + up], [xb, ya, za + up], [xb, yb, za + up], [xa, yb, za + up]]), sg)
            lo4 = [mounts.verts.new(q) for q in foot]
            hi4 = [mounts.verts.new((q[0], q[1], f["zd"])) for q in foot]
            for quad in (lo4[::-1], hi4, *[(lo4[i], lo4[(i + 1) % 4], hi4[(i + 1) % 4], hi4[i]) for i in range(4)]):
                mounts.faces.new(quad).material_index = CC.mat("frame")
    out.append({"name": "Mounts_in", "bm": tagged(mounts)})

    if lod == "game":
        for name, pts, tris, uv, _ in gear_pieces(D):
            out.append({"name": name, "mesh": (pts, tris, uv), "external": GEAR_MATERIAL})
    return out


def export_extra(spec, stage, json_name):
    """What goes into the part's json beside the pieces, and the file of the gear's poses."""
    import json
    D = spec["D"]
    t, kept, f, cut = fit(D)
    poses = {name: [[round(float(c), 6) for c in m.ravel()] for m in rel] for name, _, _, _, rel in gear_pieces(D)}
    name = json_name.replace(".json", "_gear_poses.json")
    with open(os.path.join(stage, name), "w", encoding="utf-8") as fh:
        json.dump({"what": "for each gear piece, a 4x4 (row by row) for each step from gear down (first) to folded away (last): it takes the piece as "
                           "the part's mesh file holds it to its place at that step, in the part's own frame (+X forward, +Z up, metres)",
                   "steps": len(next(iter(poses.values()))), "pieces": poses}, fh)
    return {"gear": {"kind": "the mod's twist gear (asm_twist), two of it, the right one a mirror image", "material": GEAR_MATERIAL,
                     "written": "down", "poses": name, "scale": f["k"], "leaning out, deg": f["splay"], "leg made longer by, m": f["longer"],
                     "wheel across, m": f["wheel"], "tyre wide, m": f["tyre wide"], "track, m": f["track"], "belly over the ground, m": f["clear"],
                     "ground, z": round(float(f["ground"]), 3),
                     "turning test (trial, review meshes)": f'{kept["test"]["steps"]} steps, {kept["test"]["touches"]} touches',
                     "control (trial)": f'the gear 8 % bigger: {kept["control"]["touches"]} touches',
                     "door cut": {"edges": cut["edges"], "leaves a gear": len(leaves(D)) // 2}}}


def spec(letter, D):
    t, kept, f, cut = fit(D)
    R, Lh, wall = 0.5 * D, M.half_len(D), M.WALL[D]
    x0 = f["x0"]
    if abs((f["x1"] - f["x0"]) - Lh) > 1e-6:
        raise RuntimeError("the trial's half is not as long as the modules' half")
    s = M.common(letter, D, Lh, f"gear half, {D:g} m", f"GearHalf{D:g}", f"MB-{D:g} Gear Half",
                 f"Main landing gear for the lower bay of a {D:g} m frame: two legs that fold aft into the half, wheels {f['wheel']:.2f} m, "
                 f"{f['track']:.2f} m apart, the belly {f['clear']:.2f} m over the ground.")
    openings = []
    for sg in (1, -1):
        b = sg * 0.5 * (cut["top"] + cut["bottom"]) / R        # the opening's middle, round from the keel
        n = Vector((0.0, math.sin(b), -math.cos(b)))
        ex = Vector((1.0, 0.0, 0.0))
        fr = G.Frame((0.0, 0.0, 0.0), ex, n.cross(ex))        # its axis is n: drawn in (x, across the opening), pushed outward
        chain = cut["L"] + cut["U"][::-1]
        pts = [Vector(fr.flat(CC.kpt(x - x0, sv, R, R, sg))) for x, sv in chain]
        # from just inside the bay's wall (so that it cuts the wall and not the deck over it) to well outside the skin
        d0 = min((R - wall) * math.cos(sg * sv / R - b) for _, sv in chain) - 0.03
        openings.append({"name": f"bay{'L' if sg > 0 else 'R'}", "frame": fr, "pts": pts, "d0": d0, "d1": R + 0.15})
    edge = math.degrees(math.acos(M.FLAT / R)) - 0.4
    s.update({
        "trim": [{"co": (0.0, 0.0, -M.FLAT), "no": (0.0, 0.0, 1.0), "name": "seat"}],
        "cabin": (round(f["bx0"] - x0, 5), round(f["bx1"] - x0, 5)), "floor": -R - 1.0, "ceiling": f["zd"], "bay": True,
        "round": (180.0 - edge, 180.0 + edge), "tag": "Landing",
        "scheme": M.scheme_of(D, M.band_of(D, Lh)), "bands": [x for b_ in M.band_of(D, Lh) for x in b_],
        "openings": openings, "extras": extras, "export_extra": export_extra, "inside_px": 240.0,
        "collider_points": wheel_points(D),
        "mass_add": round(2.0 * 190.0 * f["k"] ** 3),      # two gears: about 190 kg for one at its own size (a 0.77 m wheel), by the cube of the scale
        "rings": [round(max(cut["xa"] - x0 - 0.09, 0.07), 3), round(min(cut["xb"] - x0 + 0.09, Lh - 0.07), 3)],
        "strakes": [(180, 0.0, Lh)],
        "connectors": [{"key": "_bay", "pos": (0.5 * Lh, 0.0, -M.FLAT), "rot": (0.0, -0.5 * math.pi, 0.0)}],
    })
    return s
