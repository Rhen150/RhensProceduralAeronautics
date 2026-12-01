"""
Do the modules go together? From the EXPORTED files (blender/out/modules/), triangle against triangle:

    PROCAERO_SET=modules blender -b --factory-startup --python blender/module_fit_test.py

1. EVERY HALF IN ITS FRAME, at the place module_specs.py says (HALF_X0 along the frame, nothing else;
   a fuel half also turned over into the lower bay): 0 triangles of the half cutting the frame, and
   the least gap between the two, in millimetres. Then the two halves of a frame against each other,
   every upper with every lower.
2. WHAT OPENS, OPEN: a crew half's door and a gear half's leaves at their own angles, against the
   frame and against every half that can sit in the other bay. 0 cuts.
3. THE GEAR'S FOLD, for a gear half: its moving pieces at every step of their own movement
   (module_<X>_gear_poses.json) against the half's shell and mounts, its leaves standing open, and
   the frame; folded away, against the leaves shut too. 0 cuts. The trial made this test with the
   review file's meshes (crew_cabins.py, gear_test); this is the same test on what was exported.

Each has a CONTROL that must fail, or the test is not looking: (1) the half pushed 6 mm along the
frame, into a ring; (3) the gear 8 % bigger about its own middle.

Writes blender/out/modules/fit.json and prints a line a pair.
"""
import bpy
import bmesh
import json
import math
import os
import sys

import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import cockpit_set as CS                                # noqa: E402
import egress_test as E                                 # noqa: E402  (its loader)

STAGE = os.path.join(HERE, *CS.STAGE)
RING, GAP = 0.14, 0.004                                    # module_specs.py's (not imported: that would need the cockpits' specs)
HALF_X0 = RING + GAP
FRAMES = {"K": ("M", "I", "O", "S", "Q"), "L": ("N", "J", "P", "T", "R")}
LOWER, EITHER = ("Q", "R", "S", "T"), ()                   # which halves are lower halves, and which go in either bay (none now: fuel has one of each)
OVER = Matrix.Rotation(math.pi, 4, "X")                     # a half turned over into the other bay


def hinge_of(c, p):
    if p.get("mover"):
        return next(m for m in c["movers"] if m["name"] == p["mover"])
    return c["mover"] if p["moves"] else None


def solid(c, obs, place, opened=False, only=None, without=()):
    """Pieces of a part as one bmesh at `place`; movers at their open angle if asked. only / without: tests on a piece's name."""
    bm = bmesh.new()
    for name, (o, p) in obs.items():
        if name.startswith("Interior") or (only and not only(name)) or any(name.startswith(w) for w in without):
            continue
        m = Matrix.Translation(o.location)
        h = hinge_of(c, p)
        if opened and h:
            a, b = Vector(h["hinge_a"]), Vector(h["hinge_b"])
            m = m @ Matrix.Rotation(-math.radians(h["open_deg"]), 4, (b - a).normalized())
        t = bmesh.new()
        t.from_mesh(o.data)
        t.transform(place @ m)
        vs = [bm.verts.new(v.co) for v in t.verts]
        for f in t.faces:
            bm.faces.new([vs[v.index] for v in f.verts])
        t.free()
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    return bm


def cuts(a, b):
    return len(BVHTree.FromBMesh(a).overlap(BVHTree.FromBMesh(b))) if len(a.faces) and len(b.faces) else 0


def gap(a, b):
    """The least distance between two solids, from each one's points to the other's surface, in mm."""
    best = 9e9
    for p, q in ((a, b), (b, a)):
        tree = BVHTree.FromBMesh(q)
        for v in p.verts:
            hit = tree.find_nearest(v.co)
            if hit[0] is not None:
                best = min(best, hit[3])
    return round(1000.0 * best, 1)


