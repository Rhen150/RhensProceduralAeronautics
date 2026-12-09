"""Retire a paint scheme from generated XML without breaking saved craft (Rhen, 2026-12-08: keep kestrel,
albatross, harrier, heron and pelican; kite goes, to save texture slots: KSA holds at most 1024 textures on the
graphics card for the game and every mod together, Program.cs BindlessTextureLibrary(_renderer, 1024)).

The scheme's parts, sub-parts and materials stay, so a craft saved in it still loads. What changes:
  - its <Texture> entries go, and every reference to one points at the part's own (kestrel) map instead,
    so the craft loads in the default paint;
  - it leaves every <Variants> list, so the editor's paint arrows no longer offer it;
  - its parts are tagged Hidden: out of the variant lists they would otherwise get a tile of their own.
Safe to run again.

    python tools/retire_scheme.py kite [folder ...]

Without folders: the checked-in XML (src/ProcAeroParts.Ksa, blender/out/cockpits, blender/out/modules).
Run it after regenerating XML with the gen_*.py tools, which still write every scheme in tools/paint_schemes.py.
"""
import glob, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
scheme = sys.argv[1]
dirs = sys.argv[2:] or [os.path.join(ROOT, d) for d in ("src/ProcAeroParts.Ksa", "blender/out/cockpits", "blender/out/modules")]
files = [f for d in dirs for f in sorted(glob.glob(os.path.join(d, "ProcAeroParts*.xml")))]
texts = {f: open(f, encoding="utf-8").read() for f in files}

tex = set()
for s in texts.values():
    tex |= {t for t in re.findall(r'<Texture\s+Id="([^"]+)"', s) if f"_{scheme}_" in t or t.endswith(f"_{scheme}")}
all_tex = {t for s in texts.values() for t in re.findall(r'<Texture\s+Id="([^"]+)"', s)}
twin = {t: t.replace(f"_{scheme}", "", 1) for t in tex}
missing = [t for t, b in twin.items() if b not in all_tex]
if missing:
    sys.exit(f"no default map for {missing[:5]}: nothing changed")

for f, s in texts.items():
    t = s
    t = re.sub(r'[ \t]*<Texture\s+Id="([^"]+)"[^>]*/>[ \t]*\r?\n?', lambda m: "" if m.group(1) in tex else m.group(0), t)
    for old, new in twin.items():
        t = t.replace(f'Ref="{old}"', f'Ref="{new}"')
    t = re.sub(r'[ \t]*<Part Ref="[^"]*_' + scheme + r'" />[ \t]*\r?\n?', "", t)
    t = re.sub(r'(<Part Id="[^"]*_' + scheme + r'"[^>]*>)(?!\s*<EditorTags>)',
               r'\1<EditorTags><EditorTag Ref="Hidden" /></EditorTags>', t)
    if t != s:
        open(f, "w", encoding="utf-8", newline="\n").write(t)
        print("retired", scheme, "in", os.path.relpath(f, ROOT) if f.startswith(ROOT) else f)
print(len(tex), "textures dropped")
