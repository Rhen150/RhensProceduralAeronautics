"""Put the mod's parts under its own editor category (tools/editor_tags.py) in XML that is already generated, and
write the category's definition file. Safe to run again.

    python tools/apply_editor_tags.py [extra folder ...]

Without arguments: the checked-in XML (src/ProcAeroParts.Ksa, blender/out/cockpits, blender/out/modules).
Give the installed ProcAeroParts and ProcAeroPartsCockpits folders to patch an installed copy as well.
"""
import glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import editor_tags

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFS = "ProcAeroPartsEditorTagsGameData.xml"
dirs = [os.path.join(ROOT, d) for d in ("src/ProcAeroParts.Ksa", "blender/out/cockpits", "blender/out/modules")] + sys.argv[1:]
for d in dirs:
    for f in sorted(glob.glob(os.path.join(d, "ProcAeroParts*GameData.xml"))):
        if f.endswith(DEFS):
            continue
        s = open(f, encoding="utf-8").read()
        t = editor_tags.rewrite(s)
        if t != s:
            open(f, "w", encoding="utf-8", newline="\n").write(t)
            print("rewrote", os.path.relpath(f, ROOT) if f.startswith(ROOT) else f)
    if os.path.exists(os.path.join(d, "mod.toml")) and "Cockpits" not in d or d.endswith("src/ProcAeroParts.Ksa"):
        open(os.path.join(d, DEFS), "w", encoding="utf-8", newline="\n").write(editor_tags.defs_xml())
        toml = os.path.join(d, "mod.toml"); s = open(toml, encoding="utf-8").read()
        if DEFS not in s:
            s = s.replace('assets = [\n', f'assets = [\n    "{DEFS}",\n', 1)
            open(toml, "w", encoding="utf-8", newline="\n").write(s)
            print("listed", DEFS, "in", toml)
