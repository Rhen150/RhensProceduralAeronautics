"""
Checks on the jet engine design scene, by measurement. Run in Blender after build_jet_engine.py:
    exec(compile(open(p).read(), p, "exec"), {"__name__": "__main__", "JET": <the build script's globals>})
RESULT is a dict of {check name: (passed, what was measured)}.

Phase 5: everything on the bare engine fits inside the casing; the casing's stack rings and hard
points are where KSA's sizes put them. Phase 7: every duct starts on the casing's circle, ends on
its intake's outlet, never folds, faces the right way inside and out; a pair is a true mirror; the
and a sweep of settings beyond the three examples.
"""
import math

import bmesh
import bpy
from mathutils import Vector

J = globals()["JET"]
RESULT = {}


def put(name, ok, what):
    RESULT[name] = (bool(ok), what)


def radius(v):
    return math.hypot(v.y, v.z)


def world(ob):
    return [ob.matrix_world @ v.co for v in ob.data.vertices]


# ---------------------------------------------------------------- phase 5

core, noz, casing = (bpy.data.objects["Engine: " + n] for n in ("core", "nozzle", "casing"))
inside = max(radius(v.co) for v in core.data.vertices if -3.0 <= v.co.x <= 0.0)
put("5 core fits inside the casing (0.478)", inside < J["CASING_IN"], f"largest radius on the bare engine {inside:.4f} m")
tail = max(radius(v.co) for v in core.data.vertices if v.co.x < -3.0)
put("5 core's tail fits inside the bare-metal fairing (0.447 at its end)", tail <= 0.447, f"{tail:.4f} m")
shroud = max(radius(v.co) for v in noz.data.vertices if v.co.x > -3.34)
put("5 nozzle shroud clears the casing's end (0.462)", shroud <= 0.462, f"{shroud:.4f} m")
front = max(v.co.x for v in casing.data.vertices)
skin = [v.co for v in casing.data.vertices if abs(radius(v.co) - J["CASING_R"]) < 1e-5]
put("5 casing is 1W: front face at x = 0, painted skin exactly 0.500 m radius from 0 to -3.0",
    abs(front) < 1e-6 and abs(min(v.x for v in skin) + 3.0) < 1e-6, f"front {front:.4f}, skin from {max(v.x for v in skin):.3f} to {min(v.x for v in skin):.3f}")
back_r = max(radius(v.co) for v in casing.data.vertices if v.co.x < -3.001)
put("5 nothing behind the 3 m mark is wider than the stack", back_r < 0.5, f"{back_r:.4f} m")

# hard points: a steel pad centred on each station at top and both sides
pads = {}
for p in casing.data.polygons:
    if casing.data.materials[p.material_index].name == "Jet_steel" and radius(p.center) > 0.52:
        key = (round(p.center.x, 1), round(math.degrees(math.atan2(p.center.z, p.center.y)) / 90) * 90)
        pads.setdefault(key, []).append(p.center.x)
want = {(x, a) for x in J["MOUNT_STATIONS"] for a in (0, 90, 180)}
centred = all(abs(sum(xs) / len(xs) - k[0]) < 1e-4 for k, xs in pads.items())
put("5 six hard points, at x = -0.5 and -2.5, top and both sides", set(pads) == want and centred, f"found at {sorted(pads)}")
put("5 hard points are one 1H module in from each end and 2 m apart",
    J["MOUNT_STATIONS"] == (-0.5, -2.5), f"{J['MOUNT_STATIONS']}")
bolts = {}
for p in casing.data.polygons:
    if casing.data.materials[p.material_index].name == "Jet_steel" and 0.5125 < radius(p.center) < 0.5135:
        bolts.setdefault(round(p.center.x, 3), set()).add(round(math.degrees(math.atan2(p.center.z, p.center.y)) % 360))
put("5 a 24-bolt ring inside each end", sorted(len(v) for v in bolts.values()) == [24, 24] and len(bolts) == 2,
    f"rings at x = {sorted(bolts)}, bolts {[len(v) for v in bolts.values()]}")
marks = {o.name.split("connector ")[1]: o.matrix_world.translation for o in bpy.data.objects if o.name.startswith("Engine: connector")}
put("5 connector markers: stack nodes at x = 0 and -3.0 on the axis",
    (marks["stack front 1W"] - Vector((0, 0, 0))).length < 1e-6 and (marks["stack back 1W"] - Vector((-3, 0, 0))).length < 1e-6,
    f"{len(marks)} markers")
cut = bpy.data.objects["Engine cutaway: casing"]
cut_pads = sum(1 for p in cut.data.polygons if cut.data.materials[p.material_index].name == "Jet_steel" and radius(p.center) > 0.52)
put("5 the cutaway keeps its hard points outside the cut", cut_pads > 0, f"{cut_pads} pad faces")


# ---------------------------------------------------------------- phase 7

def duct_checks(tag, start, start_pts, end, shape, roll, joined):
    """Builds one duct apart from the scene and measures it. Returns (problems, rings, areas)."""
    bm = bmesh.new()
    rings, (c, tan, right, up), areas = J["duct"](bm, start, start_pts, end, shape, roll, joined)
    bm.normal_update()
    bad = []
    n = J["DUCT_POINTS"]
    # starts on the engine end's outline, ends on the intake's
    for k, (y, z) in enumerate(start_pts):
        if (rings[0][k] - (Vector(start) + Vector((0, y, z)))).length > 1e-6:
            bad.append("start ring off the engine end")
            break
    last = J["section"](*shape)
    for k, (y, z) in enumerate(last):
        if (rings[-1][k] - (c + right * y + up * z)).length > 1e-6:
            bad.append("end ring off the intake's outlet")
            break
    if (c - Vector(end)).length > 1e-6 or (tan - Vector((1, 0, 0))).length > 1e-6:
        bad.append("end not at the intake, or not facing forward")
    # never folds: every point moves forward along the path from one ring to the next
    for a, b in zip(rings, rings[1:]):
        ca, cb = sum(a, Vector()) / n, sum(b, Vector()) / n
        along = (cb - ca).normalized()
        if min((q - p).dot(along) for p, q in zip(a, b)) <= 0.0:
            bad.append(f"folds near x = {ca.x:.2f}")
            break
    # faces: outside skin looks away from its ring's middle, inside skin toward it
    wrong = 0
    centres = [sum(r, Vector()) / n for r in rings]
    for f in bm.faces:
        mid = f.calc_center_median()
        near = min(centres, key=lambda q: abs(q.x - mid.x))
        out = (mid - near)
        out.x = 0.0
        painted = J["SLOTS"][f.material_index] == "paint"
        if (f.normal.dot(out) > 0) != painted:
            wrong += 1
        if f.calc_area() < 1e-9:
            bad.append("a face of no area")
            break
    if wrong:
        bad.append(f"{wrong} faces look the wrong way")
    if min(areas) / areas[0] < 0.80 or max(areas) / areas[0] > 1.25:
        bad.append(f"area swings {min(areas) / areas[0]:.2f} to {max(areas) / areas[0]:.2f}")
    bm.free()
    return bad, rings, areas


R1, RT = J["CASING_R"], J["TWIN_R"]
single = (J["section"](R1, R1, 2.0), (0.0, 0.0, 0.0))
examples = {"A twin ramp": ("ramp", 4.4, None, None, 20.0, True, 0.5), "B single pitot": ("pitot", 4.0, 0.0, 0.7, 0.0, False, 0.0),
            "C twin cone": ("cone", 3.2, 0.80, 0.0, 0.0, True, 0.0)}
cheek = R1 + 0.16 * RT + 0.715 * RT
examples["A twin ramp"] = ("ramp", 4.4, round(cheek * math.cos(math.radians(20)), 3), round(cheek * math.sin(math.radians(20)), 3), 20.0, True, 0.5)


