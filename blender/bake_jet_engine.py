"""
Bakes the jet engines' and intakes' detailed models onto their game meshes. Run in a background
Blender on the file uv_jet_engine.py wrote:

    blender --background JetEngine_game_uv.blend --python bake_jet_engine.py -- [--only turbojet,intakes] [--res 2048]

One set of maps per sheet (the sheets are uv_jet_engine.py's), written to blender/bake_jet/:

    ProcAeroParts_Jet_<sheet>_albedo.png    colour
    ProcAeroParts_Jet_<sheet>_normal.png    tangent-space normal, Blender's own convention, as the gear's
    ProcAeroParts_Jet_<sheet>_orm.png       R = ambient occlusion, G = roughness, B = metal: what KSA's
                                            vessel shader reads as AoRoughMetal (MeshIndirect.frag)

and the game meshes, wearing them, saved as JetEngine_game_baked.blend.

How, following the modelling workflow's baking rules:
  - Selected to active in Cycles. The bake source is a frozen copy of every object of the detailed
    engine at frame 1, moved onto the game engine (they stand 11 m apart in the design file).
  - Colour, roughness and metal are baked as emission: a metal's diffuse colour pass is black.
  - Baked at twice the size and scaled down, so a seam one or two pixels wide is not left as dashes.
  - Every mesh is baked once, however many copies the engine draws: sixteen petals share a patch.
  - Ambient occlusion is baked with the whole engine in place at frame 1 (nozzle closed, straight),
    and reaches AO_REACH: a piece carries the shade of the neighbours that stand close to it then,
    not the darkness of being inside a casing.
  - The cage is fitted, not a fixed distance off. A ray starts on the cage and runs in to the game
    surface, and what it meets first is what is baked. A cage a flat 22 mm off every face (the first
    bake, 2026-11-24) started inside whatever stood closer than that: the casing's inside skin took
    the print of the gearbox 8 mm off it, from behind, which shows as olive in the normal map. So at
    every point the cage stands REACH off (the game level leaves out hardware up to 16 mm proud,
    GAME_THIN, and lies within 12 mm of the bake source), unless something else's surface faces it
    nearer than that: then half way to that. Where the point is under bake-only detail it stands
    clear of the detail first. See fitted_cage().
"""
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import uv_jet_engine as U                      # the sheets, and which parts go on which  # noqa: E402

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default):
    return ARGS[ARGS.index(name) + 1] if name in ARGS else default


RES = int(arg("--res", 2048))
ONLY = [s for s in arg("--only", "").split(",") if s]
OUT = os.path.join(HERE, "bake_jet")
os.makedirs(OUT, exist_ok=True)
AO_REACH = 0.25               # how far ambient occlusion looks, m
REACH = 0.022                 # the cage's stand-off, in engine units (metres on a 1 m engine)
# sheet: (the detailed engine's object prefixes, how far its game engine stands ahead of it)
SOURCES = {"turbojet": (("Engine: ",), 11.0), "turbofan": (("Fan engine: ",), 11.0), "combined": (("Combined engine: ",), 11.0),
           "bigjet_outside": (("Big engine: ",), 11.0), "bigjet_inside": (("Big engine: ",), 11.0),
           "intakes": (("Intake: pitot 1 m", "Intake: cone 1 m", "Intake: ramp 1 m", "Intake: chin 1 m"), 26.0),
           "combined_small": (("Combined small engine: ",), 11.0), "combined_large_outside": (("Combined large engine: ",), 11.0),
           "combined_large_inside": (("Combined large engine: ",), 11.0), "hybrid": (("Hybrid engine: ",), 11.0),
           "combined_huge_outside": (("Combined huge engine: ",), 11.0), "combined_huge_inside": (("Combined huge engine: ",), 11.0)}


def gpu():
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for kind in [arg("--device", "")] if arg("--device", "") else ("OPTIX", "CUDA"):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            if [d for d in prefs.devices if d.type == kind]:
                for d in prefs.devices:
                    d.use = d.type == kind
                return kind
        except TypeError:
            continue
    return None


