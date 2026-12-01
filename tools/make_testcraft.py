"""Writes the in-game test craft for tools/scenario_ksa.sh (docs/parts/19_ksa_mod.md).

GearPodTest1: a stock large probe core (control) with three gear pods hung under it: the nose gear
ahead and two trailing-link mains behind, either side. GearPodTest2: the same with the wide-body nose
gear (rack-and-pinion steering, +-70 deg) ahead, for the steering check; each pod set so all the tyres
stand at the same height (the gears differ in height), the tallest pod's face level with the core. Vehicle axes as the owner's Airships craft:
+X up, forward -Z; each pod turned 90 degrees about Y (part +Z up onto vehicle +X, part +X forward onto
vehicle -Z) and set so its mounting face (its connector) is level with the core's middle.

    python tools/make_testcraft.py   ->  tools/testcraft/GearPodTest{1,2}/{meta.toml, vehicle.xml}
"""
import json
import os
import re

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(HERE, "src", "ProcAeroParts.Ksa")
CORE = r"C:\Program Files\Kitten Space Agency\Content\Core\CoreCommandCAssets.xml"
ROOT = "CoreCommandC_Prefab_ProbeCoreLargeA"
parts = json.load(open(os.path.join(MOD, "parts.json"), encoding="utf-8"))
assets = open(os.path.join(MOD, "ProcAeroPartsAssets.xml"), encoding="utf-8").read()

core = open(CORE, encoding="utf-8").read()
block = re.search(rf'<Part Id="{ROOT}"(.*?)</Part>', core, re.S).group(1)
core_subs = re.findall(r'<SubPart Key="[^"]+" Ref="([^"]+)"', block)


def connector_top(gear):
    m = re.search(rf'<Part Id="ProcAeroParts_Gear_{gear}"[^>]*>.*?<Connector Key="_mount">\s*<Transform><Position X="([-0-9.]+)" Y="[-0-9.]+" Z="([-0-9.]+)"', assets, re.S)
    return float(m.group(1)), float(m.group(2))


cat = json.load(open(os.path.join(HERE, "blender", "out", "catalog.json"), encoding="utf-8"))


def tyre_bottom(gear):
    """The tyres' bottom in the gear's frame with the gear down (axle height less the tyre's radius)."""
    p = next(q for q in cat["parts"] if q["id"] == f"asm_{gear}")
    pc = next(q for q in p["pieces"] if q["name"].endswith("Tyre"))
    xs, zs = pc["positions"][0::3], pc["positions"][2::3]
    return p["poses"]["down"][pc["name"]]["p"][2] - max(max(xs) - min(xs), max(zs) - min(zs)) / 2


def craft(name, layout, wings=()):
    lines = ['<?xml version="1.0" encoding="utf-8"?>', f'<VehicleSaveData Id="{name}" ActiveSequence="0">',
             f'  <RootPartRef InstanceOf="{ROOT}" LocalInstanceId="1" Stage="0">',
             '    <Transform><Position X="0" Y="0" Z="0" /><Rotation X="0" Y="0" Z="0" /><Scale X="1" Y="1" Z="1" /></Transform>']
    nid = 2
    for ref in core_subs:
        lines.append(f'    <SubPartRef InstanceOf="{ref}" LocalInstanceId="{nid}" Stage="0" />')
        nid += 1
    # Level: every tyre's bottom at the same vehicle height; the tallest gear's face at the core's middle.
    height = max(connector_top(g)[1] - tyre_bottom(g) for g, _, _ in layout)
    for gear, y, z in layout:
        cx, top = connector_top(gear)
        x = -height - tyre_bottom(gear)
        lines.append(f'    <!-- {gear} gear pod -->')
        lines.append(f'    <PartRef InstanceOf="ProcAeroParts_Gear_{gear}" LocalInstanceId="{nid}" Stage="0">')
        # Part +Z (up) onto vehicle +X, part +X (forward) onto vehicle -Z.
        lines.append(f'      <Transform><Position X="{x:.4f}" Y="{y:.4f}" Z="{z + cx:.4f}" /><Rotation X="0" Y="1.5708" Z="0" /><Scale X="1" Y="1" Z="1" /></Transform>')
        lines.append('      <PartConnectorRef Index="0" ConnectedLocalInstanceId="1" />')
        nid += 1
        for e in parts[gear]:
            lines.append(f'      <SubPartRef InstanceOf="{e["id"]}" LocalInstanceId="{nid}" Stage="0" />')
            nid += 1
        lines.append('    </PartRef>')
    # Procedural wings (tools/gen_wing_assets.py): part +Y is the span, turned like the pods so the
    # leading edge (part +X) faces forward and part +Z is up. Scale 1: never shaped, the mod's default.
    for y, z in wings:
        lines.append('    <!-- procedural wing -->')
        lines.append(f'    <PartRef InstanceOf="ProcAeroParts_Wing" LocalInstanceId="{nid}" Stage="0">')
        lines.append(f'      <Transform><Position X="0" Y="{y:.4f}" Z="{z:.4f}" /><Rotation X="0" Y="1.5708" Z="0" /><Scale X="1" Y="1" Z="1" /></Transform>')
        lines.append('      <PartConnectorRef Index="0" ConnectedLocalInstanceId="1" />')
        lines.append(f'      <SubPartRef InstanceOf="ProcAeroParts_Wing_Panel" LocalInstanceId="{nid + 1}" Stage="0" />')
        lines.append(f'      <SubPartRef InstanceOf="ProcAeroParts_Wing_Surface" LocalInstanceId="{nid + 2}" Stage="0" />')
        lines.append('    </PartRef>')
        nid += 3
    lines += ['  </RootPartRef>', '</VehicleSaveData>']
    out = os.path.join(HERE, "tools", "testcraft", name)
    os.makedirs(out, exist_ok=True)
    open(os.path.join(out, "vehicle.xml"), "w", encoding="utf-8").write("\n".join(lines) + "\n")
    open(os.path.join(out, "meta.toml"), "w", encoding="utf-8").write(
        f'name = "{name}"\ncreated = 2026-11-20T00:00:00\nupdated = 2026-11-20T00:00:00\n'
        'version = "v2026.11.16.5901"\nsystems = [ "Sol", ]\n')
    print(f"{name}: probe core and {len(layout)} gear pods, {nid - 1} instances")


craft("GearPodTest1", [("nose", 0.0, -3.0), ("trail", -1.6, 1.5), ("trail", 1.6, 1.5)])
craft("WingTest1", [("nose", 0.0, -3.0), ("trail", -1.6, 1.5), ("trail", 1.6, 1.5)], wings=[(0.6, 0.0)])
craft("GearPodTest2", [("nose_l", 0.0, -5.0), ("trail", -1.6, 1.5), ("trail", 1.6, 1.5)])
