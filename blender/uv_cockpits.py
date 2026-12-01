"""
Unwraps and packs the cockpits' game meshes. Run in a background Blender WITHOUT --factory-startup
(UVPackmaster is an add-on) on the design file:

    blender -b Cockpits_design.blend --python uv_cockpits.py -- [A B ..]

Writes Cockpits_game_uv.blend beside it, and one picture per sheet (bake_cockpits/<X>_<sheet>_uv.png)
with the share of the sheet that is used.

Two sheets a cockpit, like the mod's large engines:

    outside   Shell, the mover (Canopy or Hatch), Glass, the mover's glass
    inside    Shell_in, the mover's _in, Interior

Seams go where the builder's face tags change (the body is cut into quarters round and a few lengths
along, a window's wall into strips about half a metre long), so nothing closed is left for the unwrap
to squash and no strip is long enough to set the scale of its whole sheet. The interior kit is boxes:
those are unwrapped by angle.

Every island gets the same texel density, then the few that deserve less are shrunk (the back face,
which is against the next part; glass, which is one flat tint). The packer keeps those sizes. The
sheet is 2048 at most (the mod's rule), and 1024 where that already gives the target density.
"""
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import cockpit_geo as G                                # noqa: E402

import cockpit_set as CS                               # noqa: E402

LETTERS = CS.LETTERS

OUT = os.path.join(HERE, f"{CS.STEM}_game_uv.blend")
PICS = os.path.join(HERE, CS.BAKE_DIR)
TARGET = {"outside": 350.0, "inside": 420.0, "kit": 420.0}            # px per metre a sheet should reach before it is allowed to be 1024
SHRINK = {"rear": 0.35, "glass": 0.5}                   # kinds of face that get less density
MARGIN = 8                                              # px at 2048


# A sheet is halved while the smaller one still gives this density. The cockpits: the full target, as they were built.
# A module: 245 outside, which keeps it inside the cockpits' own band (243 to 458 px per metre) and not above it:
# at 2048 the frames came to 622 and 505 px per metre, finer than anything they sit beside.
HALVE_AT = TARGET if not CS.SET else {"outside": 245.0, "inside": 340.0, "kit": 340.0}
SPLIT_UNDER = 300.0                                    # an inside sheet thinner than this (px per metre) gives the kit a sheet of its own


def sheet_of(ob, split=False):
    piece = ob.name.split(": ", 1)[1]
    if piece == "Interior":
        return "kit" if split else "inside"
    return "inside" if piece.endswith("_in") else "outside"


def tags_of(scene):
    return json.loads(scene["cockpit_tags"])


def seam_key(t):
    return tuple(sorted((k, str(v)) for k, v in t.items() if k != "mat"))


def mark_seams(ob, tags):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    lay = bm.faces.layers.int.get("tag")
    piece = ob.name.split(": ", 1)[1]
    for e in bm.edges:
        e.seam = False
        if len(e.link_faces) != 2:
            continue
        a, b = e.link_faces
        if lay is not None and piece != "Interior":
            ta, tb = tags[a[lay]], tags[b[lay]]
            if seam_key(ta) != seam_key(tb):
                e.seam = True
            elif ta["kind"] not in ("skin", "liner", "glass") and a.normal.angle(b.normal, 0.0) > math.radians(50):
                e.seam = True
    uv = bm.loops.layers.uv.get("Bake") or bm.loops.layers.uv.new("Bake")
    for f in bm.faces:                                   # a new map starts with every face over the whole square
        for l in f.loops:
            l[uv].uv = (0.0, 0.0)
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.uv_layers.active = ob.data.uv_layers["Bake"]


STRETCH_MAX = 1.25      # an island's stretch (below) over which its unwrap is taken to have failed


