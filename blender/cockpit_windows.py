"""
New window patterns for the cockpits the owner reshaped by hand, laid on HIS surfaces as thin dark panes: the look
only, nothing cut (2026-11-28: with the seats down the kittens look at the sill; "it won't work without the windows
being cut much lower to allow kittens a decent view"; "can you make a new window pattern for all of them?").

    1. in his open Blender, over the MCP and read only: dump the cages and kittens to %TEMP%/cages_live.json
       (the snippet is in docs/parts/22_cockpits.md, "The check of his reshaped cages")
    2. blender -b --factory-startup --python blender/cockpit_windows.py -- [--facts] [letters]
       -> blender/Cockpits_windows_v1.blend (one object a cockpit, in the part's own coordinates),
          blender/renders/cockpits_kittens/windows_view.json (what each pilot sees)
    3. bring the objects into his file beside their cages (the snippet at the foot of this file)

HOW A PANE IS DRAWN. As the inline canopies' panes were: a pane is bounded by planes, so its edges run straight and
level seen from the side or from above (the owner's rule for windows, 2026-11-26: "mostly horizontal with the ground
plane"). A pane is a rounded polygon on a flat CHART of the body:

    "side"    (x, z): seen from the side; the cut goes through both sides of the body (or one, "left" / "right")
    "top"     (x, y): seen from above; only where the skin faces up
    "visor"   (R * bearing, z): round an upright axis through a point on the centre line, for a flight deck's
              windscreen: its sill and head are level planes, its posts upright planes through the axis

The subdivided cage (four levels) is cut along the polygon's outline (each triangle clipped where the polygon's
distance function changes sign), and the piece is lifted 3 mm off the skin.

HOW A PATTERN IS SIZED. From the kitten's eyes where the owner has the kitten: the sill is put where the pilot sees
`down` degrees under level abeam, and the view is then measured by casting rays from the eyes: a direction sees out
if the first skin it meets is under a pane. --facts prints each cockpit's eyes and profile and stops.
"""
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
LETTER = {"Kestrel": "A", "Harrier": "B", "Albatross": "C", "Heron": "D", "Pelican": "E", "Kite": "G", "Inline1": "F", "Inline2": "I", "Inline3": "J"}
EYE = Vector((0.0, -0.14, 0.755))                         # the eyes, in the kitten model's own coordinates
LIFT = 0.003
OUT = os.path.join(HERE, "Cockpits_windows_v1.blend")


# ---------------------------------------------------------------------------------------- the owner's surfaces

class Body:
    """One cockpit: the owner's cage subdivided, and where its kittens' eyes are, all in the part's own coordinates."""

    def __init__(self, stem, c, kittens):
        self.stem = stem
        me = bpy.data.meshes.new(stem + " cage (read)")
        me.from_pydata([tuple(p) for p in c["co"]], [], [tuple(f) for f in c["faces"]])
        ob = bpy.data.objects.new(stem + " cage (read)", me)
        bpy.context.scene.collection.objects.link(ob)
        mod = ob.modifiers.new("Subdivision", "SUBSURF")
        mod.levels = 4
        if c.get("boundary_smooth"):
            mod.boundary_smooth = c["boundary_smooth"]
        dg = bpy.context.evaluated_depsgraph_get()
        dg.update()
        ev = ob.evaluated_get(dg).to_mesh()
        ev.calc_loop_triangles()
        self.v = np.array([tuple(v.co) for v in ev.vertices])
        self.n = np.array([tuple(v.normal) for v in ev.vertices])
        self.t = np.array([tuple(lt.vertices) for lt in ev.loop_triangles], dtype=np.int64)
        ob.evaluated_get(dg).to_mesh_clear()
        bpy.data.objects.remove(ob, do_unlink=True)
        # outward: a closed nose or an open strip, the skin's normals must point away from the centre line's cabin
        mid = self.v.mean(axis=0)
        if float(np.einsum("ij,ij->i", self.n, self.v - mid).mean()) < 0:
            self.n = -self.n
            self.t = self.t[:, ::-1]
        self.tree = BVHTree.FromPolygons([Vector(p) for p in self.v], [tuple(int(i) for i in t) for t in self.t])
        W = Matrix(c["world"])
        self.offset = W.translation.copy()
        self.eyes = {}
        for kname, k in sorted(kittens.items()):
            mine = kname.startswith(stem + " ") or (stem == "Kestrel" and kname.startswith("Kitten "))
            if mine and k["visible"]:
                seat = kname.split("Seat")[1].split(",")[0]
                self.eyes["Seat" + seat] = W.inverted() @ (Matrix(k["world"]) @ EYE)

    def top(self, x, y=0.0):
        h = self.tree.ray_cast(Vector((x, y, 9.0)), Vector((0, 0, -1)), 20.0)
        return h[0].z if h[0] is not None else None

    def half_width(self, x, z):
        h = self.tree.ray_cast(Vector((x, 9.0, z)), Vector((0, -1, 0)), 20.0)
        return h[0].y if h[0] is not None else None


