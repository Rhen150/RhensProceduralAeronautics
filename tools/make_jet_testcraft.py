"""
Writes the jet engines' in-game test craft for tools/scenario_ksa.sh:

    python tools/make_jet_testcraft.py   ->  tools/testcraft/JetFlyerTest_<kind>/{meta.toml, vehicle.xml}

Each is the owner's own flyer, FlyerTest_001 (three 2 m tanks, five procedural wings, three gear
pods, read from the game's Vehicles folder and not changed), with two things swapped:
  - its stock rocket engine for one of this mod's jet engines, front stack connector on the same
    tank face, pointing the same way;
  - what its tanks hold, for the fuel that engine burns: kerosene, or hydrogen with oxygen for the
    dual-mode engine. Less of it than the rocket carried, so the craft is light enough to fly on
    a jet's thrust.
A sub-part is listed for every piece of the engine, in jets.json's order, as a saved craft needs.
"""
import json
import os
import re

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(HERE, "src", "ProcAeroParts.Ksa")
SOURCE = os.path.expandvars(r"%USERPROFILE%\Documents\My Games\Kitten Space Agency\Vehicles\FlyerTest_001")
STOCK_CONNECTOR_X = 1.4962        # CorePropulsionA_Prefab_EngineA6's connector, ahead of its own origin (CorePropulsionAAssets.xml)
# kind: (part id, engine controller key, what each tank holds: (substance phase, kg))
CRAFT = {"turbojet": ("ProcAeroParts_Jet_Turbojet", "PAJ-10 Turbojet", [("Kerosene(l)", 2500.0)]),
         # 800 kg a tank: at 36 kN the fan flew the full flyer (14.6 t) at 45 m/s and climbed 3 m/s, behind its own drag
         "turbofan": ("ProcAeroParts_Jet_Turbofan", "PAJ-10 Turbofan", [("Kerosene(l)", 800.0)]),
         "combined": ("ProcAeroParts_Jet_Combined", "PAJ-10 Dual mode", [("H2(l)", 700.0), ("O2(l)", 3000.0)]),
         "bigjet": ("ProcAeroParts_Jet_Large", "PAJ-20 Turbojet", [("CH4(l)", 1500.0)]),      # the large turbojet burns methane
         # The half-size dual mode gives a quarter of the thrust: this craft is for the engine's own test on the runway, not for flying.
         "combined_small": ("ProcAeroParts_Jet_CombinedSmall", "PAJ-05 Dual mode", [("H2(l)", 150.0), ("O2(l)", 600.0)]),
         # and nearly empty, to fly: 27 kN lifts the flyer only at about 7 t
         "combined_small_light": ("ProcAeroParts_Jet_CombinedSmall", "PAJ-05 Dual mode", [("H2(l)", 60.0), ("O2(l)", 120.0)]),
         # Tank by tank, in the file's order: aft, middle, forward. The 2 m dual-mode engine is 6.5 t at the tail
         # of a flyer that weighs 6 t without it. With its fuel spread evenly the craft went end over end as soon
         # as it left the ground, four times (2026-11-24); here nearly all of it is in the forward tank.
         "combined_large": ("ProcAeroParts_Jet_CombinedLarge", "PAJ-20 Dual mode",
                            [[("H2(l)", 10.0), ("O2(l)", 40.0)], [("H2(l)", 300.0), ("O2(l)", 1000.0)], [("H2(l)", 500.0), ("O2(l)", 5000.0)]]),
         # 1800 kg a tank for the test on the runway. On a craft under about 10 t the game's flight computer did
         # not swing the gimbal for the pitch key at all (9.8 t: 0.0 degrees; 12.2 t: 19.6; three runs each way,
         # 2026-11-25). Why is not known: the engine, its thrust and its gimbal are the same in both.
         "hybrid": ("ProcAeroParts_Jet_Hybrid", "PAJ-10 Hybrid", [("Kerosene(l)", 1800.0)]),
         # and 600 kg a tank to fly: its own battery gives full thrust for half a minute, then the core alone gives 35 kN
         "hybrid_light": ("ProcAeroParts_Jet_Hybrid", "PAJ-10 Hybrid", [("Kerosene(l)", 600.0)]),
         # The half-size hybrid gives 12.5 kN: for its own test on the runway, not for flying. The 2 m one gives 200 kN.
         "hybrid_small": ("ProcAeroParts_Jet_HybridSmall", "PAJ-05 Hybrid", [("Kerosene(l)", 1800.0)]),
         "hybrid_small_light": ("ProcAeroParts_Jet_HybridSmall", "PAJ-05 Hybrid", [("Kerosene(l)", 60.0)]),      # to fly, with the test's push (GearScenario: an assisted flight)
         "hybrid_large": ("ProcAeroParts_Jet_HybridLarge", "PAJ-20 Hybrid", [("Kerosene(l)", 1500.0)]),
         # The 3 m engines, for their own tests on the runway: far too much engine for this flyer to fly on.
         "bigjet_huge": ("ProcAeroParts_Jet_Large3m", "PAJ-30 Turbojet", [("CH4(l)", 800.0)]),
         "combined_huge": ("ProcAeroParts_Jet_CombinedHuge", "PAJ-30 Dual mode", [("H2(l)", 700.0), ("O2(l)", 3000.0)]),      # it burns 34 kg of hydrogen a second: 900 kg ran dry before the test's end
         "hybrid_huge": ("ProcAeroParts_Jet_HybridHuge", "PAJ-30 Hybrid", [("Kerosene(l)", 1500.0)]),
         # The same craft with half a kilogram of fuel a tank: gone in two seconds, and the motor runs the fan by itself.
         "hybrid_dry": ("ProcAeroParts_Jet_Hybrid", "PAJ-10 Hybrid", [("Kerosene(l)", 0.5)])}


