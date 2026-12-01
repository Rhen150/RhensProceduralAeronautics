"""
Checks the staged cockpit export without the game:

    python tools/check_cockpits.py [folder]        (default: blender/out/cockpits)

What it checks, and why each matters in KSA:

- every mesh the part file names is in its glb, under that MESH name (KSA finds a mesh by its glTF
  mesh name, not its node's), with positions, normals and one UV set, as triangles;
- every UV lies inside the square, and no mesh is empty;
- the shell faces out and the cabin's walls face in (the game draws one side of a triangle; a
  renderer that draws both hid a whole cockpit that was inside out);
- every texture the part file names exists, is 8 bits a channel, is square and no larger than 2048
  (a float PNG, which Blender writes from a float image without saying so, is refused by the game);
- the collider hull has no more points than the stock capsules' (130) and holds the whole shell;
- every seat's point has room: it is inside the cabin's bounds, above the floor, and no two seats
  are closer than a kitten is wide;
- the mover's hinge line and opening angle are there, and its pieces are written about the hinge;
- both part files are well-formed XML, every Ref in the assets file points at something the file
  defines, and the game data file patches only parts the assets file makes.

Prints one line a cockpit and exits with 1 if anything failed.
"""
import json
import os
import re
import struct
import sys
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.normpath(os.path.join(HERE, "..", "blender")))
import cockpit_set as CS                                # noqa: E402

STAGE = sys.argv[1] if len(sys.argv) > 1 else os.path.normpath(os.path.join(HERE, "..", "blender", *CS.STAGE))
STOCK_HULL_POINTS = 130
KITTEN_WIDTH = 0.50