def load(letters):
    d = json.load(open(os.path.join(os.environ["TEMP"], "cages_live.json")))
    out = {}
    for name, c in sorted(d["cages"].items()):
        if "." in name:
            continue
        stem = name.replace(" cage", "")
        if letters and LETTER[stem] not in letters:
            continue
        out[stem] = Body(stem, c, d["kittens"])
    return out


def facts(b):
    xs = b.v[:, 0]
    print(f"[facts] {b.stem}: x {xs.min():.2f} to {xs.max():.2f}, z {b.v[:, 2].min():.2f} to {b.v[:, 2].max():.2f}, half width {np.abs(b.v[:, 1]).max():.2f}", flush=True)
    for key, e in b.eyes.items():
        print(f"[facts]   {key} eyes at ({e.x:.3f}, {e.y:.3f}, {e.z:.3f})", flush=True)
        for dz in (0.10, 0.0, -0.10, -0.20, -0.30, -0.40):
            w = b.half_width(e.x, e.z + dz)
            print(f"[facts]      half width at the eyes' station, {dz:+.2f} from eye height (z {e.z + dz:.2f}): {w if w is None else round(w, 3)}", flush=True)
    step = 0.2 if xs.max() < 4.7 else 0.3
    row = []
    x = max(0.05, round(xs.min(), 1))
    while x < xs.max():
        t = b.top(x)
        row.append(f"{x:.1f}:{'-' if t is None else format(t, '.2f')}")
        x += step
    print("[facts]   top line  " + "  ".join(row), flush=True)


# ---------------------------------------------------------------------------------------- panes

def sd_polygon(P, V):
    """Signed distance of the points P (n, 2) from the polygon V (m, 2): negative inside."""
    d = np.full(len(P), np.inf)
    inside = np.zeros(len(P), dtype=bool)
    m = len(V)
    for i in range(m):
        a_, b_ = V[i], V[(i + 1) % m]
        e = b_ - a_
        w = P - a_
        t = np.clip((w @ e) / max(float(e @ e), 1e-18), 0.0, 1.0)
        q = w - np.outer(t, e)
        d = np.minimum(d, np.einsum("ij,ij->i", q, q))
        c1 = (a_[1] <= P[:, 1]) != (b_[1] <= P[:, 1])
        with np.errstate(divide="ignore", invalid="ignore"):
            xi = a_[0] + (P[:, 1] - a_[1]) * e[0] / np.where(e[1] == 0, 1e-18, e[1])
        inside ^= c1 & (P[:, 0] < xi)
    return np.where(inside, -1.0, 1.0) * np.sqrt(d)


def rounded(pts, r):
    """A convex polygon's distance function with its corners rounded to r: -> f(P)."""
    V = np.array(pts, dtype=float)
    if 0.5 * float(np.sum(V[:, 0] * np.roll(V[:, 1], -1) - np.roll(V[:, 0], -1) * V[:, 1])) < 0:
        V = V[::-1]                                          # counter-clockwise
    m = len(V)
    shortest = min(float(np.linalg.norm(V[(i + 1) % m] - V[i])) for i in range(m))
    r = min(r, 0.3 * shortest)
    lines = []
    for i in range(m):
        e = V[(i + 1) % m] - V[i]
        e = e / np.linalg.norm(e)
        nrm = np.array([-e[1], e[0]])                        # inward, for a counter-clockwise polygon
        lines.append((V[i] + r * nrm, e))
    inner = []
    for i in range(m):
        (p0, d0), (p1, d1) = lines[i - 1], lines[i]
        A = np.array([d0, -d1]).T
        t = np.linalg.solve(A, p1 - p0)
        inner.append(p0 + t[0] * d0)
    inner = np.array(inner)
    return lambda P: sd_polygon(P, inner) - r


