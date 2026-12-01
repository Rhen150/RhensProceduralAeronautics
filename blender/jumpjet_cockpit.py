"""
A jump jet cockpit: a single-seat nose for a jet that lands straight down, so the pilot has to see
the ground beside and below him. The owner asked for it on 2026-11-26: "i think we will need a jump
jet cockpit with a window like you described". What had been described to him was a sightline: from
the pilot's eye the ground ahead and below must be in sight past the floor and the instrument panel;
and that real jump jets do it with a narrow body and low canopy sills, not with a floor window.

This file is the LOOK ONLY, like window_wrap.py and inline_cockpit.py: the plain outer body with the
glazing drawn on it as thin patches 3 mm off the skin. Nothing is cut, there is no cabin, no unwrap,
no bake. Because there is no cabin, the view angles it prints are geometry only: from where the
kitten's eyes would be to the glass. A built cockpit has to keep those lines clear of the panel,
the consoles and the floor, and that is a requirement on the cabin, not something shown here.

    blender -b --factory-startup --python blender/jumpjet_cockpit.py -- <out dir (absolute)>     # pictures and numbers, headless
    exec(compile(open(p).read(), p, "exec"), {"__name__": "jumpjet_cockpit_live"})               # into the open Blender

Not given by the owner and chosen here: 1 m across at the joining face (the fighters A and B are),
3.6 m long, one pilot.

Three trials, the same body and canopy, differing in the ground windows (drawn in amber):

    G1  a pane low on each side, under the canopy rail, beside the pilot's knee and shin
    G2  a pane each side of the keel on the underside of the nose, ahead of the pedals
    G3  both

THE BODY. Cockpit A's kind of nose (a tapering round loft with cockpit_geo's bump for the canopy),
shorter, with more droop so the pilot looks over it. THE CANOPY's rail is low and slopes down toward
the nose with the droop: a narrow body and a low rail are what give a jump jet pilot his view over
the side. The panes are loops of lines on the skin's chart (inline_cockpit.Top): the rail and the
edges of the low panes are planes seen edge-on from the side, the frames cross over the top, and
the underside panes are drawn in the view from below.
"""
import importlib
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(sys._getframe().f_code.co_filename)) if "__file__" not in globals() else os.path.dirname(os.path.abspath(__file__))
if not os.path.isdir(HERE) or not os.path.exists(os.path.join(HERE, "inline_cockpit.py")):
    HERE = os.path.join(os.environ.get("PROCAERO_REPO", os.getcwd()), "blender")
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import inline_cockpit as IC                               # noqa: E402

importlib.reload(IC)
G, S, WW = IC.G, IC.S, IC.WW

COLLECTION = "Jump jet cockpit trials (plain body)"
TRIALS = [
    {"code": "G1", "ground": ("knee",), "pattern": "Jump jet, low side panes"},
    {"code": "G2", "ground": ("chin",), "pattern": "Jump jet, underside panes"},
    {"code": "G3", "ground": ("knee", "chin"), "pattern": "Jump jet, both"},
]

LENGTH, RADIUS, TAPER_FROM = 3.6, 0.5, 1.2
HUMP = (0.45, 2.90, 0.40)                   # the canopy bump: from, to, height
SEAT = (1.85, 0.0, 0.40)                    # the seat point; the kitten's eyes are 0.125 above it
GAP, CORNER = 0.065, 0.045                  # the width of a frame or post, and the corner radius of a pane
RAIL = ((1.10, 0.26), -0.145)               # the canopy rail in the side view: a point on it, and its slope (it falls toward the nose)
REAR = ((1.10, 0.15), (1.42, 1.20))         # the canopy's back edge, side view: leans forward going up
BOW = ((2.30, 0.00), (2.12, 1.20))          # the bow between canopy and windscreen: leans back going up
FRONT = ((2.42, -0.10), (3.05, 0.55))       # the windscreen's base: runs forward as it rises, to the top of the nose
KNEE = {"drop": 0.26, "rear": ((1.98, 0.35), (2.08, -0.50)), "front": ((2.72, 0.35), (2.50, -0.50))}     # a low side pane, side view
CHIN = {"inner": ((2.25, 0.08), (3.05, 0.08)), "outer": ((2.25, 0.30), (3.05, 0.17)), "rear": 2.35, "front": 2.95}   # an underside pane, seen from below


def log(*a):
    print("[jumpjet]", *a)
    sys.stdout.flush()


def rail(x):
    (x0, z0), k = RAIL
    return z0 + k * (x - x0)


