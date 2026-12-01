"""
Bakes the cockpits' bake sources onto their game meshes. Processor only: KSA and a bake on the
graphics card at the same moment crashed the bake (2026-11-24), and the game may be running.

    blender -b Cockpits_game_uv.blend --python bake_cockpits.py -- A [--threads 6]     one cockpit's maps
    blender -b Cockpits_game_uv.blend --python bake_cockpits.py -- --assemble           Cockpits_game_baked.blend

One cockpit a process, so several can run side by side (each writes only its own files). Writes, in
bake_cockpits/, for each sheet (<X>_outside, <X>_inside, and <X>_kit where the inside was split):

    ProcAeroParts_Cockpit_<X>_<sheet>_albedo.png     colour (sRGB)
    ProcAeroParts_Cockpit_<X>_<sheet>_normal.png     tangent-space normals
    ProcAeroParts_Cockpit_<X>_<sheet>_orm.png        R occlusion, G roughness, B metal (KSA's AoRoughMetal)
    ProcAeroParts_Cockpit_<X>_<sheet>_emissive.png   what glows (screens, lamps); inside sheets only
    <X>_<sheet>_layout.txt                           a stamp of the UVs the maps were baked on
    <X>_bake.json                                    what was baked and how much of each map was reached

How: selected to active, by group, every other group hidden. The game pieces of a group are joined
into one throwaway mesh (one bake call a pass, not one a piece) with a cage: the same mesh, every
point moved out along its normal by its piece's reach.

    outside, fixed   Shell + Glass             from their bake sources and the outside detail
    outside, mover   Canopy or Hatch + glass   the same detail lies across the cut, so both see it
    inside           Shell_in, mover _in       from the liner and the detail on it
                     + Interior                from the kit (its own group where it has its own sheet)

Reach: outside 10 mm (seams and fastener heads stand under 3 mm off the skin, and the game mesh's
flats run up to 2.5 mm under the bake source's curve); the liner its frames' height plus that; the
kit 20 mm (switches and knobs stand up to 14 mm). Baked at twice the sheet's size and scaled down.
"""
import hashlib
import json
import os
import sys
import time

import bmesh
import bpy
import numpy as np
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import cockpit_geo as G                                 # noqa: E402
import cockpit_set as CS                                # noqa: E402

OUT = os.path.join(HERE, CS.BAKE_DIR)
BAKED = os.path.join(HERE, f"{CS.STEM}_game_baked.blend")
AO_REACH = 0.25                 # contact shade, not enclosure: at Blender's 10 m everything inside a cabin bakes black
SUPER = 2


def log(*a):
    print("[bake]", *a, flush=True)


def piece(ob):
    return ob.name.split(": ", 1)[1]


def reach_of(name, d):
    if name == "Interior":
        return 0.020
    if name.endswith("Glass"):
        return 0.006
    if name.endswith("_in"):
        return 0.018 + 0.005 * d
    return 0.010


def stamp(obs):
    h = hashlib.sha1()
    for ob in sorted(obs, key=lambda o: o.name):
        uv = ob.data.uv_layers["Bake"].data
        a = np.empty(len(uv) * 2, dtype=np.float32)
        uv.foreach_get("uv", a)
        h.update(ob.name.encode())
        h.update(np.round(a, 5).tobytes())
    return h.hexdigest()[:16]


def joined(obs, name, reaches=None):
    """The pieces as one mesh, each where it stands. With reaches: every point moved out by its piece's reach (the cage)."""
    bm = bmesh.new()
    for ob in obs:
        tmp = ob.data.copy()
        b2 = bmesh.new()
        b2.from_mesh(tmp)
        # Cut apart along every sharp edge, the mesh and its cage alike. With the two sides of a crease sharing their
        # vertices, a cage vertex on a window's rim goes out along something between the skin's normal and the opening's
        # wall's, so every ray near the rim leans into the opening: the skin's texels there took the wall's shading and
        # normals in bars (a barcode along every frame, the frames' edges ragged: the Heron, 2026-11-27). Cut apart, the
        # skin's cage is straight above the skin and the wall's straight off the wall. The sharp edges are the ones the
        # game mesh is shaded by (build_cockpits.finish), so the baked normals still fit it.
        sharp = [e for e in b2.edges if not e.smooth and len(e.link_faces) == 2]
        if sharp:
            bmesh.ops.split_edges(b2, edges=sharp)
        if reaches:
            b2.normal_update()
            for v in b2.verts:
                # along the vertex's TRUE normal (its faces by area, needles left out): its own can be a needle
                # triangle's and point through the skin (cockpit_geo.wild_normals), which folds the cage there
                v.co += (G.true_normal(v) or v.normal) * reaches[ob.name]
        b2.to_mesh(tmp)
        b2.free()
        tmp.transform(ob.matrix_world)
        bm.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


