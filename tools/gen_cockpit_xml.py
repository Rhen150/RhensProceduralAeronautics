"""
Writes the KSA part files for the cockpits from blender/out/cockpits/cockpits.json (export_cockpits.py):

    python tools/gen_cockpit_xml.py [--install]

    blender/out/cockpits/ProcAeroPartsCockpitAssets.xml     atlases, textures, materials, sub-parts, parts, colliders
    blender/out/cockpits/ProcAeroPartsCockpitGameData.xml   names, tags, mass, seats, lights, life support, control

--install copies both into src/ProcAeroParts.Ksa/ and adds them to mod.toml's asset list (a file left
out of that list is never loaded, and nothing reports it). Without it nothing in the mod changes.

How a cockpit is put to the game, and why (KSA 2026.11, read from its code and its own capsule):

- One part, no separate interior part. The stock capsule's cabin is a second, hidden part whose
  models are marked Internal: KSA draws those only from inside the craft. These cockpits are mostly
  glass, so the cabin has to show from outside: its pieces are ordinary models of the one part.
- Seats are IVASeat components on the part itself. The game finds seats over the whole craft
  (tree.Modules.Get<IVASeat>()), not through the interior part. A seat's Position is the game's seat
  point: the kitten's model stands 0.63 m below it along the seat's up, its eyes 0.125 m above it.
- Glass is its own sub-part with a PartModelGlass, as the stock cabin's windows are.
- The canopy or hatch is its own sub-part, placed at its hinge: its mesh is written about the hinge's
  first point, so code can turn the sub-part about its own origin. cockpits.json has the hinge line
  and the opening angle. Nothing turns it yet.
- One connector, on the joining face (x = 0), facing aft, its scale the body's diameter.
- The collider is a convex hull of about a hundred points (the stock capsules' have 74 to 130). KSA
  builds its aerodynamic mesh from colliders, so the hull follows the nose.
"""
import json
import os as _os, sys as _sys
_sys.path.insert(0, _os.path.dirname(_os.path.abspath(__file__)))
from editor_tags import refs as editor_tag_refs  # the mod's own editor category
import os
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.normpath(os.path.join(HERE, "..", "blender")))
import cockpit_set as CS                                # noqa: E402

STAGE = os.path.normpath(os.path.join(HERE, "..", "blender", *CS.STAGE))
MOD = os.path.normpath(os.path.join(HERE, "..", "src", "ProcAeroParts.Ksa"))
FILES = CS.XML

NAMES = {
    "A": ("CK-1 Kestrel", "Single-seat nose with a bubble canopy. One pilot. Joins a 1 m body."),
    "B": ("CK-2 Harrier", "Tandem two-seat nose with chines and one long canopy. A pilot in front, an operator behind. Joins a 1 m body."),
    "C": ("CK-4 Albatross", "Flat-bellied nose with flush windows, for flight at high speed. Two pilots and two operators. Joins a 2 m body."),
    "D": ("CU-3 Heron", "Short glazed utility nose with chin windows and a crew door. Two pilots and an operator at a side console. Joins a 2 m body."),
    "E": ("CU-6 Pelican", "Transport flight deck. Two pilots and four operators at consoles along the walls. Joins a 3 m body."),
    "G": ("CV-1 Kite", "Single-seat jump jet nose. A low canopy rail and a ground window on each side, for setting down vertically. One pilot. Joins a 1 m body."),
}


def v(p, names=("X", "Y", "Z"), fmt="{:.4f}"):
    return " ".join(f'{n}="{fmt.format(c)}"' for n, c in zip(names, p))