class Pane:
    """One pane: a rounded polygon on a chart of the body, with what side of the body it may lie on."""

    def __init__(self, name, chart, pts, r=0.06, side="both", axis_x=0.0, radius=1.0):
        self.name, self.chart, self.side, self.axis_x, self.radius = name, chart, side, axis_x, radius
        self.sd = rounded(pts, r)

    def f(self, P, N):
        """<= 0 where the skin point P (n, 3) with normal N (n, 3) is under the pane."""
        if self.chart == "side":
            v = self.sd(P[:, [0, 2]])
        elif self.chart == "top":
            v = np.maximum(self.sd(P[:, [0, 1]]), 0.25 - N[:, 2])
        else:                                                # "visor": the bearing round an upright axis, and the height
            bearing = np.arctan2(P[:, 1], P[:, 0] - self.axis_x)
            v = self.sd(np.stack((self.radius * bearing, P[:, 2]), axis=1))
        if self.side == "left":
            v = np.maximum(v, -P[:, 1])
        elif self.side == "right":
            v = np.maximum(v, P[:, 1])
        return v


def patch(b, pane):
    """The body's skin under a pane, lifted off it: -> [polygons of 3D points]."""
    f = pane.f(b.v, b.n)
    lifted = b.v + LIFT * b.n
    ft = f[b.t]
    inside = (ft <= 0).sum(axis=1)
    out = [[tuple(lifted[i]) for i in t] for t in b.t[inside == 3]]
    for t, fv in zip(b.t[(inside > 0) & (inside < 3)], ft[(inside > 0) & (inside < 3)]):
        poly = []
        for k in range(3):
            i, j = t[k], t[(k + 1) % 3]
            fi, fj = fv[k], fv[(k + 1) % 3]
            if fi <= 0:
                poly.append(tuple(lifted[i]))
            if (fi <= 0) != (fj <= 0):
                u = fi / (fi - fj)
                poly.append(tuple(lifted[i] + u * (lifted[j] - lifted[i])))
        if len(poly) >= 3:
            out.append(poly)
    return out


def view(b, panes, eye, outboard):
    """What a pilot sees: for ahead, 45 degrees off and abeam, the lowest and highest angle at which the first skin met is glass."""
    res = {}
    for label, az in (("ahead", 0.0), ("45 off", 45.0 * outboard), ("abeam", 90.0 * outboard)):
        seen = []
        for el in range(-70, 86):
            a_, e_ = math.radians(az), math.radians(el)
            dr = Vector((math.cos(e_) * math.cos(a_), math.cos(e_) * math.sin(a_), math.sin(e_)))
            h = b.tree.ray_cast(eye, dr, 30.0)
            if h[0] is None:
                continue
            P, N = np.array([tuple(h[0])]), np.array([tuple(h[1])])
            if any(float(pn.f(P, N)[0]) <= 0 for pn in panes):
                seen.append(el)
        res[label] = [min(seen), max(seen)] if seen else None
    return res


# ---------------------------------------------------------------------------------------- the patterns

