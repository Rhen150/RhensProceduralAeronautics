"""Phase 5 bake (docs/PARTS_PLAN.md): bakes one part's detailed model onto its game mesh.

The catalogue (tools/MeshDump) holds each part twice: the bake source in "parts" (Lod Detail.Bake:
the reference model plus bake-only lines, clamps, rivets and placards) and the game mesh in "game"
(Lod Detail.Game: fewer segments, small hardware simplified). This script:

1. builds both, piece by piece, at the part's first pose; the game pieces get a second UV map,
   "Bake": the generator's own unwrap (Piece.Uv2), packed into one atlas for the part by Atlas.Pack;
2. bakes, piece by piece with every other piece hidden (so no piece shadows another in the AO),
   a tangent-space normal map and an ambient occlusion map from the bake source onto the game mesh;
3. bakes the surface (owner, 2026-11-19: "procedural materials baked into textures"): the palette's
   colour, roughness and metal (UV0) weathered procedurally, grime in the crevices (from the baked
   AO), paint worn to bare metal on exposed spots (noise, only where the AO is open), roughness
   and metal following both, into an albedo map and an ORM map (R occlusion, G roughness, B metal,
   the glTF packing) on the same atlas;
4. gives the game pieces a review material (palette colours on UV0, the baked maps on "Bake") and
   saves blender/bake/<part>.blend with the maps beside it.

    blender -b --factory-startup --python blender/bake_part.py -- --part oleo_m [--res N] [--samples 128] [--extrusion 0.6] [--render] [--cpu]

--cpu bakes on the CPU even when a GPU is there (a render elsewhere may need it).
--extrusion caps the cage distance in inches (default 1.0). Each piece's own reach is measured: the
farthest bake-source vertex from its game surface, so pieces with no bake-only detail bake tight.
--render also writes blender/renders/bake_<part>.png: bake source, game mesh bare, game mesh baked.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Quaternion, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
LIB = {"__name__": "build_models_lib", "ARGS": [], "__file__": os.path.join(HERE, "build_models.py")}
with open(os.path.join(HERE, "build_models.py"), encoding="utf-8") as f:
    exec(f.read(), LIB)

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default=None):
    if name in ARGS:
        i = ARGS.index(name)
        return ARGS[i + 1] if i + 1 < len(ARGS) and not ARGS[i + 1].startswith("--") else True
    return default


PART = arg("--part", "oleo_m")
RES = int(arg("--res", 0))  # 0: the size the catalogue packed the part for (Atlas.ResolutionFor)
SAMPLES = int(arg("--samples", 128))
INCH = 0.0254
EXTRUSION = float(arg("--extrusion", 1.0)) * INCH
OUT = os.path.join(HERE, "bake")
os.makedirs(OUT, exist_ok=True)


def gpu():
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for kind in ("OPTIX", "CUDA"):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            devs = [d for d in prefs.devices if d.type == kind]
            if devs:
                for d in prefs.devices:
                    d.use = d.type == kind
                return kind
        except TypeError:
            continue
    return None


def place(obj, pose):
    obj.rotation_mode = "QUATERNION"
    obj.location = Vector(pose["p"])
    obj.rotation_quaternion = Quaternion(pose["q"])


def new_image(name, colour, data):
    img = bpy.data.images.new(name, RES, RES, alpha=False, float_buffer=False)
    img.generated_color = colour
    if data:
        img.colorspace_settings.name = "Non-Color"
    return img


def build():
    with open(os.path.join(LIB["CATALOG_DIR"], "catalog.json"), encoding="utf-8") as f:
        cat = json.load(f)
    high = next(p for p in cat["parts"] if p["id"] == PART)
    low = next(p for p in cat["game"] if p["id"] == PART)
    global RES
    RES = RES or low.get("resolution", 2048)
    scene = LIB["reset_scene"]()
    pal = LIB["palette_material"](cat)
    pose_name = next(iter(high["poses"]))
    pose = high["poses"][pose_name]
    col_h = LIB["collection"]("Bake source (high)")
    col_l = LIB["collection"]("Game mesh (low)")
    pairs = []
    for hp in high["pieces"]:
        lp = next((q for q in low["pieces"] if q["name"] == hp["name"]), None)
        # No game piece, or an empty one (a washer or cotter pin is only baked): nothing to bake onto.
        if lp is None or not lp["indices"] or hp["name"] not in pose:
            continue
        oh = bpy.data.objects.new(f"{hp['name']}_high", LIB["piece_mesh"](PART, hp, pal))
        ol = bpy.data.objects.new(f"{hp['name']}_low", LIB["piece_mesh"](PART + "_game", lp, pal))
        col_h.objects.link(oh)
        col_l.objects.link(ol)
        place(oh, pose[hp["name"]])
        place(ol, pose[hp["name"]])
        pairs.append((oh, ol))
    return scene, pal, pairs, low


def unwrap(pairs, low):
    """The generator's own unwrap (Piece.Uv2, packed by Atlas.Pack) as the "Bake" UV map."""
    for _, ol in pairs:
        piece = next(q for q in low["pieces"] if f"{q['name']}_low" == ol.name)
        uvs = piece["uvs2"]
        uv = ol.data.uv_layers.new(name="Bake")
        for loop in ol.data.loops:
            v = loop.vertex_index
            uv.data[loop.index].uv = (uvs[2 * v], 1.0 - uvs[2 * v + 1])


