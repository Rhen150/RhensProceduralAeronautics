"""
Writes one in-game test craft a cockpit, for tools/scenario_ksa.sh's "look" mode (pictures):

    python tools/make_cockpit_testcraft.py   ->  tools/testcraft/CockpitTest_<X>/{meta.toml, vehicle.xml}

Each is the gear test craft GearPodTest1 (tools/make_testcraft.py: a stock probe core on three gear
pods) with one cockpit added, joined to the core by the cockpit's only connector and turned the way
that script turns its pods: the part's +Z (up) onto the vehicle's +X, the part's +X (forward) onto
the vehicle's -Z. The cockpit lies level above the pods' mounting plane, its joining face a metre
behind the core, so its weight is between the nose gear and the mains.

The gear is there because the scenario code will not go on without it: a craft with no gear pod is
failed at once ("no gear parts on the craft"), before any picture. A sub-part is listed for every
piece, as a saved craft needs. Reads blender/out/cockpits/cockpits.json, so it follows whatever was
last exported.
"""
import json
import os

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
STAGE = os.path.join(HERE, "blender", "out", "cockpits")
BASE = os.path.join(HERE, "tools", "testcraft", "GearPodTest1", "vehicle.xml")
BEHIND = 1.0                    # the cockpit's joining face, this far behind the core's middle
NL = chr(10)

base = open(BASE, encoding="utf-8").read()
data = json.load(open(os.path.join(STAGE, "cockpits.json"), encoding="utf-8"))

for X, c in sorted(data.items()):
    name = f"CockpitTest_{X}"
    nid = 900
    up = 0.5 * c["diameter"] + 0.05          # clear of the pods' mounting plane
    lines = [f'    <!-- {c["name"]}: {c["title"]} -->',
             f'    <PartRef InstanceOf="{c["id"]}" LocalInstanceId="{nid}" Stage="0">',
             f'      <Transform><Position X="{up:.4f}" Y="0" Z="{BEHIND:.4f}" /><Rotation X="0" Y="1.5708" Z="0" /><Scale X="1" Y="1" Z="1" /></Transform>',
             '      <PartConnectorRef Index="0" ConnectedLocalInstanceId="1" />']
    for p in c["pieces"]:
        nid += 1
        lines.append(f'      <SubPartRef InstanceOf="{p["mesh"]}" LocalInstanceId="{nid}" Stage="0" />')
    lines.append('    </PartRef>')
    body = base.replace('Id="GearPodTest1"', f'Id="{name}"').replace("  </RootPartRef>", NL.join(lines) + NL + "  </RootPartRef>")
    assert body.count(f'InstanceOf="{c["id"]}"') == 1
    out = os.path.join(HERE, "tools", "testcraft", name)
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "vehicle.xml"), "w", encoding="utf-8", newline=NL) as f:
        f.write(body)
    with open(os.path.join(out, "meta.toml"), "w", encoding="utf-8", newline=NL) as f:
        f.write(f'name = "{name}"' + NL + "created = 2026-11-26T00:00:00" + NL + "updated = 2026-11-26T00:00:00" + NL
                + 'version = "v2026.11.16.5901"' + NL + 'systems = [ "Sol", ]' + NL)
    print(f"{name}: GearPodTest1 and {c['name']}, {len(c['pieces'])} pieces")
