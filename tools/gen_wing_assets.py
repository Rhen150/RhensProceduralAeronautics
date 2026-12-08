"""
The procedural wing's game files (docs/SPIKES.md, "Runtime meshes"):

  src/ProcAeroParts.Ksa/Meshes/ProcAeroParts_wing.glb     slot meshes the mod rewrites, and two stock meshes
  src/ProcAeroParts.Ksa/Textures/ProcAeroParts_wing_*.png a plain placeholder skin
  src/ProcAeroParts.Ksa/ProcAeroPartsWingAssets.xml       the part and its two sub-parts
  src/ProcAeroParts.Ksa/ProcAeroPartsWingGameData.xml     name, tag, stand-in mass and collider

KSA keeps every part mesh in one vertex buffer sized at load, so a wing's own mesh is written into a
spare "slot" mesh. A slot is a flat grid with a pool's vertex and index capacity (Pools in
src/ProcAeroParts/Geometry/Mesh.cs: keep the numbers here in step). No Blender needed: the glb is
written directly, with the attributes KSA uploads (position, normal, uv) and 32-bit indices.

    python tools/gen_wing_assets.py
"""
import json
import os as _os, sys as _sys
_sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
from editor_tags import refs as editor_tag_refs  # the mod's own editor category
import os
import struct
import zlib

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(REPO, "src", "ProcAeroParts.Ksa")

# (name, vertex capacity, how many). Index capacity is 12 per vertex (both windings).
POOLS = [("L", 768, 24), ("M", 256, 24)]


def grid(capacity, size):
    """A flat grid of exactly `capacity` vertices and 12 x capacity indices (repeating its triangles)."""
    cols = 32 if capacity >= 768 else 16
    rows = capacity // cols
    assert cols * rows == capacity
    pos, nrm, uv = [], [], []
    for r in range(rows):
        for c in range(cols):
            u, v = c / (cols - 1), r / (rows - 1)
            pos += [(u - 0.5) * size, v * size, 0.0]
            nrm += [0.0, 0.0, 1.0]
            uv += [0.03 + 0.06 * u, 0.03 + 0.06 * v]
    tris = []
    for r in range(rows - 1):
        for c in range(cols - 1):
            a, b, d, e = r * cols + c, r * cols + c + 1, (r + 1) * cols + c, (r + 1) * cols + c + 1
            tris += [a, b, e, a, e, d, a, e, b, a, d, e]
    idx = [tris[i % len(tris)] for i in range(12 * capacity)]
    return pos, nrm, uv, idx


def speck():
    """The moving surface's stock mesh: next to nothing, for a wing with no surface."""
    pos = [0.0, 0.0, 0.0, 0.001, 0.0, 0.0, 0.0, 0.001, 0.0]
    return pos, [0.0, 0.0, 1.0] * 3, [0.03, 0.03, 0.07, 0.03, 0.03, 0.07], [0, 1, 2]


