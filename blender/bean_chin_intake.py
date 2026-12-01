"""
Reshapes the hand-made chin intake to hang under a round body: its mouth from a D (flat top, half
circle below) to a bean, and its back end from a circle to a wide, flat-topped oval.

Owner, 2026-11-24:
  "would you be able to get the F16 intake to conform a bit better to a cylinder? so instead of a
   half circle it's sort of like a pringle from a certain angle? or maybe a bean is a better shape
   description. if the intake loft shape needs to be convex that's fine but most of the front
   should be bean shaped."
  "it's a bit rough, it will need a few more supporting edges on the top to conform properly"
  "does the air intake loft need to be circular? if it needs to be convex use a flat 'raindrop'
   shape (... circular with a flat bottom, or just another bean but if it were convex in profile)"
  "also try and keep the f16 air intake in quads instead of garbled tris"

Run in the owner's Blender, in Object Mode, with JetEngine_design.blend open:

    exec(compile(open(path).read(), path, "exec"), {"__name__": "__main__"})

The mesh as the owner left it is kept beside the intake, hidden and untouched, as "Chin intake
(flat top)". Every run starts again from that one, so running twice is the same as running once,
and changing a number below and running again is safe. Hand edits made to "Chin intake" after a
run are lost by the next run: make them to the kept mesh, or tell Claude first.

Three steps, none of which removes a point or leaves anything but four-sided faces:

  1. The loft is widened. It ran from a mouth 1.23 m wide to a round back end 1.0 m wide, so it
     necked in. The back end does not have to be round: the duct takes whatever outline the intake
     ends on (build_jet_engine.py's master_outline), so long as it bulges outward everywhere. Each
     station is stretched sideways to the width of the loft's front, which leaves the back end an
     oval 1.23 m wide and 0.94 m tall with the owner's flat top: the "flat raindrop".
  2. Loop cuts across the top of the mouth end. The splitter plate and the diverter had a point
     every 0.07 to 0.28 m across; bent like that the top was a V that cut 10 mm into the body.
     Each cut is a whole ring of edges (as Ctrl+R makes), so every face stays four-sided.
  3. The bend. Every point is lifted by how far the body's underside has risen at its distance
     from the centre line, z += BODY - sqrt(BODY^2 - y^2). The whole section moves together, so
     the mouth keeps its height and its floor curls up with its roof: the bean. The lift is in
     full from FULL forward (mouth, lip, splitter plate, diverter) and fades to nothing at the
     back end, which is sunk into the body and has to stay bulging outward for the duct.

BODY: the radius of the body the intake hangs under, for this mesh, whose outlet is 0.5 m in
radius. It is twice the outlet's (build_jet_engine.py's CHIN_BODY): the 1 m intake fits a 2 m
body, the 0.5 m one a 1 m body. It cannot be the outlet's own radius: the mouth is 1.31 m wide,
wider than a 1 m body, so there is no underside for its corners to follow.
"""
import math

import bmesh
import bpy

MASTER = "Chin intake"
KEPT = "Chin intake (flat top)"
BODY = 1.0                    # CHIN_BODY * CHIN_MASTER_R in build_jet_engine.py
FADE_FROM, FULL = 0.05, 1.10  # stations (m ahead of the back end) between which the lift comes in
LOFT_FRONT = (1.10, 1.14)     # where the loft's front station lies: its width is the width every station behind is given
LOFT_STATIONS = (0.0, 0.05, 0.40, 0.56, 0.88)
MOUTH_FROM, TOP_ABOVE = 1.40, 0.09   # the mouth end's top: edges ahead of this station and above this height get the loop cuts
SPAN = 0.075                  # the longest an edge across the top may be left (0.7 mm of sag under a 1 m radius)


def lift(y):
    return BODY - math.sqrt(max(BODY * BODY - y * y, 0.0))


def weight(x):
    t = min(max((x - FADE_FROM) / (FULL - FADE_FROM), 0.0), 1.0)
    return t * t * (3.0 - 2.0 * t)