def islands(ob):
    """
    The active UV map's islands: [(face indexes, 3D area, folded share, stretch)]. Stretch: how far the map is from
    keeping shapes, as the ratio of a triangle's greatest to its least scale from 3D to UV (1 = a square stays a
    square), the value 90 % of the island's area is under. Folded: the share of its area mapped mirror-wise.
    """
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    uv = bm.loops.layers.uv.active
    seen, out = set(), []
    for f0 in bm.faces:
        if f0.index in seen:
            continue
        stack, isl = [f0], []
        seen.add(f0.index)
        while stack:
            f = stack.pop()
            isl.append(f)
            for l in f.loops:
                e = l.edge
                if e.seam or len(e.link_faces) != 2:
                    continue
                g = e.link_faces[0] if e.link_faces[1] is f else e.link_faces[1]
                if g.index not in seen:
                    seen.add(g.index)
                    stack.append(g)
        a3, sg, an = [], [], []
        for f in isl:
            ls = list(f.loops)
            for i in range(1, len(ls) - 1):
                p = [np.array(ls[k].vert.co) for k in (0, i, i + 1)]
                q = [np.array(ls[k][uv].uv) for k in (0, i, i + 1)]
                e1, e2 = p[1] - p[0], p[2] - p[0]
                n = np.cross(e1, e2)
                area = 0.5 * np.linalg.norm(n)
                if area < 1e-10:
                    continue
                ex = e1 / np.linalg.norm(e1)
                ey = np.cross(n / np.linalg.norm(n), ex)
                J = np.array([q[1] - q[0], q[2] - q[0]]).T @ np.linalg.inv(np.array([[e1 @ ex, e2 @ ex], [e1 @ ey, e2 @ ey]]))
                s = np.linalg.svd(J, compute_uv=False)
                a3.append(area)
                sg.append(np.sign(np.linalg.det(J)))
                an.append(s[0] / max(s[1], 1e-12))
        if not a3:
            continue
        a3, sg, an = np.array(a3), np.array(sg), np.array(an)
        major = 1.0 if (a3 * sg).sum() >= 0 else -1.0
        order = np.argsort(an)
        cum = np.cumsum(a3[order]) / a3.sum()
        out.append(([f.index for f in isl], float(a3.sum()), float(a3[sg != major].sum() / a3.sum()),
                    float(an[order][min(int(np.searchsorted(cum, 0.90)), len(an) - 1)])))
    bm.free()
    return out


def mend(ob):
    """
    Unwraps again, by the other method, every island the first unwrap got wrong. The angle-based unwrap now and then
    gives a plain strip of a cylinder back sheared to twice its length one way (module H's starboard upper skin,
    2026-11-27: stretch 2.04 where its mirror image on the port side had 1.00). Nothing downstream noticed: the
    island was packed at half the density and its seams and window frames baked smeared. Least-squares conformal
    gets the same island right. -> what it did, for the report.
    """
    did = []
    for faces, area, fold, stretch in islands(ob):
        if area < 0.01 or (fold <= 0.005 and stretch <= STRETCH_MAX):
            continue
        keep = set(faces)
        for p in ob.data.polygons:
            p.select = p.index in keep
        was = [tuple(l.uv) for l in ob.data.uv_layers.active.data]
        bpy.ops.object.select_all(action="DESELECT")
        ob.select_set(True)
        bpy.context.view_layer.objects.active = ob
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_mode(type="FACE")
        bpy.ops.uv.unwrap(method="CONFORMAL", fill_holes=True, correct_aspect=False, margin=0.0)
        bpy.ops.object.mode_set(mode="OBJECT")
        now = next((i for i in islands(ob) if set(i[0]) == keep), None)
        if now is None or (now[2] > fold + 1e-6) or (now[2] <= 0.005 and fold <= 0.005 and now[3] >= stretch):
            for l, u in zip(ob.data.uv_layers.active.data, was):     # no better: the first unwrap stays
                l.uv = u
            now = (faces, area, fold, stretch)
        did.append({"area m2": round(area, 3), "stretch was": round(stretch, 2), "is": round(now[3], 2), "folded % was": round(100 * fold, 1), "is ": round(100 * now[2], 1)})
        if now[2] > 0.005 or now[3] > 1.6:
            raise RuntimeError(f"{ob.name}: an island of {area:.2f} m2 cannot be unwrapped without stretch ({did[-1]})")
    return did