def slab(span, root_chord, tip_chord, sweep_deg, thick, stub=0.0):
    """
    A wing's outline as a plain solid, for the parts list's picture (Rhen, 2026-11-25: "can you add an icon for
    the wing? even if it's just a trapezoid that is sufficient"). The game draws a part's picture from the meshes
    its template names, and the wing's were a flat square seen exactly edge-on: nothing. The mod's own code never
    draws these: a wing on a craft shows a slot mesh built from its shape.

    Span along +Y from the root at y = 0, chord along X with the leading edge at +X, thickness along Z, as the
    wing itself is. `stub` adds a short round-ish pivot at the root, for the all-moving wing's picture.
    """
    import math
    lean = math.tan(math.radians(sweep_deg)) * span
    le0, te0 = 0.5 * root_chord, -0.5 * root_chord
    le1 = le0 - lean
    te1 = le1 - tip_chord
    h0, h1 = 0.5 * thick * root_chord, 0.5 * thick * tip_chord
    boxes = [((le0, 0.0, h0), (te0, 0.0, h0), (te1, span, h1), (le1, span, h1), (le0, 0.0, -h0), (te0, 0.0, -h0), (te1, span, -h1), (le1, span, -h1))]
    if stub > 0.0:
        r = 0.9 * h0 + 0.06
        x = le0 - 0.3 * root_chord
        boxes.append(((x + r, -stub, r), (x - r, -stub, r), (x - r, 0.0, r), (x + r, 0.0, r), (x + r, -stub, -r), (x - r, -stub, -r), (x - r, 0.0, -r), (x + r, 0.0, -r)))
    pos, nrm, uv, idx = [], [], [], []

    def face(a, b, c, d):
        ux, uy, uz = b[0] - a[0], b[1] - a[1], b[2] - a[2]
        vx, vy, vz = d[0] - a[0], d[1] - a[1], d[2] - a[2]
        n = (uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx)
        length = math.sqrt(sum(k * k for k in n)) or 1.0
        n = tuple(k / length for k in n)
        # outward, away from the box's middle: the corner order gave the upper side a -Z normal (inward), so the
        # picture was lit from inside and drew nearly black (icon sheet, 2026-11-30)
        mid = [sum(q[i] for q in box) / 8.0 for i in range(3)]
        out = [sum(q[i] for q in (a, b, c, d)) / 4.0 - mid[i] for i in range(3)]
        if sum(n[i] * out[i] for i in range(3)) < 0.0:
            n = tuple(-k for k in n)
        at = len(pos) // 3
        # UVs spread over a small square of plain upper-surface paint (0.03 to 0.07), not all at one point: the
        # game's vessel shader takes no tangents from a mesh and works them out from the UVs, and with every corner
        # at one point that came out undefined and the wing's picture drew nearly black (icon sheet, 2026-11-30)
        for p, (u, v) in zip((a, b, c, d), ((0.03, 0.03), (0.07, 0.03), (0.07, 0.07), (0.03, 0.07))):
            pos.extend(p)
            nrm.extend(n)
            uv.extend((u, v))
        # both windings: whichever way the picture's camera and the game's culling have it, a face shows
        idx.extend((at, at + 1, at + 2, at, at + 2, at + 3, at, at + 2, at + 1, at, at + 3, at + 2))

    box = None
    for corners in boxes:
        box = corners
        t0, t1, t2, t3, b0, b1, b2, b3 = corners
        face(t0, t1, t2, t3)          # upper side
        face(b0, b3, b2, b1)          # lower side
        face(t0, t3, b3, b0)          # leading edge
        face(t1, b1, b2, t2)          # trailing edge
        face(t0, b0, b1, t1)          # root
        face(t3, t2, b2, b3)          # tip
    return pos, nrm, uv, idx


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
        xs, ys, zs = pos[0::3], pos[1::3], pos[2::3]
        a0 = len(accessors)
        accessors.append({"bufferView": view(struct.pack(f"<{len(pos)}f", *pos), 34962), "componentType": 5126, "count": n, "type": "VEC3",
                          "min": [min(xs), min(ys), min(zs)], "max": [max(xs), max(ys), max(zs)]})
        accessors.append({"bufferView": view(struct.pack(f"<{len(nrm)}f", *nrm), 34962), "componentType": 5126, "count": n, "type": "VEC3"})
        accessors.append({"bufferView": view(struct.pack(f"<{len(uv)}f", *uv), 34962), "componentType": 5126, "count": n, "type": "VEC2"})
        accessors.append({"bufferView": view(struct.pack(f"<{len(idx)}I", *idx), 34963), "componentType": 5125, "count": len(idx), "type": "SCALAR"})
        gl_meshes.append({"name": name, "primitives": [{"attributes": {"POSITION": a0, "NORMAL": a0 + 1, "TEXCOORD_0": a0 + 2}, "indices": a0 + 3, "material": 0}]})
        nodes.append({"name": name, "mesh": len(gl_meshes) - 1})
    while len(blob) % 4:
        blob.append(0)
    doc = {"asset": {"version": "2.0", "generator": "ProcAeroParts tools/gen_wing_assets.py"}, "scene": 0,
           "scenes": [{"name": "Scene", "nodes": list(range(len(nodes)))}], "nodes": nodes, "meshes": gl_meshes,
           "materials": [{"name": "ProcAeroParts_wing", "pbrMetallicRoughness": {"baseColorFactor": [0.8, 0.8, 0.8, 1.0], "metallicFactor": 0.0, "roughnessFactor": 0.6}}],
           "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(blob)}]}
    js = json.dumps(doc, separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    with open(path, "wb") as out:
        out.write(struct.pack("<4sII", b"glTF", 2, 12 + 8 + len(js) + 8 + len(blob)))
        out.write(struct.pack("<I4s", len(js), b"JSON") + js)
        out.write(struct.pack("<I4s", len(blob), b"BIN\0") + bytes(blob))


def write_png(path, rgb, size=64):
    row = b"\0" + bytes(rgb) * size
    raw = zlib.compress(row * size, 9)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    with open(path, "wb") as out:
        out.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0)) + chunk(b"IDAT", raw) + chunk(b"IEND", b""))


