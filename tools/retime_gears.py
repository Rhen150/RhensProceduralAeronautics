"""Puts every gear in the open Blender file on one shared timeline (owner, 2026-11-21: "can you time
it so the all the actions on the gear are in sync with eachother? door deploy, gear deploy, rotation
(if applicable), suspension travel, retract.").

Runs inside the open Blender over the Blender MCP:
    exec(compile(open(p, encoding="utf-8").read(), p, "exec"), {"__name__": "__main__"})

The gear motion built by blender/build_models.py (from tools/MeshDump) keys every piece on every
frame, in two timelines: a steered gear steers both ways first and so runs 130 frames behind the
rest. This script reads each gear's own motion back (its keys, at any frame) and keys it again on the
shared schedule below, blending where two of its old phases did not meet; the door pivots of
tools/shell_doors.py ("<gear> door <k> pivot") are keyed to the same schedule. Run it once on a
freshly built file: run again, it would read the new timeline as the old one.

Shared schedule (frames):
      1- 20  stowed, doors shut
     20- 40  doors open
     40-130  gear extends
    130-140  hold, down
    140-260  steering both ways (steered gears; the rest stand)
    260-270  hold
    270-365  touchdown: the strut compresses and rebounds, the wheels spin up
    365-380  back to full extension, wheels still
    380-470  gear retracts
    475-495  doors shut
    495-510  stowed
"""
import math
import bpy
from mathutils import Quaternion, Vector

# Each gear's own phases on the old timelines (tools/MeshDump/Program.cs, the Motion calls for the
# assemblies): (first, last) frames, or one frame for a held pose.
OLD = {
    False: dict(down=1, retract=(10, 100), stowed=130, extend=(165, 255), touch=(261, 356), steer=None),
    True: dict(down=1, retract=(140, 230), stowed=262, extend=(295, 385), touch=(391, 486), steer=(10, 130)),
}
DOORS_OPEN = (20, 40)
DOORS_SHUT = (475, 495)
END = 510


def schedule(o):
    """The new timeline as segments (new first, new last, kind, old a, old b)."""
    steer = o["steer"]
    s = [
        (1, 40, "hold", o["stowed"], None),
        (40, 130, "map", *o["extend"]),
        (130, 140, "blend", o["extend"][1], steer[0] if steer else o["down"]),
        (140, 260, "map", *steer) if steer else (140, 260, "hold", o["down"], None),
        (260, 270, "blend", steer[1] if steer else o["down"], o["touch"][0]),
        (270, 365, "map", *o["touch"]),
        (365, 380, "blend", o["touch"][1], o["retract"][0]),
        (380, 470, "map", *o["retract"]),
        (470, END, "hold", o["stowed"], None),
    ]
    return s


def channels(obj):
    ad = obj.animation_data
    if not ad or not ad.action:
        return []
    act = ad.action
    if hasattr(act, "fcurves"):
        return list(act.fcurves)
    out = []
    for layer in act.layers:
        for strip in layer.strips:
            cb = strip.channelbag(ad.action_slot)
            if cb:
                out += list(cb.fcurves)
    return out


def sampler(obj):
    fcs = {(fc.data_path, fc.array_index): fc for fc in channels(obj)}
    def at(f):
        loc = Vector([fcs[("location", i)].evaluate(f) if ("location", i) in fcs else obj.location[i] for i in range(3)])
        q = Quaternion([fcs[("rotation_quaternion", i)].evaluate(f) if ("rotation_quaternion", i) in fcs else obj.rotation_quaternion[i] for i in range(4)])
        q.normalize()
        return loc, q
    return fcs, at


def smooth(t):
    return t * t * (3 - 2 * t)


def retime(obj, steered):
    fcs, at = sampler(obj)
    if not fcs:
        return 0
    poses = []
    prev = None
    for seg in schedule(OLD[steered]):
        n0, n1, kind, a, b = seg
        for f in range(n0, n1 + (1 if seg[1] == END else 0)):
            t = (f - n0) / (n1 - n0)
            if kind == "hold":
                loc, q = at(a)
            elif kind == "map":
                loc, q = at(a + t * (b - a))
            else:
                (l0, q0), (l1, q1) = at(a), at(b)
                w = smooth(t)
                loc = l0.lerp(l1, w)
                q = q0.slerp(q1, w)
            if prev is not None and prev.dot(q) < 0:
                q = -q
            prev = q
            poses.append((f, loc, q))
    for (path, idx), fc in fcs.items():
        vals = [p[1][idx] if path == "location" else p[2][idx] for p in poses]
        kp = fc.keyframe_points
        kp.clear()
        kp.add(len(poses))
        co = []
        for (f, _, _), v in zip(poses, vals):
            co += [f, v]
        kp.foreach_set("co", co)
        kp.foreach_set("interpolation", [bpy.types.Keyframe.bl_rna.properties["interpolation"].enum_items["LINEAR"].value] * len(poses))
        fc.update()
    return len(poses)


def main():
    sc = bpy.context.scene
    report = {}
    roots = [o for o in bpy.data.objects if o.name.startswith("asm_") and o.name.endswith(" (animated)") and o.parent is None]
    for r in roots:
        pieces = [c for c in r.children_recursive if c.animation_data and c.animation_data.action]
        if not pieces:
            continue
        last = max(int(fc.keyframe_points[-1].co[0]) for fc in channels(pieces[0]) if len(fc.keyframe_points))
        steered = last > 400
        for p in pieces:
            retime(p, steered)
        report[r.name] = dict(pieces=len(pieces), steered=steered)
    # Door pivots: shut, open, open, shut.
    for piv in [o for o in bpy.data.objects if " door " in o.name and o.name.endswith(" pivot")]:
        fcs = [fc for fc in channels(piv) if fc.data_path == "rotation_euler" and fc.array_index == 2]
        if not fcs:
            continue
        fc = fcs[0]
        open_a = max((k.co[1] for k in fc.keyframe_points), key=abs)
        fc.keyframe_points.clear()
        for f, v in ((1, 0.0), (DOORS_OPEN[0], 0.0), (DOORS_OPEN[1], open_a), (DOORS_SHUT[0], open_a), (DOORS_SHUT[1], 0.0), (END, 0.0)):
            k = fc.keyframe_points.insert(f, v)
            k.interpolation = 'BEZIER'
        fc.update()
        report[piv.name] = round(math.degrees(open_a), 1)
    sc.frame_start, sc.frame_end = 1, END
    return report


if __name__ == "__main__":
    RESULT = main()
    print(RESULT)