# WHAT THE COVERAGE CHECK FOUND (bake_coverage.py, 2026-11-28) AND WHAT THE BAKE DOES ABOUT IT. Two kinds of place where
# a texel's ray met nothing, and Blender's padding then painted the texel from its neighbours with no sign of it:
#
#   * The bake source standing ABOVE the cage. A game face is flat and its source is curved; across a facet 0.2 m wide
#     on a nose of 0.5 m radius the source stands 10 mm above the middle of the face, which is where the cage was. The
#     ray started under the skin it was sent to fetch: lens-shaped holes in the middle of facets (D, E, B, F ...).
#     fit_cage() measures every face and lifts the cage where it has to (CAGE_ROOM over the source, CAGE_TOP at most).
#   * A game face running PAST THE END of its source. A cut wall (a door's jamb, a window's reveal) ends where the cut
#     meets the inside of the wall: an arc on the bake source, chords on the game mesh, and a chord lies up to 8 mm
#     deeper than its arc. The deepest strip of every game wall, 2 to 4 texels wide, had no source. The same along the
#     liner's edges. skirt() gives every open edge of a source a strip SKIRT wide that carries the face on in its own
#     plane; it is in no part, it only stands in the bake.
CAGE_TOP = 0.030
CAGE_ROOM = 0.004
SKIRT = 0.015
_W = ((1 / 3, 1 / 3, 1 / 3), (.5, .5, 0), (.5, 0, .5), (0, .5, .5), (.6, .2, .2), (.2, .6, .2), (.2, .2, .6), (.8, .1, .1), (.1, .8, .1), (.1, .1, .8))


def soup(obs):
    """World-space triangles of some objects -> BVH."""
    verts, tris = [], []
    for ob in obs:
        me = ob.data
        me.calc_loop_triangles()
        base, M = len(verts), ob.matrix_world
        verts.extend(M @ v.co for v in me.vertices)
        tris.extend(tuple(base + i for i in lt.vertices) for lt in me.loop_triangles)
    return BVHTree.FromPolygons(verts, tris, epsilon=0.0)