meshes = [("ProcAeroParts_Wing_PanelStock", slab(6.0, 2.5, 1.2, 10.0, 0.12)), ("ProcAeroParts_Wing_SurfaceStock", speck()),
          ("ProcAeroParts_WingMoving_PanelStock", slab(3.2, 2.2, 1.0, 28.0, 0.10, stub=0.45))]
for pool, capacity, count in POOLS:
    for k in range(count):
        meshes.append((f"ProcAeroParts_WingSlot_{pool}{k:02d}", grid(capacity, 1.0)))
glb = os.path.join(MOD, "Meshes", "ProcAeroParts_wing.glb")
write_glb(glb, meshes)

# The wing's skin is painted by tools/wing_skin.py (2048 px, laid out as src/ProcAeroParts/Geometry/WingSkin.cs
# unwraps a panel). This script must not write over it: a plain grey stand-in goes down only where a map is
# missing, so a fresh checkout still loads. The slot meshes above keep their UVs at one point near the sheet's
# top left corner (the mod writes the real ones); the stock meshes spread theirs over a small square there.
for kind, rgb in (("albedo", (198, 200, 204)), ("normal", (128, 128, 255)), ("orm", (255, 150, 0))):
    skin = os.path.join(MOD, "Textures", f"ProcAeroParts_wing_{kind}.png")
    if not os.path.exists(skin):
        write_png(skin, rgb)

HEAD = '<?xml version="1.0" encoding="utf-8"?>\n<!-- Generated by tools/gen_wing_assets.py; do not edit by hand. -->\n<Assets>\n'


# The paint schemes a wing comes in besides its own plain one: the six cockpit palettes (docs/parts/24_paint_schemes.md,
# Rhen's ruling of 2026-11-27), in the order of tools/paint_schemes.py. Each is a "variant" of the wing, a part of
# its own named after it, which the editor steps through with the arrows under the wing's picture, the way the cockpits'
# schemes are picked (tools/paint_variants.py has how the game does it). Owner, 2026-12-06: "we don't have the other
# textures set up for the wings". The plain wing stays first, so craft built before keep their look. Their sheets are
# painted by tools/wing_skin.py --schemes; the normal map is the plain wing's, and the ORM too but where a scheme has its own.
SCHEMES = ["kestrel", "harrier", "albatross", "heron", "pelican", "kite"]
SCHEMES = [n for n in SCHEMES if os.path.exists(os.path.join(MOD, "Textures", f"ProcAeroParts_wing_{n}_albedo.png"))]


def subpart(piece, wing="Wing", mesh=None, scheme=None):
    """A wing's sub-part. Its name must END in the piece's: WingParts.PieceOf reads it there."""
    mesh = mesh or f"ProcAeroParts_{wing}_{piece}Stock"
    tag = f"_{scheme}" if scheme else ""
    return f"""  <SubPart Id="ProcAeroParts_{wing}{tag}_{piece}">
    <Components>
      <PartModel Key="ProcAeroParts_{wing}{tag}_{piece}_Model">
        <Mesh Ref="{mesh}" />
        <Material Ref="ProcAeroParts_wing{tag}_Material" />
      </PartModel>
      <MeshView>
        <Mesh Ref="{mesh}" />
      </MeshView>
    </Components>
  </SubPart>
"""


