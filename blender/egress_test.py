"""
Can a kitten get out? The owner, 2026-11-27: "also make sure the doors are big enough for the kittens
to get out". For every crewed part, from the EXPORTED files (the meshes the game is given):

    blender -b --factory-startup --python blender/egress_test.py                          the cockpits
    PROCAERO_SET=modules blender -b --factory-startup --python blender/egress_test.py     the modules
    ... -- A M                                                                            only these letters

Writes blender/out/<cockpits|modules>/egress.json and prints one line a seat.

THE KITTEN. Read from the game's own files, KSA 2026.11 (Content/Core/Characters): the body
(Kitten/KSA_Cat.gltf) is 0.70 m across, 0.57 deep and 1.06 tall. The helmet (KittenHelmet/
KSA_Cat_Helmet.gltf, which is in centimetres) is 0.81 across, 0.76 deep and 0.72 tall, so the helmet
is the widest thing that has to pass. A kitten can turn, so what an opening has to let through is the
helmet's two smaller measures: NEED, 0.76 m. The body passes wherever the helmet has.

THE TEST. The solid moved is a ball, and the question asked is the largest ball that can be taken
from the seat to the open air without touching anything fixed. That is the widest way out, to the
grid's step: the space round the part is cut into cells of CELL, each cell knows how far it is from the
nearest surface (shell inside and out, glass, the door standing open at its own angle), and the
search finds the way from the seat to the edge of the grid whose narrowest place is widest
(a shortest-path search with "narrowest place so far" as the cost). Twice that narrowest distance
is the ball's diameter, reported as "way out". It passes at NEED or more.

A ball is the fair solid for a hole and a little strict for a long slot (a canopy rail): the helmet
is 0.72 on its smallest measure, so a slot from 0.72 to 0.76 wide is marked "tight" and not failed.

WHERE IT STARTS. A seated kitten's head is at the seat point, with the canopy or the wall close by,
and a ball of the helmet's size does not always fit exactly there. The search may start from any
cell within START of the head that the head can see in a straight line: the kitten leans or stands
that far before it has to fit through anything.

WHAT IS NOT IN IT. The interior kit (seats, panels, sticks): a kitten climbs over those, and they
are placed by the same seat points. The half below or the frame round a half: a half's door is in its
own skin, outside the frame.

THE CONTROL. The same search with the door shut has to find no way out (under LEAK, which is what
a grid this coarse can leak through a wall). A test that passes with the door shut is not testing the door.
"""
import bpy
import bmesh
import heapq
import json
import math
import os
import sys
import time

from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import cockpit_set as CS                                # noqa: E402

STAGE = os.path.join(HERE, *CS.STAGE)
UNTURN = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, -1, 0, 0), (0, 0, 0, 1)))
NEED, TIGHT = 0.76, 0.72
START = 0.45
LEAK = 0.15
MARGIN = 0.70                                              # the grid reaches this far past the part: more than the ball's radius
HEAD_UP = 0.125                                            # the kitten's eyes above the seat point (cockpit_overview.py uses the same)


