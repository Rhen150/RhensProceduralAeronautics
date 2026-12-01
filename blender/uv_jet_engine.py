"""
UVs for the jet engines' and intakes' game meshes. Run in a background Blender on the design file:

    blender --background JetEngine_design.blend --python uv_jet_engine.py [-- --only hybrid,combined_small]

With --only, just those sheets are laid out. Every other sheet keeps the layout it has in
JetEngine_game_uv.blend, copied across corner for corner and checked against the stamp its textures
were baked on: a new engine must not cost every finished engine a new bake (the packer is given 45
seconds and does not find the same layout twice).

(without --factory-startup, or UVPackmaster is not there). It never saves over the design file: the
result goes to JetEngine_game_uv.blend beside it, with a drawing of every sheet and a report,
JetEngine_game_uv.json.

One sheet per engine, and one for the four intakes. Every mesh is unwrapped once, however many
copies of it the engine draws (sixteen petals share one patch). A mesh gets a UV map "Bake":

  1. seams on every hard edge (over 50 degrees), on open edges, and along the line every lathe-made
     skin starts from (local z = 0, y > 0), so a casing unrolls as a rectangle;
  2. an angle-based unwrap;
  3. faces that came out crushed (a small tube with no hard edge has no seam to open along) are
     laid out again by Smart UV Project at 66 degrees;
  4. every island is scaled to its true size in metres, times the density its part is given: the
     engine inside the casing gets 0.6 of the outside's, since it is seen only through the nozzle,
     the intake, or a hole.

Then the whole engine is packed on one sheet, by UVPackmaster where it is installed, and the script
measures what it got: pixels per metre on a 2048 sheet, the share of the sheet used, the share of
pixels claimed twice, and the stretch.
"""
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
SHEET = 2048
TARGET = 350.0                 # stock KSA's pixels per metre
MARGIN = 4                     # pixels between islands at SHEET
GROUPS = {"turbojet": ("Game turbojet: ",), "turbofan": ("Game turbofan: ",), "combined": ("Game combined: ",),
          "bigjet_outside": ("Game large: ",), "bigjet_inside": ("Game large: ",), "intakes": ("Game intake: ",),
          "combined_small": ("Game combined small: ",), "combined_large_outside": ("Game combined large: ",),
          "combined_large_inside": ("Game combined large: ",), "hybrid": ("Game hybrid: ",),
          "combined_huge_outside": ("Game combined huge: ",), "combined_huge_inside": ("Game combined huge: ",)}
ONLY = [s for s in (sys.argv[sys.argv.index("--only") + 1] if "--only" in sys.argv else "").split(",") if s]
# The large engine is 2 m across and 9 m long: on one sheet it got 129 pixels a metre. It takes two,
# what is seen from outside and what is inside the casing, before it would take a 4096.
SPLIT = {"bigjet_outside": False, "bigjet_inside": True, "combined_large_outside": False, "combined_large_inside": True,
         "combined_huge_outside": False, "combined_huge_inside": True}
INSIDE = ("core", "exhaust", "burner", "liner", "bell")          # words in a part's name that put it inside the casing
INSIDE_DENSITY = 0.6


def inside(name):
    part = name.split(": ", 1)[1].lower()
    if "nozzle" in part or "casing" in part or "intake" in name.lower():
        return False
    return any(w in part for w in INSIDE)


def density(name):
    return INSIDE_DENSITY if inside(name) else 1.0


CURSOR = [0.0]                 # where the next island is set down before packing


def sheet_objects(game, name):
    """The game pieces on one sheet, one object for each different mesh, in the collection's order."""
    seen, out = set(), []
    for ob in game.objects:
        if ob.type != "MESH" or not ob.name.startswith(GROUPS[name]) or not len(ob.data.polygons):
            continue
        if name in SPLIT and inside(ob.name) != SPLIT[name]:
            continue
        if ob.data.name not in seen:
            seen.add(ob.data.name)
            out.append(ob)
    return out