def duct_scale(length=3.0, side=0.0, up=0.0, roll=0.0, size=1, intake=0, twin=False, joined=0.0, symmetry=0):
    """A duct's shape packed into a part's Scale, as DuctCodec.Encode does it (DuctGeometry.cs): keep the two in step."""
    fields = [(1, 0, 1, 2), (length, 0.4, 0.02, 10), (side, -5.1, 0.01, 10), (up, -5.1, 0.01, 10), (roll, -180, 1, 9), (size, 0, 1, 2), (intake, 0, 1, 2),
              (1 if twin else 0, 0, 1, 1), (joined, 0, 0.05, 5), (symmetry, 0, 1, 3)]
    bits, at = 0, 0
    for value, low, step, width in fields:
        bits |= min((1 << width) - 1, max(0, round((value - low) / step))) << at
        at += width
    mask = (1 << 33) - 1
    return [1.0 + ((bits >> (33 * k)) & mask) * 1e-12 for k in range(3)]


# The ducts on the duct test craft: (how far along the craft's Z its engine end sits, the shape). Each sits on top of the fuselage.
DUCTS = [(-11.5, dict(length=3.0, up=0.3, size=1, intake=3)),                       # one chin intake
         (-5.5, dict(length=3.5, side=0.9, up=0.2, roll=20, size=1, intake=2, twin=True, joined=0.3)),     # a pair of ramps
         (0.5, dict(length=2.5, size=1, intake=1))]                                   # a shock cone, straight