def load(c):
    """One part's pieces at their own places: {piece name: (object, its entry in the json)}."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=os.path.join(STAGE, "Meshes", c["atlas"] + ".glb"))
    obs = {}
    for o in [o for o in bpy.data.objects if o not in before]:
        if o.type != "MESH":
            continue
        p = next(p for p in c["pieces"] if p["mesh"] == o.data.name)
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(UNTURN)
        o.location = Vector(p["pos"])
        obs[p["piece"]] = (o, p)
    bpy.context.view_layer.update()
    return obs


def from_design(X):
    """
    --design: the part as it stands in the open design file (Cockpits_design.blend, straight after the build step),
    not as exported: (a json-like entry, its pieces). For trying a door's size or angle in two minutes, without the
    unwrap and the bake a staged part needs. The verdict that counts is still the exported part's.
    """
    import cockpit_specs as S
    spec = S.SPECS[X]()
    root = bpy.data.objects[f"Cockpit {X}"]
    inv = root.matrix_world.inverted()
    mv = spec.get("mover") or {}
    obs = {}
    for o in [o for o in bpy.data.objects if o.type == "MESH" and o.get("cockpit") == X and o.get("lod") == "game" and not o.get("external")]:
        name = o.name.split(": ", 1)[1]
        me = o.data.copy()
        me.transform(inv @ o.matrix_world)
        ob = bpy.data.objects.new("egress " + name, me)
        obs[name] = (ob, {"moves": bool(mv) and name.startswith(mv["name"])})
    c = {"diameter": spec["D"], "name": spec["id"], "seats": [{"key": f"Seat{i + 1}", "role": s["role"], "up": (0.0, 0.0, 1.0),
                                                              "pos": (s["eye"][0], s["eye"][1], s["eye"][2] - HEAD_UP)} for i, s in enumerate(spec["seats"])]}
    if mv:
        c["mover"] = {"name": mv["name"], "hinge_a": mv["hinge"][0], "hinge_b": mv["hinge"][1], "open_deg": mv["open_deg"]}
    return c, obs


def clash(c, obs):
    """The open door against its own part: (triangles of it that cut a fixed piece, the farthest of them from the hinge line, m)."""
    mv = c.get("mover")
    if not mv:
        return 0, 0.0
    a, b = Vector(mv["hinge_a"]), Vector(mv["hinge_b"])
    u = (b - a).normalized()
    turn = Matrix.Rotation(-math.radians(mv["open_deg"]), 4, u)
    sets = {True: bmesh.new(), False: bmesh.new()}
    for name, (o, p) in obs.items():
        if name.startswith("Interior"):
            continue
        t = bmesh.new()
        t.from_mesh(o.data)
        t.transform(Matrix.Translation(o.location) @ (turn if p["moves"] else Matrix.Identity(4)))
        bm = sets[bool(p["moves"])]
        vs = [bm.verts.new(v.co) for v in t.verts]
        for f in t.faces:
            try:
                bm.faces.new([vs[v.index] for v in f.verts])
            except ValueError:
                pass
        t.free()
    for bm in sets.values():
        bmesh.ops.triangulate(bm, faces=bm.faces)
        bm.faces.ensure_lookup_table()
    hit = {i for i, _ in BVHTree.FromBMesh(sets[True]).overlap(BVHTree.FromBMesh(sets[False]))}
    worst = 0.0
    for i in hit:
        q = sets[True].faces[i].calc_center_median() - a
        worst = max(worst, (q - u * q.dot(u)).length)
    for bm in sets.values():
        bm.free()
    return len(hit), worst


def tree(c, obs, opened):
    """Everything fixed, and the door at its open angle (or shut), as one tree of triangles. The interior kit is left out."""
    mv = c.get("mover")
    turn = Matrix.Identity(4)
    if mv and opened:
        a, b = Vector(mv["hinge_a"]), Vector(mv["hinge_b"])
        turn = Matrix.Rotation(-math.radians(mv["open_deg"]), 4, (b - a).normalized())       # left-handed about a -> b
    bm = bmesh.new()
    for name, (o, p) in obs.items():
        if name.startswith("Interior"):
            continue
        m = Matrix.Translation(o.location) @ (turn if p["moves"] else Matrix.Identity(4))
        t = bmesh.new()
        t.from_mesh(o.data)
        t.transform(m)
        vs = [bm.verts.new(v.co) for v in t.verts]
        for f in t.faces:
            try:
                bm.faces.new([vs[v.index] for v in f.verts])
            except ValueError:                              # two faces on the same corners (a design file's mesh, before export welds it)
                pass
        t.free()
    bmesh.ops.triangulate(bm, faces=bm.faces)
    lo = Vector([min(v.co[i] for v in bm.verts) for i in range(3)])
    hi = Vector([max(v.co[i] for v in bm.verts) for i in range(3)])
    bvh = BVHTree.FromBMesh(bm)
    bm.free()
    return bvh, lo, hi


def way_out(bvh, lo, hi, head, cell):
    """The widest way from the head to the edge of the grid: (the ball's diameter, where its narrowest place is)."""
    lo, hi = lo - Vector((MARGIN,) * 3), hi + Vector((MARGIN,) * 3)
    n = [int(math.ceil((hi[i] - lo[i]) / cell)) + 1 for i in range(3)]
    dist = {}

    def d(i, j, k):
        key = (i, j, k)
        v = dist.get(key)
        if v is None:
            hit = bvh.find_nearest(lo + Vector((i, j, k)) * cell)
            v = dist[key] = hit[3] if hit[0] is not None else 9.0
        return v

    h = [int(round((head[i] - lo[i]) / cell)) for i in range(3)]
    r = int(START / cell)
    heap, best, came = [], {}, {}
    # "Can see" is asked with five rays, the middle one and four 2 cm round it: the door and the shell are meshes
    # of their own, and a single ray found hairline gaps between them and started the search outside a shut door.
    def sees(way):
        u = way.normalized()
        side = u.orthogonal().normalized()
        up = u.cross(side)
        return all(bvh.ray_cast(head + off, u, way.length)[0] is None for off in (Vector(), 0.02 * side, -0.02 * side, 0.02 * up, -0.02 * up))
    for i in range(h[0] - r, h[0] + r + 1):
        for j in range(h[1] - r, h[1] + r + 1):
            for k in range(h[2] - r, h[2] + r + 1):
                p = lo + Vector((i, j, k)) * cell
                way = p - head
                if way.length > START or not all(0 <= q < m for q, m in zip((i, j, k), n)):
                    continue
                if way.length > 1e-6 and not sees(way):
                    continue                              # something stands between the head and here
                best[(i, j, k)] = d(i, j, k)
                heap.append((-best[(i, j, k)], (i, j, k)))
    heapq.heapify(heap)
    steps = ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1))
    while heap:
        w, (i, j, k) = heapq.heappop(heap)
        w = -w
        if w < best.get((i, j, k), -1.0):
            continue
        if i in (0, n[0] - 1) or j in (0, n[1] - 1) or k in (0, n[2] - 1):
            q, at = (i, j, k), (i, j, k)                    # back along the way taken, to its narrowest cell
            while q in came:
                q = came[q]
                if dist[q] < dist[at]:
                    at = q
            return 2.0 * w, [round(c, 2) for c in (lo + Vector(at) * cell)]
        for a, b, c in steps:
            q = (i + a, j + b, k + c)
            nw = min(w, d(*q))
            if nw > best.get(q, -1.0):
                best[q] = nw
                came[q] = (i, j, k)
                heapq.heappush(heap, (-nw, q))
    return 0.0, None