def schemes_xml():
    """Each scheme's sheet, its material, and the four sub-parts drawn in it."""
    out = ""
    for n in SCHEMES:
        # a scheme with a painted leading edge has an ORM of its own (tools/wing_skin.py --schemes)
        own = os.path.exists(os.path.join(MOD, "Textures", f"ProcAeroParts_wing_{n}_orm.png"))
        orm = f"ProcAeroParts_wing_{n}_orm" if own else "ProcAeroParts_wing_orm"
        out += f"""  <Texture Id="ProcAeroParts_wing_{n}_albedo" Path="Textures/ProcAeroParts_wing_{n}_albedo.png" Category="Vessel" />
"""
        if own:
            out += f"""  <Texture Id="{orm}" Path="Textures/{orm}.png" Category="Vessel" />
"""
        out += f"""  <PbrMaterial Id="ProcAeroParts_wing_{n}_Material">
    <Diffuse Ref="ProcAeroParts_wing_{n}_albedo" />
    <Normal Ref="ProcAeroParts_wing_normal" />
    <AoRoughMetal Ref="{orm}" />
  </PbrMaterial>
"""
        out += (subpart("Panel", scheme=n) + subpart("Surface", scheme=n) + subpart("Panel", "WingMoving", scheme=n)
                + subpart("Surface", "WingMoving", "ProcAeroParts_Wing_SurfaceStock", scheme=n))
    return out


def variants(wing):
    """The head's list of itself and its schemes. The scheme parts themselves are written by scheme_parts."""
    if not SCHEMES:
        return ""
    rows = "".join(f'      <Part Ref="ProcAeroParts_{wing}{tag}" />\n' for tag in [""] + [f"_{n}" for n in SCHEMES])
    return f"    <Variants>\n{rows}    </Variants>\n"


def scheme_parts():
    """
    A scheme of a wing: a part whose Parent is the wing, so it has the wing's connector, and the name, tag, mass and
    collider the game-data file patches onto the wing, and only its two sub-parts are its own. Its name is the
    wing's with the scheme after it, which is how the mod's code knows it for a wing (WingParts.IsWingId).
    """
    out = ""
    for wing in ("Wing", "WingMoving"):
        for n in SCHEMES:
            out += f"""  <Part Id="ProcAeroParts_{wing}_{n}" Parent="ProcAeroParts_{wing}">
    <SubParts>
      <SubPart Key="ProcAeroParts_{wing}_Panel_1" Ref="ProcAeroParts_{wing}_{n}_Panel" />
      <SubPart Key="ProcAeroParts_{wing}_Surface_1" Ref="ProcAeroParts_{wing}_{n}_Surface" />
    </SubParts>
  </Part>
"""
    return out