def layout_stamp(game, name):
    """
    A fingerprint of a sheet's layout: every piece's "Bake" texture coordinates, in order. The bake
    writes it beside the textures and the export writes it into jets.json; tools/gen_jet_xml.py
    refuses to go on if the two differ. They differed once (2026-11-24): a bake died without saving
    its file, the export read an older file with an older layout, and every piece in the game drew
    the wrong patch of its texture, with nothing anywhere saying so.
    """
    import hashlib
    h = hashlib.md5()
    # By the piece's object name, not its mesh's: a rebuild in a file that still holds an older copy
    # of a mesh names the new one "... .002", and the same layout then had a different stamp.
    for ob in sorted(sheet_objects(game, name), key=lambda o: o.name):
        layer = ob.data.uv_layers.get("Bake") or ob.data.uv_layers.get("UVMap")
        h.update(ob.name.encode())
        if layer is not None:
            h.update(("".join(f"{d.uv[0]:.4f},{d.uv[1]:.4f};" for d in layer.data)).encode())
    return h.hexdigest()


def islands_of(bm, uv):
    """Faces grouped into UV islands: faces sharing an edge whose two ends have the same UVs on both sides."""
    seen, out = set(), []
    for f0 in bm.faces:
        if f0.index in seen:
            continue
        stack, isle = [f0], []
        seen.add(f0.index)
        while stack:
            f = stack.pop()
            isle.append(f)
            for lp in f.loops:
                for other in lp.edge.link_loops:
                    g = other.face
                    if g.index in seen or g is f:
                        continue
                    # the two loops on this edge run opposite ways
                    a0, a1 = lp[uv].uv, lp.link_loop_next[uv].uv
                    b0, b1 = other.link_loop_next[uv].uv, other[uv].uv
                    if (a0 - b0).length < 1e-6 and (a1 - b1).length < 1e-6:
                        seen.add(g.index)
                        stack.append(g)
        out.append(isle)
    return out


def uv_area(f, uv):
    p = [lp[uv].uv for lp in f.loops]
    return abs(sum(p[i].x * p[(i + 1) % len(p)].y - p[(i + 1) % len(p)].x * p[i].y for i in range(len(p)))) / 2.0


# How big a sheet's engine is beside the 1 m engines the cutting rules below were written on. The
# half-size dual mode keeps full rings up to 1.6 m round like the rest, but on its sheet those are
# twice the size: a third of the sheet went to rings with nothing inside them, 65 % used (2026-11-24).
SPAN = {"combined_small": 0.5}


