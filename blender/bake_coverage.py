"""
Shows what a bake did NOT reach, in loud colours, the way a texturing program marks unmatched areas. Asked for by the
owner, 2026-11-28: "can you make something to show high contrast on areas that aren't included in the cage? ... then
use that to confirm there are no areas that are getting missed".

    blender -b --factory-startup Cockpits_game_uv.blend --python bake_coverage.py -- A [--threads 6]      one part's maps and numbers
    blender -b --factory-startup --python bake_coverage.py -- --overview Bake_coverage_v1.blend [letters]  every part, to look at
    (modules: PROCAERO_SET=<letter> and Module_<X>_game_uv.blend for the first; the second takes all 22 by itself)
    tools/bake_coverage.sh runs both.

Changes nothing: no texture of the part, no mesh, no file of the pipeline. Writes into <bake folder>/coverage/.

WHY. A bake can lose things without any sign of it in the result:

  * A ray that meets nothing leaves no trace. Blender drops such a texel from the island (object_bake_api: "if it
    fails mask out the original pixel array") and then the PADDING paints it from its neighbours, so a strip the bake
    never saw comes out as a smear of whatever lies beside it. Only holes wider than the padding stay at the fill
    colour (tools/fill_bake_holes.py counts those; they are the small part).
  * Detail that stands higher than the cage is never met: every ray starts below it.
  * Where the cage is cut apart along a sharp edge (bake_cockpits.joined), a wedge above every outward corner belongs
    to no face's rays.
  * A ray can pass what it was meant for and meet something behind it.

TWO VIEWS, both from the bake's own groups, cage, reach and ray length (bake_cockpits.groups_of, joined, reach_of):

  THE GAME MESH: every texel of every island is asked what its ray met, with Blender's own baker (the same rays as
  the real bake: selected to active, the same cage, twice the sheet's size, no padding). Four small emission bakes a
  group: what the ray met, as the normal and the place of the surface it met; and the game mesh's own normal and place.
      red      HOLE     no ray met anything, in a patch at least 1.5 texels across, with no source beside it. In the
                        part's textures these texels are copies of a neighbour: this is the colour to look for.
      dark red PAST THE END  no ray met anything because the game face runs a little past the end of its source: a
                        hairline one texel wide along an edge (the two meshes' outlines differ by up to 1.2 mm), or a
                        patch whose nearest source lies within PAST and beside it, not over or under it (the square
                        corner of a game box against the round corner of its source). The neighbour's value is the
                        right one for such a texel, and that is what the padding gives it.
      orange   BEHIND   the ray met a face from behind (more than BACK degrees past edge on).
      yellow   FAR      what it met lies more than FAR_UNDER under the game mesh or FAR_OVER above it.
      grey     met, shown as the part's own albedo in grey so that one can see where one is.
  -> <id>_<sheet>_coverage.png (the sheet's size; a texel is marked if any of its four rays is), <X>_coverage.json

  THE BAKE SOURCE: every face of the detailed model is asked whether a ray of the game mesh can meet it. A point is
  followed back to the place on the game mesh whose ray runs through it (the ray from the cage to the game mesh,
  found by stepping), and then:
      red      OUTSIDE  above the cage: the ray starts under it.
      orange   GAP      on no ray at all: in the wedge between two cut-apart cage faces, or off the mesh's edge.
      magenta  NOWHERE  no game mesh within reach of it.
      blue     DEEP     in sight down the ray but past where the ray stops.
      dark     hidden behind other detail (as it should be), light grey: met.
  A source shared by several groups (the outside detail lies across the door's cut) counts as met if any group meets it.
  -> <X>_coverage.npz (a class a face corner), numbers in <X>_coverage.json

READING IT. The numbers print as texels and as square centimetres, with the places (in the part's own metres, 5 cm
cells) of the largest patches, so a fault can be found without a picture. docs/parts/23_modules.md, "Bake coverage",
has what it found the first time and what is expected to stay (a part's hidden joining faces, for one).
"""
import json
import os
import sys
import time

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.interpolate import poly_3d_calc

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import bake_cockpits as B                               # noqa: E402
import cockpit_set as CS                                # noqa: E402