def piece_reach(oh, ol):
    """How far the cage has to stand out for this piece: the farthest any bake-source vertex lies
    from the game surface, plus a margin, between 0.03 in and EXTRUSION. A piece whose game mesh only
    has fewer segments needs almost none, and a long reach there lets rays jump across thin flanges
    and print the far side's edges onto the near face."""
    from mathutils.bvhtree import BVHTree
    dg = bpy.context.evaluated_depsgraph_get()
    tree = BVHTree.FromObject(ol, dg)
    to_low = ol.matrix_world.inverted() @ oh.matrix_world
    far = 0.0
    for v in oh.data.vertices:
        hit = tree.find_nearest(to_low @ v.co)
        if hit[0] is not None:
            far = max(far, hit[3])
    return min(EXTRUSION, max(0.03 * INCH, 1.15 * far + 0.02 * INCH))


def bake(scene, pairs):
    scene.render.engine = "CYCLES"
    # --cpu: leave the GPU alone (owner, 2026-11-19: a Houdini render holds it).
    dev = None if "--cpu" in ARGS else gpu()
    scene.cycles.device = "GPU" if dev else "CPU"
    scene.cycles.samples = SAMPLES
    scene.render.bake.use_clear = False
    # Bleed no wider than the gap Atlas.Pack leaves between charts (1 px up to 256, then res / 256):
    # a wider one paints a neighbour, and a hidden chart's black AO onto a visible one.
    scene.render.bake.margin = max(1, RES // 256)
    scene.render.bake.use_selected_to_active = True
    scene.render.bake.cage_extrusion = EXTRUSION
    scene.render.bake.max_ray_distance = 2.5 * EXTRUSION
    nimg = new_image(f"{PART}_normal", (0.5, 0.5, 1.0, 1.0), True)
    aimg = new_image(f"{PART}_ao", (1.0, 1.0, 1.0, 1.0), True)
    target = bpy.data.materials.new("BakeTarget")
    target.use_nodes = True
    node = target.node_tree.nodes.new("ShaderNodeTexImage")
    uvn = target.node_tree.nodes.new("ShaderNodeUVMap")
    uvn.uv_map = "Bake"
    target.node_tree.links.new(uvn.outputs["UV"], node.inputs["Vector"])
    target.node_tree.nodes.active = node
    saved = {}
    for oh, ol in pairs:
        saved[ol.name] = list(ol.data.materials)
        ol.data.materials.clear()
        ol.data.materials.append(target)
        ol.data.uv_layers["Bake"].active = True
    every = [o for pr in pairs for o in pr]
    reach = {ol.name: piece_reach(oh, ol) for oh, ol in pairs}
    for kind, img in (("NORMAL", nimg), ("AO", aimg)):
        node.image = img
        for oh, ol in pairs:
            for o in every:
                o.hide_render = o not in (oh, ol)
            bpy.ops.object.select_all(action="DESELECT")
            oh.select_set(True)
            ol.select_set(True)
            bpy.context.view_layer.objects.active = ol
            scene.render.bake.cage_extrusion = reach[ol.name]
            scene.render.bake.max_ray_distance = 2.5 * reach[ol.name]
            print(f"bake {kind} {ol.name} reach {reach[ol.name] / INCH:.2f} in", flush=True)
            bpy.ops.object.bake(type=kind, normal_space="TANGENT")
    for o in every:
        o.hide_render = False
    for oh, ol in pairs:
        ol.data.materials.clear()
        for m in saved[ol.name]:
            ol.data.materials.append(m)
    for img in (nimg, aimg):
        img.filepath_raw = os.path.join(OUT, f"{img.name}.png")
        img.file_format = "PNG"
        img.save()
    return nimg, aimg


def surface_material(pal, aimg, out):
    """The weathered surface as emission, for baking: out "albedo" (colour) or "orm" (AO, roughness, metal)."""
    mat = pal.copy()
    mat.name = f"{PART}_surface_{out}"
    nt = mat.node_tree
    for n in list(nt.nodes):
        if n.type not in ("TEX_IMAGE",):
            nt.nodes.remove(n)
    alb = next(n for n in nt.nodes if n.image and "albedo" in n.image.name)
    orm = next(n for n in nt.nodes if n.image and "orm" in n.image.name)
    N = nt.nodes.new
    L = nt.links.new
    uv0 = N("ShaderNodeUVMap"); uv0.uv_map = "UV0"
    uvb = N("ShaderNodeUVMap"); uvb.uv_map = "Bake"
    L(uv0.outputs["UV"], alb.inputs["Vector"]); L(uv0.outputs["UV"], orm.inputs["Vector"])
    ao = N("ShaderNodeTexImage"); ao.image = aimg
    L(uvb.outputs["UV"], ao.inputs["Vector"])
    sep = N("ShaderNodeSeparateColor"); L(orm.outputs["Color"], sep.inputs["Color"])
    # Grime: where the AO closes in, (1 - AO)^1.5 at most 60%.
    inv = N("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1.0
    L(ao.outputs["Color"], inv.inputs[1])
    gp = N("ShaderNodeMath"); gp.operation = "POWER"; gp.inputs[1].default_value = 1.5
    L(inv.outputs[0], gp.inputs[0])
    grime = N("ShaderNodeMath"); grime.operation = "MULTIPLY"; grime.inputs[1].default_value = 0.6; grime.use_clamp = True
    L(gp.outputs[0], grime.inputs[0])
    # Wear: object-space noise (about 4 cm features), sharpened, only where the AO is open.
    tc = N("ShaderNodeTexCoord")
    noise = N("ShaderNodeTexNoise"); noise.inputs["Scale"].default_value = 25.0; noise.inputs["Detail"].default_value = 8.0
    L(tc.outputs["Object"], noise.inputs["Vector"])
    ramp = N("ShaderNodeMapRange"); ramp.inputs["From Min"].default_value = 0.66; ramp.inputs["From Max"].default_value = 0.72
    L(noise.outputs["Fac"], ramp.inputs["Value"])
    open_ = N("ShaderNodeMapRange"); open_.inputs["From Min"].default_value = 0.85; open_.inputs["From Max"].default_value = 1.0
    L(ao.outputs["Color"], open_.inputs["Value"])
    wear = N("ShaderNodeMath"); wear.operation = "MULTIPLY"
    L(ramp.outputs["Result"], wear.inputs[0]); L(open_.outputs["Result"], wear.inputs[1])
    # Colour: palette -> grime -> bare metal.
    c1 = N("ShaderNodeMix"); c1.data_type = "RGBA"; c1.inputs["B"].default_value = (0.12, 0.105, 0.09, 1.0)
    L(grime.outputs[0], c1.inputs["Factor"]); L(alb.outputs["Color"], c1.inputs["A"])
    c2 = N("ShaderNodeMix"); c2.data_type = "RGBA"; c2.inputs["B"].default_value = (0.55, 0.56, 0.58, 1.0)
    L(wear.outputs[0], c2.inputs["Factor"]); L(c1.outputs["Result"], c2.inputs["A"])
    # Roughness: palette, rougher with grime, smoother and metallic where worn; fine noise variation.
    fine = N("ShaderNodeTexNoise"); fine.inputs["Scale"].default_value = 120.0
    L(tc.outputs["Object"], fine.inputs["Vector"])
    fv = N("ShaderNodeMapRange"); fv.inputs["To Min"].default_value = -0.06; fv.inputs["To Max"].default_value = 0.06
    L(fine.outputs["Fac"], fv.inputs["Value"])
    r1 = N("ShaderNodeMix"); r1.data_type = "FLOAT"; r1.inputs["B"].default_value = 0.95
    L(grime.outputs[0], r1.inputs["Factor"]); L(sep.outputs["Green"], r1.inputs["A"])
    r2 = N("ShaderNodeMix"); r2.data_type = "FLOAT"; r2.inputs["B"].default_value = 0.35
    L(wear.outputs[0], r2.inputs["Factor"]); L(r1.outputs["Result"], r2.inputs["A"])
    r3 = N("ShaderNodeMath"); r3.operation = "ADD"; r3.use_clamp = True
    L(r2.outputs["Result"], r3.inputs[0]); L(fv.outputs["Result"], r3.inputs[1])
    m1 = N("ShaderNodeMix"); m1.data_type = "FLOAT"; m1.inputs["B"].default_value = 1.0
    L(wear.outputs[0], m1.inputs["Factor"]); L(sep.outputs["Blue"], m1.inputs["A"])
    comb = N("ShaderNodeCombineColor")
    L(ao.outputs["Color"], comb.inputs["Red"]); L(r3.outputs[0], comb.inputs["Green"]); L(m1.outputs["Result"], comb.inputs["Blue"])
    em = N("ShaderNodeEmission")
    L(c2.outputs["Result"] if out == "albedo" else comb.outputs["Color"], em.inputs["Color"])
    o = N("ShaderNodeOutputMaterial")
    L(em.outputs["Emission"], o.inputs["Surface"])
    return mat


def bake_surface(scene, pairs, pal, aimg):
    """Bakes the weathered surface (albedo, ORM) on each game piece alone, onto the Bake atlas."""
    scene.render.bake.use_selected_to_active = False
    scene.cycles.samples = 4
    out = {}
    lows = [ol for _, ol in pairs]
    for kind in ("albedo", "orm"):
        img = new_image(f"{PART}_{kind}", (0.5, 0.5, 0.5, 1.0), kind == "orm")
        mat = surface_material(pal, aimg, kind)
        tgt = mat.node_tree.nodes.new("ShaderNodeTexImage")
        tgt.image = img
        uvb = next(n for n in mat.node_tree.nodes if n.type == "UVMAP" and n.uv_map == "Bake")
        mat.node_tree.links.new(uvb.outputs["UV"], tgt.inputs["Vector"])
        mat.node_tree.nodes.active = tgt
        saved = {}
        for ol in lows:
            saved[ol.name] = list(ol.data.materials)
            ol.data.materials.clear()
            ol.data.materials.append(mat)
            ol.data.uv_layers["Bake"].active = True
        for ol in lows:
            for o in bpy.data.objects:
                o.hide_render = o is not ol
            bpy.ops.object.select_all(action="DESELECT")
            ol.select_set(True)
            bpy.context.view_layer.objects.active = ol
            print(f"bake {kind} {ol.name}", flush=True)
            bpy.ops.object.bake(type="EMIT")
        for o in bpy.data.objects:
            o.hide_render = False
        for ol in lows:
            ol.data.materials.clear()
            for m in saved[ol.name]:
                ol.data.materials.append(m)
        img.filepath_raw = os.path.join(OUT, f"{img.name}.png")
        img.file_format = "PNG"
        img.save()
        out[kind] = img
    return out["albedo"], out["orm"]


def review_material(pal, nimg, aimg):
    """The palette colours on UV0, darkened by the baked AO and lit through the baked normals."""
    mat = pal.copy()
    mat.name = f"{PART}_baked_review"
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    uvb = nt.nodes.new("ShaderNodeUVMap")
    uvb.uv_map = "Bake"
    uvb.location = (-1100, -500)
    uv0 = nt.nodes.new("ShaderNodeUVMap")
    uv0.uv_map = "UV0"
    uv0.location = (-1100, 200)
    tex = next(n for n in nt.nodes if n.type == "TEX_IMAGE" and n.image and "albedo" in n.image.name)
    nt.links.new(uv0.outputs["UV"], tex.inputs["Vector"])
    for n in nt.nodes:
        if n.type == "TEX_IMAGE" and n is not tex:
            nt.links.new(uv0.outputs["UV"], n.inputs["Vector"])
    nmap_t = nt.nodes.new("ShaderNodeTexImage")
    nmap_t.image = nimg
    nmap_t.location = (-800, -500)
    nt.links.new(uvb.outputs["UV"], nmap_t.inputs["Vector"])
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nmap.uv_map = "Bake"
    nmap.location = (-450, -500)
    nt.links.new(nmap_t.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    ao_t = nt.nodes.new("ShaderNodeTexImage")
    ao_t.image = aimg
    ao_t.location = (-800, 500)
    nt.links.new(uvb.outputs["UV"], ao_t.inputs["Vector"])
    mul = nt.nodes.new("ShaderNodeMix")
    mul.data_type = "RGBA"
    mul.blend_type = "MULTIPLY"
    mul.inputs["Factor"].default_value = 1.0
    mul.location = (-300, 300)
    nt.links.new(tex.outputs["Color"], mul.inputs["A"])
    nt.links.new(ao_t.outputs["Color"], mul.inputs["B"])
    nt.links.new(mul.outputs["Result"], bsdf.inputs["Base Color"])
    nt.nodes.active = tex
    return mat


if __name__ == "__main__":
    scene, pal, pairs, low = build()
    unwrap(pairs, low)
    nimg, aimg = bake(scene, pairs)
    if "--no-surface" not in ARGS:
        bake_surface(scene, pairs, pal, aimg)
    rev = review_material(pal, nimg, aimg)
    for _, ol in pairs:
        ol.data.materials[0] = rev
    scene.render.engine = "BLENDER_EEVEE"
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, f"{PART}.blend"))
    print("saved", os.path.join(OUT, f"{PART}.blend"))