def edit(obs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in obs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = obs[0]
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")


def leave():
    bpy.ops.object.mode_set(mode="OBJECT")


def shrink(ob, tags):
    """Scale the UVs of the faces that deserve less, each connected patch about its own middle."""
    me = ob.data
    lay = me.attributes.get("tag")
    if lay is None:
        return
    uv = me.uv_layers["Bake"].data
    groups = {}
    for p in me.polygons:
        k = tags[lay.data[p.index].value]["kind"]
        if k in SHRINK:
            groups.setdefault((k, tags[lay.data[p.index].value].get("side", "")), []).append(p)
    for (k, _), polys in groups.items():
        # patches: polygons sharing UV corners (a pane each for glass, one disc for the back face)
        loops = [li for p in polys for li in p.loop_indices]
        pts = np.array([uv[li].uv[:] for li in loops])
        if k == "glass":
            parent = {}

            def find(a):
                while parent.get(a, a) != a:
                    a = parent[a]
                return a
            for p in polys:
                keys = [(round(uv[li].uv[0], 5), round(uv[li].uv[1], 5)) for li in p.loop_indices]
                for q in keys[1:]:
                    parent[find(q)] = find(keys[0])
            patches = {}
            for p in polys:
                root = find((round(uv[p.loop_indices[0]].uv[0], 5), round(uv[p.loop_indices[0]].uv[1], 5)))
                patches.setdefault(root, []).extend(p.loop_indices)
            sets = list(patches.values())
        else:
            sets = [loops]
        for ls in sets:
            c = np.mean([uv[li].uv[:] for li in ls], axis=0)
            for li in ls:
                u = np.array(uv[li].uv[:])
                uv[li].uv = tuple(c + (u - c) * SHRINK[k])


def pack(obs):
    edit(obs)
    used = "blender"
    try:
        props = bpy.context.scene.uvpm3_props.default_main_props
        props.pixel_margin_enable = True
        props.pixel_margin = MARGIN
        props.pixel_margin_tex_size = 2048
        props.rotation_enable = True
        props.rotation_step = 5
        props.normalize_scale = False
        props.heuristic_enable = True
        props.heuristic_search_time = 20
        props.advanced_heuristic = True
        props.precision = 1000
        r = bpy.ops.uvpackmaster3.pack(mode_id="pack.single_tile")
        used = "uvpackmaster " + str(r)
    except Exception as ex:                              # the add-on is not there (a factory start), or its engine refused
        print("[uv] UVPackmaster not used:", repr(ex)[:200], flush=True)
        bpy.ops.uv.pack_islands(rotate=True, margin_method="FRACTION", margin=MARGIN / 2048.0, shape_method="CONCAVE", scale=True)
    leave()
    return used


def measure(obs):
    """(share of the square used, px per metre at 2048, bounds of all UVs)."""
    a3 = a2 = 0.0
    lo, hi = np.array([9.0, 9.0]), np.array([-9.0, -9.0])
    for ob in obs:
        me = ob.data
        uv = me.uv_layers["Bake"].data
        for p in me.polygons:
            a3 += p.area
            pts = [uv[li].uv for li in p.loop_indices]
            a2 += 0.5 * abs(sum(pts[i - 1].x * pts[i].y - pts[i].x * pts[i - 1].y for i in range(len(pts))))
            for q in pts:
                lo = np.minimum(lo, (q.x, q.y))
                hi = np.maximum(hi, (q.x, q.y))
    return a2, (math.sqrt(a2 / a3) * 2048.0 if a3 > 0 else 0.0), lo, hi


def density_check(obs):
    """The spread of texel density over the faces (what the unwrap stretched): 5th and 95th percentile against the median."""
    vals = []
    for ob in obs:
        me = ob.data
        uv = me.uv_layers["Bake"].data
        for p in me.polygons:
            pts = [uv[li].uv for li in p.loop_indices]
            a2 = 0.5 * abs(sum(pts[i - 1].x * pts[i].y - pts[i].x * pts[i - 1].y for i in range(len(pts))))
            if p.area > 1e-7 and a2 > 0:
                vals.append(math.sqrt(a2 / p.area))
    v = np.array(vals)
    med = np.median(v)
    return round(float(np.percentile(v, 5) / med), 2), round(float(np.percentile(v, 95) / med), 2)


def picture(obs, path, size=1024):
    """The sheet drawn: every triangle filled, overlaps in red. Returns the share of texels covered twice."""
    cover = np.zeros((size, size), np.uint8)
    for ob in obs:
        me = ob.data
        uv = me.uv_layers["Bake"].data
        me.calc_loop_triangles()
        for t in me.loop_triangles:
            p = np.array([uv[li].uv[:] for li in t.loops]) * size
            x0, y0 = np.floor(p.min(0)).astype(int)
            x1, y1 = np.ceil(p.max(0)).astype(int)
            x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, size - 1), min(y1, size - 1)
            if x1 < x0 or y1 < y0:
                continue
            xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
            d = (p[1, 1] - p[2, 1]) * (p[0, 0] - p[2, 0]) + (p[2, 0] - p[1, 0]) * (p[0, 1] - p[2, 1])
            if abs(d) < 1e-12:
                continue
            a = ((p[1, 1] - p[2, 1]) * (xs - p[2, 0]) + (p[2, 0] - p[1, 0]) * (ys - p[2, 1])) / d
            b = ((p[2, 1] - p[0, 1]) * (xs - p[2, 0]) + (p[0, 0] - p[2, 0]) * (ys - p[2, 1])) / d
            inside = (a >= 0.02) & (b >= 0.02) & (a + b <= 0.98)
            cover[y0:y1 + 1, x0:x1 + 1] += inside.astype(np.uint8)
    img = np.zeros((size, size, 4), np.float32)
    img[..., 3] = 1.0
    img[cover == 0, :3] = 0.06
    img[cover == 1, :3] = (0.55, 0.62, 0.70)
    img[cover >= 2, :3] = (0.95, 0.10, 0.10)
    im = bpy.data.images.new("uv picture", size, size)
    im.pixels.foreach_set(img.ravel())
    im.filepath_raw = path
    im.file_format = "PNG"
    im.save()
    bpy.data.images.remove(im)
    return float((cover >= 2).sum()) / float(max((cover >= 1).sum(), 1))


