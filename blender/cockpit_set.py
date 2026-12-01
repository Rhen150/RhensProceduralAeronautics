"""
Which set of parts the cockpit pipeline is working on, read once from the environment variable
PROCAERO_SET by every pipeline script (build, unwrap, bake, export, part files, checks, overview).
No Blender needed, so the tools outside Blender read it too. docs/parts/23_modules.md has the table.

    unset            the six cockpits, as before: Cockpits_*.blend, bake_cockpits/, out/cockpits/
    one module letter that module alone, in files of its own: Module_<X>_*.blend, bake_modules/,
                     out/modules/module_<X>.json (merged into out/modules/modules.json)
    "modules"        every module that has been exported: for the part files, the checks, the overview

A module is built in files of its own so that no run can disturb the finished cockpits or another
module: the unwrap and the packer do not find the same layout twice, and a sheet baked on one
layout is wrong on the next.
"""
import os

COCKPITS = "ABCDEG"
MODULES = "KLMNOPSTQRHFIJ"            # in the order they are built (docs/parts/23_modules.md)
SET = os.environ.get("PROCAERO_SET", "").strip()
if SET and SET != "modules" and not (len(SET) == 1 and SET in MODULES):
    raise SystemExit(f"PROCAERO_SET={SET!r}: leave it unset for the cockpits, or give 'modules' or one of {' '.join(MODULES)}")
ONE = SET if len(SET) == 1 else ""
LETTERS = COCKPITS if not SET else (ONE or MODULES)
STEM = "Cockpits" if not SET else (f"Module_{ONE}" if ONE else "Modules")       # <STEM>_design.blend, _game_uv.blend, _game_baked.blend
BAKE_DIR = "bake_cockpits" if not SET else "bake_modules"
STAGE = ("out", "cockpits") if not SET else ("out", "modules")
IDP = "ProcAeroParts_Cockpit" if not SET else "ProcAeroParts_Module"            # ids: <IDP>_<X>, <IDP>_<X>_<piece>, textures <IDP>_<sheet>_<map>
JSON = "cockpits.json" if not SET else (f"module_{ONE}.json" if ONE else "modules.json")
MERGED = "cockpits.json" if not SET else "modules.json"
XML = ("ProcAeroPartsCockpitAssets.xml", "ProcAeroPartsCockpitGameData.xml") if not SET else ("ProcAeroPartsModuleAssets.xml", "ProcAeroPartsModuleGameData.xml")
WORD = "cockpit" if not SET else "module"