def skirt(obs, name="bake skirt"):
    """Every open edge of these bake sources carried on by SKIRT in its face's own plane, as one more bake source (or None)."""
    out = bmesh.new()
    mats = []
    for ob in obs:
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        M = ob.matrix_world
        R = M.to_3x3()
        for e in bm.edges:
            if len(e.link_faces) != 1:
                continue
            f = e.link_faces[0]
            l = next(l for l in f.loops if l.edge is e)
            a, b = M @ l.vert.co, M @ l.link_loop_next.vert.co
            t = b - a
            n = (R @ f.normal).normalized()
            o = t.cross(n)
            if o.length < 1e-9:
                continue
            o = o.normalized() * SKIRT
            mat = ob.data.materials[f.material_index] if ob.data.materials else None
            if mat not in mats:
                mats.append(mat)
            q = out.faces.new([out.verts.new(p) for p in (b, a, a + o, b + o)])
            q.material_index = mats.index(mat)
            q.smooth = False
        bm.free()
    if not len(out.faces):
        out.free()
        return None
    me = bpy.data.meshes.new(name)
    out.to_mesh(me)
    out.free()
    for m in mats:
        me.materials.append(m)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def fit_cage(low, cage, sources, leave=()):
    """
    Lifts the cage wherever a bake source stands higher above a game face than the cage does; -> (faces lifted, the
    highest reach). `leave`: face indices not to touch (the kit's: its game pieces are the bake source's own boxes, flat
    on flat, and what stands 2 cm over one of its faces is another thing, not that face's skin).
    """
    bvh = soup(sources)
    lm, cm = low.data, cage.data
    need = {}
    lifted = 0
    for p in lm.polygons:
        vs = [lm.vertices[i].co for i in p.vertices]
        if len(vs) != 3 or p.index in leave:
            continue
        n = p.normal
        have = min((cm.vertices[i].co - lm.vertices[i].co).dot(n) for i in p.vertices)
        top = 0.0
        for w in _W:
            q = vs[0] * w[0] + vs[1] * w[1] + vs[2] * w[2]
            h = bvh.ray_cast(q + n * CAGE_TOP, -n, CAGE_TOP)
            # the first thing met coming down from CAGE_TOP, if it faces the way this face does: its own skin, or detail
            # standing on it. A neighbouring wall (a valley's other side) faces another way and is none of this face's.
            if h[0] is not None and h[1].dot(n) > 0.5:
                top = max(top, CAGE_TOP - h[3])
        if top + CAGE_ROOM > have:
            lifted += 1
            for i in p.vertices:
                d = cm.vertices[i].co - lm.vertices[i].co
                if d.length > 1e-9:
                    need[i] = max(need.get(i, 0.0), (top + CAGE_ROOM) / max(d.normalized().dot(n), 0.5))
    for i, r in need.items():
        v = lm.vertices[i].co
        d = cm.vertices[i].co - v
        if r > d.length:
            cm.vertices[i].co = v + d.normalized() * r
    cm.update()
    reach = max((cm.vertices[i].co - lm.vertices[i].co).length for i in range(len(lm.vertices))) if len(lm.vertices) else 0.0
    return lifted, reach


def stage(targets, extra, src, d):
    """
    One group ready to bake: -> (low, cage, sources, max_ray, throwaway). `sources` has the group's skirt in it;
    `throwaway` is what to remove afterwards (low, cage, skirt). bake_coverage.py stages its rays with this too, so it
    asks exactly what the bake asks.
    """
    reaches = {o.name: reach_of(piece(o), d) for o in targets}
    low = joined(targets, "bake low")
    cage = joined(targets, "bake cage", reaches)
    if len(cage.data.polygons) != len(low.data.polygons) or len(cage.data.vertices) != len(low.data.vertices):
        raise RuntimeError("the cage does not match its mesh")
    own = [src[piece(o)] for o in targets if piece(o) in src]
    sources = own + [src[e] for e in extra if e in src]
    sk = skirt([s for s in own if not piece(s).endswith("Glass") and piece(s) != "Interior"])
    if sk is not None:
        sources.append(sk)
    leave, at = set(), 0
    for o in targets:                                       # joined() lays the pieces down in this order, face for face
        if piece(o) == "Interior":
            leave.update(range(at, at + len(o.data.polygons)))
        at += len(o.data.polygons)
    lifted, reach = fit_cage(low, cage, sources, leave)
    log([piece(o) for o in targets], f"cage lifted over {lifted} of {len(low.data.polygons)} faces, highest reach {1000 * reach:.1f} mm" + ("" if sk is None else f", skirt of {len(sk.data.polygons)} strips"))
    return low, cage, sources, reach + 0.025, [o for o in (low, cage, sk) if o is not None]


