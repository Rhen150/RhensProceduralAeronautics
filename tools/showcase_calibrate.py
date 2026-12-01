"""
Reads the wheel loads of the showcase aircraft from the mod's log after a `spawn` run and writes, for each craft, how
far its real centre of mass is from the one tools/make_showcase_aircraft.py reckoned (tools/showcase_com.json).

    python tools/make_showcase_aircraft.py --calibrate
    GEAR_LOCATION="site:Kilimanjaro_Runway" bash tools/scenario_ksa.sh batch Showcase_Viper:spawn ... --no-deploy
    python tools/showcase_calibrate.py
    python tools/make_showcase_aircraft.py

A craft standing still on three legs has its centre of mass where the legs' loads balance: (the two main legs' load x
their place + the nose leg's x its place) / all three. A craft whose nose leg carries nothing is sitting on its tail and
tells nothing: it is reported and left out.
"""
import json
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
LOG = os.path.join(os.path.expanduser("~"), "Documents", "My Games", "Kitten Space Agency", "logs", "ProcAeroParts.log")
OUT = os.path.join(HERE, "showcase_com.json")

fixes = json.load(open(OUT, encoding="utf-8")) if os.path.exists(OUT) else {}
craft, loads = None, []
for line in open(LOG, encoding="utf-8", errors="ignore"):
    m = re.search(r"SCENARIO (?:REQUEST|NEXT) craft=(\S+)", line)
    if m:
        craft, loads = m.group(1), []
        continue
    if "SCENARIO STATE" in line:
        loads = []
        continue
    m = re.search(r"SCENARIO   \S+: gear .*load ([-0-9.]+) kN, touching (True|False)", line)
    if m and craft:
        loads.append((float(m.group(1)), m.group(2) == "True"))
        lay = os.path.join(HERE, "testcraft", craft, "layout.json")
        if len(loads) == 3 and os.path.exists(lay):
            L = json.load(open(lay, encoding="utf-8"))
            (a, _), (b, _), (n, touching) = loads          # the gear are written mains first, then the nose leg
            if not touching or n < 0.02 * (a + b):
                print(f"{craft}: the nose leg carries {n:.1f} kN of {a + b + n:.0f}: sitting on its tail, nothing learned")
            else:
                real = ((a + b) * L["z_main"] + n * L["z_nose_gear"]) / (a + b + n)
                fixes[craft] = round(L["fix_used"] + real - (L["model_com"] + L["fix_used"]), 3)
                print(f"{craft}: mains {a:.1f} + {b:.1f} kN, nose {n:.1f} kN -> centre of mass at {real:.2f}, reckoned {L['model_com']:.2f}: {fixes[craft]:+.2f} m")
            loads = []
json.dump(fixes, open(OUT, "w", encoding="utf-8"), indent=1)
print("written", OUT, fixes)