CELL = None                                                # --cell 0.015: a finer grid, for a part the usual one reads within a step of the need


def main(argv):
    global CELL
    if "--cell" in argv:
        CELL = float(argv[argv.index("--cell") + 1])
    design = "--design" in argv
    data = json.load(open(os.path.join(STAGE, CS.MERGED), encoding="utf-8"))
    which = [a for a in argv if a in data] or sorted(data)
    report = {}
    for X in which:
        c = data[X]
        if not c["seats"]:
            continue
        if design:
            c, obs = from_design(X)
            n, far = clash(c, obs)
            print(f"[egress] {X} open against itself: {n} triangles of the open door cut the part, the farthest {1000 * far:.0f} mm from the hinge line "
                  f"({'its own edge turning in its seat' if far <= 0.09 else 'IT DOES NOT OPEN CLEAR'})", flush=True)
        else:
            for o in list(bpy.data.objects):
                bpy.data.objects.remove(o, do_unlink=True)
            obs = load(c)
        cell = CELL or (0.03 if c["diameter"] < 1.5 else 0.04)
        t0 = time.time()
        bo, lo, hi = tree(c, obs, True)
        bs, _, _ = tree(c, obs, False)
        seats = []
        for s in c["seats"]:
            head = Vector(s["pos"]) + Vector(s["up"]) * HEAD_UP
            out, at = way_out(bo, lo, hi, head, cell)
            shut, _ = way_out(bs, lo, hi, head, cell)
            verdict = "passes" if out >= NEED else ("tight" if out >= TIGHT else "FAILS")
            seats.append({"seat": s["key"], "role": s["role"], "way out, m": round(out, 2), "margin, m": round(out - NEED, 2),
                          "verdict": verdict, "narrowest at": at, "door shut, m": round(shut, 2), "control": "fails as it should" if shut < LEAK else "PASSED SHUT: the test is wrong"})
            print(f"[egress] {X} {s['key']:6s} {s['role']:8s} way out {out:.2f} m ({out - NEED:+.2f} against {NEED}) {verdict}, narrowest at {at}; door shut {shut:.2f} m", flush=True)
        mv = c.get("mover") or {}
        report[X] = {"name": c["name"], "door": mv.get("name"), "open_deg": mv.get("open_deg"), "cell, m": cell, "seats": seats,
                     "worst way out, m": min(s["way out, m"] for s in seats), "seconds": round(time.time() - t0)}
    if design:
        return report                                       # a trial: nothing is written
    out = os.path.join(STAGE, "egress.json")
    old = json.load(open(out, encoding="utf-8")) if os.path.exists(out) else {}
    old.pop("the test", None)
    old.update(report)
    doc = {"the test": {"need, m": NEED, "tight from, m": TIGHT, "start within, m": START, "what": "the widest ball that gets from the seat to the open air, door open; the same with the door shut is the control"}}
    doc.update(old)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(doc, f, indent=1)
    return report


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    print("egress:", json.dumps({X: (r["worst way out, m"], [s["verdict"] for s in r["seats"]]) for X, r in main(args).items()}))