def show_all():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        lc.collection.hide_viewport = False
        for c in lc.children:
            walk(c)
    walk(bpy.context.view_layer.layer_collection)
    for o in bpy.data.objects:
        o.hide_viewport = False
        o.hide_set(False)


def main(args):
    which = [a for a in args if len(a) == 1 and a in LETTERS] or list(LETTERS)
    scene = bpy.context.scene
    tags = tags_of(scene)
    show_all()                                           # the unwrap and the packer see only what the view layer shows
    os.makedirs(PICS, exist_ok=True)
    report = {}
    for X in which:
        game = [o for o in bpy.data.objects if o.type == "MESH" and o.get("cockpit") == X and o.get("lod") == "game" and not o.get("external")]
        for ob in game:
            mark_seams(ob, tags)
            edit([ob])
            if ob.name.endswith(": Interior") or ob.get("smart_uv"):
                bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=0.0, area_weight=0.0, scale_to_bounds=False)
            else:
                bpy.ops.uv.unwrap(method="ANGLE_BASED", fill_holes=True, correct_aspect=False, margin=0.0)
            leave()
            if not (ob.name.endswith(": Interior") or ob.get("smart_uv")):
                mended = mend(ob)
                if mended:
                    print(f"[uv] {ob.name}: unwrapped again, conformal: {mended}", flush=True)
        # the inside first, on one sheet: if that comes out too thin, the kit gets its own (two sheets before a 4096)
        split = False
        probe = [o for o in game if sheet_of(o) == "inside"]
        if probe:                                           # a part with no cabin has no inside sheet
            edit(probe)
            bpy.ops.uv.average_islands_scale()
            leave()
            pack(probe)
            if measure(probe)[1] < SPLIT_UNDER:
                split = True
        for sheet in ("outside", "inside", "kit"):
            obs = [o for o in game if sheet_of(o, split) == sheet]
            if not obs:
                continue
            edit(obs)
            bpy.ops.uv.average_islands_scale()
            leave()
            for ob in obs:
                shrink(ob, tags)
            used = pack(obs)
            share, ppm, lo, hi = measure(obs)
            if share < 0.05 or lo.min() < -1e-3 or hi.max() > 1.0 + 1e-3:
                raise RuntimeError(f"{X} {sheet}: a sheet that cannot be right (share {share:.3f}, UVs from {lo} to {hi})")
            res = 2048                                      # the smallest sheet that still gives the density wanted (a frame needs 512, a cockpit 2048)
            want = HALVE_AT[sheet]
            if sheet != "outside":                          # a part may ask less of its inside (a gear bay is not a cabin)
                want = min([want] + [float(o["inside_px"]) for o in obs if o.get("inside_px")])
            while res > 512 and ppm * (res // 2) / 2048.0 >= want:
                res //= 2
            name = f"{X}_{sheet}"
            twice = picture(obs, os.path.join(PICS, f"{name}_uv.png"))
            for ob in obs:
                ob["sheet"] = name
                ob["sheet_res"] = res
                ob["px_per_m"] = round(ppm * res / 2048.0, 1)
            report[name] = {"packer": used, "used %": round(100 * share, 1), "overlap %": round(100 * twice, 2), "sheet": res,
                            "px per m": round(ppm * res / 2048.0), "density spread (5%, 95%)": density_check(obs),
                            "triangles": sum(len(o.data.polygons) for o in obs)}
            print("[uv]", name, report[name], flush=True)
    bpy.ops.wm.save_as_mainfile(filepath=OUT)
    return report


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    RESULT = main(argv)
    print("uv:", json.dumps(RESULT))