def unwrap(ob, weight, hard_angle=50.0, span=1.0):
    """Steps 1 to 4 for one mesh. Returns (islands, faces laid out again, share of area laid out again)."""
    me = ob.data
    while me.uv_layers:
        me.uv_layers.remove(me.uv_layers[0])
    me.uv_layers.new(name="Bake")
    bm = bmesh.new()
    bm.from_mesh(me)
    uv = bm.loops.layers.uv["Bake"]
    for f in bm.faces:
        for lp in f.loops:
            lp[uv].uv = (0.0, 0.0)              # a new map starts with every face over the whole square
    # The longest island sets the scale of the whole sheet, so long strips are cut: a skin over 1.6 m
    # round is opened on the far side too, one over 3.2 m into quarters, and one over 4 m long is
    # cut across at the ring nearest every 3 m.
    ws0 = abs(ob.matrix_world.to_scale()[0])
    xs = [v.co.x for v in bm.verts]
    rings = sorted({round(e.verts[0].co.x, 5) for e in bm.edges if abs(e.verts[0].co.x - e.verts[1].co.x) < 1e-6})
    cuts = set()
    if xs and (max(xs) - min(xs)) * ws0 > 4.0 * span and rings:
        n_cut = int((max(xs) - min(xs)) * ws0 / (3.0 * span))
        for i in range(1, n_cut + 1):
            want = min(xs) + (max(xs) - min(xs)) * i / (n_cut + 1)
            cuts.add(min(rings, key=lambda r: abs(r - want)))
    # A lathe-made part that stands off the engine's axis, or was turned on its way into place (one of
    # the four bells), has no edge on that line. It is opened along its own busiest meridian: the angle, about the middle of its own
    # bounds, that most of its lengthwise edges lie at.
    ys, zs = [v.co.y for v in bm.verts], [v.co.z for v in bm.verts]
    yc, zc = (min(ys) + max(ys)) / 2.0, (min(zs) + max(zs)) / 2.0
    own = set()
    on_line = any(all(abs(v.co.z) < 1e-5 and v.co.y > 1e-4 for v in e.verts) for e in bm.edges)
    if math.hypot(yc, zc) > 0.02 or not on_line:
        bins = {}
        for e in bm.edges:
            a, b = e.verts[0].co, e.verts[1].co
            ra, rb = math.hypot(a.y - yc, a.z - zc), math.hypot(b.y - yc, b.z - zc)
            if ra < 1e-4 or rb < 1e-4:
                continue
            ta, tb = math.atan2(a.z - zc, a.y - yc), math.atan2(b.z - zc, b.y - yc)
            if abs(math.atan2(math.sin(ta - tb), math.cos(ta - tb))) < 1e-3:
                bins.setdefault(round(ta, 2), []).append(e.index)
        if bins:
            own = set(max(bins.values(), key=len))
    for e in bm.edges:
        hard = len(e.link_faces) != 2 or e.calc_face_angle(0.0) > math.radians(hard_angle) or e.index in own
        a, b = e.verts[0].co, e.verts[1].co
        girth = math.tau * min(math.hypot(a.y, a.z), math.hypot(b.y, b.z)) * ws0
        start = abs(a.z) < 1e-5 and abs(b.z) < 1e-5 and a.y > 1e-4 and b.y > 1e-4
        far = girth > 1.6 * span and abs(a.z) < 1e-5 and abs(b.z) < 1e-5 and a.y < -1e-4 and b.y < -1e-4
        quarter = girth > 3.2 * span and abs(a.y) < 1e-5 and abs(b.y) < 1e-5 and a.z * b.z > 1e-8
        across = abs(a.x - b.x) < 1e-6 and round(a.x, 5) in cuts
        e.seam = hard or start or far or quarter or across
    bm.to_mesh(me)
    bm.free()

    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.reveal()
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.unwrap(method="ANGLE_BASED", margin=0.001)
    bm = bmesh.from_edit_mesh(me)
    uv = bm.loops.layers.uv["Bake"]
    bm.faces.ensure_lookup_table()
    bad = set()
    for isle in islands_of(bm, uv):
        a3, a2 = sum(f.calc_area() for f in isle), sum(uv_area(f, uv) for f in isle)
        if a3 <= 0.0:
            continue
        if a2 < 1e-10:
            bad.update(f.index for f in isle)
            continue
        k = a2 / a3
        for f in isle:
            fa = f.calc_area()
            r = uv_area(f, uv) / fa / k if fa > 1e-12 else 1.0
            if r < 0.45 or r > 2.2:
                bad.add(f.index)
            else:
                # a face squashed one way and stretched the other keeps its area: look at its edges too
                s = [(lp[uv].uv - lp.link_loop_next[uv].uv).length / max(lp.edge.calc_length(), 1e-9) / math.sqrt(k) for lp in f.loops if lp.edge.calc_length() > 1e-6]
                if s and (min(s) < 0.4 or max(s) > 2.5):
                    bad.add(f.index)
    total = sum(f.calc_area() for f in bm.faces)
    bad_area = sum(bm.faces[i].calc_area() for i in bad)
    if bad:
        for f in bm.faces:
            f.select = f.index in bad
        bmesh.update_edit_mesh(me)
        bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.0, scale_to_bounds=False)
        bm = bmesh.from_edit_mesh(me)
        uv = bm.loops.layers.uv["Bake"]
    # every island to its true size, in metres, times its density
    ws = abs(ob.matrix_world.to_scale()[0])
    count = 0
    for isle in islands_of(bm, uv):
        a3, a2 = sum(f.calc_area() for f in isle), sum(uv_area(f, uv) for f in isle)
        if a2 < 1e-12 or a3 <= 0.0:
            continue
        count += 1
        s = math.sqrt(a3 / a2) * ws * weight
        loops = [lp for f in isle for lp in f.loops]
        cx = sum(lp[uv].uv.x for lp in loops) / len(loops)
        cy = sum(lp[uv].uv.y for lp in loops) / len(loops)
        # Scaled up to metres about its own middle, an island lands on its neighbours, and two equal
        # halves of one ring came out of the packer laid on each other. So each island is set down
        # clear of every other, in one long row, before the packer sees it.
        pts = [((lp[uv].uv.x - cx) * s, (lp[uv].uv.y - cy) * s) for lp in loops]
        x0, y0 = min(p[0] for p in pts), min(p[1] for p in pts)
        for lp, p in zip(loops, pts):
            lp[uv].uv = (p[0] - x0 + CURSOR[0], p[1] - y0)
        CURSOR[0] += max(p[0] for p in pts) - x0 + 0.05
    for f in bm.faces:
        f.select = True
    bmesh.update_edit_mesh(me)
    bpy.ops.object.mode_set(mode="OBJECT")
    return count, len(bad), bad_area / total if total else 0.0