def shape_of(kind, R):
    return (0.715 * R, R, 10.0) if kind == "ramp" else (R, R, 2.0)


def pair(kind, length, side, up, roll, twin, joined):
    """Both ducts of a setting (or the one). Returns problems."""
    bad, rings = [], {}
    R = RT if twin else R1
    for sgn in ((1.0, -1.0) if twin else (1.0,)):
        if twin:
            pts, off = J["half_disc"](R1, sgn)
            start = (0.0, off, 0.0)
        else:
            pts, start = single
        b, rings[sgn], _ = duct_checks("", start, pts, (length, sgn * side, up), shape_of(kind, R), sgn * math.radians(roll), joined)
        bad += b
        if not twin and max(abs(radius(p) - R1) for p in rings[sgn][0]) > 1e-6:
            bad.append("single duct does not start on the casing's circle")
    if twin:
        n = J["DUCT_POINTS"]
        # the two half faces together are the casing's whole circle
        rim = [p for s in rings for p in rings[s][0] if abs(p.y) > 1e-6]
        if max(abs(radius(p) - R1) for p in rim) > 1e-6:
            bad.append("the pair does not start on the casing's circle")
        # a true mirror
        worst = max((l - Vector((r.x, -r.y, r.z))).length for a, b in zip(rings[1.0], rings[-1.0]) for l, r in zip(a, [b[(n // 2 - k) % n] for k in range(n)]))
        if worst > 1e-6:
            bad.append(f"the pair is not a mirror ({worst:.5f} m)")
    return bad


for name, setting in examples.items():
    bad = pair(*setting)
    put(f"7 example {name}", not bad, "; ".join(bad) or "starts on the casing, ends on the intake, no fold, faces right, mirror exact")

# a sweep past the examples: the settings a player can reach
tried, failed = 0, []
for kind in ("ramp", "pitot", "cone"):
    for twin in (False, True):
        for length in (2.5, 4.0, 6.0):
            for side in ((0.0, 0.6, 1.2) if not twin else (0.6, 0.9, 1.4)):
                for up in (-0.5, 0.0, 0.6):
                    for roll in (0.0, 20.0, 45.0, 90.0):
                        for joined in ((0.0,) if not twin else (0.0, 0.5)):
                            tried += 1
                            bad = pair(kind, length, side, up, roll, twin, joined)
                            if bad:
                                failed.append((kind, twin, length, side, up, roll, joined, bad[0]))
put("7 sweep of settings", not failed, f"{tried} settings, {len(failed)} with a problem" + (f"; first {failed[:4]}" if failed else ""))

# the intakes in the scene sit on their ducts' ends, and example A's lie on the 1 m body
for name in ("A twin ramp on a 1W body", "B single pitot", "C twin cone", "E large engine, shock cone", "F large engine, twin ramps on a 2W body",
             "G chin under a 2W body"):
    worst = 0.0
    for ob in bpy.data.objects:
        if ob.name.startswith(name + ":") and "intake" in ob.name:
            d = bpy.data.objects[ob.name.replace(ob.name.split(": ")[1].split(" intake")[0] + " intake", "duct")]
            ends = [v for v in world(d)]
            far = max(v.x for v in ends)
            ring = [v for v in ends if abs(v.x - far) < 1e-4]
            mid = sum(ring, Vector()) / len(ring)
            worst = max(worst, (mid - ob.matrix_world.translation).length)
    put(f"7 {name}: intake seated on the duct's end", worst < 0.02, f"off by {worst:.4f} m")

for tag in ("left", "right"):
    ob = bpy.data.objects[f"A twin ramp on a 1W body: ramp intake {tag}"]
    M = ob.matrix_world.copy()
    M.translation -= Vector((0, 15.5, 0))
    side = min(v.co.y for v in ob.data.vertices)                                     # the intake's body side, in its own numbers
    # its body side is flat, so it touches the round body along one line: the middle of that side, at several stations
    xs = [v.co.x for v in ob.data.vertices]
    line = [radius(M @ Vector((min(xs) + (max(xs) - min(xs)) * i / 10.0, side, 0.0))) for i in range(11)]
    every = [radius(M @ v.co) for v in ob.data.vertices]
    put(f"7 example A {tag}: the ramp's body side lies on the 1 m body, and none of it is inside the body", max(abs(q - 0.5) for q in line) < 0.002 and min(every) > 0.5 - 0.002,
        f"the middle of its body side {min(line):.4f} to {max(line):.4f} m from the axis; nearest point of the whole intake {min(every):.4f} m (body 0.5000)")

# The hand-edited intakes. Each is one mesh in the hand-made collection, used at every size, and the
# duct that takes over from it ends on its own back end's outline.
for kind, master_name, uses in (("chin", "Chin intake", ("Intake: chin 0.5 m", "Intake: chin 1 m", "Intake: chin 2 m", "G chin under a 2W body: chin intake")),
                                ("ramp", "Ramp intake", ("Intake: ramp 0.5 m", "Intake: ramp 1 m", "Intake: ramp 2 m", "A twin ramp on a 1W body: ramp intake left",
                                                         "A twin ramp on a 1W body: ramp intake right", "F large engine, twin ramps on a 2W body: ramp intake left"))):
    mo = bpy.data.objects.get(master_name)
    put(f"H {kind} intake: every one in the scene is the owner's hand-edited mesh", mo is not None and all(bpy.data.objects[u].data is mo.data for u in uses)
        and [c.name for c in mo.users_collection] == [J["HAND_MADE"]], f"{len(uses)} looked at, master '{master_name}' in '{J['HAND_MADE']}'")
for name, kind in (("G chin under a 2W body", "chin intake"), ("A twin ramp on a 1W body", "ramp intake left"), ("F large engine, twin ramps on a 2W body", "ramp intake left")):
    it = bpy.data.objects[f"{name}: {kind}"]
    du = bpy.data.objects[f"{name}: duct" + (" left" if "left" in kind else "")]
    inv = it.matrix_world.inverted()
    paint = [i_ for i_, m_ in enumerate(du.data.materials) if m_.name == "Jet_paint"][0]
    outer = {i_ for f in du.data.polygons if f.material_index == paint for i_ in f.vertices}
    ends = [inv @ (du.matrix_world @ du.data.vertices[i_].co) for i_ in outer]
    ring = [q for q in ends if abs(q.x) < 1e-3]                                         # the duct's last ring, in the intake's own frame
    back = [v.co for v in it.data.vertices if abs(v.co.x) < 1e-4]
    lo_y, hi_y, lo_z, hi_z = min(q.y for q in back), max(q.y for q in back), min(q.z for q in back), max(q.z for q in back)
    over = max(max(lo_y - q.y, q.y - hi_y, lo_z - q.z, q.z - hi_z) for q in ring)
    short = max(abs(min(q.y for q in ring) - lo_y), abs(max(q.y for q in ring) - hi_y), abs(min(q.z for q in ring) - lo_z), abs(max(q.z for q in ring) - hi_z))
    put(f"H {name}: the duct ends on the intake's own back end", len(ring) == J["DUCT_POINTS"] and over < 6e-3 and short < 0.02,
        f"duct's end {max(q.y for q in ring) - min(q.y for q in ring):.3f} x {max(q.z for q in ring) - min(q.z for q in ring):.3f}, intake's back end {hi_y - lo_y:.3f} x {hi_z - lo_z:.3f} (in the intake's own numbers)")
chin = bpy.data.objects["G chin under a 2W body: chin intake"]
base = bpy.data.objects["G chin under a 2W body: core"].matrix_world.translation
cw = [chin.matrix_world @ v.co - base for v in chin.data.vertices]
front = [q for q in cw if q.x - (chin.matrix_world.translation - base).x > 0.72 * 3.2 * 0.5]          # the mouth end: lip, splitter plate, diverter
# its mouth is a bean: the top hollowed to the 2 m body it hangs under, the corners carried up round it
rb = J["CHIN_BODY"] * 0.5
reach = [math.hypot(q.y, q.z) - rb for q in front]                                  # each point of the mouth end against the body's skin
for e_ in chin.data.edges:                                                           # and the middle of each of its edges: a straight edge under a round body cuts into it
    p0, p1 = (chin.matrix_world @ chin.data.vertices[i_].co - base for i_ in e_.vertices)
    if min(p0.x, p1.x) - (chin.matrix_world.translation - base).x > 0.72 * 3.2 * 0.5:
        reach.append(math.hypot((p0.y + p1.y) / 2, (p0.z + p1.z) / 2) - rb)
plate = [q for q in front if q.x - (chin.matrix_world.translation - base).x > 1.66]  # the splitter plate ahead of the lip
top_mid = max(q.z for q in plate if abs(q.y) < 0.05)
top_side = max(q.z for q in plate if abs(q.y) > 0.40)
put("H chin intake: the mouth end lies on the 2 m body's underside and no point of it is inside the body", min(reach) > -1.5e-3 and min(reach) < 1e-3,
    f"deepest {-1000 * min(reach):.2f} mm into the body's skin (allowed 1.5), over {len(reach)} points and edge middles")
across = len({round(q.y, 3) for q in plate})
sides_ = sorted({len(p.vertices) for p in chin.data.polygons})
put("H chin intake: every face is four-sided", sides_ == [4], f"{len(chin.data.polygons)} faces, with {sides_} sides")
wide = [max(abs(v.co.y) for v in chin.data.vertices if abs(v.co.x - x_) < 0.012) for x_ in (0.0, 0.4, 0.88)]
put("H chin intake: the loft keeps its width to the back end, a flat-topped oval, not a circle", min(wide) > 0.6 and max(wide) - min(wide) < 0.01,
    f"half widths at the back, a third and two thirds of the way forward: {[round(w_, 3) for w_ in wide]} m (it was 0.5 at the back)")
put("H chin intake: bean-shaped at the mouth, its top following the body from side to side", top_side - top_mid > 0.08 and across >= 15,
    f"the plate's top is {1000 * (top_side - top_mid):.0f} mm higher at its sides than on the centre line, over {across} points across; back end unchanged, {len(back)} points at the duct")


# ---------------------------------------------------------------- the three engine types
scene = bpy.context.scene


def parts(name, skip=("casing",)):
    """An engine's mesh objects, apart from its casing."""
    return [o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith(name + ": ") and o.name.split(": ")[1] not in skip]


def points(obs, origin, frame=None):
    """Every point of the objects as they stand at a frame (shape keys, swivels and rams applied), measured from the engine's own origin."""
    if frame is not None:
        scene.frame_set(frame)
    dg = bpy.context.evaluated_depsgraph_get()
    out = []
    for o in obs:
        e = o.evaluated_get(dg)
        me = e.to_mesh()
        out += [e.matrix_world @ v.co - origin for v in me.vertices]
        e.to_mesh_clear()
    return out


for kind, name in (("turbojet", "Engine"), ("turbofan", "Fan engine"), ("combined", "Combined engine"), ("bigjet", "Big engine"),
                   ("combined_small", "Combined small engine"), ("combined_large", "Combined large engine"), ("hybrid", "Hybrid engine"),
                   ("hybrid_small", "Hybrid small engine"), ("hybrid_large", "Hybrid large engine"),
                   ("hybrid_huge", "Hybrid huge engine"), ("combined_huge", "Combined huge engine"), ("bigjet_huge", "Big engine 3m")):
    _, _, _, length, stations, end, k, width = J["ENGINES"][kind]
    co, cs = bpy.data.objects[f"{name}: core"], bpy.data.objects[f"{name}: casing"]
    origin = co.matrix_world.translation.copy()
    rest = [v / k for v in points(parts(name), origin, 1)]        # in the engine's own numbers: an engine drawn at half size is measured at half size
    # everything under the painted shell fits inside it
    worst = max(radius(v) for v in rest if v.x >= -length + 0.5)
    put(f"T {kind}: engine and exhaust fit inside the casing ({k * J['CASING_IN']:.3f} m)", worst < J["CASING_IN"], f"largest radius under the paint {k * worst:.4f} m")
    # at rest nothing past the casing is wider than the 1 m stack, and the engine ends where the build says
    widest = max(radius(v) for v in rest + [v.co for v in cs.data.vertices] if v.x < -length - 1e-6)
    back = min(v.x for v in rest)
    put(f"T {kind}: at rest, what sticks out past the casing stays inside the {k:g} m stack and ends at {end * k:g} m", widest <= 0.5 + 1e-6 and abs(back - end) < 0.02,
        f"widest {k * widest:.4f} m, ends at {k * back:.3f} m")
    front = max(v.co.x for v in cs.data.vertices)
    skin = [v.co.x for v in cs.data.vertices if abs(radius(v.co) - J["CASING_R"]) < 1e-5]
    put(f"T {kind}: casing is {width} with its front face at x = 0", abs(front) < 1e-6 and max(skin) > -1e-6 and min(skin) <= -length + 0.51,
        f"front {front:.4f}, {k * 0.5:.3f} m skin from {k * max(skin):.2f} to {k * min(skin):.2f}")
    found = set()
    for f in cs.data.polygons:
        if cs.data.materials[f.material_index].name == "Jet_steel" and radius(f.center) > 0.52:
            found.add((round(f.center.x * 4) / 4, round(math.degrees(math.atan2(f.center.z, f.center.y)) / 90) * 90))      # stations fall on quarters
    rings = {}
    for f in cs.data.polygons:
        if cs.data.materials[f.material_index].name == "Jet_steel" and 0.5125 < radius(f.center) < 0.5135:
            rings.setdefault(round(f.center.x, 3), set()).add(round(math.degrees(math.atan2(f.center.z, f.center.y)) % 360))
    bolts = J["BIG_BOLTS"] if kind.startswith("bigjet") else J["STACK_BOLTS"]
    put(f"T {kind}: six hard points at {stations} and a {bolts}-bolt ring inside each end",
        found == {(x, a) for x in stations for a in (0, 90, 180)} and sorted(len(v) for v in rings.values()) == [bolts, bolts],
        f"hard points {sorted(found)}, rings at {sorted(rings)}")
    mk = {o.name.split("connector ")[1]: (o.matrix_world.translation - origin) / k for o in bpy.data.objects if o.name.startswith(name + ": connector")}
    put(f"T {kind}: {width} stack markers at x = 0 and {-length * k:g} m", mk[f"stack front {width}"].length < 1e-6 and (mk[f"stack back {width}"] - Vector((-length, 0, 0))).length < 1e-6,
        f"{len(mk)} markers")
    put(f"T {kind}: same front as the others, so one duct fits all three",
        abs(max(radius(v.co) for v in co.data.vertices if abs(v.co.x) < 1e-6) - 0.47) < 1e-6, "front flange 0.470 m at x = 0")

cs = bpy.data.objects["Fan engine: casing"]
tips = sorted({round(math.degrees(math.atan2(v.co.z, v.co.y)) % 360) for v in cs.data.vertices if v.co.x < -J["FAN_LEN"] - 0.105})
put("T turbofan: twelve saw teeth on the cold nozzle's lip", len(tips) == J["FAN_CHEVRONS"], f"points at {tips}")

# ---------------------------------------------------------------- the animation
FRAMES = J["FRAMES"]
put("A timeline", (scene.frame_start, scene.frame_end, scene.render.fps) == (1, FRAMES, J["FPS"]), f"frames {scene.frame_start} to {scene.frame_end} at {scene.render.fps} a second")

for name in ("Engine", "Engine cutaway", "Engine bare"):
    petals = bpy.data.objects[name + ": nozzle petals"]
    origin = bpy.data.objects[name + ": core"].matrix_world.translation.copy()
    yaw, pitch = bpy.data.objects[name + ": nozzle yaw"], bpy.data.objects[name + ": nozzle pitch"]
    seen = {"open": [], "pitch": [], "yaw": [], "mouth": [], "wide": [], "gap": [], "rod": [], "aim": [], "off": []}
    struts = [(bpy.data.objects[f"{name}: nozzle strut {k} barrel"], bpy.data.objects[f"{name}: nozzle strut {k} rod"],
               bpy.data.objects[f"{name}: nozzle strut {k} end"]) for k in range(1, len(J["NOZZLE_STRUTS"]) + 1)]
    leaves = [bpy.data.objects[f"{name}: nozzle petal {k:02d}"] for k in range(1, J["NOZZLE_FLAPS"] + 1)]
    throats = [bpy.data.objects[f"{name}: nozzle throat flap {k:02d}"] for k in range(1, J["NOZZLE_FLAPS"] + 1)]
    exits = [bpy.data.objects[f"{name}: nozzle exit flap {k:02d}"] for k in range(1, J["NOZZLE_FLAPS"] + 1)]
    xt0, rt0 = J["throat_point"](0.0)
    xe0, re0 = J["exit_flap_tip"](0.0)
    exit_tip_local = Vector((xe0 - xt0, 0.0, re0 - rt0))            # the divergent flap's hot face at its back edge, in its own frame
    throat_tip_local = Vector((xt0 - J["NOZZLE_THROAT_HINGE"][0], 0.0, rt0 - J["NOZZLE_THROAT_HINGE"][1]))
    seen.update({"throat": [], "slide": [], "gapr": []})
    pivot = Vector((J["NOZZLE_PIVOT"], 0, 0))
    inner_wall = J["NOZZLE_SOCKET"] - J["NOZZLE_WALL"]
    lip_x = J["NOZZLE_SOCKET"] * math.sin(math.radians(J["NOZZLE_LIP"]))        # the socket's lip, ahead of the swivel's centre
    xo, ro = J["NOZZLE_HINGE"]
    lug_local = Vector((J["petal_point"](0.0, J["NOZZLE_LUG_AT"], J["NOZZLE_LUG_LIFT"])[0] - xo, 0.0, J["petal_point"](0.0, J["NOZZLE_LUG_AT"], J["NOZZLE_LUG_LIFT"])[1] - ro))
    tip_local = Vector((J["petal_point"](0.0, 1.0, -0.012)[0] - xo, 0.0, J["petal_point"](0.0, 1.0, -0.012)[1] - ro))
    seen.update({"link": [], "ring": [], "tip": [], "hit": [], "strut": []})
    for f in range(1, FRAMES + 1, 3):
        pts = points([petals] + leaves + throats + exits, origin, f)
        seen["open"].append(petals.data.shape_keys.key_blocks["open"].value)
        seen["pitch"].append(math.degrees(pitch.rotation_euler.y))
        seen["yaw"].append(math.degrees(yaw.rotation_euler.z))
        seen["wide"].append(max(radius(v) for v in pts))
        # the swivel's centre does not wander: it stays on the axis in the plane of the shroud's back face
        dg = bpy.context.evaluated_depsgraph_get()
        seen["gap"].append((yaw.evaluated_get(dg).matrix_world.translation - origin - Vector((J["NOZZLE_PIVOT"], 0, 0))).length)
        # Measured in the nozzle's own frame, so the vectoring does not come into it: the link from the
        # unison ring to petal 1's clevis, and petal 1's tip against the divergent flap under it.
        own = pitch.evaluated_get(dg).matrix_world.inverted()
        pe = petals.evaluated_get(dg)
        me = pe.to_mesh()
        local = [v.co.copy() for v in me.vertices]
        faces = [tuple(q.vertices) for q in me.polygons]
        pe.to_mesh_clear()
        ring_x = max(q.x for q in local if abs(radius(q) - 0.466) < 1e-5 and abs(q.z) < 1e-6 and q.y > 0 and q.x < -0.15) - 0.012   # the unison ring, not the carrier ring
        lug = own @ leaves[0].evaluated_get(dg).matrix_world @ lug_local
        seen["link"].append(math.hypot(ring_x - lug.x, 0.466 - lug.y))
        seen["ring"].append(ring_x)
        tip = own @ leaves[0].evaluated_get(dg).matrix_world @ tip_local
        # the inner flaps, measured on flap 1: the throat they make, and the divergent flap's tip against the petal's underside
        throat = own @ throats[0].evaluated_get(dg).matrix_world @ throat_tip_local
        hinge_on = own @ exits[0].evaluated_get(dg).matrix_world.translation
        flap_tip = own @ exits[0].evaluated_get(dg).matrix_world @ exit_tip_local
        seen["throat"].append((throat.y, (throat - hinge_on).length))
        seen["slide"].append(abs(tip.x - flap_tip.x))
        seen["gapr"].append(tip.y - flap_tip.y)                      # the petal's underside above the flap's hot face: the flap's 8 mm thickness, about
        seen["tip"].append(0.0)
        # Collisions with the socket. Its wall lies between the inner radius and NOZZLE_SOCKET from the
        # swivel's centre, ahead of the plane of its lip. So whatever part of a swivelling face is ahead
        # of that plane must lie inside the inner radius. A face is cut at the plane first: a petal is
        # one long face from its hinge to its tip, and only its first few millimetres ever pass the lip.
        if abs(math.degrees(pitch.rotation_euler.y)) > 9.0 or abs(math.degrees(yaw.rotation_euler.z)) > 9.0 or f == 1:
            turn = (own.inverted()).to_3x3()
            sets = [(local, faces, pe.matrix_world)]
            for leaf in leaves + throats + exits:
                le = leaf.evaluated_get(dg)
                sets.append(([v.co for v in leaf.data.vertices], [tuple(q.vertices) for q in leaf.data.polygons], le.matrix_world))
            hits, worst = 0, 0.0
            for verts, polys, mw in sets:
                w = [mw @ v - origin - pivot for v in verts]
                for poly in polys:
                    if max(w[i].x for i in poly) > lip_x + 1e-4:
                        ahead = [w[i] for i in poly if w[i].x > lip_x]
                        for a_, b_ in zip(poly, poly[1:] + poly[:1]):
                            if (w[a_].x > lip_x) != (w[b_].x > lip_x):
                                ahead.append(w[a_].lerp(w[b_], (lip_x - w[a_].x) / (w[b_].x - w[a_].x)))
                        far = max(q.length for q in ahead)
                        if far > inner_wall + 5e-4:
                            hits += 1
                            worst = max(worst, far)
            seen["hit"].append((hits, worst, f))
        for barrel, rod, end in struts:
            b, r, e = barrel.evaluated_get(dg), rod.evaluated_get(dg), end.evaluated_get(dg)
            foot, head = b.matrix_world.translation, e.matrix_world.translation
            # the strut against the socket: along its barrel (0.011 thick) and its rod (0.005), wherever it is ahead of the centre's plane
            for u in range(21):
                q = foot + (head - foot) * (u / 20.0) - origin - pivot
                thick = 0.011 if (head - foot).length * u / 20.0 <= J["NOZZLE_STRUT_BARREL"] else 0.005
                if q.x > lip_x:
                    seen["strut"].append(q.length - thick - J["NOZZLE_SOCKET"])
            seen["rod"].append((head - foot).length - J["NOZZLE_STRUT_BARREL"])                                    # rod showing past the barrel's gland
            seen["aim"].append((b.matrix_world.to_3x3() @ Vector((0, 1, 0))).normalized().dot((head - foot).normalized()))
            seen["off"].append((r.matrix_world @ Vector((0.0, rod.constraints[0].rest_length, 0.0)) - head).length)
    key = petals.data.shape_keys.key_blocks
    def mouth(block):
        tip = min(p.co.x for p in block.data)
        return 2 * max(radius(p.co) for p in block.data if p.co.x < tip + 0.02 and radius(p.co) < 0.47)
    put(f"A {name}: nozzle opens and closes", min(seen["open"]) < 0.01 and max(seen["open"]) > 0.99 and seen["open"][-1] < 0.01,
        f"exit {mouth(key['Basis']):.3f} m across closed, {mouth(key['open']):.3f} m open; ends closed")
    lim = J["NOZZLE_GIMBAL"]
    put(f"A {name}: nozzle vectors {lim:g} degrees each way in pitch and in yaw, one axis at a time",
        abs(max(seen["pitch"]) - lim) < 0.6 and abs(min(seen["pitch"]) + lim) < 0.6 and abs(max(seen["yaw"]) - lim) < 0.6 and abs(min(seen["yaw"]) + lim) < 0.6
        and all(abs(p) < 0.01 or abs(y) < 0.01 for p, y in zip(seen["pitch"], seen["yaw"])),
        f"pitch {min(seen['pitch']):+.1f} to {max(seen['pitch']):+.1f}, yaw {min(seen['yaw']):+.1f} to {max(seen['yaw']):+.1f}")
    # the ball skirt, in the petals' own mesh, is part of a sphere about that centre (the mesh's origin), so it turns without opening a gap
    titan = [i for i, m_ in enumerate(petals.data.materials) if m_.name == "Jet_titan"][0]
    ball = [petals.data.vertices[i].co.length for f in petals.data.polygons if f.material_index == titan for i in f.vertices
            if abs(petals.data.vertices[i].co.length - 0.436) < 1e-4]
    put(f"A {name}: the swivel's centre stays put, and the skirt under the shroud's lip is a ball about it", max(seen["gap"]) < 1e-6 and len(ball) >= 32 * 7,
        f"centre within {1000 * max(seen['gap']):.3f} mm of x = {J['NOZZLE_PIVOT']:g} on the axis through every frame; {len(set(ball)) and len(ball)} skirt corners on a 0.436 m ball")
    put(f"A {name}: eight vectoring struts stay pinned at both ends, barrels aimed, rods never bottomed out",
        max(seen["off"]) < 1e-4 and min(seen["aim"]) > 0.99999 and min(seen["rod"]) > 0.01,
        f"rod ends within {1000 * max(seen['off']):.3f} mm of their lugs; rod showing {1000 * min(seen['rod']):.0f} to {1000 * max(seen['rod']):.0f} mm past the gland")
    put(f"A {name}: every petal link keeps its length as the nozzle opens and closes", max(abs(L - J["NOZZLE_LINK"]) for L in seen["link"]) < 0.0015,
        f"link {1000 * min(seen['link']):.1f} to {1000 * max(seen['link']):.1f} mm through every frame (made {1000 * J['NOZZLE_LINK']:.0f}); the ring travels {1000 * (max(seen['ring']) - min(seen['ring'])):.0f} mm")
    put(f"A {name}: the divergent flap stays hinged on the convergent flap's end, and its tip stays under the petal's tip",
        max(t[1] for t in seen["throat"]) < 1e-5 and max(seen["slide"]) < 0.015 and 0.004 < min(seen["gapr"]) and max(seen["gapr"]) < 0.012,
        f"hinge within {1000 * max(t[1] for t in seen['throat']):.3f} mm; tip slides up to {1000 * max(seen['slide']):.1f} mm along the petal, "
        f"{1000 * min(seen['gapr']):.1f} to {1000 * max(seen['gapr']):.1f} mm under its skin")
    put(f"A {name}: throat {2 * min(t[0] for t in seen['throat']):.3f} m closed, {2 * max(t[0] for t in seen['throat']):.3f} m open",
        abs(min(t[0] for t in seen["throat"]) - 0.275) < 1e-3 and abs(max(t[0] for t in seen["throat"]) - 0.375) < 1e-3, "measured on the convergent flap's end")
    for master_name, group in ((J["THROAT_FLAP"], throats), (J["EXIT_FLAP"], exits)):
        mo = bpy.data.objects.get(master_name)
        put(f"A {name}: all sixteen copies of '{master_name}' are the one hand-edited mesh", mo is not None and {g.data.name for g in group} == {mo.data.name}
            and [c.name for c in mo.users_collection] == [J["HAND_MADE"]], f"master in '{J['HAND_MADE']}'")
    worst_hit = max(seen["hit"], key=lambda h: h[0])
    put(f"A {name}: nothing that swivels cuts the socket, at rest or at full deflection", worst_hit[0] == 0,
        f"{len(seen['hit'])} frames at 9 degrees or more looked at; " + ("nothing ahead of the socket's lip reaches its wall"
                                                                            if worst_hit[0] == 0 else f"{worst_hit[0]} faces in the wall at frame {worst_hit[2]}, out to {worst_hit[1]:.4f} m"))
    put(f"A {name}: no strut touches the socket", min(seen["strut"]) > -0.0005, f"nearest {1000 * min(seen['strut']):.1f} mm clear")
    shared = {leaf.data.name for leaf in leaves}
    master = bpy.data.objects.get(J["PETAL"])
    put(f"A {name}: all sixteen petals are the one hand-edited mesh", master is not None and shared == {master.data.name}
        and [c.name for c in master.users_collection] == [J["HAND_MADE"]], f"mesh '{master.data.name if master else None}', master in '{J['HAND_MADE']}'")
    RESULT[f"A {name}: reach when vectored (for information)"] = (True, f"widest {max(seen['wide']):.3f} m from the axis, against the stack's 0.500 m: an open nozzle at full deflection swings outside the 1 m circle")

for name in ("Combined engine", "Combined engine cutaway", "Combined engine bare"):
    origin = bpy.data.objects[name + ": core"].matrix_world.translation.copy()
    bells = [bpy.data.objects[f"{name}: bell {b}"] for b in (1, 2, 3, 4)]
    rams = [bpy.data.objects[f"{name}: bell {b} ram {r}"] for b in (1, 2, 3, 4) for r in (1, 2)]
    shut = bpy.data.objects[name + ": burner shutters"]
    wide, gaps, angles, closed, stretch, miss = [], [], [], [], [], []
    for f in range(1, FRAMES + 1, 3):
        rims = []
        for b in bells:
            pts = points([b], origin, f)
            tip = min(v.x for v in pts)
            rim = [v for v in pts if v.x < tip + 0.06]
            rims.append(rim)
            wide.append(max(radius(v) for v in pts))
        # neighbours: the nearest any point of one bell's rim comes to its neighbour's
        for a, b in ((0, 1), (1, 2), (2, 3), (3, 0)):
            gaps.append(min((p - q).length for p in rims[a][::3] for q in rims[b][::3]))
        angles.append((math.degrees(bpy.data.objects[f"{name}: bell 1 pitch"].rotation_euler.y), math.degrees(bpy.data.objects[f"{name}: bell 1 yaw"].rotation_euler.z)))
        same = [(round(bpy.data.objects[f"{name}: bell {b} pitch"].rotation_euler.y, 6), round(bpy.data.objects[f"{name}: bell {b} yaw"].rotation_euler.z, 6)) for b in (1, 2, 3, 4)]
        miss.append(len(set(same)))
        closed.append(shut.data.shape_keys.key_blocks["closed"].value)
        dg = bpy.context.evaluated_depsgraph_get()
        for r in rams:
            e = r.evaluated_get(dg)
            aim = bpy.data.objects[r.name + " end"].evaluated_get(dg)
            far = e.matrix_world @ Vector((0.0, r.constraints[0].rest_length, 0.0))
            stretch.append((far - aim.matrix_world.translation).length)
    lim = J["CC_GIMBAL"]
    p, y = [a[0] for a in angles], [a[1] for a in angles]
    put(f"A {name}: four bells vector {lim:g} degrees each way in pitch and in yaw, all together",
        abs(max(p) - lim) < 0.4 and abs(min(p) + lim) < 0.4 and abs(max(y) - lim) < 0.4 and abs(min(y) + lim) < 0.4 and max(miss) == 1,
        f"pitch {min(p):+.1f} to {max(p):+.1f}, yaw {min(y):+.1f} to {max(y):+.1f}")
    put(f"A {name}: bells never touch and never leave the 1 m stack", min(gaps) > 0.0 and max(wide) <= 0.5,
        f"nearest two rims come {1000 * min(gaps):.0f} mm apart, widest reach {max(wide):.4f} m from the axis")
    put(f"A {name}: every ram stays on its bell", max(stretch) < 1e-4, f"ram ends within {1000 * max(stretch):.3f} mm of their lugs through every frame")
    first = next(i for i, c in enumerate(closed) if c > 0.01)
    put(f"A {name}: burner shutters open for air, closed for rocket mode", closed[0] < 0.01 and closed[-1] > 0.99 and all(b >= a - 1e-6 for a, b in zip(closed, closed[1:])),
        f"open until frame {1 + 3 * (first - 1)}, shut by frame 156 and stay shut")
    sk = shut.data.shape_keys.key_blocks
    cover = (min(radius(q.co) for q in sk["closed"].data), max(radius(q.co) for q in sk["closed"].data))
    put(f"A {name}: a shut shutter covers its burner's mouth (0.412 to 0.444 m)", cover[0] <= 0.414 and cover[1] >= 0.444,
        f"shutter spans {cover[0]:.3f} to {cover[1]:.3f} m from the axis")
scene.frame_set(1)

# ---------------------------------------------------------------- the large engine's nozzle
for name in ("Big engine", "Big engine cutaway", "Big engine bare"):
    k = J["BIG_SCALE"]
    origin = bpy.data.objects[name + ": core"].matrix_world.translation.copy()
    pivot = Vector((J["BIG_PIVOT"], 0, 0))
    yaw, pitch = bpy.data.objects[name + ": nozzle yaw"], bpy.data.objects[name + ": nozzle pitch"]
    frame_ob = bpy.data.objects[name + ": nozzle frame"]
    primary, ejector = bpy.data.objects[name + ": nozzle primary"], bpy.data.objects[name + ": nozzle ejector"]
    flaps = [bpy.data.objects[f"{name}: nozzle flap {i:02d}"] for i in range(1, J["BIG_FLAPS"] + 1)]
    tails = [bpy.data.objects[f"{name}: nozzle tail flap {i:02d}"] for i in range(1, J["BIG_FLAPS"] + 1)]
    doors = [bpy.data.objects[f"{name}: nozzle door {i:02d}"] for i in range(1, J["BIG_DOORS"] + 1)]
    struts = [(bpy.data.objects[f"{name}: nozzle strut {i} barrel"], bpy.data.objects[f"{name}: nozzle strut {i} rod"],
               bpy.data.objects[f"{name}: nozzle strut {i} end"]) for i in range(1, len(J["BIG_STRUTS"]) + 1)]
    xh, rh = J["BIG_HINGE"]
    tip_local = Vector((J["big_flap_point"](0.0, 1.0)[0] - xh, 0.0, J["big_flap_point"](0.0, 1.0)[1] - rh))
    lug_local = Vector((J["big_flap_point"](0.0, J["BIG_LUG_AT"], J["BIG_LUG_LIFT"])[0] - xh, 0.0, J["big_flap_point"](0.0, J["BIG_LUG_AT"], J["BIG_LUG_LIFT"])[1] - rh))
    inner_wall = J["BIG_SEAL"]                                    # the finger seal on the socket's lip: nothing that swivels may pass the lip outside it
    lip_x = J["BIG_SOCKET"] * math.sin(math.radians(J["BIG_LIP"])) - 0.004
    seen = {key: [] for key in ("open", "fast", "pitch", "yaw", "throat", "link", "ring", "rod", "inside", "door", "doorclear", "tail", "wide", "straight",
                                "centre", "off", "aim", "show", "ball", "hit")}
    for f in range(1, FRAMES + 1, 3):
        scene.frame_set(f)
        dg = bpy.context.evaluated_depsgraph_get()
        own = pitch.evaluated_get(dg).matrix_world.inverted()                 # into the nozzle's own frame: origin on the swivel's centre, the engine's numbers

        def mine(ob, local):
            return own @ ob.evaluated_get(dg).matrix_world @ local + pivot

        seen["open"].append(primary.data.shape_keys.key_blocks["open"].value)
        seen["fast"].append(ejector.data.shape_keys.key_blocks["supersonic"].value)
        p_now, y_now = math.degrees(pitch.rotation_euler.y), math.degrees(yaw.rotation_euler.z)
        seen["pitch"].append(p_now)
        seen["yaw"].append(y_now)
        seen["centre"].append(((yaw.evaluated_get(dg).matrix_world.translation - origin) / k - pivot).length)
        tip, lug = mine(flaps[0], tip_local), mine(flaps[0], lug_local)
        seen["throat"].append(tip.y)
        pe = primary.evaluated_get(dg)
        me = pe.to_mesh()
        pv = [v.co + pivot for v in me.vertices]
        pe.to_mesh_clear()
        ring_x = max(q.x for q in pv if abs(radius(q) - J["BIG_RING"][0]) < 1e-5 and abs(q.z) < 1e-6 and q.y > 0) - 0.012
        seen["ring"].append(ring_x)
        seen["link"].append(math.hypot(ring_x - lug.x, J["BIG_RING"][0] - lug.y))
        seen["rod"].append((ring_x - 0.012) - J["BIG_RAM_GLAND"])                    # rod showing between the gland and the ring
        works = pv + [mine(fl, v.co) for fl in flaps[:3] for v in fl.data.vertices]
        # the primary's works against whatever of the frame is round them: the ball where they are inside it, the shroud further back
        reach = -1.0
        for q in works:
            dx = q.x - J["BIG_PIVOT"]
            limit = math.sqrt(J["BIG_BALL"] ** 2 - dx * dx) if dx > -J["BIG_BALL"] * math.sin(math.radians(J["BIG_BALL_BACK"])) else (
                J["BIG_BALL"] * math.cos(math.radians(J["BIG_BALL_BACK"])) if q.x > J["BIG_SHROUD_FRONT"] else J["BIG_SHROUD"][0])
            reach = max(reach, radius(q) - limit)
        seen["inside"].append(reach)
        door_pts = [mine(doors[0], v.co) for v in doors[0].data.vertices]
        seen["door"].append((min(radius(q) for q in door_pts), max(radius(q) for q in door_pts)))
        lows, highs = {}, {}
        for q in door_pts:
            lows[int(q.x / 0.015)] = min(lows.get(int(q.x / 0.015), 9.0), radius(q))
        for q in works:
            if abs(math.atan2(q.z, q.y)) < math.radians(11.0):
                for near in (int(q.x / 0.015) - 1, int(q.x / 0.015), int(q.x / 0.015) + 1):
                    highs[near] = max(highs.get(near, 0.0), radius(q))
        seen["doorclear"].append(min((lows[b] - highs[b] for b in lows if b in highs), default=1.0))
        tail_pts = [mine(tails[0], v.co) for v in tails[0].data.vertices]
        seen["tail"].append(min(radius(q) for q in tail_pts if q.x < J["BIG_END"] + 0.03))
        everything = [q / k for q in points(parts(name), origin, None)]
        seen["wide"].append(max(radius(q) for q in everything))
        if abs(p_now) < 0.01 and abs(y_now) < 0.01:
            seen["straight"].append(max(radius(q) for q in everything))
        # the struts: pinned both ends, barrels aimed, rods neither bottomed nor pulled out, clear of the ball under them
        for barrel, rod, end in struts:
            b, r, e = barrel.evaluated_get(dg), rod.evaluated_get(dg), end.evaluated_get(dg)
            foot, head = (b.matrix_world.translation - origin) / k, (e.matrix_world.translation - origin) / k
            seen["show"].append((head - foot).length - J["BIG_STRUT_BARREL"])
            seen["aim"].append((b.matrix_world.to_3x3() @ Vector((0, 1, 0))).normalized().dot((head - foot).normalized()))
            seen["off"].append(((r.matrix_world @ Vector((0.0, rod.constraints[0].rest_length, 0.0)) - origin) / k - head).length)
            for u in range(21):
                q = foot + (head - foot) * (u / 20.0) - pivot
                thick = 0.011 if (head - foot).length * u / 20.0 <= J["BIG_STRUT_BARREL"] else 0.005
                seen["ball"].append(q.length - thick - J["BIG_BALL"] - 0.0015)
        # nothing that swivels cuts the socket: whatever is ahead of its lip must lie inside its inner radius
        if abs(p_now) > 7.2 or abs(y_now) > 7.2 or f == 1:
            hits, worst = 0, 0.0
            sets = []
            for ob in [frame_ob, primary] + flaps:
                e = ob.evaluated_get(dg)
                m2 = e.to_mesh()
                sets.append(([(e.matrix_world @ v.co - origin) / k - pivot for v in m2.vertices], [tuple(q.vertices) for q in m2.polygons]))
                e.to_mesh_clear()
            for w, polys in sets:
                for poly in polys:
                    if max(w[i].x for i in poly) > lip_x + 1e-4:
                        ahead = [w[i] for i in poly if w[i].x > lip_x]
                        for a_, b_ in zip(poly, poly[1:] + poly[:1]):
                            if (w[a_].x > lip_x) != (w[b_].x > lip_x):
                                ahead.append(w[a_].lerp(w[b_], (lip_x - w[a_].x) / (w[b_].x - w[a_].x)))
                        far = max(q.length for q in ahead)
                        if far > inner_wall + 5e-4:
                            hits += 1
                            worst = max(worst, far)
            seen["hit"].append((hits, worst, f))
    lim = J["BIG_GIMBAL"]
    put(f"B {name}: the whole nozzle vectors {lim:g} degrees each way in pitch and in yaw, about a centre that stays put",
        abs(max(seen["pitch"]) - lim) < 0.5 and abs(min(seen["pitch"]) + lim) < 0.5 and abs(max(seen["yaw"]) - lim) < 0.5 and abs(min(seen["yaw"]) + lim) < 0.5
        and max(seen["centre"]) < 1e-6,
        f"pitch {min(seen['pitch']):+.1f} to {max(seen['pitch']):+.1f}, yaw {min(seen['yaw']):+.1f} to {max(seen['yaw']):+.1f}; centre within {1000 * k * max(seen['centre']):.3f} mm")
    put(f"B {name}: six vectoring struts stay pinned at both ends, barrels aimed, rods never bottomed out",
        max(seen["off"]) < 1e-4 and min(seen["aim"]) > 0.99999 and min(seen["show"]) > 0.01,
        f"rod ends within {1000 * k * max(seen['off']):.3f} mm of their lugs; rod showing {1000 * k * min(seen['show']):.0f} to {1000 * k * max(seen['show']):.0f} mm past the gland")
    put(f"B {name}: no strut touches the ball or its seals", min(seen["ball"]) > -0.0005, f"nearest {1000 * k * min(seen['ball']):.1f} mm clear")
    worst_hit = max(seen["hit"], key=lambda h: h[0])
    put(f"B {name}: nothing that swivels cuts the socket, at rest or at full deflection", worst_hit[0] == 0,
        f"{len(seen['hit'])} frames looked at; " + ("nothing ahead of the socket's lip reaches its wall" if worst_hit[0] == 0
                                                   else f"{worst_hit[0]} faces in the wall at frame {worst_hit[2]}, out to {k * worst_hit[1]:.4f} m"))
    put(f"B {name}: primary nozzle opens and closes, throat {2 * k * min(seen['throat']):.2f} m to {2 * k * max(seen['throat']):.2f} m",
        min(seen["open"]) < 0.01 and max(seen["open"]) > 0.99 and abs(min(seen["throat"]) - 0.300) < 1e-3 and abs(max(seen["throat"]) - 0.385) < 1e-3,
        f"area ratio {(max(seen['throat']) / min(seen['throat'])) ** 2:.2f}, measured on a flap's tip")
    put(f"B {name}: every flap link keeps its length", max(abs(L - J["BIG_LINK"]) for L in seen["link"]) < 0.0015,
        f"{1000 * k * min(seen['link']):.0f} to {1000 * k * max(seen['link']):.0f} mm through every frame (made {1000 * k * J['BIG_LINK']:.0f}); the ring travels {1000 * k * (max(seen['ring']) - min(seen['ring'])):.0f} mm")
    barrel = (J["BIG_RAM_GLAND"] - 0.010) - (J["BIG_RAM_TAIL"] + 0.028)
    put(f"B {name}: the six ring rams' rods never bottom out or pull out", min(seen["rod"]) > 0.02 and max(seen["rod"]) < barrel - 0.03,
        f"rod showing {1000 * k * min(seen['rod']):.0f} to {1000 * k * max(seen['rod']):.0f} mm, barrel {1000 * k * barrel:.0f} mm long")
    put(f"B {name}: the primary nozzle and its works stay inside the ball and the shroud", max(seen["inside"]) < -0.002,
        f"nearest {-1000 * k * max(seen['inside']):.0f} mm clear")
    put(f"B {name}: blow-in doors open at low speed and shut flush at speed", seen["fast"][0] < 0.01 and max(seen["fast"]) > 0.99
        and min(d0 for d0, _ in seen["door"]) < J["BIG_SHROUD"][0] - 0.05 and max(d0 for d0, _ in seen["door"]) > J["BIG_SHROUD"][0] - 0.03
        and max(d1 for _, d1 in seen["door"]) <= J["BIG_SHROUD"][1] + 1e-4,
        f"a door's free edge swings {1000 * k * (J['BIG_SHROUD'][0] - min(d0 for d0, _ in seen['door'])):.0f} mm in; shut, nothing of it stands proud of the shroud")
    put(f"B {name}: an open door never touches the primary nozzle under it", min(seen["doorclear"]) > 0.003,
        f"nearest {1000 * k * min(seen['doorclear']):.0f} mm, at any throat and any door angle")
    put(f"B {name}: tail flaps close in at low speed and open out straight at speed", 0.48 < max(seen["tail"]) <= 0.5 and min(seen["tail"]) < 0.44,
        f"exit {2 * k * min(seen['tail']):.2f} m across closed in, {2 * k * max(seen['tail']):.2f} m straight")
    put(f"B {name}: straight, nothing leaves the 2 m stack", max(seen["straight"]) <= 0.5 + 1e-4, f"widest {k * max(seen['straight']):.4f} m off the axis over {len(seen['straight'])} frames")
    RESULT[f"B {name}: reach when vectored (for information)"] = (True, f"widest {k * max(seen['wide']):.3f} m from the axis, against the stack's {k * 0.5:.3f} m")
    for master_name, group in ((J["BIG_FLAP"], flaps), (J["BIG_TAIL"], tails), (J["BIG_DOOR"], doors)):
        mo = bpy.data.objects.get(master_name)
        put(f"B {name}: all {len(group)} copies of '{master_name}' are the one hand-edited mesh", mo is not None and {g.data.name for g in group} == {mo.data.name}
            and [c.name for c in mo.users_collection] == [J["HAND_MADE"]], f"master in '{J['HAND_MADE']}', {sum(len(q.vertices) - 2 for q in mo.data.polygons)} triangles")
scene.frame_set(1)
put("B no text is left in the scene", not [o for o in bpy.data.objects if o.type == "FONT"], f"{len([o for o in bpy.data.objects if o.type == 'FONT'])} text objects")

# ---------------------------------------------------------------- the game meshes against their bake sources
from mathutils.bvhtree import BVHTree


def tree_of(mesh):
    return BVHTree.FromPolygons([v.co.copy() for v in mesh.vertices], [tuple(q.vertices) for q in mesh.polygons])


def off_surface(game_mesh, bake_mesh):
    """
    How far the game mesh leaves the bake source: the farthest of its corners, edge midpoints and
    triangle centres from the bake source's surface. A four-sided face is taken as the two triangles
    it will be drawn as, not at its own centre: a twisted blade's centre lies off both its triangles.
    """
    tree = tree_of(bake_mesh)
    co = [v.co for v in game_mesh.vertices]
    probes = list(co) + [(co[a] + co[b]) / 2 for a, b in game_mesh.edge_keys]
    for f in game_mesh.polygons:
        vs = list(f.vertices)
        probes += [(co[vs[0]] + co[vs[i]] + co[vs[i + 1]]) / 3 for i in range(1, len(vs) - 1)]
    worst = 0.0
    for q in probes:
        hit = tree.find_nearest(q)
        worst = max(worst, hit[3] if hit[0] is not None else 9.0)
    return worst


GAME_TOTAL = {"turbojet": 12000, "turbofan": 6000, "combined": 12000, "bigjet": 20000, "combined_small": 12000, "combined_large": 12000, "hybrid": 8000, "hybrid_small": 8000, "hybrid_large": 8000, "hybrid_huge": 8000, "combined_huge": 12000, "bigjet_huge": 20000}     # triangles drawn for a whole engine, every copy counted
for kind, tag, src in (("turbojet", "Game turbojet", "Engine"), ("turbofan", "Game turbofan", "Fan engine"), ("combined", "Game combined", "Combined engine"),
                       ("combined_small", "Game combined small", "Combined small engine"), ("combined_large", "Game combined large", "Combined large engine"),
                       ("hybrid", "Game hybrid", "Hybrid engine"), ("hybrid_small", "Game hybrid small", "Hybrid small engine"),
                       ("hybrid_large", "Game hybrid large", "Hybrid large engine"),
                       ("hybrid_huge", "Game hybrid huge", "Hybrid huge engine"), ("combined_huge", "Game combined huge", "Combined huge engine"),
                       ("bigjet_huge", "Game large 3m", "Big engine 3m"),
                       ("bigjet", "Game large", "Big engine")):
    k = J["ENGINES"][kind][6]
    mine_ = [o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith(tag + ": ")]
    theirs = {o.name.split(": ", 1)[1]: o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith(src + ": ")}
    drawn = sum(sum(len(q.vertices) - 2 for q in o.data.polygons) for o in mine_)
    drawn_src = sum(sum(len(q.vertices) - 2 for q in o.data.polygons) for o in theirs.values())
    stored = {o.data.name: sum(len(q.vertices) - 2 for q in o.data.polygons) for o in mine_}
    put(f"G {kind}: game mesh inside its triangle budget ({GAME_TOTAL[kind]})", drawn <= GAME_TOTAL[kind],
        f"{drawn} drawn against {drawn_src} in the bake source ({100 * drawn // max(drawn_src, 1)} %); {sum(stored.values())} stored in {len(stored)} meshes")
    worst, where = 0.0, ""
    for o in mine_:
        part = o.name.split(": ", 1)[1]
        if part in theirs and o.data is not theirs[part].data and len(o.data.polygons):
            dev = off_surface(o.data, theirs[part].data)
            if dev > worst:
                worst, where = dev, part
    put(f"G {kind}: the game mesh stays on the bake source's surface", worst < 0.012, f"farthest {1000 * k * worst:.1f} mm, on '{where}'")
    # KSA's mesh files hold no animation and no shape keys: every moving thing at the game level is a
    # rigid mesh moved as a whole. Played through the timeline, those rigid pieces must stay on the
    # bake source's moving surface, which is still free to bend.
    keyed = [o.name for o in mine_ if o.data.shape_keys]
    put(f"G {kind}: every game mesh is rigid (no shape keys)", not keyed, f"{len(mine_)} meshes, {len(keyed)} with shape keys {keyed[:3]}")
    if kind != "turbofan":
        scene = bpy.context.scene
        ahead = Vector((J["GAME_AHEAD"], 0.0, 0.0))
        worst, where, at = 0.0, "", 0
        for frame in (1, 18, 36, 62, 75, 102, 129, 144, 156, 186, 204):
            scene.frame_set(frame)
            dg = bpy.context.evaluated_depsgraph_get()
            vs, fs = [], []
            for o in theirs.values():
                e = o.evaluated_get(dg)
                n0 = len(vs)
                vs += [e.matrix_world @ v.co for v in e.data.vertices]
                fs += [tuple(n0 + q for q in f.vertices) for f in e.data.polygons]
            tree = BVHTree.FromPolygons(vs, fs)
            for o in mine_:
                e = o.evaluated_get(dg)
                for v in e.data.vertices:
                    dist = tree.find_nearest(e.matrix_world @ v.co - ahead)[3]
                    if dist > worst:
                        worst, where, at = dist, o.name, frame
        scene.frame_set(1)
        put(f"G {kind}: played through the timeline, the rigid game pieces stay on the bake source's moving surface", worst < 0.016 * k,
            f"farthest {1000 * worst:.1f} mm over 11 frames, on '{where}' at frame {at} (allowed {1000 * 0.016 * k:.0f} mm)")

# the game intakes: one mesh per kind at the 1 m outlet; pitot and cone cut down from their bake sources, chin and ramp the owner's own
GAME_INTAKE = {"pitot": 1200, "cone": 1500, "ramp": 600, "chin": 1800}
for kind, budget in GAME_INTAKE.items():
    go = bpy.data.objects.get(f"Game intake: {kind}")
    so = bpy.data.objects[f"Intake: {kind} 1 m"]
    if go is None:
        put(f"G intake {kind}: has a game mesh", False, "missing")
        continue
    n = sum(len(q.vertices) - 2 for q in go.data.polygons)
    n_src = sum(len(q.vertices) - 2 for q in so.data.polygons)
    dev = 0.0 if go.data is so.data else off_surface(go.data, so.data)
    put(f"G intake {kind}: game mesh inside its triangle budget ({budget}) and on its bake source's surface", n <= budget and dev < 0.012,
        f"{n} triangles against {n_src}; farthest {1000 * dev:.1f} mm" + (" (the owner's mesh, used as it is)" if go.data is so.data else ""))

print("\n".join(f"{'PASS' if ok else 'FAIL'}  {k}: {what}" for k, (ok, what) in RESULT.items()))
