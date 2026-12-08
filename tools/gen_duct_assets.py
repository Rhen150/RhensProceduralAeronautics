"""
The procedural air intake and duct's game files. Run after blender/export_jet_engine.py:

    python tools/gen_duct_assets.py

  src/ProcAeroParts.Ksa/Meshes/ProcAeroParts_duct.glb     slot meshes the mod rewrites, and a stock mesh
  src/ProcAeroParts.Ksa/jet_intakes.json                  the four intakes' meshes, for the mod to copy into a slot
  src/ProcAeroParts.Ksa/ProcAeroPartsDuctAssets.xml       the part and its sub-part
  src/ProcAeroParts.Ksa/ProcAeroPartsDuctGameData.xml     name, tag, stand-in mass and collider

KSA keeps every part mesh in one vertex buffer sized at load, so a duct's own mesh is written into a
spare "slot" mesh (as the wing's is: tools/gen_wing_assets.py). No Blender needed. A slot carries
position, normal and texture coordinate, as every part mesh here does: KSA's vessel shader takes no
tangents from a mesh (there is no "tangent" anywhere in its Shaders/Mesh folder), and Blender's
exporter writes none into the part files.

jet_intakes.json is read straight out of the mesh file the game itself loads
(Meshes/ProcAeroParts_Jet_intakes.glb), not exported a second time from Blender, so the copy the mod
makes in a duct's slot has the very same points, normals, tangents and texture coordinates as the
intake parts. It also holds two spots on the intakes' texture sheet for the duct to wear, since the
duct has no chart of its own there: "paint_uv", in the middle of the largest face of the pitot
intake's painted outside, and "dark_uv", the same on its dark inside. Each is [u, v, radius]: the
duct is spread over a small patch of that radius, not put on the one point. KSA's vessel shader
builds its normal-map frame from how the texture coordinates change across the screen; with every
point of a mesh on one coordinate there is no change, and the duct came out speckled black
(the first look at it in the game, 2026-11-24).
"""
import json
import math
import os
import struct

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(REPO, "src", "ProcAeroParts.Ksa")
SLOTS, COLS, ROWS = 12, 64, 128               # DuctParts.Slots; a slot holds COLS x ROWS vertices
CAPACITY = COLS * ROWS
KINDS = ("pitot", "cone", "ramp", "chin")
DUCT_VERTICES = 2 * (27 + 15) * 28            # two ducts, outside and inside rings, 28 points each (DuctBuilder)


# ---------------------------------------------------------------- reading the intakes' mesh file
def read_glb(path):
    data = open(path, "rb").read()
    jlen = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20 + jlen])
    blob = data[20 + jlen + 8:]
    sizes = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}
    kinds = {5126: "f", 5125: "I", 5123: "H", 5121: "B"}

    def accessor(i):
        a = doc["accessors"][i]
        v = doc["bufferViews"][a["bufferView"]]
        n, fmt = sizes[a["type"]], kinds[a["componentType"]]
        start = v.get("byteOffset", 0) + a.get("byteOffset", 0)
        stride = v.get("byteStride") or struct.calcsize(fmt) * n
        return [struct.unpack_from(f"<{n}{fmt}", blob, start + k * stride) for k in range(a["count"])]

    out = {}
    for m in doc["meshes"]:
        p = m["primitives"][0]
        at = p["attributes"]
        out[m["name"]] = {"pos": accessor(at["POSITION"]), "nrm": accessor(at["NORMAL"]),
                          "uv": accessor(at["TEXCOORD_0"]), "idx": [i[0] for i in accessor(p["indices"])]}
    return out


def spot(mesh, outside, x_lo, x_hi):
    """
    A plain spot on the texture sheet: the middle of the mesh's largest triangle facing out of (or into)
    its axis between two stations, and how far round that middle the triangle reaches (the radius of
    the circle that fits in it, halved to stay clear of its edges). Returns [u, v, radius].
    """
    best, at = 0.0, None
    for i in range(0, len(mesh["idx"]), 3):
        a, b, c = (mesh["idx"][i + k] for k in range(3))
        pa, pb, pc = mesh["pos"][a], mesh["pos"][b], mesh["pos"][c]
        mid = [(pa[k] + pb[k] + pc[k]) / 3 for k in range(3)]
        r = math.hypot(mid[1], mid[2])
        if not (x_lo < mid[0] < x_hi) or r < 1e-6:
            continue
        n = [sum(mesh["nrm"][v][k] for v in (a, b, c)) / 3 for k in range(3)]
        facing = (n[1] * mid[1] + n[2] * mid[2]) / r
        if (facing > 0.9) != outside or abs(facing) < 0.8:
            continue
        u, v = [pb[k] - pa[k] for k in range(3)], [pc[k] - pa[k] for k in range(3)]
        area = 0.5 * math.sqrt((u[1] * v[2] - u[2] * v[1]) ** 2 + (u[2] * v[0] - u[0] * v[2]) ** 2 + (u[0] * v[1] - u[1] * v[0]) ** 2)
        if area > best:
            ua, ub, uc = mesh["uv"][a], mesh["uv"][b], mesh["uv"][c]
            sides = [math.dist(ua, ub), math.dist(ub, uc), math.dist(uc, ua)]
            flat = 0.5 * abs((ub[0] - ua[0]) * (uc[1] - ua[1]) - (uc[0] - ua[0]) * (ub[1] - ua[1]))
            best, at = area, [sum(q[k] for q in (ua, ub, uc)) / 3 for k in range(2)] + [flat / (sum(sides) / 2) / 2]
    if at is None:
        raise RuntimeError("no face found for the duct's colour: has the pitot intake's shape changed?")
    return [round(at[0], 5), round(at[1], 5), round(at[2], 5)]