assets = HEAD + """  <MeshAtlas Id="ProcAeroParts_wing_Atlas" Path="Meshes/ProcAeroParts_wing.glb" />
  <Texture Id="ProcAeroParts_wing_albedo" Path="Textures/ProcAeroParts_wing_albedo.png" Category="Vessel" />
  <Texture Id="ProcAeroParts_wing_normal" Path="Textures/ProcAeroParts_wing_normal.png" Category="Vessel" />
  <Texture Id="ProcAeroParts_wing_orm" Path="Textures/ProcAeroParts_wing_orm.png" Category="Vessel" />
  <PbrMaterial Id="ProcAeroParts_wing_Material">
    <Diffuse Ref="ProcAeroParts_wing_albedo" />
    <Normal Ref="ProcAeroParts_wing_normal" />
    <AoRoughMetal Ref="ProcAeroParts_wing_orm" />
  </PbrMaterial>
""" + subpart("Panel") + subpart("Surface") + subpart("Panel", "WingMoving") + subpart("Surface", "WingMoving", "ProcAeroParts_Wing_SurfaceStock") + schemes_xml() + """  <!-- The wing: span along +Y from the root at the origin, chord along X (leading edge +X), thickness Z.
       Its shape travels in the part's Scale (WingCodec); the mod builds the meshes. The connector at the
       root: Z = -90 degrees, which turns the connector's +X onto the part's -Y. The editor seats a
       surface part with minus the connector's +X along the surface normal and the part's +X along the
       parent's +X (VehicleEditor.ComputeMountQuat, run on the game's own maths library 2026-11-23):
       span out along the normal, leading edge to the nose, right way up. +90 seats it into the craft.
       Rhen saw the wing inward with both signs before the mod's own outward check
       (WingPanelUi.PointOutward) ran at all; that check stays as the backstop. -->
  <Part Id="ProcAeroParts_Wing" CrashTolerance="2.5e7">
    <SubParts>
      <SubPart Key="ProcAeroParts_Wing_Panel_1" Ref="ProcAeroParts_Wing_Panel" />
      <SubPart Key="ProcAeroParts_Wing_Surface_1" Ref="ProcAeroParts_Wing_Surface" />
    </SubParts>
""" + variants("Wing") + """    <Connectors>
      <Connector Key="_root">
        <Transform><Rotation Z="-1.5708" /></Transform>
      </Connector>
    </Connectors>
  </Part>
  <!-- The all-moving wing (Rhen, 2026-11-25: "can you make another wing type where it moves along the root? it
       should have all the same parameters but it should have a larger range of motion and no control surface
       because it is one obviously"). The same part in every way but its name: the mod's code turns the whole
       panel about its root in flight (WingFlight), and gives it no surface of its own (WingParts.Read). -->
  <Part Id="ProcAeroParts_WingMoving" CrashTolerance="2.5e7">
    <SubParts>
      <SubPart Key="ProcAeroParts_WingMoving_Panel_1" Ref="ProcAeroParts_WingMoving_Panel" />
      <SubPart Key="ProcAeroParts_WingMoving_Surface_1" Ref="ProcAeroParts_WingMoving_Surface" />
    </SubParts>
""" + variants("WingMoving") + """    <Connectors>
      <Connector Key="_root">
        <Transform><Rotation Z="-1.5708" /></Transform>
      </Connector>
    </Connectors>
  </Part>
""" + scheme_parts() + """</Assets>
"""
game = HEAD + """  <!-- Mass and collider are stand-ins: the mod sizes both from the wing's shape. -->
  <!-- ThumbnailRotation: the parts list's picture is taken with the part's +Z pointing off to the side
       (ThumbnailCreator.BaseRotation), which for a wing is exactly edge-on. A quarter turn about X, the turn the
       game's own flat panels have, brings its upper side round to the camera, leading edge up and tip to the left
       (worked out with the game's own maths library, 2026-11-25). -->
  <Part Id="ProcAeroParts_Wing" Modify="Patch" DisplayName="Procedural wing">
    <ThumbnailRotation X="-1.5708" />
    <EditorTags Modify="Extend">""" + editor_tag_refs("Structural") + """</EditorTags>
    <InertMasses Modify="Extend">
      <SolidCuboidMass>
        <Mass Kg="100" />
        <LocationAsmb Y="3" />
        <LengthX M="2" /><LengthY M="6" /><LengthZ M="0.25" />
      </SolidCuboidMass>
    </InertMasses>
    <Components Modify="Extend">
      <Collider Key="WingCollider">
        <Colliders>
          <Box Key="WingBox">
            <LocationAsmb X="0" Y="3" Z="0" />
            <LengthX M="2" /><LengthY M="6" /><LengthZ M="0.25" />
          </Box>
        </Colliders>
      </Collider>
    </Components>
    <Connectors Modify="Extend"><Connector Key="_root" Modify="Patch"><Flags>ToSurface</Flags></Connector></Connectors>
  </Part>
  <Part Id="ProcAeroParts_WingMoving" Modify="Patch" DisplayName="Procedural all-moving wing">
    <ThumbnailRotation X="-1.5708" />
    <EditorTags Modify="Extend">""" + editor_tag_refs("Structural") + """</EditorTags>
    <InertMasses Modify="Extend">
      <SolidCuboidMass>
        <Mass Kg="100" />
        <LocationAsmb Y="3" />
        <LengthX M="2" /><LengthY M="6" /><LengthZ M="0.25" />
      </SolidCuboidMass>
    </InertMasses>
    <Components Modify="Extend">
      <Collider Key="WingCollider">
        <Colliders>
          <Box Key="WingBox">
            <LocationAsmb X="0" Y="3" Z="0" />
            <LengthX M="2" /><LengthY M="6" /><LengthZ M="0.25" />
          </Box>
        </Colliders>
      </Collider>
    </Components>
    <Connectors Modify="Extend"><Connector Key="_root" Modify="Patch"><Flags>ToSurface</Flags></Connector></Connectors>
  </Part>
</Assets>
"""
open(os.path.join(MOD, "ProcAeroPartsWingAssets.xml"), "w", encoding="utf-8", newline="\n").write(assets)
open(os.path.join(MOD, "ProcAeroPartsWingGameData.xml"), "w", encoding="utf-8", newline="\n").write(game)
print(f"{len(meshes)} meshes, {os.path.getsize(glb) / 1e6:.1f} MB: {glb}")