def bean():
    if bpy.context.mode != "OBJECT":
        raise RuntimeError("Blender is in " + bpy.context.mode + ": leave Edit Mode first, nothing was changed")
    master = bpy.data.objects[MASTER]
    kept = bpy.data.objects.get(KEPT)
    if kept is None:
        kept = bpy.data.objects.new(KEPT, master.data.copy())
        kept.data.name = KEPT
        kept.matrix_world = master.matrix_world
        for coll in master.users_collection:
            coll.objects.link(kept)
        kept.hide_set(True)
        kept.hide_render = True
    bm = bmesh.new()
    bm.from_mesh(kept.data)
    before = len(bm.verts)

    # 1. the loft, to one width
    front = max(abs(v.co.y) for v in bm.verts if LOFT_FRONT[0] < v.co.x < LOFT_FRONT[1])

    def width(x):
        # The section's half width at x: where its edges cross the plane, the widest. Not the points
        # standing at x: at 0.40 and 0.88 only the duct's inside wall has points, and measured by them
        # the duct was stretched out to the outside skin, which left the wall between them 0 mm thick
        # (the dark slivers in the intakes' bake, owner, 2026-11-29). The outside skin crosses every
        # station between its own rings, so it is what this finds.
        best = 0.0
        for e in bm.edges:
            a, b = e.verts[0].co, e.verts[1].co
            if (a.x - x) * (b.x - x) > 0.0 or a.x == b.x:
                if abs(a.x - x) < 1e-6:
                    best = max(best, abs(a.y))
                continue
            t = (x - a.x) / (b.x - a.x)
            best = max(best, abs(a.y + (b.y - a.y) * t))
        return best
    table = [(x, front / width(x)) for x in LOFT_STATIONS] + [(LOFT_FRONT[0], 1.0)]
    for v in bm.verts:
        x = v.co.x
        if x >= LOFT_FRONT[0]:
            continue
        for (x0, a0), (x1, a1) in zip(table, table[1:]):
            if x0 - 1e-6 <= x <= x1 + 1e-6:
                v.co.y *= a0 + (a1 - a0) * (x - x0) / (x1 - x0)
                break

    # 2. loop cuts across the top of the mouth end
    rings = 0
    for _ in range(60):
        bm.edges.ensure_lookup_table()
        long = [e for e in bm.edges
                if all(v.co.x > MOUTH_FROM and v.co.z > TOP_ABOVE for v in e.verts)
                and abs(e.verts[0].co.y - e.verts[1].co.y) > SPAN * 1.2
                and abs(e.verts[0].co.y - e.verts[1].co.y) > 2.0 * math.hypot(e.verts[0].co.x - e.verts[1].co.x, e.verts[0].co.z - e.verts[1].co.z)]
        if not long:
            break
        seed = max(long, key=lambda e: e.calc_length())
        ring, todo = {seed}, [seed]
        while todo:
            e = todo.pop()
            for f in e.link_faces:
                if len(f.verts) != 4:
                    continue
                for other in f.edges:
                    if other not in ring and not (set(other.verts) & set(e.verts)):
                        ring.add(other)
                        todo.append(other)
        bmesh.ops.subdivide_edges(bm, edges=list(ring), cuts=math.ceil(seed.calc_length() / SPAN) - 1, use_grid_fill=True)
        rings += 1

    # 3. the bend
    most = 0.0
    for v in bm.verts:
        dz = weight(v.co.x) * lift(v.co.y)
        v.co.z += dz
        most = max(most, dz)
    sides = sorted({len(f.verts) for f in bm.faces})
    bm.to_mesh(master.data)
    count = len(bm.verts)
    bm.free()
    master.data.update()
    return {"points": count, "points added by the loop cuts": count - before, "rings cut": rings, "sides of its faces": sides,
            "loft widened to, m": round(2 * front, 3), "most lifted, m": round(most, 4), "body radius, m": BODY, "kept": KEPT}


if __name__ == "__main__":
    RESULT = bean()
    print("bean:", RESULT)