def pack(obs):
    """All the group's meshes on one sheet, one uniform scale. Returns the packer used."""
    bpy.ops.object.select_all(action="DESELECT")
    for ob in obs:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = obs[0]
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    used = "Blender"
    try:
        mp = bpy.context.scene.uvpm3_props.default_main_props
        mp.pixel_margin_enable = True
        mp.pixel_margin = MARGIN
        mp.pixel_margin_tex_size = SHEET
        mp.rotation_enable = True
        mp.rotation_step = 5
        mp.normalize_scale = False
        mp.heuristic_enable = True
        mp.heuristic_search_time = 45
        mp.advanced_heuristic = True
        mp.precision = 1000
        bpy.ops.uvpackmaster3.pack(mode_id="pack.single_tile")
        used = "UVPackmaster"
    except Exception as e:                                       # not installed, or it will not run here
        print("UVPackmaster not used:", repr(e)[:200])
        bpy.ops.uv.pack_islands(rotate=True, rotate_method="CARDINAL", scale=True, margin_method="FRACTION", margin=MARGIN / SHEET, shape_method="CONCAVE")
    bpy.ops.object.mode_set(mode="OBJECT")
    return used


def measure(name, obs, weights):
    """What the packed sheet is worth, and a drawing of it."""
    n = 1024
    grid = np.zeros((n, n), dtype=np.uint8)
    ratios, stretch, outside, each = [], [], 0, {}
    for ob in obs:
        me = ob.data
        ws = abs(ob.matrix_world.to_scale()[0]) * weights[me.name]
        uvs = np.array([d.uv[:] for d in me.uv_layers["Bake"].data])
        if len(uvs) and (uvs.min() < -1e-4 or uvs.max() > 1 + 1e-4):
            outside += 1
        for p in me.polygons:
            li = list(p.loop_indices)
            q = uvs[li]
            co = [me.vertices[me.loops[i].vertex_index].co for i in li]
            per = []
            for i in range(len(li)):
                d3 = (co[i] - co[(i + 1) % len(li)]).length * ws
                if d3 > 1e-5:
                    per.append(float(np.linalg.norm(q[i] - q[(i + 1) % len(li)])) / d3)
            if per:
                ratios.append(float(np.median(per)))
                stretch.append(max(per) / max(min(per), 1e-9))
                each.setdefault(ob.name, []).append(stretch[-1])
            for i in range(1, len(li) - 1):                       # draw the face, a triangle at a time
                a, b, c = q[0] * n, q[i] * n, q[i + 1] * n
                x0, x1 = int(max(min(a[0], b[0], c[0]), 0)), int(min(max(a[0], b[0], c[0]) + 1, n))
                y0, y1 = int(max(min(a[1], b[1], c[1]), 0)), int(min(max(a[1], b[1], c[1]) + 1, n))
                if x1 <= x0 or y1 <= y0:
                    continue
                X, Y = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
                den = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
                if abs(den) < 1e-12:
                    continue
                l1 = ((b[1] - c[1]) * (X - c[0]) + (c[0] - b[0]) * (Y - c[1])) / den
                l2 = ((c[1] - a[1]) * (X - c[0]) + (a[0] - c[0]) * (Y - c[1])) / den
                inside = (l1 >= 0) & (l2 >= 0) & (l1 + l2 <= 1)
                grid[y0:y1, x0:x1] += inside.astype(np.uint8)
    # A face is drawn a triangle at a time, so pixels on a shared edge can count twice: an overlap
    # is a pixel claimed three times or more, or twice well inside both.
    used = float((grid > 0).mean())
    twice = float((grid > 2).mean())
    px = SHEET * float(np.median(ratios)) if ratios else 0.0
    img = bpy.data.images.new(f"sheet {name}", n, n, alpha=False)
    rgb = np.zeros((n, n, 4), dtype=np.float32)
    rgb[..., 3] = 1.0
    rgb[grid == 0, :3] = 0.08
    rgb[(grid > 0) & (grid <= 2), :3] = 0.85
    rgb[grid > 2] = (1.0, 0.1, 0.1, 1.0)
    img.pixels.foreach_set(rgb.ravel())
    img.filepath_raw = os.path.join(HERE, f"JetEngine_uv_sheet_{name}.png")
    img.file_format = "PNG"
    img.save()
    return {"pixels per metre at 2048": round(px, 1), "sheet used %": round(100 * used, 1), "claimed more than once %": round(100 * twice, 2),
            "stretch, 95th percentile": round(float(np.percentile(stretch, 95)), 2) if stretch else 0.0,
            "stretch, worst": round(float(max(stretch)), 2) if stretch else 0.0, "meshes outside the sheet": outside,
            "most stretched meshes (95th percentile)": sorted(((round(float(np.percentile(v, 95)), 2), k) for k, v in each.items()), reverse=True)[:3], "drawing": os.path.basename(img.filepath_raw)}      # the name only: it stands beside this script, and a full path names the machine