def fitted_cage(joined, frozen, reach, whole):
    """
    A copy of the joined game mesh with every point moved out along its normal by as much room as it
    has, up to `reach`. The room is found by a ray out from the surface through the bake source:
      - leaving through the back of a face, the point was under bake-only detail (a bolt on a skin),
        or just inside the bake source where the two levels differ: the cage has to clear that;
      - meeting the front of a face that the game mesh has too, that is another part's surface
        looking back at this one: the cage has to stop short of it, half way.
    Rays go from every corner, the middle of every edge and the middle of every face, and a corner
    takes the least room found on any face it belongs to: the cage between corners is flat, and a
    neighbour can stand over the middle of a large face and none of its corners.
    Returns the cage object and the share of points that had less than the full reach.
    """
    from mathutils import geometry
    from mathutils.bvhtree import BVHTree
    verts, polys = [], []
    for ob in frozen:
        mw, n0 = ob.matrix_world, len(verts)
        verts += [mw @ v.co for v in ob.data.vertices]
        polys += [tuple(n0 + i for i in f.vertices) for f in ob.data.polygons]
    tree = BVHTree.FromPolygons(verts, polys)
    facing = [geometry.normal([verts[i] for i in f]) for f in polys]
    # every piece of the game engine, not only the ones on this sheet: the large engine's casing is
    # on one sheet and the core it faces on another, and the core is no less in the casing's way
    gv, gp = [], []
    for ob in whole:
        mw, n0 = ob.matrix_world, len(gv)
        gv += [mw @ v.co for v in ob.data.vertices]
        gp += [tuple(n0 + i for i in f.vertices) for f in ob.data.polygons]
    own = BVHTree.FromPolygons(gv, gp)

    def room(point, n):
        clear, start = 0.0, 1e-4
        for _ in range(8):
            hit = tree.ray_cast(point + n * start, n, reach - start)
            if hit[0] is None:
                return reach
            d = start + hit[3]
            way = facing[hit[2]].dot(n)
            if way < -0.3:
                # The front of a surface. If the game mesh has a surface there too, it is another part
                # looking back at this one, with texels of its own: stop half way. If it has none,
                # this is bake-only detail standing a hair off the skin (a boss 1 mm clear of a
                # casing): it belongs on this skin, and the cage has to clear it like any other.
                mine = own.ray_cast(point + n * start, n, reach - start)
                if mine[0] is not None and abs(start + mine[3] - d) < 0.004:
                    return max(0.5 * (clear + d), 4e-4)
            # A wall the ray only grazes (the side of a stack ring, at the very station a game edge
            # lies on) is neither: taken for a surface in the way, it pinned whole bands of skin to
            # the least cage, which put the cage under the bake source's own skin (the first fitted
            # bake's olive hardware, 2026-11-24).
            if way > 0.3:
                clear = d                                 # out through the back of bake-only detail
            start = d + 1e-4
        return reach

    me = joined.data
    least = [reach] * len(me.vertices)
    step = reach * 3.0                       # how far apart a large face is probed: 66 mm on a 1 m engine
    for f in me.polygons:
        ids = list(f.vertices)
        co = [me.vertices[i].co for i in ids]
        k = len(ids)
        # A corner takes the least room at itself and the middles of its own two edges: something
        # close to one edge of a face then lowers the cage along that edge only, not over the whole
        # face. (The first try took the least of the whole face for every corner: one boss by an
        # edge pinned a skin's cage under the bake source's own surface, which stands up to 2.5 mm
        # proud of the game mesh's flat faces half way round each one.)
        edge = [room((co[i] + co[(i + 1) % k]) / 2.0, f.normal) for i in range(k)]
        corner = [min(room(co[i], me.vertices[ids[i]].normal), edge[i], edge[i - 1]) for i in range(k)]
        # The inside of the face, on a grid: a casing panel is over a square metre, and a part can
        # stand close to its middle and to none of its edges. What is found there is for all corners.
        inside = room(f.center, f.normal)
        for i in range(1, k - 1):
            a, b, c = co[0], co[i], co[i + 1]
            n = max(1, min(6, int(max((b - a).length, (c - a).length, (c - b).length) / step)))
            for u in range(1, n):
                for v in range(1, n - u):
                    inside = min(inside, room(a + (b - a) * (u / n) + (c - a) * (v / n), f.normal))
        for i in range(k):
            least[ids[i]] = min(least[ids[i]], corner[i], inside)
    cm = me.copy()
    for v in cm.vertices:
        v.co = v.co + v.normal * least[v.index]
    cage = bpy.data.objects.new(joined.name + " cage", cm)
    bpy.context.scene.collection.objects.link(cage)
    return cage, sum(1 for r in least if r < 0.98 * reach) / max(len(least), 1)


