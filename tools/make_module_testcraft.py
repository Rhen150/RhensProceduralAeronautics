"""
Writes the in-game test craft for the modules, for tools/scenario_ksa.sh's "look" mode (pictures):

    python tools/make_module_testcraft.py   ->  tools/testcraft/ModuleTest_<name>/{meta.toml, vehicle.xml}

Each is the gear test craft GearPodTest1 (a stock probe core on three gear pods; the scenario code fails
a craft with no gear pod before any picture) with a cockpit joined to the core as
tools/make_cockpit_testcraft.py joins it, and behind the cockpit what STACKS says:

    ModuleTest_2crew     D Heron    | frame K: crew half M over gear half Q
    ModuleTest_2fuel     D Heron    | frame K: fuel half O over fuel half S
    ModuleTest_2inline   D Heron    | frame K: inline cockpit I over fuel half S
    ModuleTest_3crew     E Pelican  | frame L: crew half N over gear half R
    ModuleTest_3fuel     E Pelican  | frame L: fuel half P over fuel half T
    ModuleTest_3inline   E Pelican  | frame L: inline cockpit J over fuel half T
    ModuleTest_1         A Kestrel  | crew cabin H | inline cockpit F

One frame a craft, so the weight stays between the nose gear and the mains.

WHERE A PART STANDS. Every part here keeps the cockpit's turn (the part's +Z, up, onto the vehicle's +X;
the part's +X, forward, onto the vehicle's -Z), so in the parts' own axes they all lie along one line. A
part is put where the connector it is joined by meets the connector it is joined to: its origin is the
other part's origin plus (the other's connector place - its own connector's place). That is the same
sum the fit test does with HALF_X0 (blender/module_fit_test.py), read from the exported connectors, so a
half sits in its frame exactly as it was tested.

Reads blender/out/cockpits/cockpits.json and blender/out/modules/modules.json: it follows what was last
exported. Not for flying: the pods are GearPodTest1's, sized for a probe core.
"""
import json
import os

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASE = os.path.join(HERE, "tools", "testcraft", "GearPodTest1", "vehicle.xml")
BEHIND = 1.0                    # the cockpit's joining face, this far behind the core's middle (as the cockpit test craft)
NL = chr(10)

# name: (cockpit, [(part, the connector of its own it is joined by, joined to which part, that part's connector)])
STACKS = {
    "ModuleTest_2crew":   ("D", [("K", "_stack_front", "D", "_stack_back"), ("M", "_bay", "K", "_bay_upper"), ("Q", "_bay", "K", "_bay_lower")]),
    "ModuleTest_2fuel":   ("D", [("K", "_stack_front", "D", "_stack_back"), ("O", "_bay", "K", "_bay_upper"), ("S", "_bay", "K", "_bay_lower")]),
    "ModuleTest_2inline": ("D", [("K", "_stack_front", "D", "_stack_back"), ("I", "_bay", "K", "_bay_upper"), ("S", "_bay", "K", "_bay_lower")]),
    "ModuleTest_3crew":   ("E", [("L", "_stack_front", "E", "_stack_back"), ("N", "_bay", "L", "_bay_upper"), ("R", "_bay", "L", "_bay_lower")]),
    "ModuleTest_3fuel":   ("E", [("L", "_stack_front", "E", "_stack_back"), ("P", "_bay", "L", "_bay_upper"), ("T", "_bay", "L", "_bay_lower")]),
    "ModuleTest_3inline": ("E", [("L", "_stack_front", "E", "_stack_back"), ("J", "_bay", "L", "_bay_upper"), ("T", "_bay", "L", "_bay_lower")]),
    "ModuleTest_1":       ("A", [("H", "_stack_front", "A", "_stack_back"), ("F", "_stack_front", "H", "_stack_back")]),
}


def connectors(c):
    """A part's connectors in the order its part file lists them: [(key, place)]."""
    if c.get("connectors"):
        return [(k["key"], tuple(k["pos"])) for k in c["connectors"]]
    return [("_stack_back", (0.0, 0.0, 0.0))]            # a cockpit: one, on its joining face


def main():
    base = open(BASE, encoding="utf-8").read()
    parts = json.load(open(os.path.join(HERE, "blender", "out", "cockpits", "cockpits.json"), encoding="utf-8"))
    parts.update(json.load(open(os.path.join(HERE, "blender", "out", "modules", "modules.json"), encoding="utf-8")))
    for name, (nose, stack) in STACKS.items():
        c = parts[nose]
        nid = 900
        ids = {nose: nid}
        at = {nose: (0.0, 0.0, 0.0)}                     # each part's origin, in the parts' own axes, from the cockpit's
        up = 0.5 * c["diameter"] + 0.05

        def ref(X, origin, joined):
            nonlocal nid
            p = parts[X]
            me = ids[X]
            # the parts' axes onto the vehicle's: x -> -Z, y -> Y, z -> X
            pos = (up + origin[2], origin[1], BEHIND - origin[0])
            out = [f'    <!-- {p["name"]}: {p["title"]} -->',
                   f'    <PartRef InstanceOf="{p["id"]}" LocalInstanceId="{me}" Stage="0">',
                   f'      <Transform><Position X="{pos[0]:.4f}" Y="{pos[1]:.4f}" Z="{pos[2]:.4f}" /><Rotation X="0" Y="1.5708" Z="0" /><Scale X="1" Y="1" Z="1" /></Transform>',
                   f'      <PartConnectorRef Index="{joined[0]}" ConnectedLocalInstanceId="{joined[1]}" />']
            for piece in p["pieces"]:
                nid += 1
                out.append(f'      <SubPartRef InstanceOf="{piece["mesh"]}" LocalInstanceId="{nid}" Stage="0" />')
            out.append('    </PartRef>')
            return out

        lines = ref(nose, at[nose], (0, 1))
        for X, mine, other, theirs in stack:
            own, oth = connectors(parts[X]), connectors(parts[other])
            i = [k for k, _ in own].index(mine)
            a, b = dict(oth)[theirs], own[i][1]
            at[X] = tuple(at[other][k] + a[k] - b[k] for k in range(3))
            nid += 1
            ids[X] = nid
            lines += ref(X, at[X], (i, ids[other]))
        body = base.replace('Id="GearPodTest1"', f'Id="{name}"').replace("  </RootPartRef>", NL.join(lines) + NL + "  </RootPartRef>")
        out = os.path.join(HERE, "tools", "testcraft", name)
        os.makedirs(out, exist_ok=True)
        with open(os.path.join(out, "vehicle.xml"), "w", encoding="utf-8", newline=NL) as f:
            f.write(body)
        with open(os.path.join(out, "meta.toml"), "w", encoding="utf-8", newline=NL) as f:
            f.write(f'name = "{name}"' + NL + "created = 2026-11-28T00:00:00" + NL + "updated = 2026-11-28T00:00:00" + NL
                    + 'version = "v2026.11.16.5901"' + NL + 'systems = [ "Sol", ]' + NL)
        mass = sum(parts[X]["mass_kg"] for X in [nose] + [s[0] for s in stack])
        print(f"{name}: {nose} + {' '.join(s[0] for s in stack)}, {body.count('<SubPartRef') - base.count('<SubPartRef')} pieces, {mass:.0f} kg; "
              + ", ".join(f"{X} at x {at[X][0]:+.3f} z {at[X][2]:+.3f}" for X in at if X != nose))


if __name__ == "__main__":
    main()