def assets(c):
    X, pid = c["letter"], c["id"]
    out = [f'  <MeshAtlas Id="{c["atlas"]}_Atlas" Path="Meshes/{c["atlas"]}.glb" />',
           f'  <MeshAtlas Id="{c["collision"]["atlas"]}" Path="Meshes/{c["collision"]["atlas"]}.glb" HostOnly="true" />']
    for sheet, s in c["sheets"].items():
        base = f"{CS.IDP}_{sheet}"
        for what in s["maps"]:
            out.append(f'  <Texture Id="{base}_{what}" Path="Textures/{base}_{what}.png" Category="Vessel" />')
        out.append(f'  <PbrMaterial Id="{base}_Material">')
        out.append(f'    <Diffuse Ref="{base}_albedo" />')
        out.append(f'    <Normal Ref="{base}_normal" />')
        out.append(f'    <AoRoughMetal Ref="{base}_orm" />')
        if "emissive" in s["maps"]:
            out.append(f'    <Emissive Ref="{base}_emissive" />')
        out.append('  </PbrMaterial>')
    for i, p in enumerate(c["pieces"]):
        mat = p.get("material") or f'{CS.IDP}_{p["sheet"]}_Material'
        out.append(f'  <SubPart Id="{p["mesh"]}">')
        out.append('    <Components>')
        if p["glass"]:
            out.append(f'      <PartModelGlass Key="{p["mesh"]}_Model">')
            out.append(f'        <Mesh Ref="{p["mesh"]}" />')
            out.append(f'        <Material Ref="{mat}" />')
            out.append('        <RayTracing>true</RayTracing>')
            out.append('      </PartModelGlass>')
        else:
            out.append(f'      <PartModel Key="{p["mesh"]}_Model">')
            out.append(f'        <Mesh Ref="{p["mesh"]}" />')
            out.append(f'        <Material Ref="{mat}" />')
            out.append('      </PartModel>')
            if p["piece"] == "Shell":
                out.append('      <MeshView>')
                out.append(f'        <Mesh Ref="{p["mesh"]}" />')
                out.append('      </MeshView>')
        out.append('    </Components>')
        out.append('  </SubPart>')
    out.append(f'  <Part Id="{pid}" CrashTolerance="6e7">')
    out.append('    <SubParts>')
    for p in c["pieces"]:
        out.append(f'      <SubPart Key="{p["piece"]}_1" Ref="{p["mesh"]}">')
        out.append(f'        <Transform><Position {v(p["pos"], fmt="{:.5f}")} /></Transform>')
        out.append('      </SubPart>')
    out.append('    </SubParts>')
    out.append('    <Connectors>')
    for j in c.get("connectors") or [dict(c["connector"], key="_stack_back", rot=[0.0, 0.0, 3.14159])]:
        d = j["diameter"]
        out.append(f'      <Connector Key="{j["key"]}">')
        out.append('        <Transform>')
        out.append(f'          <Position {v(j["pos"])} />')
        turn = " ".join(f'{n}="{a:.4f}"' for n, a in zip("XYZ", j["rot"]) if abs(a) > 1e-6)
        if turn:
            out.append(f'          <Rotation {turn} />')
        if abs(d - 1.0) > 1e-6:
            out.append(f'          <Scale X="{d:g}" Y="{d:g}" Z="{d:g}" />')
        out.append('        </Transform>')
        out.append('      </Connector>')
    out.append('    </Connectors>')
    out.append('    <Components>')
    out.append('      <Collider Key="Collider1">')
    out.append('        <Colliders>')
    out.append('          <ConvexHull Key="ConvexHullCollider1">')
    out.append('            <LocationAsmb X="0" Y="0" Z="0" />')
    out.append('            <Collider2Asmb X="0" Y="0" Z="0" />')
    out.append(f'            <Mesh Ref="{c["collision"]["mesh"]}" />')
    out.append('          </ConvexHull>')
    out.append('        </Colliders>')
    out.append('      </Collider>')
    out.append('    </Components>')
    out.append('  </Part>')
    return out


# THE PICTURE IN THE PARTS LIST (Rhen, 2026-11-28, with the editor open: "can you make icons for all the pieces").
# The game takes each part's picture itself: it turns the part by the part's ThumbnailRotation, looks down on it by
# 25 degrees and stands off far enough to fit it. In the picture's own axes +X is up, +Y is toward the camera and +Z is
# to the right (read off the two pictures this mod already sets: a jet engine's, X -90 Z -90 degrees, shows its nozzle
# with its top up; the wing's, X -90, shows its upper side with its leading edge up and its tip to the left). With no
# ThumbnailRotation these parts stood on their tails seen from the side. Each is now shown as an aircraft part is
# looked at: top up, nose to the left and THUMB_YAW degrees toward the camera, its left side (where the doors are)
# to the camera. The lower halves, which have nothing to show on top, are rolled so their belly faces the camera.
THUMB_YAW, THUMB_BELLY = 45.0, 110.0
BELLY_UP = "QRST"


def thumbnail(c):
    """The part's <ThumbnailRotation>: angles about X, then Y, then Z, as the game reads a rotation."""
    import math
    a, r = math.radians(THUMB_YAW), math.radians(THUMB_BELLY if c["letter"] in BELLY_UP else 0.0)
    nose = (0.0, math.sin(a), -math.cos(a))                 # where the part's +X goes: left, and toward the camera
    up, away = (1.0, 0.0, 0.0), (0.0, -math.cos(a), -math.sin(a))      # away = nose x up
    top = tuple(up[k] * math.cos(r) + away[k] * math.sin(r) for k in range(3))      # the part's +Z, rolled about its nose
    left = (top[1] * nose[2] - top[2] * nose[1], top[2] * nose[0] - top[0] * nose[2], top[0] * nose[1] - top[1] * nose[0])     # +Y = +Z x +X
    m = [[nose[k], left[k], top[k]] for k in range(3)]      # rows: the picture's X, Y, Z; columns: the part's
    y = math.asin(max(-1.0, min(1.0, -m[2][0])))
    x, z = math.atan2(m[2][1], m[2][2]), math.atan2(m[1][0], m[0][0])
    return f'    <ThumbnailRotation X="{x:.4f}" Y="{y:.4f}" Z="{z:.4f}" />'