def spec_g():
    L, R, x0 = LENGTH, RADIUS, TAPER_FROM

    def shape(x):
        tau = (x - x0) / (L - x0)
        s = S.nose(tau, 1.9, 0.85)
        droop = -0.30 * max(tau, 0.0) ** 2
        xi = min(max((x - HUMP[0]) / (HUMP[1] - HUMP[0]), 0.0), 1.0)
        f = math.sin(math.pi * xi ** 1.5) ** 1.1 if 0.0 < xi < 1.0 else 0.0
        return {"w": R * s, "zt": droop + R * s, "zb": droop - R * s, "zc": droop, "nt": 2.0, "nb": 2.2,
                "bh": HUMP[2] * f, "bw": 0.20 + 0.20 * math.sqrt(f)}

    return {"name": "G", "title": "single-seat jump jet nose", "D": 2 * R, "L": L, "shape": shape, "nose_cluster": 1.9,
            "seats": [{"eye": SEAT, "role": "pilot"}]}


def glazing(spec, ground):
    """The panes on this body: (name, outline on the chart, is it a ground window) each."""
    top = IC.Top(spec)
    rail_l = top.line((0.95, rail(0.95)), (3.05, rail(3.05)), 1)
    rail_r = [(x, -s) for x, s in rail_l]
    rear, bow_c = top.frame(*REAR), top.frame(*BOW)
    bow_w = top.frame((BOW[0][0] + GAP, BOW[0][1]), (BOW[1][0] + GAP, BOW[1][1]))
    front = top.frame(*FRONT)
    panes = [("canopy", IC.pane([bow_c, rail_l, rear, rail_r], CORNER, "canopy"), False),
             ("windscreen", IC.pane([bow_w, rail_l, front, rail_r], CORNER, "windscreen"), False)]
    both = lambda name, o: [(name + ", left", o, True), (name + ", right", [(x, -s) for x, s in reversed(o)], True)]
    if "knee" in ground:
        hi = top.line((1.80, rail(1.80) - GAP), (2.95, rail(2.95) - GAP), 1)
        lo = top.line((1.80, rail(1.80) - GAP - KNEE["drop"]), (2.95, rail(2.95) - GAP - KNEE["drop"]), 1)
        panes += both("low side pane", IC.pane([hi, top.line(*KNEE["front"], 1), lo, top.line(*KNEE["rear"], 1)], CORNER, "knee"))
    if "chin" in ground:
        c = CHIN
        lines = [top.post(*c["inner"], 1, lower=True), top.post((c["front"], 0.02), (c["front"], 0.40), 1, lower=True),
                 top.post(*c["outer"], 1, lower=True), top.post((c["rear"], 0.02), (c["rear"], 0.45), 1, lower=True)]
        panes += both("underside pane", IC.pane(lines, CORNER, "chin"))
    return top, panes