def main():
    data = json.load(open(os.path.join(STAGE, CS.MERGED), encoding="utf-8"))
    parts = {}
    for X, c in data.items():
        parts[X] = (c, E.load(c))
    report, bad = {}, []

    def say(key, **what):
        report[key] = what
        print(f"[fit] {key}: " + ", ".join(f"{k} {v}" for k, v in what.items()), flush=True)

    # 0. Everything that opens, open, against its own part: what it cuts, and how far from its hinge line the
    # farthest cut is (at the hinge itself a turned edge always meets its jamb: the cockpits' doors cut within 55 mm).
    for X, (c, obs) in sorted(parts.items()):
        hinges = ([c["mover"]] if c.get("mover") else []) + c.get("movers", [])
        if not hinges:
            continue
        fixed = solid(c, obs, Matrix.Identity(4), only=lambda nm, c=c, obs=obs: hinge_of(c, obs[nm][1]) is None, without=("Gear",))
        ft = BVHTree.FromBMesh(fixed)
        worst, n = 0.0, 0
        for h in hinges:
            mv = solid(c, obs, Matrix.Identity(4), opened=True, only=lambda nm, h=h: nm in h["pieces"])
            mv.faces.ensure_lookup_table()
            a, b = Vector(h["hinge_a"]), Vector(h["hinge_b"])
            u = (b - a).normalized()
            hit = {i for i, _ in BVHTree.FromBMesh(mv).overlap(ft)}
            n += len(hit)
            for i in hit:
                q = mv.faces[i].calc_center_median() - a
                worst = max(worst, (q - u * q.dot(u)).length)
            mv.free()
        fixed.free()
        say(f"{X} open against itself", movers=len(hinges), cuts=n, farthest_from_hinge_mm=round(1000 * worst))
        # Within 9 cm of the hinge line it is the mover's own thick edge turning in its seat (a canopy's rail is as thick
        # as the wall, cut level, and hinged on its outer skin; a leaf's knuckles sit between the body's). The cockpits'
        # doors do the same within 5.5 cm with thinner walls. Farther out than that it is a mover that does not open clear.
        if worst > 0.09:
            bad.append(f"{X} open against itself")

    for F, halves in FRAMES.items():
        if F not in parts:
            continue
        fc, fobs = parts[F]
        frame = solid(fc, fobs, Matrix.Identity(4))
        placed = {}                                         # (half, bay) -> its solid shut, its movers open, the rest of it
        for H in halves:
            if H not in parts:
                continue
            hc, hobs = parts[H]
            bays = (("lower", Matrix.Identity(4)),) if H in LOWER else ((("upper", Matrix.Identity(4)), ("lower", OVER)) if H in EITHER else (("upper", Matrix.Identity(4)),))
            for bay, turn in bays:
                at = Matrix.Translation((HALF_X0, 0.0, 0.0)) @ turn
                gear = lambda n: n.startswith("Gear")
                shut = solid(hc, hobs, at, without=("Gear",))
                n, g = cuts(shut, frame), gap(shut, frame)
                pushed = solid(hc, hobs, Matrix.Translation((0.006, 0.0, 0.0)) @ at, without=("Gear",))
                ctl = cuts(pushed, frame)
                pushed.free()
                say(f"{H} in {F}, {bay} bay", cuts=n, gap_mm=g, control_cuts=ctl)
                if n or ctl == 0 or g < 1.0:
                    bad.append(f"{H} in {F} ({bay})")
                has_movers = any(hinge_of(hc, p) for _, (o, p) in hobs.items())
                opened = solid(hc, hobs, at, opened=True, only=lambda nm: hinge_of(hc, hobs[nm][1]) is not None) if has_movers else None
                if opened is not None:
                    n = cuts(opened, frame)
                    say(f"{H} in {F}, {bay} bay, open", cuts_with_the_frame=n)
                    if n:
                        bad.append(f"{H} open against {F}")
                placed[(H, bay)] = (shut, opened)
        for (A, ba), (sa, oa) in placed.items():            # the two bays' halves against each other, shut and open
            for (B, bb), (sb, ob) in placed.items():
                if ba != "upper" or bb != "lower":
                    continue
                n = cuts(sa, sb)
                m1 = cuts(oa, sb) if oa is not None else 0
                m2 = cuts(ob, sa) if ob is not None else 0
                m3 = cuts(oa, ob) if oa is not None and ob is not None else 0
                say(f"{A} over {B} in {F}", cuts=n, gap_mm=gap(sa, sb), open_cuts=m1 + m2 + m3)
                if n or m1 or m2 or m3:
                    bad.append(f"{A} over {B}")

        # the gear's fold
        for H in halves:
            if H not in parts or not parts[H][0].get("gear"):
                continue
            hc, hobs = parts[H]
            at = Matrix.Translation((HALF_X0, 0.0, 0.0))
            poses = json.load(open(os.path.join(STAGE, hc["gear"]["poses"]), encoding="utf-8"))
            steps = poses["steps"]
            still = lambda nm: all(np.allclose(m, poses["pieces"][nm][0], atol=1e-6) for m in poses["pieces"][nm])
            moving = [nm for nm in poses["pieces"] if nm.startswith("GearL") and not still(nm)]     # the left gear; the right is its mirror image
            body = solid(hc, hobs, at, only=lambda nm: nm.startswith(("Shell", "Mounts", "Fittings")))
            open_l = solid(hc, hobs, at, opened=True, only=lambda nm: nm.startswith("Door"))
            shut_l = solid(hc, hobs, at, only=lambda nm: nm.startswith("Door"))
            trees = [BVHTree.FromBMesh(q) for q in (body, open_l, frame)]
            shut_tree = BVHTree.FromBMesh(shut_l)
            mesh = {}
            for nm in moving:
                o, p = hobs[nm]
                V = np.array([(Matrix.Translation(o.location) @ v.co)[:] for v in o.data.vertices])
                T = [tuple(t.vertices) for t in o.data.polygons]
                mesh[nm] = (V, T)
            out = {}
            for bigger in (1.0, 1.08):
                touches, mid = 0, None
                for k in range(steps):
                    V, T, n = [], [], 0
                    for nm in moving:
                        M = np.array(poses["pieces"][nm][k]).reshape(4, 4)
                        P = mesh[nm][0] @ M[:3, :3].T + M[:3, 3]
                        V.append(P + np.array([HALF_X0, 0.0, 0.0]))
                        T += [tuple(i + n for i in t) for t in mesh[nm][1]]
                        n += len(P)
                    V = np.vstack(V)
                    if bigger != 1.0:
                        mid = V.mean(0) if mid is None else mid
                        V = mid + (V - mid) * bigger
                    tree = BVHTree.FromPolygons(V.tolist(), T)
                    touches += sum(len(tree.overlap(tr)) for tr in trees)
                    if k == steps - 1:
                        touches += len(tree.overlap(shut_tree))
                out[bigger] = touches
            say(f"{H} gear fold in {F}", steps=steps, moving_pieces=len(moving), cuts=out[1.0], control_cuts=out[1.08])
            if out[1.0] or out[1.08] == 0:
                bad.append(f"{H} gear fold")
    report["failed"] = bad
    with open(os.path.join(STAGE, "fit.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, indent=1)
    print("fit:", "all pass" if not bad else f"FAILED: {bad}")


if __name__ == "__main__":
    main()