def gamedata(c):
    X, pid, crew = c["letter"], c["id"], c["crew"]
    name, blurb = (c["display"], c["blurb"]) if c.get("display") else NAMES[X]
    com, ipk = c["centre_of_mass"], c["inertia_per_kg"]
    r = 0.5 * c["diameter"]
    if not c.get("cabin"):                                  # a part with no cabin: a frame, a fuel half, a gear half
        out = [f'  <Part Id="{pid}" Modify="Patch" DisplayName="{name}">',
               f'    <!-- {blurb} -->',
               thumbnail(c),
               '    <EditorTags Modify="Extend">',
               f'      {editor_tag_refs(c.get("editor_tag", "Structural"))}',
               '    </EditorTags>',
               '    <Diameters Modify="Extend">',
               f'      <Diameter M="{c["diameter"]:g}" />',
               '    </Diameters>']
        fluid = [j for j in c.get("connectors", []) if j.get("fluid")]
        if fluid:
            out.append('    <Connectors Modify="Extend">')
            for j in fluid:
                out += [f'      <Connector Key="{j["key"]}" Modify="Patch">', '        <Capabilities>BulkFluid</Capabilities>', '      </Connector>']
            out.append('    </Connectors>')
        out += ['    <InertMasses Modify="Extend">',
                '      <CustomMass>',
                f'        <LocationAsmb {v(com)} />',
                f'        <Mass Kg="{c["mass_kg"]:.0f}" />',
                f'        <MassSpecificInertia Ixx="{ipk[0]:.4f}" Iyy="{ipk[1]:.4f}" Izz="{ipk[2]:.4f}" />',
                '      </CustomMass>',
                '    </InertMasses>']
        if c.get("tank"):                                   # a tank as the stock ones are written (CoreFairingAGameData.xml): a cylinder of the same volume
            t = c["tank"]
            out += ['    <Components Modify="Extend">', '      <Tank>', '        <CylindricalTank>',
                    f'          <LocationAsmb {v(t["at"])} />',
                    '          <Material Ref="Aluminum.2014" Phase="Solid" />',
                    f'          <Length M="{t["length"]:g}" />', f'          <OuterRadius M="{t["radius"]:g}" />', '          <WallThickness Mm="4" />',
                    '        </CylindricalTank>', '      </Tank>', '    </Components>']
        else:
            out.append('    <Components Modify="Extend" />')
        out.append('  </Part>')
        return out
    x0, x1, floor = c["cabin"]["x0"], c["cabin"]["x1"], c["cabin"]["floor"]
    volume = round(0.55 * 3.1416 * (r - 0.05) ** 2 * (x1 - x0), 2)        # the cabin above its floor, roughly
    cabin_x = round(0.5 * (x0 + x1), 3)
    days = 1.0 if c["diameter"] < 1.5 else 3.0                             # kitten-days carried per seat
    o2_r = round((0.9 * crew * days * 0.75 / (4.189 * 290.0)) ** (1.0 / 3.0), 4)      # 0.9 kg a kitten-day at 203 bar, about 290 kg/m3
    water_r = round((3.2 * crew * days / (4.189 * 1000.0)) ** (1.0 / 3.0), 4)
    out = [f'  <Part Id="{pid}" Modify="Patch" DisplayName="{name}">',
           f'    <!-- {blurb} -->',
           thumbnail(c),
           '    <EditorTags Modify="Extend">',
           f'      {editor_tag_refs(c.get("editor_tag", "Capsules"))}',
           '    </EditorTags>',
           '    <Diameters Modify="Extend">',
           f'      <Diameter M="{c["diameter"]:g}" />',
           '    </Diameters>',
           '    <InertMasses Modify="Extend">',
           '      <CustomMass>',
           f'        <LocationAsmb {v(com)} />',
           f'        <Mass Kg="{c["mass_kg"]:.0f}" />',
           f'        <MassSpecificInertia Ixx="{ipk[0]:.4f}" Iyy="{ipk[1]:.4f}" Izz="{ipk[2]:.4f}" />',
           '      </CustomMass>',
           '    </InertMasses>',
           '    <Components Modify="Extend">']
    for i, s in enumerate(c["seats"]):
        out.append(f'      <!-- seat {i + 1}: {s["role"]} -->')
        out.append(f'      <IVASeat Key="{pid}_{s["key"]}">')
        out.append(f'        <Position {v(s["pos"])} />')
        out.append(f'        <ForwardAxis {v(s["forward"], fmt="{:.5f}")} />')
        out.append(f'        <UpAxis {v(s["up"], fmt="{:.5f}")} />')
        out.append('      </IVASeat>')
    for i, l in enumerate(c["lights"]):
        out.append(f'      <Light Key="Cabin{i + 1}">')
        out.append('        <Type>Point</Type>')
        out.append('        <Transform>')
        out.append(f'          <Position {v(l["pos"])} />')
        out.append('        </Transform>')
        out.append(f'        <Range Value="{l["range"]:g}" />')
        out.append(f'        <Intensity Value="{l["intensity"]:g}" />')
        out.append('        <Color R="1.0" G="0.9" B="0.7" />')
        out.append('        <RayTracing>true</RayTracing>')
        out.append('      </Light>')
    out += ['      <Habitat Key="Cabin">',
            f'        <HabitableVolume M3="{volume:g}" />',
            f'        <StorageVolume M3="{0.021 * crew:g}" />',
            f'        <LocationAsmb X="{cabin_x:g}" />',
            '      </Habitat>',
            '      <Tank Key="OxygenBottle">',
            '        <SphericalTank>',
            f'          <LocationAsmb X="{x0 - 0.02 if x0 > o2_r + 0.05 else cabin_x:g}" Z="{floor - 0.02:g}" />',
            '          <Material Ref="Aluminum.2014" Phase="Solid" />',
            f'          <OuterRadius M="{o2_r:g}" />',
            '          <WallThickness Mm="8.3" />',
            '          <RoleAffinity>Air</RoleAffinity>',
            '        </SphericalTank>',
            '      </Tank>',
            '      <Tank Key="WaterTank">',
            '        <SphericalTank>',
            f'          <LocationAsmb X="{cabin_x:g}" Z="{floor - 0.02:g}" />',
            '          <Material Ref="Aluminum.2014" Phase="Solid" />',
            f'          <OuterRadius M="{water_r:g}" />',
            '          <WallThickness Mm="1" />',
            '          <RoleAffinity>Water</RoleAffinity>',
            '        </SphericalTank>',
            '      </Tank>',
            '      <Battery>',
            f'        <MaximumCapacity J="{10000 * crew}" />',
            '      </Battery>',
            '      <PowerConsumer LightSwitch="true" LightIsActive="true">',
            f'        <Consumed W="{5 * crew + 5}" />',
            '      </PowerConsumer>']
    if c.get("wants", {}).get("pilot", True):               # a cabin with no pilot's seat steers nothing
        out.append('      <Control />')
    out += ['    </Components>', '  </Part>']
    return out