# Engines that are another engine at a different scale wear its sheet: piece for piece the same mesh,
# so the same layout, and no sheet or bake of their own. (The hybrid at half and at twice the size.)
SHARE = {"Game hybrid small: ": "Game hybrid: ", "Game hybrid large: ": "Game hybrid: ", "Game hybrid huge: ": "Game hybrid: ",
         "Game large 3m: ": "Game large: "}      # and the 3 m turbojet wears the 2 m one's (the 3 m dual mode has seven bells: its own sheets)


def share_layouts(game):
    """Gives every piece of a scaled engine (SHARE) its counterpart's "Bake" coordinates, corner for corner. Returns how many."""
    done = 0
    for ob in game.objects:
        for mine, theirs in SHARE.items():
            if ob.type != "MESH" or not ob.name.startswith(mine) or not len(ob.data.polygons):
                continue
            src = bpy.data.objects.get(theirs + ob.name[len(mine):])
            if src is None:
                raise RuntimeError(f"'{ob.name}' has no counterpart '{theirs + ob.name[len(mine):]}' to take its layout from")
            if src.data is ob.data:
                continue                                 # one mesh between them already (a hand-made master)
            layer = src.data.uv_layers.get("Bake")
            if layer is None or len(src.data.loops) != len(ob.data.loops):
                raise RuntimeError(f"'{ob.name}' is not the same mesh as '{src.name}': it cannot wear its layout")
            uv = np.empty(2 * len(src.data.loops), dtype=np.float32)
            layer.data.foreach_get("uv", uv)
            to = ob.data.uv_layers.get("Bake") or ob.data.uv_layers.new(name="Bake")
            to.data.foreach_set("uv", uv)
            ob.data.uv_layers.active = to
            done += 1
    return done