def emit(mat, what):
    """Wires a bake-source material to glow with one of its own numbers; None puts its surface back."""
    nt = mat.node_tree
    out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    em = nt.nodes.get("BAKE_EMIT") or nt.nodes.new("ShaderNodeEmission")
    em.name = "BAKE_EMIT"
    for l in list(em.inputs["Color"].links):
        nt.links.remove(l)
    if what is None:
        nt.links.new(bsdf.outputs[0], out.inputs["Surface"])
        return
    if what == "colour":
        nt.links.new(nt.nodes["ALBEDO"].outputs["Vector"], em.inputs["Color"])
    elif what == "rough":
        nt.links.new(nt.nodes["ROUGH"].outputs["Value"], em.inputs["Color"])
    elif what == "metal":
        m = float(mat.get("metal", 0.0))
        em.inputs["Color"].default_value = (m, m, m, 1.0)
    elif what == "glow":
        k = min(float(mat.get("emit", 0.0)) / 1.6, 1.0)
        base = mat.get("base", (0.0, 0.0, 0.0))
        em.inputs["Color"].default_value = (base[0] * k, base[1] * k, base[2] * k, 1.0)
    elif what == "paint":
        em.inputs["Color"].default_value = (*paint_id(mat.name.split(" ", 1)[1]), 1.0)
    elif what == "shade":                                   # the factor the albedo's colour is scaled by, halved so that 1 is mid grey
        half = nt.nodes.get("BAKE_SHADE") or nt.nodes.new("ShaderNodeMath")
        half.name, half.operation = "BAKE_SHADE", "MULTIPLY"
        half.inputs[1].default_value = 0.5
        if not half.inputs[0].links:
            nt.links.new(nt.nodes["ALBEDO"].inputs["Scale"].links[0].from_socket, half.inputs[0])
        nt.links.new(half.outputs[0], em.inputs["Color"])
    nt.links.new(em.outputs[0], out.inputs["Surface"])


