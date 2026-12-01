"""
The numbers of blender/bake_coverage.py for every part that has been checked, as one table.

    python tools/coverage_report.py            the table
    python tools/coverage_report.py A H        these parts, with the places of their largest faults

rays      how many texel rays the part's bake casts (at twice the sheets' size)
missed    rays that met nothing: in the textures these are copies of a neighbour
holes     those of them that are real holes: in a patch, with no source beside them (the rest lie a hair past the
          end of their source, along an edge or at a box's square corner, and are rightly painted from a neighbour)
behind    rays that met a face from behind
far       rays that met something well under or over the game mesh
no ray    square centimetres of the detailed model that no ray of the game mesh can meet (outside the cage, between
          cage faces, too deep, or with no game mesh near)
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
BL = os.path.normpath(os.path.join(HERE, "..", "blender"))
COCKPITS, MODULES = "ABCDEG", "KLMNOPSTQRHFIJ"


def load(X):
    f = os.path.join(BL, "bake_cockpits" if X in COCKPITS else "bake_modules", "coverage", f"{X}_coverage.json")
    return json.load(open(f, encoding="utf-8")) if os.path.exists(f) else None


def holes(s):
    return s.get("holes", s.get("in patches", -1))


def main():
    detail = [a for a in sys.argv[1:] if len(a) == 1]
    print(f"{'part':<5}{'sheet':<12}{'rays':>10}{'missed':>9}{'holes':>9}{'behind':>10}{'far':>8}   no ray, cm2 (by bake source)")
    total = [0, 0, 0]
    for X in detail or COCKPITS + MODULES:
        r = load(X)
        if r is None:
            continue
        srcs = ", ".join(f"{n} {s['not met cm2']:.0f}" for n, s in r["sources"].items() if s["not met cm2"] >= 0.5)
        first = True
        for sheet, s in r["sheets"].items():
            total = [total[0] + s["rays"], total[1] + s["missed"], total[2] + max(holes(s), 0)]
            print(f"{X if first else '':<5}{sheet:<12}{s['rays']:>10}{s['missed']:>9}{holes(s):>9}{s['behind']:>10}{s['far']:>8}   {srcs if first else ''}")
            first = False
            if detail:
                for g, v in s["groups"].items():
                    print(f"       group {g}: missed {v['missed']} ({holes(v)} holes), behind {v['behind']}, far {v['far']}")
                for key in ("where missed (x, y, z in the part, rays)", "where past the end", "where behind", "where far"):
                    if s.get(key):
                        print(f"       {key}: " + "  ".join(f"({c[0]}, {c[1]}, {c[2]}) {c[3]:.0f}" for c in s[key][:8]))
        if detail:
            for n, s in r["sources"].items():
                if s["not met cm2"] >= 0.5:
                    print(f"       source {n}: {s['cm2']}")
                    print("         where: " + "  ".join(f"({c[0]}, {c[1]}, {c[2]}) {c[3]:.1f}" for c in s["where not met (x, y, z in the part, cm2)"][:8]))
    print(f"all: {total[0]} rays, {total[1]} missed, {total[2]} of them holes")


if __name__ == "__main__":
    main()