def probe(name, joined, cage, frozen, targets):
    """
    For finding a bake fault without baking: what a ray from the cage to the middle of each game face
    meets first. Prints the faces that meet a surface from behind, largest first, with what they met.
    """
    from mathutils import geometry
    from mathutils.bvhtree import BVHTree
    verts, polys, owner = [], [], []
    for ob in frozen:
        mw, n0 = ob.matrix_world, len(verts)
        verts += [mw @ v.co for v in ob.data.vertices]
        for f in ob.data.polygons:
            polys.append(tuple(n0 + i for i in f.vertices))
            owner.append(ob.name)
    tree = BVHTree.FromPolygons(verts, polys)
    facing = [geometry.normal([verts[i] for i in f]) for f in polys]
    # which game piece each joined face came from, in the order they were joined
    piece, at = [], 0
    for ob in targets:
        piece += [ob.name] * len(ob.data.polygons)
    me, cm = joined.data, cage.data
    rows, total, wrong = [], 0.0, 0.0
    for f in me.polygons:
        start = sum((cm.vertices[i].co for i in f.vertices), cm.vertices[f.vertices[0]].co * 0.0) / len(f.vertices)
        d = f.center - start
        gap = d.length
        total += f.area
        if gap < 1e-7:
            continue
        hit = tree.ray_cast(start, d / gap, gap + 0.055)
        if hit[0] is None:
            rows.append((f.area, "nothing met", piece[f.index], tuple(round(c, 3) for c in f.center), round(1000 * gap, 2), ""))
            wrong += f.area
        elif facing[hit[2]].dot(f.normal) < 0.2:
            rows.append((f.area, "met from behind", piece[f.index], tuple(round(c, 3) for c in f.center), round(1000 * gap, 2),
                         f"{owner[hit[2]]} {1000 * (hit[3] - gap):+.1f} mm past the face, its normal {tuple(round(c, 2) for c in facing[hit[2]])} ours {tuple(round(c, 2) for c in f.normal)}"))
            wrong += f.area
    rows.sort(reverse=True)
    by_piece = {}
    for r in rows:
        if r[1] == "met from behind" and "+0.0 mm" not in r[5] and "-0.0 mm" not in r[5] or r[1] == "nothing met":
            key = r[2].split(": ", 1)[1].rstrip("0123456789 ")
            by_piece[key] = by_piece.get(key, 0.0) + r[0]
    print(f"PROBE {name} by piece, cm2 (two faces back to back left out): " + ", ".join(f"{k} {1e4 * v:.0f}" for k, v in sorted(by_piece.items(), key=lambda kv: -kv[1])[:8]))
    print(f"PROBE {name}: {100 * wrong / total:.1f} % of the area goes wrong, {len(rows)} faces of {len(me.polygons)}")
    for r in rows[:14]:
        print("PROBE", r[1], f"{1e4 * r[0]:.1f} cm2", r[2], r[3], f"cage {r[4]} mm off", r[5])


def emit(mat, what):
    """Makes a material glow with one of its own numbers: 'colour', 'rough' or 'metal'. None puts a plain surface back."""
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    if what is None:
        sh = nt.nodes.new("ShaderNodeBsdfDiffuse")
        sh.inputs["Color"].default_value = (0.8, 0.8, 0.8, 1.0)
        nt.links.new(sh.outputs[0], out.inputs["Surface"])
        return
    sh = nt.nodes.new("ShaderNodeEmission")
    v = {"colour": tuple(mat.diffuse_color[:3]), "rough": (mat.roughness,) * 3, "metal": (mat.metallic,) * 3}[what]
    sh.inputs["Color"].default_value = (*v, 1.0)
    nt.links.new(sh.outputs[0], out.inputs["Surface"])


def new_image(name, colour):
    img = bpy.data.images.new(name, 2 * RES, 2 * RES, alpha=False, float_buffer=False)
    img.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    return img