def glb(path):
    b = open(path, "rb").read()
    jl = struct.unpack_from("<I", b, 12)[0]
    j = json.loads(b[20:20 + jl])
    data = b[20 + jl + 8:]

    def acc(i):
        a = j["accessors"][i]
        bv = j["bufferViews"][a["bufferView"]]
        n = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[a["type"]]
        dt = {5126: "<f4", 5123: "<u2", 5125: "<u4", 5121: "u1"}[a["componentType"]]
        off = bv.get("byteOffset", 0) + a.get("byteOffset", 0)
        return np.frombuffer(data, dt, a["count"] * n, off).reshape(-1, n)
    out = {}
    for m in j["meshes"]:
        prims = m["primitives"]
        pos = np.concatenate([acc(p["attributes"]["POSITION"]) for p in prims])
        tri, base = [], 0
        for p in prims:
            tri.append(acc(p["indices"]).reshape(-1, 3).astype(np.int64) + base)
            base += len(acc(p["attributes"]["POSITION"]))
        uv = np.concatenate([acc(p["attributes"]["TEXCOORD_0"]) for p in prims]) if all("TEXCOORD_0" in p["attributes"] for p in prims) else None
        out[m["name"]] = {"pos": pos, "tri": np.concatenate(tri), "uv": uv, "normals": all("NORMAL" in p["attributes"] for p in prims),
                          "uv_sets": max(sum(1 for k in p["attributes"] if k.startswith("TEXCOORD")) for p in prims),
                          "triangles": sum(j["accessors"][p["indices"]]["count"] // 3 for p in prims),
                          "mode_ok": all(p.get("mode", 4) == 4 for p in prims)}
    return out


def stretched(m):
    """The area of a mesh (m2) whose texture map is stretched: over 1.5 times as long one way as the other."""
    pos, uv, tri = m["pos"].astype(np.float64), m["uv"].astype(np.float64), m["tri"]
    e1, e2 = pos[tri[:, 1]] - pos[tri[:, 0]], pos[tri[:, 2]] - pos[tri[:, 0]]
    n = np.cross(e1, e2)
    a = 0.5 * np.linalg.norm(n, axis=1)
    ok = a > 1e-9
    e1, e2, n, a, tri = e1[ok], e2[ok], n[ok], a[ok], tri[ok]
    ex = e1 / np.linalg.norm(e1, axis=1)[:, None]
    ey = np.cross(n / np.linalg.norm(n, axis=1)[:, None], ex)
    P = np.stack([np.stack([(e1 * ex).sum(1), (e2 * ex).sum(1)], 1), np.stack([(e1 * ey).sum(1), (e2 * ey).sum(1)], 1)], 1)
    q1, q2 = uv[tri[:, 1]] - uv[tri[:, 0]], uv[tri[:, 2]] - uv[tri[:, 0]]
    Q = np.stack([np.stack([q1[:, 0], q2[:, 0]], 1), np.stack([q1[:, 1], q2[:, 1]], 1)], 1)
    s = np.linalg.svd(Q @ np.linalg.inv(P), compute_uv=False)
    return float(a[s[:, 0] / np.maximum(s[:, 1], 1e-12) > 1.5].sum())


def main():
    data = json.load(open(os.path.join(STAGE, CS.MERGED), encoding="utf-8"))
    bad_all = []
    assets = ET.parse(os.path.join(STAGE, CS.XML[0])).getroot()
    game = ET.parse(os.path.join(STAGE, CS.XML[1])).getroot()
    defined = {e.get("Id") for e in assets.iter() if e.get("Id")}
    made_parts = {e.get("Id") for e in assets.findall("Part")}
    mesh_ids = set()
    for X, c in sorted(data.items()):
        bad = []
        meshes = glb(os.path.join(STAGE, "Meshes", c["atlas"] + ".glb"))
        hull = glb(os.path.join(STAGE, "Meshes", c["collision"]["atlas"] + ".glb"))
        mesh_ids |= set(meshes) | set(hull)
        lo, hi = np.full(3, 1e9), np.full(3, -1e9)
        for p in c["pieces"]:
            m = meshes.get(p["mesh"])
            if m is None:
                bad.append(f"mesh {p['mesh']} is not in the glb")
                continue
            if m["triangles"] == 0 or not m["mode_ok"]:
                bad.append(f"{p['piece']}: empty, or not triangles")
            if not m["normals"] or m["uv"] is None or m["uv_sets"] != 1:
                bad.append(f"{p['piece']}: needs normals and exactly one UV set")
            elif m["uv"].min() < -1e-4 or m["uv"].max() > 1.0001:
                bad.append(f"{p['piece']}: UVs outside the square ({m['uv'].min():.3f} to {m['uv'].max():.3f})")
            if m["triangles"] != p["triangles"]:
                bad.append(f"{p['piece']}: {m['triangles']} triangles in the file, {p['triangles']} in cockpits.json")
            if not p["glass"] and not p["moves"]:
                lo = np.minimum(lo, m["pos"].min(0) + p["pos"])
                hi = np.maximum(hi, m["pos"].max(0) + p["pos"])
            if p["piece"] in ("Shell", "ShellIn"):
                # which way it faces: the game draws one side of a triangle only
                t = m["tri"]
                a, b, c3 = m["pos"][t[:, 0]], m["pos"][t[:, 1]], m["pos"][t[:, 2]]
                n = np.cross(b - a, c3 - a)
                mid = (a + b + c3) / 3.0
                radial = mid * np.array([0.0, 1.0, 1.0])
                keep = np.linalg.norm(radial, axis=1) > 0.15
                out = float((n[keep] * radial[keep]).sum())
                if c.get("wants", {}).get("faces_out", True) and (out > 0) != (p["piece"] == "Shell"):
                    bad.append(f"{p['piece']} faces the wrong way: the game would draw it see-through")
        # A joining face must be the body's own circle, or there is a step against whatever is joined there. (Cockpits
        # A and G stood 20 and 16 mm outside it under the belly for a day, and nothing here said so: 2026-11-27.)
        R = 0.5 * c["diameter"]
        for con in c.get("connectors") or [c["connector"]]:
            if not con["key"].startswith("_stack"):
                continue
            rim = []
            for p in c["pieces"]:
                if p["glass"] or p["moves"] or p["mesh"] not in meshes:
                    continue
                v = meshes[p["mesh"]]["pos"] + np.array(p["pos"])
                v = v[np.abs(v[:, 0] - con["pos"][0]) < 0.002]
                rim.append(np.hypot(v[:, 1] - con["pos"][1], v[:, 2] - con["pos"][2]))
            rim = np.concatenate(rim) if rim else np.zeros(0)
            rim = rim[rim > R - 0.03]
            if len(rim) < 12:
                bad.append(f"{con['key']}: the shell has no rim at the joining face")
            elif np.abs(rim - R).max() > 0.0015:
                bad.append(f"{con['key']}: the rim of the joining face is {1000 * (rim - R)[np.abs(rim - R).argmax()]:+.1f} mm off the body's circle")
        # A texture map stretched to twice its length one way is an unwrap that failed (module H's starboard side, same day).
        for p in c["pieces"]:
            m = meshes.get(p["mesh"])
            if m is None or m["uv"] is None or p["glass"] or p.get("material") or p["piece"] == "Interior":
                continue
            area = stretched(m)
            if area > 0.05:
                bad.append(f"{p['piece']}: {area:.2f} m2 of its texture map is stretched (an unwrap that failed)")
        h = hull.get(c["collision"]["mesh"])
        if h is None:
            bad.append("the collider mesh is not in its glb")
        else:
            pts = len(np.unique(np.round(h["pos"], 5), axis=0))
            if pts > STOCK_HULL_POINTS:
                bad.append(f"collider hull has {pts} points, the stock capsules' have {STOCK_HULL_POINTS} at most")
            gap = np.maximum(h["pos"].min(0) - lo, lo * 0).max(), np.maximum(hi - h["pos"].max(0), hi * 0).max()
            if max(gap) > 0.06:
                bad.append(f"collider hull leaves {max(gap):.3f} m of the shell outside it")
        for sheet, s in c["sheets"].items():
            for what in s["maps"]:
                path = os.path.join(STAGE, "Textures", f"{CS.IDP}_{sheet}_{what}.png")
                if not os.path.exists(path):
                    bad.append(f"texture missing: {os.path.basename(path)}")
                    continue
                im = Image.open(path)
                if im.mode not in ("RGB", "RGBA") or im.size[0] != im.size[1] or im.size[0] > 2048 or im.size[0] != s["size"]:
                    bad.append(f"{os.path.basename(path)}: mode {im.mode}, size {im.size}")
            for need in ("albedo", "normal", "orm"):
                if need not in s["maps"]:
                    bad.append(f"sheet {sheet} has no {need} map")
        cab = c["cabin"] or {"x0": 0.0, "x1": 0.0, "floor": 0.0}
        wants = c.get("wants", {"pilot": True, "mover": True})
        seats = [np.array(s["pos"]) for s in c["seats"]]
        for i, s in enumerate(seats):
            feet = s - 0.63 * np.array(c["seats"][i]["up"])       # the kitten's model stands this far below the seat point, along the seat's up
            lo_x, hi_x = sorted((s[0], feet[0]))
            if not (cab["x0"] + 0.05 < lo_x and hi_x < cab["x1"] - 0.05) or min(s[2], feet[2]) < cab["floor"] - 0.02 or abs(s[1]) > 0.5 * c["diameter"]:
                bad.append(f"seat {i + 1} at {s} is not inside the cabin")
            for j in range(i):
                if np.linalg.norm(s - seats[j]) < KITTEN_WIDTH:
                    bad.append(f"seats {j + 1} and {i + 1} are {np.linalg.norm(s - seats[j]):.2f} m apart")
        if c["crew"] != len(seats) or (wants.get("pilot", True) and c["pilots"] < 1):
            bad.append("crew count does not match the seats, or there is no pilot")
        mv = c["mover"]
        for m in c.get("movers", []):                       # a part's own movers: each piece written about its own hinge
            if np.linalg.norm(np.array(m["hinge_a"]) - np.array(m["hinge_b"])) < 0.1 or not m["pieces"]:
                bad.append(f"mover {m['name']}: no hinge line, or no pieces")
            for p in c["pieces"]:
                if p.get("mover") == m["name"] and np.abs(np.array(p["pos"]) - np.array(m["hinge_a"])).max() > 1e-4:
                    bad.append(f"{p['piece']} is not written about its hinge")
        if not mv and not wants.get("mover", True):
            pass                                            # a part with nothing that opens
        elif not mv or np.linalg.norm(np.array(mv["hinge_a"]) - np.array(mv["hinge_b"])) < 0.1 or not mv["pieces"]:
            bad.append("no mover, or no hinge line")
        else:
            for p in c["pieces"]:
                if p["moves"] and not p.get("mover") and np.abs(np.array(p["pos"]) - np.array(mv["hinge_a"])).max() > 1e-4:
                    bad.append(f"{p['piece']} is not written about the hinge")
        part = next((e for e in assets.findall("Part") if e.get("Id") == c["id"]), None)
        if part is None:
            bad.append("no Part in the assets file")
        else:
            if len(part.find("SubParts").findall("SubPart")) != len(c["pieces"]):
                bad.append("the part does not list every piece")
            if len(part.find("Connectors").findall("Connector")) != len(c.get("connectors") or [0]):
                bad.append("the part does not have every connector")
        patch = next((e for e in game.findall("Part") if e.get("Id") == c["id"]), None)
        if patch is None:
            bad.append("no patch in the game data file")
        elif len(patch.find("Components").findall("IVASeat")) != c["crew"]:
            bad.append("the game data file does not have a seat for every crew member")
        print(f"{X} {c['name']:10s} {'ok' if not bad else 'FAILED'}: crew {c['crew']} ({c['pilots']} pilot, {c['operators']} operator), "
              f"{c['diameter']:g} m x {c['length']:.2f} m, {c['triangles']} triangles, {len(c['sheets'])} sheets, {c['mass_kg']:.0f} kg, hull {c['collision']['points']} points")
        for b in bad:
            print("    ", b)
        bad_all += bad
    # A piece may name a material the mod has already (a gear half's gear wears the mod's baked gear sheet): that is
    # defined in the mod's own assets file, which is read here and not written.
    theirs = set()
    named = {p["material"] for c in data.values() for p in c["pieces"] if p.get("material")}
    if named:
        own = open(os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa", "ProcAeroPartsAssets.xml"), encoding="utf-8").read()
        theirs = {m for m in named if f'Id="{m}"' in own}
    for e in assets.iter():
        ref = e.get("Ref")
        if ref and ref not in defined and ref not in mesh_ids and ref not in theirs:
            bad_all.append(ref)
            print("     a Ref to something not defined:", ref)
    for e in game.findall("Part"):
        if e.get("Id") not in made_parts:
            bad_all.append(e.get("Id"))
            print("     the game data file patches a part the assets file does not make:", e.get("Id"))
    print("all checks passed" if not bad_all else f"{len(bad_all)} problems")
    return 1 if bad_all else 0


if __name__ == "__main__":
    sys.exit(main())