def canopy(b, down=25.0, r=0.06, reach=0.90, ahead=5.0):
    """
    A canopy over one seat or over seats one behind the other, and a windscreen ahead of it: every pane a cut seen
    from the side, through both sides and over the top.

      * the sill: where the front pilot sees `down` degrees under level abeam, falling 4 degrees toward the nose;
      * a pane a seat, from 0.62 m behind the eyes (the head rest) to 0.30 m ahead of them, its rear frame leaning
        forward and its bow leaning back; between two seats a frame half way;
      * the windscreen from the bow forward to where the front pilot sees `ahead` degrees under level over the nose
        (at least `reach` ahead of the eyes; never past the part's end, nor where less than 8 cm of glass would stand
        over the sill), and 0.25 m less at the sill, so its foot is an arch on the nose. With `reach` alone (0.90 m)
        the Kestrel, the Harrier and the inline cockpits saw nothing under 1 to 8 degrees ABOVE level ahead: the
        glass stopped where the reshaped canopy ends and the pilot looked at the nose's skin.
    """
    eyes = sorted(b.eyes.values(), key=lambda e: e.x)
    front = eyes[-1]
    w = b.half_width(front.x, front.z - 0.2) or 0.45
    z_s = front.z - w * math.tan(math.radians(down))
    sill = lambda x: z_s - 0.07 * (x - front.x)
    Z = float(b.v[:, 2].max()) + 0.6
    lean = lambda x, k: x + k * (Z - sill(x))                  # a frame line's station at the height Z
    panes = []
    cuts = [eyes[0].x - 0.62] + [0.5 * (a_.x + c_.x) for a_, c_ in zip(eyes, eyes[1:])] + [front.x + 0.30]
    for i in range(len(eyes)):
        x_r = cuts[i] + (0.04 if i > 0 else 0.0)
        x_b = cuts[i + 1] - (0.04 if i < len(eyes) - 1 else 0.0)
        k_r = 0.15 if i == 0 else -0.10
        k_b = -0.25 if i == len(eyes) - 1 else -0.10
        panes.append(Pane(f"canopy {i + 1}", "side", [(x_r, sill(x_r)), (x_b, sill(x_b)), (lean(x_b, k_b), Z), (lean(x_r, k_r), Z)], r))
    x0 = front.x + 0.30 + 0.07
    x_end = float(b.v[:, 0].max()) - 0.06
    x_f = front.x + reach
    while x_f < x_end and (b.top(x_f) or -9) > front.z - math.tan(math.radians(ahead)) * (x_f - front.x):
        x_f += 0.02                                            # forward, until the crown is `ahead` degrees under the eyes
    x_f = min(x_f, x_end)
    while x_f > x0 + 0.25 and ((b.top(x_f) or -9) - sill(x_f)) < 0.08:
        x_f -= 0.02
    rise = max(0.08, (b.top(x_f) or 0.0) - sill(x_f))
    foot = x_f - 0.25
    panes.append(Pane("windscreen", "side", [(x0, sill(x0)), (foot, sill(foot)), (foot + 0.25 * (Z - sill(foot)) / rise, Z), (lean(x0, -0.25), Z)], r))
    note = f"sill at z {z_s:.2f} under the front eyes ({front.z - z_s:.2f} m under them), glass from x {cuts[0]:.2f} to {x_f:.2f}"
    return panes, note


def albatross(b):
    """
    A flight deck's windscreen on a long sloping nose, the pilots sitting 30 cm lower than it was drawn for: three
    panes a side round an upright axis at the front pilots' station (their sills and heads level, their posts
    upright), the sills stepping down from the front pane to the side pane; and a side window each for the rear pair.
    """
    ex = max(e.x for e in b.eyes.values())
    ez = max(b.eyes.values(), key=lambda e: e.x).z
    R = 0.9
    panes = []
    for name, b0, b1, lo, hi in (("front", 3.0, 30.0, ez - 0.05, ez + 0.40), ("quarter", 34.5, 66.0, ez - 0.14, ez + 0.38), ("side", 70.5, 108.0, ez - 0.22, ez + 0.32)):
        for sgn, tag in ((1.0, "left"), (-1.0, "right")):
            u0, u1 = sorted((sgn * R * math.radians(b0), sgn * R * math.radians(b1)))
            panes.append(Pane(f"{name} {tag}", "visor", [(u0, lo), (u1, lo), (u1, hi), (u0, hi)], 0.07, axis_x=ex, radius=R))
    rear = min(b.eyes.values(), key=lambda e: e.x)
    for tag in ("left", "right"):
        panes.append(Pane(f"rear {tag}", "side", [(rear.x - 0.32, rear.z - 0.20), (rear.x + 0.34, rear.z - 0.20), (rear.x + 0.34, rear.z + 0.30), (rear.x - 0.32, rear.z + 0.30)], 0.11, side=tag))
    return panes, f"round an upright axis at x {ex:.2f}; front sill at z {ez - 0.05:.2f}, side sill at z {ez - 0.22:.2f}"


PATTERNS = {"Kestrel": lambda b: canopy(b), "Harrier": lambda b: canopy(b), "Kite": lambda b: canopy(b), "Inline1": lambda b: canopy(b),
            "Inline2": lambda b: canopy(b, down=15.0), "Inline3": lambda b: canopy(b, down=15.0), "Albatross": albatross}
# The Heron and the Pelican are as built: the owner did not reshape them, and the seat study measured their pilots
# seeing 28 to 30 and 20 to 22 degrees under level ahead through the windows they have.