def pixels(img):
    a = np.empty(img.size[0] * img.size[1] * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(img.size[1], img.size[0], 4)


def save(img, path):
    img.scale(RES, RES)
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()


def bake_sheet(scene, name):
    prefixes, ahead = SOURCES[name]
    game = bpy.data.collections["Jet engine game"]
    # the game meshes on this sheet, one object for each mesh
    targets = {}
    for ob in game.objects:
        if ob.type != "MESH" or not ob.name.startswith(U.GROUPS[name]) or not len(ob.data.polygons):
            continue
        if name in U.SPLIT and U.inside(ob.name) != U.SPLIT[name]:
            continue
        targets.setdefault(ob.data.name, ob)
    targets = list(targets.values())
    # the bake source: every object of the detailed engine, frozen as it stands at frame 1 and moved onto the game engine
    dg = bpy.context.evaluated_depsgraph_get()
    frozen = []
    shift = Matrix.Translation((ahead, 0.0, 0.0))
    for ob in list(bpy.data.collections["Jet engine"].objects):
        if ob.type != "MESH" or not ob.name.startswith(prefixes) or not len(ob.data.polygons):
            continue
        me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
        copy = bpy.data.objects.new("frozen " + ob.name, me)
        copy.matrix_world = shift @ ob.matrix_world
        scene.collection.objects.link(copy)
        frozen.append(copy)
    for ob in bpy.data.objects:
        ob.hide_render = True
    for ob in frozen:
        ob.hide_render = False
    mats = {m for ob in frozen for m in ob.data.materials if m}

    # one material for the whole sheet, holding the image being baked into
    mat = bpy.data.materials.new(f"Jet baked {name}")
    mat.use_nodes = True
    node = mat.node_tree.nodes.new("ShaderNodeTexImage")
    mat.node_tree.nodes.active = node
    for ob in targets:
        ob.data.materials.clear()               # every face to slot 0: one material is what is wanted here
        ob.data.materials.append(mat)
    # One bake a pass, not one a piece: a bake of one piece took ten seconds at this size, most of it
    # spent setting up, and an engine has up to twenty-eight. So the pieces are joined, each where it
    # stands, into one throwaway mesh that carries their UVs; what is baked into the image is the same.
    import bmesh
    jb = bmesh.new()
    for ob in targets:
        tmp = ob.data.copy()
        tmp.transform(ob.matrix_world)
        jb.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)
    jm = bpy.data.meshes.new(f"joined {name}")
    jb.to_mesh(jm)
    jb.free()
    jm.materials.append(mat)
    joined = bpy.data.objects.new(f"joined {name}", jm)
    scene.collection.objects.link(joined)
    ws = max(abs(ob.matrix_world.to_scale()[0]) for ob in targets)
    whole = [ob for ob in game.objects if ob.type == "MESH" and ob.name.startswith(U.GROUPS[name]) and len(ob.data.polygons)]
    cage, tight = fitted_cage(joined, frozen, REACH * ws, whole)
    if "--probe" in ARGS:
        probe(name, joined, cage, frozen, targets)
    print(f"cage for {name}: {100 * tight:.0f} % of its points stand closer than {1000 * REACH * ws:.0f} mm", flush=True)

    bk = scene.render.bake
    bk.use_selected_to_active = True
    bk.use_clear = False
    bk.margin = 6
    bk.margin_type = "EXTEND"
    bk.use_cage = True
    bk.cage_object = cage
    bk.cage_extrusion = 0.0
    images = {}
    passes = (("normal", "NORMAL", 16, False), ("ao", "AO", 64, False), ("colour", "EMIT", 8, True), ("rough", "EMIT", 8, False), ("metal", "EMIT", 8, False))
    if "--probe" in ARGS:
        return {"probed": name}
    for what, kind, samples, colour in passes:
        img = new_image(f"{name} {what}", colour)
        fill = {"normal": (0.5, 0.5, 1.0, 1.0), "ao": (1.0, 1.0, 1.0, 1.0), "colour": (0.5, 0.5, 0.5, 1.0), "rough": (0.6, 0.6, 0.6, 1.0),
                "metal": (0.0, 0.0, 0.0, 1.0)}[what]
        img.generated_color = fill
        img.pixels.foreach_set(np.tile(np.array(fill, dtype=np.float32), 4 * RES * RES))
        node.image = img
        scene.cycles.samples = samples
        for m in mats:
            emit(m, what if kind == "EMIT" else None)
        bk.max_ray_distance = 2.5 * REACH * ws
        bpy.ops.object.select_all(action="DESELECT")
        for src in frozen:
            src.select_set(True)
        joined.hide_render = False
        joined.select_set(True)
        bpy.context.view_layer.objects.active = joined
        if kind == "NORMAL":
            bpy.ops.object.bake(type="NORMAL", normal_space="TANGENT")
        else:
            bpy.ops.object.bake(type=kind)
        images[what] = img
        print(f"baked {name} {what}", flush=True)

    # A normal pointing into the surface is a ray that met a face from behind. Most are the second
    # skin of a sheet drawn with two faces back to back, where which of the two a ray meets is a
    # toss-up: its normal is the right one turned round, so turning it back is exact. The rest are
    # rays that passed under the bake source's skin and met something beyond; turned round, those
    # read as near enough flat, which is what a missed texel should be.
    na = pixels(images["normal"]).copy()
    back = na[..., 2] < 0.5
    na[back, :3] = 1.0 - na[back, :3]
    images["normal"].pixels.foreach_set(na.ravel())
    turned = float(back.mean())

    # R = ambient occlusion, G = roughness, B = metal
    orm = new_image(f"{name} orm", False)
    a = pixels(images["ao"]).copy()
    a[..., 1] = pixels(images["rough"])[..., 0]
    a[..., 2] = pixels(images["metal"])[..., 0]
    orm.pixels.foreach_set(a.ravel())
    paths = {}
    for what, img in (("albedo", images["colour"]), ("normal", images["normal"]), ("orm", orm)):
        paths[what] = os.path.join(OUT, f"ProcAeroParts_Jet_{name}_{what}.png")
        save(img, paths[what])
    # how much of each map the bake reached: a patch no ray landed on keeps the fill colour
    n = na
    flat = float(((abs(n[..., 0] - 0.5) < 0.004) & (abs(n[..., 1] - 0.5) < 0.004)).mean())
    black = float((pixels(images["colour"])[..., :3].max(axis=2) < 0.01).mean())
    backward = turned                                    # normals that pointed into the surface, before they were turned round

    # the game meshes wear the maps
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs[0], out.inputs["Surface"])

    def tex(path, colour):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = bpy.data.images.load(path)
        t.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
        return t
    nt.links.new(tex(paths["albedo"], True).outputs["Color"], bsdf.inputs["Base Color"])
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(tex(paths["orm"], False).outputs["Color"], sep.inputs[0])
    nt.links.new(sep.outputs[1], bsdf.inputs["Roughness"])
    nt.links.new(sep.outputs[2], bsdf.inputs["Metallic"])
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(tex(paths["normal"], False).outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])

    bk.cage_object = None
    cm = cage.data
    bpy.data.objects.remove(cage, do_unlink=True)
    bpy.data.meshes.remove(cm)
    bpy.data.objects.remove(joined, do_unlink=True)
    bpy.data.meshes.remove(jm)
    for ob in frozen:
        me = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.meshes.remove(me)
    with open(os.path.join(OUT, f"ProcAeroParts_Jet_{name}_layout.txt"), "w", encoding="utf-8") as f:
        f.write(U.layout_stamp(game, name))        # which layout these maps were baked on (uv_jet_engine.layout_stamp)
    return {"game meshes": len(targets), "bake source objects": len(frozen), "share of the sheet with a flat normal %": round(100 * flat, 1),
            "share of the sheet black %": round(100 * black, 1), "share of the sheet with a backward normal %": round(100 * backward, 2),
            "share of the cage standing close %": round(100 * tight), "maps": paths}