OUT = os.path.join(HERE, CS.BAKE_DIR, "coverage")
SCALE = 0.05                    # a place is baked as (metres from the part's root) x SCALE + 0.5: 10 m either way
BACK = -0.25                    # cosine between the game face's normal and the met face's below which it was met from behind
FAR_UNDER, FAR_OVER = 0.015, 0.002   # metres under / over the game mesh (over: plus the piece's reach) before a hit is called far
PAST = 0.010                    # how far past the end of its source a game face may run and still be "past the end", not a hole
CELL = 0.05

MET, HIDDEN, DEEP, OUTSIDE, GAP, NOWHERE = range(6)
NAMES = ("met", "hidden", "deep", "outside", "gap", "nowhere")
SRC_COLOUR = ((0.30, 0.30, 0.30, 1), (0.03, 0.03, 0.04, 1), (0.0, 0.2, 1.0, 1), (1.0, 0.0, 0.0, 1), (1.0, 0.35, 0.0, 1), (1.0, 0.0, 1.0, 1))


def log(*a):
    print("[cover]", *a, flush=True)


def emission(name, origin):
    """A material that glows with the surface's normal or its place; -> (material, its image node, switch(what))."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    mad = nt.nodes.new("ShaderNodeVectorMath")
    mad.operation = "MULTIPLY_ADD"
    img = nt.nodes.new("ShaderNodeTexImage")
    nt.nodes.active = img
    nt.links.new(mad.outputs["Vector"], em.inputs["Color"])
    nt.links.new(em.outputs[0], out.inputs["Surface"])

    def switch(what):
        for l in list(mad.inputs[0].links):
            nt.links.remove(l)
        if what == "normal":
            nt.links.new(geo.outputs["True Normal"], mad.inputs[0])
            mad.inputs[1].default_value = (0.5, 0.5, 0.5)
            mad.inputs[2].default_value = (0.5, 0.5, 0.5)
        else:
            nt.links.new(geo.outputs["Position"], mad.inputs[0])
            mad.inputs[1].default_value = (SCALE, SCALE, SCALE)
            mad.inputs[2].default_value = tuple(0.5 - c * SCALE for c in origin)
    return m, img, switch


def read(img):
    a = np.empty(img.size[0] * img.size[1] * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(img.size[1], img.size[0], 4)[..., :3]


def soup(obs, dg):
    """World-space triangles of some objects as they are baked; -> BVH."""
    verts, tris = [], []
    for ob in obs:
        ev = ob.evaluated_get(dg)
        me = ev.to_mesh()
        me.calc_loop_triangles()
        base, M = len(verts), ob.matrix_world
        verts.extend(M @ v.co for v in me.vertices)
        tris.extend(tuple(base + i for i in lt.vertices) for lt in me.loop_triangles)
        ev.to_mesh_clear()
    return BVHTree.FromPolygons(verts, tris, epsilon=0.0)


def samples_of(ob):
    """
    A bake source's test points, by TRIANGLE: one near each corner (15 % of the way to the triangle's middle) and one in
    its middle. -> (points, the area each stands for, what each belongs to: a face corner's index, or -1 - the face's
    index for a middle). By triangle and not by face: a door's jamb is one face in the shape of a ring, its "middle" is
    in the doorway, and every point taken toward it hung in the air (the first run called 900 cm2 of sound jamb unmet).
    """
    me, M = ob.data, ob.matrix_world
    me.calc_loop_triangles()
    pts, area, ref = [], [], []
    for lt in me.loop_triangles:
        vs = [M @ me.vertices[i].co for i in lt.vertices]
        c = (vs[0] + vs[1] + vs[2]) / 3.0
        share = lt.area / 4.0
        for v, li in zip(vs, lt.loops):
            pts.append(v + (c - v) * 0.15)
            area.append(share)
            ref.append(li)
        pts.append(c)
        area.append(share)
        ref.append(-1 - lt.polygon_index)
    return pts, np.array(area, np.float64), np.array(ref, np.int64)


def classify(P, lowbvh, tris, lv, cv, srcbvh, max_ray, near):
    """Can a ray of this group's game mesh meet the point P of a bake source?"""
    r = lowbvh.find_nearest(P, near)
    if r[0] is None:
        return NOWHERE
    Q, fi = r[0], r[2]
    e = None
    for _ in range(8):                                   # step to the place whose ray (cage -> game mesh) runs through P
        a, b, c = tris[fi]
        w = poly_3d_calc((lv[a], lv[b], lv[c]), Q)
        C = cv[a] * w[0] + cv[b] * w[1] + cv[c] * w[2]
        d = Q - C
        if d.length < 1e-9:
            return GAP
        d.normalize()
        t = (P - C).dot(d)
        e = P - (C + d * t)
        if e.length < 2e-4:
            break
        r = lowbvh.find_nearest(Q + e, near)
        if r[0] is None:
            return GAP
        Q, fi = r[0], r[2]
    if e.length > 1e-3:
        return GAP
    if t < -2e-4:
        return OUTSIDE
    hit = srcbvh.ray_cast(C, d, t + 1.0)
    if hit[0] is not None and hit[3] < t - 1e-3:
        return HIDDEN
    return DEEP if t > max_ray else MET