def main(args):
    with open(os.path.join(STAGE, CS.MERGED), encoding="utf-8") as f:
        data = json.load(f)
    head = ['<?xml version="1.0" encoding="utf-8"?>', '<!-- Generated by tools/gen_cockpit_xml.py; do not edit by hand. -->', '<Assets>']
    a, g = list(head), list(head)
    for X in sorted(data):
        a += assets(data[X])
        g += gamedata(data[X])
    a.append('</Assets>')
    g.append('</Assets>')
    for name, lines in zip(FILES, (a, g)):
        with open(os.path.join(STAGE, name), "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(lines) + "\n")
    import xml.dom.minidom
    for name in FILES:
        xml.dom.minidom.parse(os.path.join(STAGE, name))             # well-formed, at least
    report = {"cockpits": sorted(data), "written": [os.path.join(STAGE, n) for n in FILES]}
    if "--install" in args and not CS.SET:
        for name in FILES:
            shutil.copy2(os.path.join(STAGE, name), os.path.join(MOD, name))
        toml = os.path.join(MOD, "mod.toml")
        text = open(toml, encoding="utf-8").read()
        add = [n for n in FILES if f'"{n}"' not in text]
        if add:
            at = text.index("]", text.index("assets = ["))
            text = text[:at] + "".join(f'    "{n}",\n' for n in add) + text[at:]
            with open(toml, "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
        report["installed"] = True
        report["added to mod.toml"] = add
    return report


if __name__ == "__main__":
    print(json.dumps(main(sys.argv[1:]), indent=1))