def pixels(img):
    a = np.empty(img.size[0] * img.size[1] * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(img.size[1], img.size[0], 4)


FILL = {"normal": (0.5, 0.5, 1.0, 1.0), "ao": (1.0, 1.0, 1.0, 1.0), "colour": (0.25, 0.25, 0.25, 1.0), "rough": (0.6, 0.6, 0.6, 1.0),
        "metal": (0.0, 0.0, 0.0, 1.0), "glow": (0.0, 0.0, 0.0, 1.0), "paint": (0.0, 0.0, 0.0, 1.0), "shade": (0.5, 0.5, 0.5, 1.0)}
PASSES = (("normal", "NORMAL", 8), ("ao", "AO", 16), ("colour", "EMIT", 4), ("rough", "EMIT", 4), ("metal", "EMIT", 4), ("glow", "EMIT", 4),
          ("paint", "EMIT", 1), ("shade", "EMIT", 4))

# PAINT AS A LAYER OF ITS OWN (asked for on the owner's behalf, 2026-11-27: every part is to get paint
# schemes, picked later). Two more maps a sheet, kept in the bake folder beside the others and not sent
# to the game:
#
#     <id>_<sheet>_paint.png   which palette entry each texel wears (paint, paint2, stripe, dark, radome,
#                              frame, bare ...), as a flat colour with no shading: PAINT_ID gives the colour
#                              of each entry, paint_ids.json in the bake folder says the same for any tool.
#                              Baked at the sheet's own size, not twice it: scaled down, two entries'
#                              colours would mix along every border into a colour that is no entry.
#     <id>_<sheet>_shade.png   how much lighter or darker than its palette colour each texel of the albedo
#                              is (the bake source's own unevenness), as grey: 0.5 is "exactly the colour".
#
# So albedo = palette colour of the paint map's entry x 2 x shade, and another scheme is that sum with
# other colours: no rebuild and no new bake.
import cockpit_specs as _S                              # noqa: E402  (the palette's entries, in their order)


def paint_id(key):
    """The flat colour that stands for a palette entry in a paint map: red says which, green and blue make it easy to tell apart by eye."""
    keys = list(_S.PALETTE)
    i = keys.index(key) if key in keys else len(keys)
    return ((8 * (i + 1)) / 255.0, ((97 * (i + 1)) % 256) / 255.0, ((181 * (i + 1)) % 256) / 255.0)


def parts_of(X):
    """-> (the game pieces that are baked, the names of the part's own movers, {piece: its bake source})."""
    game = [o for o in bpy.data.objects if o.type == "MESH" and o.get("cockpit") == X and o.get("lod") == "game" and not o.get("external")]
    own = sorted((h["mover"] for h in bpy.data.objects if h.name.startswith(f"Cockpit {X} hinge ") and h.get("mover")), key=len, reverse=True)
    src = {piece(o): o for o in bpy.data.objects if o.type == "MESH" and o.get("cockpit") == X and o.get("lod") == "bake"}
    return game, own, src


def groups_of(sheet, obs, own):
    """What is baked together on a sheet: [(the game pieces, the extra bake sources they see)]. bake_coverage.py reads this too."""
    kind = sheet.split("_", 1)[1]
    mover = [o for o in obs if piece(o).startswith(("Canopy", "Hatch"))]
    leaves = {m: [o for o in obs if piece(o).startswith(m)] for m in own}      # a part's own movers: each baked alone, as the canopy is
    fixed = [o for o in obs if o not in mover and not any(o in v for v in leaves.values())]
    if kind == "outside":
        # The glass is baked on its own, after the body it sits in, and the body's rays never see it. Baked together, a
        # ray sent at the wall of a window's opening started 10 mm off the wall, inside the opening, and where the pane
        # curves it met the BACK of the pane before it met the wall: the wall took the glass's colour and a normal
        # turned sideways, in a band round the opening (bake_coverage.py's orange, 2026-11-28: 141 000 rays on I, 1 % of
        # its sheet; the "strange" window frames of I and J). And a pane's rays see the pane alone: with the body in sight
        # the rim of every pane met the back of the frame round it (6 355 rays on I).
        out = []
        for g in [fixed, mover] + list(leaves.values()):
            solid = [o for o in g if not piece(o).endswith("Glass")]
            glass = [o for o in g if piece(o).endswith("Glass")]
            out.append((solid, ["Detail"]))
            out.append((glass, []))
        return out
    if kind == "inside":
        return [(obs, ["Detail_in"])]
    return [(obs, [])]


def bake_cockpit(X):
    scene = bpy.context.scene
    game, own, src = parts_of(X)
    root = bpy.data.objects[f"Cockpit {X}"]
    d = bpy.data.objects[f"Cockpit {X} connector"]["diameter"]
    mats = [m for m in bpy.data.materials if m.name.startswith(f"Ck{X} ")]
    sheets = sorted({o["sheet"] for o in game})
    report = {}
    tm = bpy.data.materials.new("bake target")
    tm.use_nodes = True
    node = tm.node_tree.nodes.new("ShaderNodeTexImage")
    tm.node_tree.nodes.active = node
    for o in bpy.data.objects:
        o.hide_render = True
    bk = scene.render.bake
    for sheet in sheets:
        t0 = time.time()
        obs = [o for o in game if o["sheet"] == sheet]
        res = int(obs[0]["sheet_res"])
        kind = sheet.split("_", 1)[1]
        groups = groups_of(sheet, obs, own)
        images = {}
        for what, _, _ in PASSES:
            if what == "glow" and kind == "outside":
                continue
            size = res if what == "paint" else SUPER * res
            img = bpy.data.images.new(f"{sheet} {what}", size, size, alpha=False, float_buffer=False)
            img.colorspace_settings.name = "sRGB" if what in ("colour", "glow") else "Non-Color"
            img.pixels.foreach_set(np.tile(np.array(FILL[what], dtype=np.float32), size ** 2))
            images[what] = img
        tight = 0
        for targets, extra in groups:
            if not targets:
                continue
            low, cage, sources, max_ray, throwaway = stage(targets, extra, src, d)
            low.data.materials.append(tm)
            for p in low.data.polygons:
                p.material_index = 0
            low.data.uv_layers.active = low.data.uv_layers["Bake"]
            for o in bpy.data.objects:
                o.hide_render = True
            for o in sources + [low]:
                o.hide_render = False
                o.hide_viewport = False
            bk.use_selected_to_active = True
            bk.use_cage = True
            bk.cage_object = cage
            bk.cage_extrusion = 0.0
            bk.max_ray_distance = max_ray
            # The padding round an island must stay inside the gap the packer left between islands (uv_cockpits.MARGIN:
            # 8 texels at 2048, so 4 on a sheet halved to 1024). It was 6 texels on every sheet. The groups (fixed pieces,
            # the canopy or hatch, each leaf) are baked one after another into the same images, and a later group's
            # padding is written over whatever lies there: on a 1024 sheet it ran 2 texels into the shell's islands
            # (module H, 2026-11-27: 0.78 % of its shell's texels, along window frames and seams).
            pad = max(1, int(8 * res / 2048) - 2)
            bk.margin = pad * SUPER
            bk.margin_type = "EXTEND"
            bk.use_clear = False
            bk.target = "IMAGE_TEXTURES"
            for what, how, samples in PASSES:
                if what not in images:
                    continue
                node.image = images[what]
                bk.margin = pad * (1 if what == "paint" else SUPER)
                scene.cycles.samples = samples
                for m in mats:
                    emit(m, what if how == "EMIT" else None)
                bpy.ops.object.select_all(action="DESELECT")
                for s in sources:
                    s.select_set(True)
                low.select_set(True)
                bpy.context.view_layer.objects.active = low
                if how == "NORMAL":
                    bpy.ops.object.bake(type="NORMAL", normal_space="TANGENT")
                else:
                    bpy.ops.object.bake(type=how)
                log(sheet, [piece(o) for o in targets], what, f"{time.time() - t0:.0f} s")
            bk.cage_object = None
            for o in throwaway:
                me = o.data
                bpy.data.objects.remove(o, do_unlink=True)
                bpy.data.meshes.remove(me)
        for m in mats:
            emit(m, None)

        # A normal pointing into the surface is a ray that met a face from behind (the door's cut face
        # and the shell's lie back to back): turned round, it is the right one.
        na = pixels(images["normal"]).copy()
        back = na[..., 2] < 0.5
        na[back, :3] = 1.0 - na[back, :3]
        images["normal"].pixels.foreach_set(na.ravel())
        orm = bpy.data.images.new(f"{sheet} orm", SUPER * res, SUPER * res, alpha=False, float_buffer=False)
        orm.colorspace_settings.name = "Non-Color"
        a = pixels(images["ao"]).copy()
        a[..., 1] = pixels(images["rough"])[..., 0]
        a[..., 2] = pixels(images["metal"])[..., 0]
        orm.pixels.foreach_set(a.ravel())
        paths = {}
        out = [("albedo", images["colour"]), ("normal", images["normal"]), ("orm", orm), ("paint", images["paint"]), ("shade", images["shade"])]
        if "glow" in images and pixels(images["glow"])[..., :3].max() > 0.02:
            out.append(("emissive", images["glow"]))
        for what, img in out:
            paths[what] = os.path.join(OUT, f"{CS.IDP}_{sheet}_{what}.png")
            img.scale(res, res)
            img.filepath_raw = paths[what]
            img.file_format = "PNG"
            img.save()
        with open(os.path.join(OUT, f"{sheet}_layout.txt"), "w", encoding="utf-8") as f:
            f.write(stamp(obs))
        col = pixels(images["colour"])[..., :3]
        report[sheet] = {"size": res, "seconds": round(time.time() - t0), "maps": sorted(paths),
                         "normals turned round %": round(100 * float(back.mean()), 2),
                         "texels left at the fill colour %": round(100 * float((np.abs(col - 0.25).max(axis=2) < 0.004).mean()), 1),
                         "black texels %": round(100 * float((col.max(axis=2) < 0.004).mean()), 2)}
        log(sheet, report[sheet])
    with open(os.path.join(OUT, f"{X}_bake.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, indent=1)
    with open(os.path.join(OUT, "paint_ids.json"), "w", encoding="utf-8") as f:
        json.dump({k: [round(255 * c) for c in paint_id(k)] for k in _S.PALETTE}, f, indent=1)
    return report


def assemble():
    """The game meshes wear their maps: Cockpits_game_baked.blend, for looking at and for the export."""
    out = {}
    glass = bpy.data.materials.new("Cockpit glass (preview)")
    glass.use_nodes = True
    b = glass.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (0.04, 0.06, 0.07, 1.0)
    b.inputs["Roughness"].default_value = 0.04
    b.inputs["Alpha"].default_value = 0.30
    try:
        glass.surface_render_method = "BLENDED"
    except Exception:
        pass
    everything = [o for o in bpy.data.objects if o.type == "MESH" and o.get("lod") == "game"]
    game = [o for o in everything if not o.get("external")]
    # A piece that names a material of the mod's own (a gear half's gear) is dressed from the mod's textures, for the
    # pictures: <id minus _Material>_albedo / _normal / _orm in src/ProcAeroParts.Ksa/Textures. Read only.
    worn = {}
    for ob in [o for o in everything if o.get("external")]:
        stem = ob["external"].replace("_Material", "")
        if stem not in worn:
            tx = os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa", "Textures", stem + "_")
            m = bpy.data.materials.new(f"{stem} (the mod's)")
            m.use_nodes = True
            nt = m.node_tree
            bsdf = nt.nodes["Principled BSDF"]

            def tex(what, colour, nt=nt, tx=tx):
                t = nt.nodes.new("ShaderNodeTexImage")
                t.image = bpy.data.images.load(os.path.abspath(tx + what + ".png"))
                t.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
                return t
            nt.links.new(tex("albedo", True).outputs["Color"], bsdf.inputs["Base Color"])
            sep = nt.nodes.new("ShaderNodeSeparateColor")
            nt.links.new(tex("orm", False).outputs["Color"], sep.inputs[0])
            nt.links.new(sep.outputs[1], bsdf.inputs["Roughness"])
            nt.links.new(sep.outputs[2], bsdf.inputs["Metallic"])
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nm.uv_map = "Bake"
            nt.links.new(tex("normal", False).outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])
            worn[stem] = m
        ob.data.materials.clear()
        ob.data.materials.append(worn[stem])
    for sheet in sorted({o["sheet"] for o in game}):
        base = os.path.join(OUT, f"{CS.IDP}_{sheet}_")
        if not os.path.exists(base + "albedo.png"):
            out[sheet] = "not baked"
            continue
        obs = [o for o in game if o["sheet"] == sheet]
        want = open(os.path.join(OUT, f"{sheet}_layout.txt"), encoding="utf-8").read().strip()
        if want != stamp(obs):
            out[sheet] = "REFUSED: the maps were baked on another layout than these meshes carry"
            continue
        mat = bpy.data.materials.new(f"Cockpit {sheet} baked")
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()
        o_ = nt.nodes.new("ShaderNodeOutputMaterial")
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        nt.links.new(bsdf.outputs[0], o_.inputs["Surface"])

        def tex(what, colour):
            t = nt.nodes.new("ShaderNodeTexImage")
            t.image = bpy.data.images.load(base + what + ".png")
            t.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
            return t
        alb = tex("albedo", True)
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(tex("orm", False).outputs["Color"], sep.inputs[0])
        mix = nt.nodes.new("ShaderNodeMix")
        mix.data_type = "RGBA"
        mix.blend_type = "MULTIPLY"
        mix.inputs["Factor"].default_value = 1.0
        nt.links.new(alb.outputs["Color"], mix.inputs["A"])
        nt.links.new(sep.outputs[0], mix.inputs["B"])
        nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
        nt.links.new(sep.outputs[1], bsdf.inputs["Roughness"])
        nt.links.new(sep.outputs[2], bsdf.inputs["Metallic"])
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nm.uv_map = "Bake"
        nt.links.new(tex("normal", False).outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])
        if os.path.exists(base + "emissive.png"):
            nt.links.new(tex("emissive", True).outputs["Color"], bsdf.inputs["Emission Color"])
            bsdf.inputs["Emission Strength"].default_value = 1.5
        for ob in obs:
            is_glass = piece(ob).endswith("Glass")
            ob.data.materials.clear()
            ob.data.materials.append(glass if is_glass else mat)
            ob["baked"] = True
        out[sheet] = "ok"
    bpy.ops.wm.save_as_mainfile(filepath=BAKED)
    return out


def main(args):
    os.makedirs(OUT, exist_ok=True)
    scene = bpy.context.scene
    if "--assemble" in args:
        return assemble()
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False
    if "--threads" in args:
        scene.render.threads_mode = "FIXED"
        scene.render.threads = int(args[args.index("--threads") + 1])
    if scene.world is None:
        scene.world = bpy.data.worlds.new("bake")
    scene.world.light_settings.distance = AO_REACH

    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        lc.collection.hide_viewport = False
        lc.collection.hide_render = False
        for c in lc.children:
            walk(c)
    walk(bpy.context.view_layer.layer_collection)
    return {X: bake_cockpit(X) for X in args if len(X) == 1 and X in CS.LETTERS}


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    RESULT = main(argv)
    print("bake:", json.dumps(RESULT))