# ---------------------------------------------------------------- writing the slots' mesh file
def tube(cols, rows, radius, length, uv):
    """A plain tube along +X: the stock mesh, seen only until a duct's own mesh is in its slot."""
    pos, nrm, uvs, idx = [], [], [], []
    for r in range(rows):
        for c in range(cols):
            a = 2 * math.pi * c / (cols - 1)
            pos += [length * r / (rows - 1), radius * math.cos(a), radius * math.sin(a)]
            nrm += [0.0, math.cos(a), math.sin(a)]
            # over the plain patch: along the tube one way, round it the other (there and back, so the seam joins)
            uvs += [uv[0] + 0.7 * uv[2] * (2.0 * r / (rows - 1) - 1.0), uv[1] + 0.7 * uv[2] * (2.0 * abs(2.0 * c / (cols - 1) - 1.0) - 1.0)]
    for r in range(rows - 1):
        for c in range(cols - 1):
            a, b, d, e = r * cols + c, r * cols + c + 1, (r + 1) * cols + c, (r + 1) * cols + c + 1
            idx += [a, b, e, a, e, d, a, e, b, a, d, e]
    return pos, nrm, uvs, idx


def slot(uv):
    """A slot: a tube of exactly CAPACITY vertices and 12 x CAPACITY indices (repeating its triangles)."""
    pos, nrm, uvs, tris = tube(COLS, ROWS, 0.5, 3.0, uv)
    return pos, nrm, uvs, [tris[i % len(tris)] for i in range(12 * CAPACITY)]