def main():
    letters = [a for a in argv if len(a) == 1 and a.isalpha()]
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bodies = load(letters)
    if "--facts" in argv:
        for b in bodies.values():
            facts(b)
        return
    glass = bpy.data.materials.new("window (proposal)")
    glass.diffuse_color = (0.02, 0.035, 0.05, 1.0)
    glass.roughness = 0.15
    report = {}
    for stem, b in bodies.items():
        if stem not in PATTERNS:
            continue
        panes, note = PATTERNS[stem](b)
        polys = []
        sizes = {}
        for pn in panes:
            got = patch(b, pn)
            sizes[pn.name] = len(got)
            polys += got
        index, verts, faces = {}, [], []
        for poly in polys:
            face = []
            for q in poly:
                key = (round(q[0], 5), round(q[1], 5), round(q[2], 5))
                if key not in index:
                    index[key] = len(verts)
                    verts.append(q)
                if index[key] not in face:
                    face.append(index[key])
            if len(face) >= 3:
                faces.append(face)
        me = bpy.data.meshes.new(f"{stem} windows v1")
        me.from_pydata(verts, [], faces)
        me.materials.append(glass)
        for poly in me.polygons:
            poly.use_smooth = True
        ob = bpy.data.objects.new(f"{stem} windows v1", me)
        bpy.context.scene.collection.objects.link(ob)
        sees = {}
        for key, e in b.eyes.items():
            sees[key] = view(b, panes, e, 1.0 if e.y >= -0.05 else -1.0)
        ob["pattern"] = note
        ob["offset"] = list(b.offset)
        report[stem] = {"note": note, "panes": sizes, "sees": sees, "eyes": {k: [round(c, 3) for c in e] for k, e in b.eyes.items()}}
        print(f"[windows] {stem}: {note}; faces a pane {sizes}", flush=True)
        for key, sv in sees.items():
            print(f"[windows]    {key}: ahead {sv['ahead']}, 45 off {sv['45 off']}, abeam {sv['abeam']}  (degrees, lowest to highest seen through glass)", flush=True)
    json.dump(report, open(os.path.join(HERE, "renders", "cockpits_kittens", "windows_view.json"), "w", encoding="utf-8"), indent=1)
    bpy.ops.wm.save_as_mainfile(filepath=OUT)
    print("[windows] saved", OUT, flush=True)
    if "--pictures" in argv:
        pictures(bodies)


def pictures(bodies):
    """A small picture a cockpit, for a first look: the processor only, four threads, below-normal priority (the owner may be in a game)."""
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 24
    sc.cycles.use_denoising = True
    sc.render.threads_mode = "FIXED"
    sc.render.threads = 4
    sc.render.resolution_x, sc.render.resolution_y = 1000, 560
    sc.view_settings.view_transform = "Standard"
    try:
        import ctypes
        ctypes.windll.kernel32.SetPriorityClass(ctypes.windll.kernel32.GetCurrentProcess(), 0x4000)
    except Exception:
        pass
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.6, 0.66, 0.74, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.1
    sc.world = world
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 3.0
    sun.rotation_euler = (math.radians(50), 0.0, math.radians(125))
    sc.collection.objects.link(sun)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    skin = bpy.data.materials.new("skin")
    skin.use_nodes = True
    skin.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.62, 0.65, 0.68, 1.0)
    skin.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.55
    gl = bpy.data.materials["window (proposal)"]
    gl.use_nodes = True
    gl.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.012, 0.02, 0.03, 1.0)
    gl.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.12
    made = []
    for stem, b in bodies.items():
        win = bpy.data.objects.get(f"{stem} windows v1")
        if win is None:
            continue
        me = bpy.data.meshes.new(stem + " skin")
        me.from_pydata([tuple(p) for p in b.v], [], [tuple(int(i) for i in t) for t in b.t])
        for poly in me.polygons:
            poly.use_smooth = True
        me.materials.append(skin)
        body = bpy.data.objects.new(stem + " skin", me)
        sc.collection.objects.link(body)
        made.append((stem, body, win, b))
    for stem, body, win, b in made:
        for s2, o2, w2, _ in made:
            o2.hide_render = w2.hide_render = s2 != stem
        eye = max(b.eyes.values(), key=lambda e: e.x)
        span = float(b.v[:, 0].max() - b.v[:, 0].min())
        at = Vector((eye.x + 0.1, 0.0, eye.z - 0.1))
        for tag, way, far in (("", Vector((0.80, 0.55, 0.32)), 1.5 + 1.25 * span), ("_side", Vector((0.05, 1.0, 0.12)), 1.2 + 1.5 * span)):
            cam.location = at + way.normalized() * far
            cam.rotation_euler = (at - cam.location).to_track_quat("-Z", "Y").to_euler()
            cam.data.lens = 55
            sc.render.filepath = os.path.join(HERE, "renders", "cockpits_kittens", f"windows_{stem}{tag}.png")
            bpy.ops.render.render(write_still=True)
        print("[windows] picture", stem, flush=True)


main()