def keep(game, names):
    """
    The layouts of the sheets not being laid out again, from JetEngine_game_uv.blend: each mesh's
    "Bake" coordinates copied corner for corner. Refuses if a mesh is missing there, has changed, or
    ends up with a layout other than the one its textures were baked on.
    """
    # Read by a second Blender run on that file (dump, below), not through the library loader: loaded
    # into a file that already has things of the same names, what the loader hands back could not be
    # read at all (Blender 5.2: KeyError on the first touch, appended or linked).
    import subprocess
    kept = os.path.join(HERE, "bake_jet", "kept_layouts.npz")
    subprocess.run([bpy.app.binary_path, "--background", os.path.join(HERE, "JetEngine_game_uv.blend"), "--python", os.path.abspath(__file__), "--", "--dump", kept],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    was = np.load(kept)
    for name in names:
        for ob in sheet_objects(game, name):
            me = ob.data
            if ob.name not in was.files:
                raise RuntimeError(f"'{ob.name}' is not in JetEngine_game_uv.blend, so its sheet needs laying out, not keeping")
            uv = was[ob.name]
            if len(uv) != 2 * len(me.loops):
                raise RuntimeError(f"'{ob.name}' has changed since it was laid out ({len(uv) // 2} corners then, {len(me.loops)} now): its sheet needs laying out and baking again")
            mine = me.uv_layers.get("Bake") or me.uv_layers.new(name="Bake")
            mine.data.foreach_set("uv", uv)
            me.uv_layers.active = mine
    for name in names:
        stamp = os.path.join(HERE, "bake_jet", f"ProcAeroParts_Jet_{name}_layout.txt")
        if os.path.exists(stamp) and open(stamp, encoding="utf-8").read().strip() != layout_stamp(game, name):
            raise RuntimeError(f"sheet '{name}': the layout kept is not the one its textures were baked on")


def main():
    report = {}
    game = bpy.data.collections["Jet engine game"]
    bpy.context.scene.frame_set(1)
    if bpy.context.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    # The unwrap and the packer are operators: they only see what the view layer shows. The design
    # file is left with this collection hidden when the baked copies are the ones on show, and four
    # new sheets then came out with no islands and nothing on them, without a word (2026-11-24).
    game.hide_viewport = False

    def show(lc):
        if lc.collection == game:
            lc.exclude = lc.hide_viewport = False
            return True
        return any(show(c) for c in lc.children)
    if not show(bpy.context.view_layer.layer_collection):
        raise RuntimeError("the collection 'Jet engine game' is not in this view layer")
    for ob in game.objects:
        ob.hide_viewport = False
        ob.hide_set(False)
    if ONLY:
        keep(game, [name for name in GROUPS if name not in ONLY])
        old = os.path.join(HERE, "JetEngine_game_uv.json")
        if os.path.exists(old):
            report = json.load(open(old, encoding="utf-8"))
    for name, prefixes in GROUPS.items():
        if ONLY and name not in ONLY:
            continue
        unique, weights = {}, {}
        for ob in game.objects:
            if name in SPLIT and inside(ob.name) != SPLIT[name]:
                continue
            if ob.type == "MESH" and ob.name.startswith(prefixes) and len(ob.data.polygons) and ob.data.name not in unique:
                unique[ob.data.name] = ob
                weights[ob.data.name] = density(ob.name)
        obs = list(unique.values())
        isles = again = 0
        worst_again = (0.0, "")
        for ob in obs:
            # a hand-made intake is all soft curves: cut it at gentler edges, or most of it has no seam to open along
            c, b, share = unwrap(ob, 1.0 if name in SPLIT else weights[ob.data.name], 28.0 if ob.data.name in ("Chin intake", "Ramp intake") else 50.0, SPAN.get(name, 1.0))
            isles += c
            again += b
            if share > worst_again[0]:
                worst_again = (share, ob.name)
        used = pack(obs)
        report[name] = {"meshes": len(obs), "islands": isles, "faces laid out again by Smart UV Project": again,
                        "most of one mesh laid out again": f"{100 * worst_again[0]:.0f} % of '{worst_again[1]}'", "packer": used}
        if name in SPLIT:
            weights = {k: 1.0 for k in weights}
        report[name].update(measure(name, obs, weights))
        print(name, report[name])
        if not isles or report[name]["sheet used %"] < 30.0:
            raise RuntimeError(f"sheet '{name}' came out with {isles} islands on {report[name]['sheet used %']} % of the sheet: not saved")
    print("shared layouts:", share_layouts(game))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "JetEngine_game_uv.blend"), copy=True)
    with open(os.path.join(HERE, "JetEngine_game_uv.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, indent=1)
    return report


def dump(path):
    """Every game piece's "Bake" coordinates, by object name, to a file: for keep(), run on JetEngine_game_uv.blend."""
    out = {}
    for ob in bpy.data.collections["Jet engine game"].objects:
        layer = ob.data.uv_layers.get("Bake") if ob.type == "MESH" else None
        if layer is not None:
            uv = np.empty(2 * len(ob.data.loops), dtype=np.float32)
            layer.data.foreach_get("uv", uv)
            out[ob.name] = uv
    np.savez(path, **out)


if __name__ == "__main__":
    if "--dump" in sys.argv:
        dump(sys.argv[sys.argv.index("--dump") + 1])
    else:
        RESULT = main()