def write_glb(path, meshes):
    blob = bytearray()
    views, accessors, gl_meshes, nodes = [], [], [], []

    def view(data, target):
        while len(blob) % 4:
            blob.append(0)
        views.append({"buffer": 0, "byteOffset": len(blob), "byteLength": len(data), "target": target})
        blob.extend(data)
        return len(views) - 1

    for name, (pos, nrm, uv, idx) in meshes:
        n = len(pos) // 3
        a0 = len(accessors)
        accessors.append({"bufferView": view(struct.pack(f"<{len(pos)}f", *pos), 34962), "componentType": 5126, "count": n, "type": "VEC3",
                          "min": [min(pos[k::3]) for k in range(3)], "max": [max(pos[k::3]) for k in range(3)]})
        accessors.append({"bufferView": view(struct.pack(f"<{len(nrm)}f", *nrm), 34962), "componentType": 5126, "count": n, "type": "VEC3"})
        accessors.append({"bufferView": view(struct.pack(f"<{len(uv)}f", *uv), 34962), "componentType": 5126, "count": n, "type": "VEC2"})
        accessors.append({"bufferView": view(struct.pack(f"<{len(idx)}I", *idx), 34963), "componentType": 5125, "count": len(idx), "type": "SCALAR"})
        gl_meshes.append({"name": name, "primitives": [{"attributes": {"POSITION": a0, "NORMAL": a0 + 1, "TEXCOORD_0": a0 + 2}, "indices": a0 + 3, "material": 0}]})
        nodes.append({"name": name, "mesh": len(gl_meshes) - 1})
    while len(blob) % 4:
        blob.append(0)
    doc = {"asset": {"version": "2.0", "generator": "ProcAeroParts tools/gen_duct_assets.py"}, "scene": 0,
           "scenes": [{"name": "Scene", "nodes": list(range(len(nodes)))}], "nodes": nodes, "meshes": gl_meshes,
           "materials": [{"name": "ProcAeroParts_duct", "pbrMetallicRoughness": {"baseColorFactor": [0.8, 0.8, 0.8, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.6}}],
           "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(blob)}]}
    js = json.dumps(doc, separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    with open(path, "wb") as out:
        out.write(struct.pack("<4sII", b"glTF", 2, 12 + 8 + len(js) + 8 + len(blob)))
        out.write(struct.pack("<I4s", len(js), b"JSON") + js)
        out.write(struct.pack("<I4s", len(blob), b"BIN\0") + bytes(blob))


def main():
    game = read_glb(os.path.join(MOD, "Meshes", "ProcAeroParts_Jet_intakes.glb"))
    intakes = {}
    for kind in KINDS:
        m = game[f"ProcAeroParts_Jet_Intake_{kind.capitalize()}_1p0m"]
        intakes[kind] = {"pos": [round(c, 5) for p in m["pos"] for c in p], "nrm": [round(c, 4) for p in m["nrm"] for c in p],
                         "uv": [round(c, 5) for p in m["uv"] for c in p], "idx": m["idx"]}
    most = max(len(m["pos"]) // 3 for m in intakes.values())
    if DUCT_VERTICES + 2 * most > CAPACITY:
        raise RuntimeError(f"a slot of {CAPACITY} vertices is too small: two ducts take {DUCT_VERTICES} and two intakes up to {2 * most}")
    pitot = game["ProcAeroParts_Jet_Intake_Pitot_1p0m"]
    paint, dark = spot(pitot, True, 0.08, 0.30), spot(pitot, False, 0.20, 0.50)
    with open(os.path.join(MOD, "jet_intakes.json"), "w", encoding="utf-8") as f:
        json.dump({"paint_uv": paint, "dark_uv": dark, "meshes": intakes}, f, separators=(",", ":"))

    meshes = [("ProcAeroParts_Duct_SkinStock", tube(17, 8, 0.5, 3.0, paint))]
    meshes += [(f"ProcAeroParts_DuctSlot_{k:02d}", slot(paint)) for k in range(SLOTS)]
    glb = os.path.join(MOD, "Meshes", "ProcAeroParts_duct.glb")
    write_glb(glb, meshes)

    head = '<?xml version="1.0" encoding="utf-8"?>\n<!-- Generated by tools/gen_duct_assets.py; do not edit by hand. -->\n<Assets>\n'
    assets = head + """  <MeshAtlas Id="ProcAeroParts_duct_Atlas" Path="Meshes/ProcAeroParts_duct.glb" />
  <!-- The duct wears the intakes' sheet (ProcAeroPartsJetAssets.xml, listed before this file in mod.toml). -->
  <SubPart Id="ProcAeroParts_Duct_Skin">
    <Components>
      <PartModel Key="ProcAeroParts_Duct_Skin_Model">
        <Mesh Ref="ProcAeroParts_Duct_SkinStock" />
        <Material Ref="ProcAeroParts_Jet_intakes_Material" />
      </PartModel>
      <MeshView>
        <Mesh Ref="ProcAeroParts_Duct_SkinStock" />
      </MeshView>
    </Components>
  </SubPart>
  <!-- The duct runs forward (+X) from the engine's front face at the origin. Its shape travels in the
       part's Scale (DuctCodec); the mod builds the mesh. Its connector looks back along -X, onto the
       engine's front stack connector. -->
  <Part Id="ProcAeroParts_Duct" CrashTolerance="2.5e7">
    <SubParts>
      <SubPart Key="ProcAeroParts_Duct_Skin_1" Ref="ProcAeroParts_Duct_Skin" />
    </SubParts>
    <Connectors>
      <Connector Key="_engine">
        <Transform><Rotation Y="3.14159" /></Transform>
      </Connector>
    </Connectors>
  </Part>
</Assets>
"""
    data = head + """  <!-- Mass and collider are stand-ins for a 1 m duct 3 m long. -->
  <Part Id="ProcAeroParts_Duct" Modify="Patch" DisplayName="Air intake and duct (procedural)">
    <!-- Not in the parts list (Rhen, 2026-11-25: "right now the air intakes can go anywhere and the ducting doesn't have to
         go to the engine"): a duct is put on a jet engine's front node from that engine's section of the mod's window. -->
    <EditorTags Modify="Extend"><EditorTag Ref="Hidden" /></EditorTags>
    <InertMasses Modify="Extend">
      <SolidCuboidMass>
        <Mass Kg="220" />
        <LocationAsmb X="1.5" />
        <LengthX M="3" /><LengthY M="1" /><LengthZ M="1" />
      </SolidCuboidMass>
    </InertMasses>
    <Components Modify="Extend">
      <Collider Key="DuctCollider">
        <Colliders>
          <Box Key="DuctBox">
            <LocationAsmb X="1.5" Y="0" Z="0" />
            <LengthX M="3" /><LengthY M="1" /><LengthZ M="1" />
          </Box>
        </Colliders>
      </Collider>
    </Components>
    <Connectors Modify="Extend"><Connector Key="_engine" Modify="Patch"><Flags>ToSurface</Flags></Connector></Connectors>
  </Part>
</Assets>
"""
    open(os.path.join(MOD, "ProcAeroPartsDuctAssets.xml"), "w", encoding="utf-8", newline="\n").write(assets)
    open(os.path.join(MOD, "ProcAeroPartsDuctGameData.xml"), "w", encoding="utf-8", newline="\n").write(data)
    print(json.dumps({"slots": SLOTS, "vertices a slot": CAPACITY, "glb MB": round(os.path.getsize(glb) / 1e6, 1),
                      "intake vertices": {k: len(v["pos"]) // 3 for k, v in intakes.items()}, "paint_uv": paint, "dark_uv": dark}, indent=1))


if __name__ == "__main__":
    main()
    print("NOW RUN tools/part_schemes.py: this file was written afresh, without its paint schemes (a craft saved in a scheme will not load until it is run)")