def main():
    scene = bpy.context.scene
    scene.frame_set(1)
    scene.render.engine = "CYCLES"
    dev = gpu()
    scene.cycles.device = "GPU" if dev else "CPU"
    scene.cycles.use_denoising = False
    # Ambient occlusion only from what is near. Left at Blender's 10 m, everything inside the casing
    # is fully shut in and bakes black: in the game the engine's insides, seen down the nozzle or
    # through a hole, were pitch black wherever the sun did not reach (the first look, 2026-11-24).
    # At AO_REACH a part is shaded where it meets or passes close to another, and no more.
    if scene.world is None:
        scene.world = bpy.data.worlds.new("bake")
    scene.world.light_settings.distance = AO_REACH
    scene.cycles.use_auto_tile = False          # a 4096 bake went through a tile file on disk, and one pass failed reading it back
    was = {ob.name: ob.hide_render for ob in bpy.data.objects}
    report = {"device": dev or "CPU"}
    for name in U.GROUPS:
        if ONLY and name not in ONLY:
            continue
        report[name] = bake_sheet(scene, name)
        print(name, report[name], flush=True)
    for ob in bpy.data.objects:
        ob.hide_render = was.get(ob.name, False)
    if not ONLY and "--probe" not in ARGS:           # a part bake, or a probe, must not replace the whole one's file
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "JetEngine_game_baked.blend"), copy=True)
    return report


if __name__ == "__main__":
    RESULT = main()
    print("bake:", RESULT)