def near(m, n=1):
    """A mask grown by n texels (the eight neighbours)."""
    for _ in range(n):
        g = m.copy()
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                if dy or dx:
                    g |= np.roll(m, (dy, dx), (0, 1))
        m = g
    return m


def patches(miss):
    """The missed rays that lie in a patch at least 3 rays (1.5 texels) across; the rest are hairlines along an edge."""
    core = ~near(~miss)
    return near(core, 2) & miss


def cells(pos, weight, top=12):
    """The fullest 5 cm cells of some points: [(x, y, z, weight)]."""
    if not len(pos):
        return []
    key = np.round(pos / CELL).astype(np.int32)
    uniq, inv = np.unique(key, axis=0, return_inverse=True)
    w = np.bincount(inv.ravel(), weights=weight, minlength=len(uniq))
    order = np.argsort(-w)[:top]
    return [[round(float(v) * CELL, 2) for v in uniq[i]] + [round(float(w[i]), 2)] for i in order]


def cover(X):
    scene = bpy.context.scene
    game, own, src = B.parts_of(X)
    root = bpy.data.objects[f"Cockpit {X}"]
    origin = tuple(root.matrix_world.translation)
    d = bpy.data.objects[f"Cockpit {X} connector"]["diameter"]
    low_mat, node, low_switch = emission("coverage game", origin)
    src_mat, _, src_switch = emission("coverage source", origin)
    for o in src.values():
        for slot in o.material_slots:
            slot.material = src_mat
    dg = bpy.context.evaluated_depsgraph_get()
    pts = {name: samples_of(o) for name, o in src.items()}
    klass = {name: np.full(len(p[0]), NOWHERE, np.uint8) for name, p in pts.items()}
    bk = scene.render.bake
    bk.margin = 0
    bk.use_clear = False
    bk.target = "IMAGE_TEXTURES"
    scene.cycles.samples = 1
    report = {"sheets": {}, "sources": {}}
    for sheet in sorted({o["sheet"] for o in game}):
        t0 = time.time()
        obs = [o for o in game if o["sheet"] == sheet]
        res = int(obs[0]["sheet_res"])
        S = B.SUPER * res
        img = {}
        for k in ("hit normal", "hit place", "low normal", "low place"):
            img[k] = bpy.data.images.new(f"{sheet} {k}", S, S, alpha=False, float_buffer=True)
            img[k].colorspace_settings.name = "Non-Color"
            img[k].pixels.foreach_set(np.tile(np.array((0, 0, 0, 1), np.float32), S * S))
        group_of = np.zeros((S, S), np.uint8)
        reach_px = np.zeros((S, S), np.float32)
        groups = []
        bvhs = {}
        for targets, extra in B.groups_of(sheet, obs, own):
            if not targets:
                continue
            low, cage, sources, max_ray, throwaway = B.stage(targets, extra, src, d)
            low.data.materials.append(low_mat)
            for p in low.data.polygons:
                p.material_index = 0
            low.data.uv_layers.active = low.data.uv_layers["Bake"]
            for o in sources:                               # the skirt wears the sources' own materials
                for slot in o.material_slots:
                    slot.material = src_mat
            reach = max_ray - 0.025
            for o in bpy.data.objects:
                o.hide_render = True
            for o in sources + [low]:
                o.hide_render = False
                o.hide_viewport = False
            for what in ("normal", "place"):
                low_switch(what)
                src_switch(what)
                for s2a in (True, False):
                    node.image = img[("hit " if s2a else "low ") + what]
                    bk.use_selected_to_active = s2a
                    bk.use_cage = s2a
                    bk.cage_object = cage if s2a else None
                    bk.cage_extrusion = 0.0
                    bk.max_ray_distance = max_ray
                    bpy.ops.object.select_all(action="DESELECT")
                    if s2a:
                        for s in sources:
                            s.select_set(True)
                    low.select_set(True)
                    bpy.context.view_layer.objects.active = low
                    bpy.ops.object.bake(type="EMIT")
            mask = read(img["low normal"]).max(axis=2) > 1e-4
            new = mask & (group_of == 0)
            groups.append([B.piece(o) for o in targets])
            group_of[new] = len(groups)
            reach_px[new] = reach

            # the bake source's side: which of its faces this group's rays can meet
            lv = [v.co.copy() for v in low.data.vertices]
            cv = [v.co.copy() for v in cage.data.vertices]
            tris = []
            for p in low.data.polygons:
                vs = list(p.vertices)
                tris.extend((vs[0], vs[i], vs[i + 1]) for i in range(1, len(vs) - 1))
            lowbvh = BVHTree.FromPolygons(lv, tris, epsilon=0.0)
            srcbvh = soup(sources, dg)
            bvhs[len(groups)] = srcbvh
            within = max_ray + 0.05
            for s in sources:
                if ": " not in s.name:                      # the skirt: it stands in the bake only
                    continue
                name = B.piece(s)
                k = klass[name]
                for i, P in enumerate(pts[name][0]):
                    if k[i] == MET:
                        continue
                    k[i] = min(k[i], classify(P, lowbvh, tris, lv, cv, srcbvh, max_ray, within))
            bk.cage_object = None
            for o in throwaway:
                me = o.data
                bpy.data.objects.remove(o, do_unlink=True)
                bpy.data.meshes.remove(me)

        hn, ln = read(img["hit normal"]), read(img["low normal"])
        mask = group_of > 0
        hit = hn.max(axis=2) > 1e-4
        miss = mask & ~hit
        nl = ln * 2.0 - 1.0
        dot = ((hn * 2.0 - 1.0) * nl).sum(axis=2)
        behind = mask & hit & (dot < BACK)
        del hn, ln
        pl = (read(img["low place"]) - 0.5) / SCALE
        under = ((pl - (read(img["hit place"]) - 0.5) / SCALE) * nl).sum(axis=2)      # + : what was met lies under the game mesh
        far = mask & hit & ~behind & ((under > FAR_UNDER) | (under < -(reach_px + FAR_OVER)))
        for im in img.values():
            bpy.data.images.remove(im)
        k2 = np.zeros((S, S), np.uint8)
        k2[mask] = 1
        k2[far] = 2
        k2[behind] = 3
        patch = patches(miss)
        # A patch is a HOLE unless the game face there only runs past the end of its source: no source straight over or
        # under the texel (3 cm either way along the face's normal), and one within PAST of it, which is then beside it.
        # (A lens-shaped hole under a cage that was too low has its source straight above. The square corner of a game
        # box has the round corner of its source beside it, and so has the rim of a pane a little larger than its source.)
        hole = np.zeros_like(patch)
        o3 = Vector(origin)
        for y, x in zip(*np.nonzero(patch)):
            P, nrm = Vector(pl[y, x].tolist()) + o3, Vector(nl[y, x].tolist())
            bvh = bvhs[int(group_of[y, x])]
            if nrm.length < 0.5 or bvh.ray_cast(P, nrm, 0.03)[0] is not None or bvh.ray_cast(P, -nrm, 0.03)[0] is not None \
                    or bvh.find_nearest(P, PAST)[0] is None:
                hole[y, x] = True
        k2[miss] = 4
        k2[hole] = 5
        k1 = k2.reshape(res, B.SUPER, res, B.SUPER).max(axis=(1, 3))
        n = int(mask.sum())
        rep = {"size": res, "rays": n, "seconds": 0, "groups": {}}
        for gi, names in enumerate(groups, 1):
            g = group_of == gi
            rep["groups"]["+".join(names)] = {
                "rays": int(g.sum()), "missed": int((miss & g).sum()), "in patches": int((patch & g).sum()), "holes": int((hole & g).sum()),
                "behind": int((behind & g).sum()), "far": int((far & g).sum()), "missed %": round(100.0 * float((miss & g).sum()) / max(1, int(g.sum())), 3)}
        rep.update({"missed": int(miss.sum()), "in patches": int(patch.sum()), "holes": int(hole.sum()), "behind": int(behind.sum()), "far": int(far.sum()),
                    "missed %": round(100.0 * float(miss.sum()) / max(1, n), 3),
                    "texels marked %": round(100.0 * float((k1 > 1).sum()) / max(1, int((k1 > 0).sum())), 3),
                    "under the game mesh, mm (1 % / median / 99 %)": [round(1000 * float(v), 2) for v in np.percentile(under[mask & hit], (1, 50, 99))] if (mask & hit).any() else None,
                    "where missed (x, y, z in the part, rays)": cells(pl[hole], np.ones(int(hole.sum()))),
                    "where past the end": cells(pl[patch & ~hole], np.ones(int((patch & ~hole).sum())), 8),
                    "where behind": cells(pl[behind], np.ones(int(behind.sum())), 8),
                    "where far": cells(pl[far], np.ones(int(far.sum())), 8)})
        del pl, under

        # the picture: the part's albedo in grey, the faults in colour
        view = np.zeros((res, res, 4), np.float32)
        view[..., :3] = 0.22
        view[..., 3] = 1.0
        alb = os.path.join(B.OUT, f"{CS.IDP}_{sheet}_albedo.png")
        if os.path.exists(alb):
            im = bpy.data.images.load(alb)
            if im.size[0] == res:
                a = np.empty(res * res * 4, np.float32)
                im.pixels.foreach_get(a)
                lum = a.reshape(res, res, 4)[..., :3] @ np.array((0.2126, 0.7152, 0.0722), np.float32)
                view[..., :3] = np.where((k1 > 0)[..., None], (0.10 + 0.55 * lum)[..., None], 0.22)
            bpy.data.images.remove(im)
        view[k1 == 2, :3] = (1.0, 0.9, 0.0)
        view[k1 == 3, :3] = (1.0, 0.45, 0.0)
        view[k1 == 4, :3] = (0.45, 0.0, 0.0)
        view[k1 == 5, :3] = (1.0, 0.0, 0.0)
        out = bpy.data.images.new(f"{sheet} coverage", res, res, alpha=False)
        out.pixels.foreach_set(view.ravel())
        out.filepath_raw = os.path.join(OUT, f"{CS.IDP}_{sheet}_coverage.png")
        out.file_format = "PNG"
        out.save()
        bpy.data.images.remove(out)
        rep["seconds"] = round(time.time() - t0)
        report["sheets"][sheet] = rep
        log(sheet, {k: v for k, v in rep.items() if k not in ("groups",)})
        for g, v in rep["groups"].items():
            log(sheet, "  group", g, v)

    save = {}
    for name, o in src.items():
        P, area, ref = pts[name]
        k = klass[name]
        loopk = np.zeros(len(o.data.loops), np.uint8)
        np.maximum.at(loopk, ref[ref >= 0], k[ref >= 0])
        polyk = np.zeros(len(o.data.polygons), np.uint8)
        np.maximum.at(polyk, -1 - ref[ref < 0], k[ref < 0])
        save[name], save[name + "|face"] = loopk, polyk
        cm2 = {NAMES[c]: round(1e4 * float(area[k == c].sum()), 1) for c in range(6) if (k == c).any()}
        bad = k >= DEEP
        rel = np.array([tuple(p) for p in P], np.float64) - np.array(origin)
        report["sources"][name] = {"cm2": cm2, "not met cm2": round(1e4 * float(area[bad].sum()), 1),
                                   "where not met (x, y, z in the part, cm2)": cells(rel[bad], 1e4 * area[bad])}
        log("source", name, report["sources"][name])
    np.savez_compressed(os.path.join(OUT, f"{X}_coverage.npz"), **save)
    with open(os.path.join(OUT, f"{X}_coverage.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, indent=1)
    return {s: (r["missed"], r["holes"], r["behind"], r["far"]) for s, r in report["sheets"].items()}


# ---------------------------------------------------------------------------------------------------------------------
# Every part side by side, to look at: the game meshes in one row wearing their coverage maps, the bake sources in a
# second row coloured by what the cage holds.

def overview(path, letters):
    import cockpit_specs  # noqa: F401  (only so that a missing module fails here, not half way)
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    sc = bpy.context.scene
    sc.view_settings.view_transform = "Standard"
    if sc.world is None:
        sc.world = bpy.data.worlds.new("coverage")
    sc.world.use_nodes = True
    sc.world.node_tree.nodes["Background"].inputs[0].default_value = (0.012, 0.012, 0.014, 1.0)
    src_mat = bpy.data.materials.new("what the cage holds")
    src_mat.use_nodes = True
    nt = src_mat.node_tree
    nt.nodes.clear()
    o_ = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    at = nt.nodes.new("ShaderNodeAttribute")
    at.attribute_name = "coverage"
    nt.links.new(at.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs[0], o_.inputs["Surface"])
    white = bpy.data.materials.new("label")
    white.use_nodes = True
    white.node_tree.nodes["Principled BSDF"].inputs["Emission Color"].default_value = (1, 1, 1, 1)
    white.node_tree.nodes["Principled BSDF"].inputs["Emission Strength"].default_value = 1.0

    def text(body, at, size=0.22):
        cu = bpy.data.curves.new("label", "FONT")
        cu.body, cu.size = body, size
        ob = bpy.data.objects.new("label", cu)
        ob.location = at
        ob.rotation_euler = (1.5708, 0.0, -1.5708)        # standing, read from -X looking along +X... turned to face the viewer
        cu.materials.append(white)
        sc.collection.objects.link(ob)
        return ob

    sheet_mats = {}

    def sheet_mat(folder, idp, sheet):
        if sheet not in sheet_mats:
            m = bpy.data.materials.new(f"{sheet} coverage")
            m.use_nodes = True
            nt = m.node_tree
            nt.nodes.clear()
            o_ = nt.nodes.new("ShaderNodeOutputMaterial")
            em = nt.nodes.new("ShaderNodeEmission")
            t = nt.nodes.new("ShaderNodeTexImage")
            f = os.path.join(folder, f"{idp}_{sheet}_coverage.png")
            if os.path.exists(f):
                t.image = bpy.data.images.load(f)
                t.interpolation = "Closest"
            uv = nt.nodes.new("ShaderNodeUVMap")
            uv.uv_map = "Bake"
            nt.links.new(uv.outputs[0], t.inputs[0])
            nt.links.new(t.outputs["Color"], em.inputs["Color"])
            nt.links.new(em.outputs[0], o_.inputs["Surface"])
            sheet_mats[sheet] = m
        return sheet_mats[sheet]

    row = 0
    totals = []
    for X in letters:
        cockpit = X in CS.COCKPITS
        blend = os.path.join(HERE, "Cockpits_game_uv.blend" if cockpit else f"Module_{X}_game_uv.blend")
        folder = os.path.join(HERE, "bake_cockpits" if cockpit else "bake_modules", "coverage")
        idp = "ProcAeroParts_Cockpit" if cockpit else "ProcAeroParts_Module"
        rep = os.path.join(folder, f"{X}_coverage.json")
        if not (os.path.exists(blend) and os.path.exists(rep)):
            log("no coverage for", X)
            continue
        report = json.load(open(rep, encoding="utf-8"))
        classes = np.load(os.path.join(folder, f"{X}_coverage.npz"))
        with bpy.data.libraries.load(blend) as (have, take):
            take.objects = [n for n in have.objects if n == f"Cockpit {X}" or n.startswith((f"Cockpit {X} game: ", f"Cockpit {X} bake: "))]
        root = next(o for o in take.objects if o.name == f"Cockpit {X}")
        cg = bpy.data.collections.new(f"{X} game mesh: red = no bake ray met anything")
        cs = bpy.data.collections.new(f"{X} bake source: red = outside the cage")
        sc.collection.children.link(cg)
        sc.collection.children.link(cs)
        cg.objects.link(root)
        root.location = (0.0, row * 5.5, 0.0)
        for o in take.objects:
            if o is root:
                continue
            if o.get("lod") == "game":
                if o.get("external") or not o.get("sheet"):
                    bpy.data.objects.remove(o, do_unlink=True)
                    continue
                cg.objects.link(o)
                o.data.materials.clear()
                o.data.materials.append(sheet_mat(folder, idp, o["sheet"]))
            else:
                cs.objects.link(o)
                o.delta_location = (9.0, 0.0, 0.0)
                name = B.piece(o)
                me = o.data
                me.materials.clear()
                me.materials.append(src_mat)
                for p in me.polygons:
                    p.material_index = 0
                if name in classes.files:
                    k = classes[name]
                    col = np.array(SRC_COLOUR, np.float32)[k]
                    mid = classes[name + "|face"]
                    for p in me.polygons:                       # a small face whose middle is not met is that colour all over
                        if mid[p.index] >= DEEP and p.loop_total <= 4:
                            col[p.loop_start:p.loop_start + p.loop_total] = SRC_COLOUR[mid[p.index]]
                    ca = me.color_attributes.new("coverage", "FLOAT_COLOR", "CORNER")
                    ca.data.foreach_set("color", col.ravel())
        rays = sum(s["rays"] for s in report["sheets"].values())
        missed = sum(s["holes"] for s in report["sheets"].values())
        hair = sum(s["missed"] - s["holes"] for s in report["sheets"].values())
        other = sum(s["behind"] + s["far"] for s in report["sheets"].values())
        out_cm2 = sum(s["not met cm2"] for s in report["sources"].values())
        totals.append((X, rays, missed, hair, other, out_cm2))
        text(f"{X}   {root.get('title', '')}\nholes: {missed} rays of {rays / 1e6:.1f} million ({hair} more along edges, dark red)\n"
             f"met from behind or far off: {other}\ndetail no ray can meet: {out_cm2:.0f} cm2",
             (-0.6, row * 5.5 + 2.4, -1.9))
        row += 1
    text("BAKE COVERAGE\nfront row, the game mesh:  RED a hole, no ray met anything   DARK RED the face runs a hair past the end of its source   ORANGE met from behind   YELLOW met something far off\n"
         "back row, the detailed model:  RED above the cage   ORANGE between cage faces   MAGENTA no game mesh near   BLUE too deep   dark = hidden behind other detail",
         (-0.6, row * 5.5 + 2.4, 0.0), 0.3)
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                for space in area.spaces:
                    if space.type == "VIEW_3D":
                        space.shading.type = "MATERIAL"
    bpy.ops.wm.save_as_mainfile(filepath=path)
    return totals


def main(args):
    os.makedirs(OUT, exist_ok=True)
    scene = bpy.context.scene
    if "--overview" in args:
        i = args.index("--overview")
        letters = [a for a in args[i + 2:] if len(a) == 1] or list(CS.COCKPITS + CS.MODULES)
        return overview(os.path.abspath(args[i + 1]), letters)
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False
    if "--threads" in args:
        scene.render.threads_mode = "FIXED"
        scene.render.threads = int(args[args.index("--threads") + 1])

    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        lc.collection.hide_viewport = False
        lc.collection.hide_render = False
        for c in lc.children:
            walk(c)
    walk(bpy.context.view_layer.layer_collection)
    return {X: cover(X) for X in args if len(X) == 1 and X in CS.LETTERS}


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    RESULT = main(argv)
    print("coverage:", json.dumps(RESULT))