def views(spec, top, panes):
    """What the pilot could see, as geometry: angles in degrees down from level, from the kitten's eyes to the glass."""
    eye = Vector(SEAT) + Vector((0.0, 0.0, 0.125))
    shape = spec["shape"]
    out = {}
    # over the side: to the rail, square to the body
    p = top.point(eye.x, top.s_of_z(eye.x, rail(eye.x)))
    out["over the side, deg down"] = round(math.degrees(math.atan2(eye.z - p.z, abs(p.y))))
    # over the nose: the top line ahead of the windscreen's base is what hides the ground straight ahead
    base = next(x for x, sv in top.frame(*FRONT) if sv == 0.0)            # where the windscreen's base crosses the top of the nose
    xs = np.linspace(base, spec["L"], 200)
    out["over the nose, deg down"] = round(min(math.degrees(math.atan2(eye.z - top.top(x), x - eye.x)) for x in xs))
    for kind in ("low side pane", "underside pane"):
        els, azs = [], []
        for name, outline, _ in panes:
            if name != kind + ", left":
                continue
            cx, cs = sum(q[0] for q in outline) / len(outline), sum(q[1] for q in outline) / len(outline)
            for q in outline[::max(1, len(outline) // 20)]:
                for t in (0.5, 1.0):
                    d = top.point(cx + t * (q[0] - cx), cs + t * (q[1] - cs)) - eye
                    els.append(-math.degrees(math.asin(d.z / d.length)))
                    azs.append(math.degrees(math.atan2(d.y, d.x)))
        if els:
            out[kind] = {"deg down": (round(min(els)), round(max(els))), "deg round from ahead": (round(min(azs)), round(max(azs)))}
    return out


def build_trial(trial, coll, location):
    spec = spec_g()
    top, panes = glazing(spec, trial["ground"])
    name = f'JumpJetTrial {trial["code"]}'
    bm = WW.fuselage(spec, m=240, n=320)
    me = bpy.data.meshes.new(name + " fuselage")
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = True
    me.materials.append(WW.material("WrapTrial paint", (0.62, 0.64, 0.66), 0.45))
    fus = bpy.data.objects.new(name + " fuselage", me)
    fus.location = location
    coll.objects.link(fus)
    gb = bmesh.new()
    missed = sum(WW.pane_mesh(gb, top.at, outline, 1 if fresh else 0) for _, outline, fresh in panes)
    gm = bpy.data.meshes.new(name + " pattern")
    gb.to_mesh(gm)
    gb.free()
    gm.materials.append(WW.material("WrapTrial glass", (0.012, 0.018, 0.024), 0.08))
    gm.materials.append(WW.material("WrapTrial new glass", (0.55, 0.26, 0.02), 0.18))
    gl = bpy.data.objects.new(name + " pattern", gm)
    gl.parent = fus
    coll.objects.link(gl)
    gl["code"] = trial["code"]
    rep = {"body": f'{spec["D"]:g} m across, {spec["L"]:g} m long, one pilot', "panes": len(panes), "ground windows": sum(1 for p in panes if p[2]),
           "points that found no skin": missed, "pilot's eyes at": tuple(round(v, 2) for v in Vector(SEAT) + Vector((0, 0, 0.125))),
           "canopy top above the eyes, m": round(max(top.top(SEAT[0] + d) for d in (-0.1, 0.0, 0.1)) - SEAT[2] - 0.125, 2),
           "view": views(spec, top, panes)}
    return fus, gl, rep


def collection():
    coll = bpy.data.collections.get(COLLECTION)
    if coll is None:
        coll = bpy.data.collections.new(COLLECTION)
        bpy.context.scene.collection.children.link(coll)
    for o in list(coll.objects):
        data = o.data
        bpy.data.objects.remove(o, do_unlink=True)
        if data is not None and data.users == 0:
            (bpy.data.meshes if isinstance(data, bpy.types.Mesh) else bpy.data.curves).remove(data)
    return coll


def build_all(origin=(18.0, 31.0, 0.0), step_x=8.0):
    """The three trials in the open scene, in a row behind the inline cockpits (which stand at y = 26). Replaces the last lot."""
    coll = collection()
    out = {}
    for j, t in enumerate(TRIALS):
        fus, gl, rep = build_trial(t, coll, (origin[0] + step_x * j, origin[1], origin[2]))
        WW.add_labels(coll, fus, t["code"], t)
        out[t["code"]] = rep
        log(t["code"], rep)
    return out


def render_all(out_dir):
    os.makedirs(out_dir, exist_ok=True)
    sc = bpy.context.scene
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 24
    sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = 1000, 640
    sc.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("jumpjet")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.60, 0.65, 0.72, 1.0)
    bg.inputs[1].default_value = 0.9
    sc.world = world
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 2.6
    sun.rotation_euler = (math.radians(50), 0.0, math.radians(120))
    sc.collection.objects.link(sun)
    fill = bpy.data.objects.new("fill", bpy.data.lights.new("fill", "SUN"))       # from below, so the underside view is not black
    fill.data.energy = 1.2
    fill.rotation_euler = (math.radians(150), 0.0, math.radians(120))
    sc.collection.objects.link(fill)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.lens = 70
    sc.collection.objects.link(cam)
    sc.camera = cam
    coll = collection()
    result = {}
    for t in TRIALS:
        for o in list(coll.objects):
            o.hide_render = True
        fus, gl, rep = build_trial(t, coll, (0.0, 0.0, 0.0))
        result[t["code"]] = {"pattern": t["pattern"], "summary": rep}
        log(t["code"], rep)
        for vname, d in (("quarter", (1.0, 0.75, 0.42)), ("side", (0.0, 1.0, 0.05)), ("front", (1.0, 0.0, 0.10)), ("under", (1.0, 0.75, -0.65))):
            WW.look(cam, (0.5 * LENGTH + 0.2, 0.0, 0.12), d, 8.6)
            sc.render.filepath = os.path.join(out_dir, f'{t["code"]}_{vname}.png')
            bpy.ops.render.render(write_still=True)
    with open(os.path.join(out_dir, "jumpjet_report.json"), "w", encoding="utf-8") as f:
        json.dump(result, f, indent=1)
    return result


if __name__ == "jumpjet_cockpit_live":
    RESULT = build_all()
elif __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    render_all(os.path.abspath(argv[0]) if argv else os.path.join(HERE, "renders", "jumpjet_cockpit"))