def main():
    jets = json.load(open(os.path.join(MOD, "jets.json"), encoding="utf-8"))["engines"]
    src = open(os.path.join(SOURCE, "vehicle.xml"), encoding="utf-8").read()
    meta = open(os.path.join(SOURCE, "meta.toml"), encoding="utf-8").read()
    block = re.search(r'( *)<PartRef InstanceOf="CorePropulsionA_Prefab_EngineA6".*?</PartRef>\n', src, re.S)
    pad = block.group(1)
    px, py, pz = (float(v) for v in re.search(r'<Position X="([-0-9.]+)" Y="([-0-9.]+)" Z="([-0-9.]+)"', block.group(0)).groups())
    rot = re.search(r'<Rotation [^>]*/>', block.group(0)).group(0)
    tank = re.search(r'<PartConnectorRef Index="0" ConnectedLocalInstanceId="(\d+)"', block.group(0)).group(1)
    for kind, (part, controller, fill) in CRAFT.items():
        name = f"JetFlyerTest_{kind}"
        nid = 1000
        # The stock engine's +X runs along the craft's +Z here (its rotation), so its connector is that far along Z.
        lines = [f'{pad}<PartRef InstanceOf="{part}" LocalInstanceId="{nid}" Stage="0">', f'{pad}  <Transform>',
                 f'{pad}    <Position X="{px}" Y="{py}" Z="{pz + STOCK_CONNECTOR_X:.4f}" />', f'{pad}    {rot}', f'{pad}    <Scale X="1" Y="1" Z="1" />',
                 f'{pad}  </Transform>', f'{pad}  <PartConnectorRef Index="0" ConnectedLocalInstanceId="{tank}" />']
        for n in jets[kind.replace("_dry", "").replace("_light", "")]["nodes"]:
            if n["mesh"]:
                nid += 1
                lines.append(f'{pad}  <SubPartRef InstanceOf="{n["mesh"]}" LocalInstanceId="{nid}" Stage="0" />')
        lines.append(f'{pad}  <EngineController InstanceOf="{controller}" LocalInstanceId="{nid + 1}" ActiveInStage="false" Sequence="1" />')
        lines.append(f'{pad}</PartRef>\n')
        plain = "\n".join(lines)
        if kind == "turbofan":
            # The duct test craft, JetDuctTest: the turbofan flyer with three procedural intake-and-duct parts
            # along the top of its fuselage (the craft's top is +X), each pointing forward like the engine, its
            # shape in its Scale. A craft of its own: with the ducts on its back the flyer spun out on the
            # ground at 47 m/s (their stand-in colliders are three boxes high over its middle), 2026-11-24.
            for z, shape in DUCTS:
                nid += 10
                sx, sy, sz = duct_scale(**shape)
                lines[-1:] = [f'{pad}</PartRef>', f'{pad}<PartRef InstanceOf="ProcAeroParts_Duct" LocalInstanceId="{nid}" Stage="0">', f'{pad}  <Transform>',
                              f'{pad}    <Position X="{px + 1.55:.4f}" Y="{py}" Z="{z:.4f}" />', f'{pad}    {rot}',
                              f'{pad}    <Scale X="{sx!r}" Y="{sy!r}" Z="{sz!r}" />', f'{pad}  </Transform>',
                              f'{pad}  <PartConnectorRef Index="0" ConnectedLocalInstanceId="{tank}" />',
                              f'{pad}  <SubPartRef InstanceOf="ProcAeroParts_Duct_Skin" LocalInstanceId="{nid + 1}" Stage="0" />', f'{pad}</PartRef>' + chr(10)]
        per_tank = fill if isinstance(fill[0], list) else None      # one fill for every tank, or a list of them
        variants = [(f"JetFlyerTest_{kind}", plain)] + ([("JetDuctTest", "\n".join(lines))] if kind == "turbofan" else [])

        def tank_data(m):
            fill = per_tank[min(tank_data.n, len(per_tank) - 1)] if per_tank else tank_fill
            tank_data.n += 1
            total = sum(kg for _, kg in fill)
            inner = "".join(f'{m.group(1)}  <Mole SubstancePhaseId="{phase}">\n{m.group(1)}    <Mass Kg="{kg:.4f}" />\n{m.group(1)}    <MassFraction Value="{kg / total:.4f}" />\n{m.group(1)}  </Mole>\n'
                            for phase, kg in fill)
            return f'{m.group(1)}<TankData{m.group(2)}>\n{m.group(1)}  <RoleAffinity>Engine</RoleAffinity>\n{inner}{m.group(1)}</TankData>'
        tank_fill = fill
        for name, body in variants:
            tank_data.n = 0
            out = src.replace(block.group(0), body)
            out, tanks = re.subn(r'( *)<TankData([^>]*)>\s*<RoleAffinity>Engine</RoleAffinity>\s*<Mole.*?</TankData>', tank_data, out, flags=re.S)
            out = out.replace('Id="FlyerTest_001"', f'Id="{name}"')
            folder = os.path.join(HERE, "tools", "testcraft", name)
            os.makedirs(folder, exist_ok=True)
            open(os.path.join(folder, "vehicle.xml"), "w", encoding="utf-8", newline="\n").write(out)
            open(os.path.join(folder, "meta.toml"), "w", encoding="utf-8", newline="\n").write(meta.replace("FlyerTest_001", name))
            print(f"{name}: {body.count('<SubPartRef')} pieces added, {tanks} tanks refilled with {per_tank if per_tank else ' + '.join(f'{kg:g} kg {p}' for p, kg in fill)}")


if __name__ == "__main__":
    main()
