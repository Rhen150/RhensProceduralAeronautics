"""
Paint schemes you can switch in the game's vehicle editor (owner, 2026-11-30: "can you fix the paint scheme
switching"). Run by tools/deploy_cockpits_ksa.sh on the INSTALLED cockpit mod, after the outside sheets have been
put in the one installed scheme (COCKPIT_SCHEME, "heron").

How the game does it (KSA 2026.11.16, decompiled): a part may list "variants" of itself,

    <Part Id="X"> ... <Variants><Part Ref="X" /><Part Ref="X_kestrel" /> ...</Variants> </Part>
    <Part Id="X_kestrel" Parent="X"> <SubParts> ... </SubParts> </Part>

The first is the head, the one the parts list shows; the editor draws a row of dots under its picture and
arrows to step through the others (VehicleEditor's DrawVariantDecoration, CycleRemembered), and the part picked
is the variant placed. A variant names the head as its Parent, so it inherits everything (connectors, crew,
mass, the gameplay patch in the GameData file) and overrides only its sub-parts. The stock fuel tanks do this
(Content/Core/CoreFuelTankAAssets.xml, CoreFuelTankA_Prefab_LF1W1HB).

Here a variant is a scheme. For each part with an outside sheet and each of the six schemes that is not the
installed one, it adds:
  - the scheme's outside sheet (blender/paint_schemes/<part>_outside_<scheme>_albedo.png, or the sheet the paint
    tool's report says serves that scheme for that part, or the part's own baked sheet for "as baked"),
  - a material: the outside material with that sheet as its colour (normal and ORM shared),
  - a copy of every sub-part drawn with the outside material, drawn with the new one,
  - the variant part, X_<scheme>, Parent X, with the head's sub-parts and the copies in place of the originals.
The head gets the <Variants> list: itself (the installed scheme) first, then the schemes in the order of
tools/paint_schemes.py.

    python tools/paint_variants.py <installed mod dir> <paint_schemes dir> <installed scheme> <baked textures dir>...
"""
import json
import os
import re
import shutil
import sys
import xml.etree.ElementTree as ET

SCHEMES = ["kestrel", "harrier", "albatross", "heron", "pelican", "kite"]   # tools/paint_schemes.py's order


def main():
    dest, schemes_dir, installed = sys.argv[1:4]
    baked_dirs = sys.argv[4:]
    report_path = os.path.join(schemes_dir, "cockpits_report.json")
    report = json.load(open(report_path, encoding="utf-8")) if os.path.exists(report_path) else {}
    textures = os.path.join(dest, "Textures")
    parts_made = variants_made = 0
    for name in sorted(os.listdir(dest)):
        if not (name.startswith("ProcAeroParts") and name.endswith("Assets.xml")):
            continue
        path = os.path.join(dest, name)
        text = open(path, encoding="utf-8").read()
        root = ET.fromstring(text)
        subparts = {e.get("Id"): e for e in root.findall("SubPart")}
        materials = {e.get("Id"): e for e in root.findall("PbrMaterial")}
        added = []          # new rows, as text, before </Assets>
        for part in root.findall("Part"):
            pid = part.get("Id")
            if part.get("Parent") or part.find("Variants") is not None:
                continue
            outside = f"{pid}_outside_Material"
            if outside not in materials:
                continue
            stem = f"{pid}_outside"
            refs = [(sp.get("Key"), sp.get("Ref"), sp) for sp in part.find("SubParts").findall("SubPart")]
            painted = {ref for _, ref, _ in refs if ref in subparts and any(m.get("Ref") == outside for m in subparts[ref].iter("Material"))}
            if not painted:
                continue
            members = []
            for scheme in SCHEMES:
                if scheme == installed:
                    continue
                sheet = sheet_for(stem, scheme, schemes_dir, report, baked_dirs)
                if sheet is None:
                    print(f"  {pid}: no sheet for '{scheme}', left out")
                    continue
                stale_check(sheet, stem, baked_dirs)
                tex_id = f"{stem}_{scheme}_albedo"
                shutil.copyfile(sheet, os.path.join(textures, f"{tex_id}.png"))
                added.append(f'  <Texture Id="{tex_id}" Path="Textures/{tex_id}.png" Category="Vessel" />')
                mat = ET.fromstring(ET.tostring(materials[outside], encoding="unicode"))
                mat.set("Id", f"{stem}_{scheme}_Material")
                mat.find("Diffuse").set("Ref", tex_id)
                added.append("  " + ET.tostring(mat, encoding="unicode").strip())
                for ref in sorted(painted):
                    sp = ET.fromstring(ET.tostring(subparts[ref], encoding="unicode"))
                    sp.set("Id", f"{ref}_{scheme}")
                    for m in sp.iter("Material"):
                        if m.get("Ref") == outside:
                            m.set("Ref", f"{stem}_{scheme}_Material")
                    for comp in sp.find("Components"):
                        if comp.get("Key"):
                            comp.set("Key", f"{comp.get('Key')}_{scheme}")
                    added.append("  " + ET.tostring(sp, encoding="unicode").strip())
                # the variant: the head's sub-parts, the painted ones swapped for this scheme's copies
                lines = [f'  <Part Id="{pid}_{scheme}" Parent="{pid}">', "    <SubParts>"]
                for key, ref, sp in refs:
                    copy = ET.fromstring(ET.tostring(sp, encoding="unicode"))
                    if ref in painted:
                        copy.set("Ref", f"{ref}_{scheme}")
                    lines.append("      " + ET.tostring(copy, encoding="unicode").strip())
                lines += ["    </SubParts>", "  </Part>"]
                added.append("\n".join(lines))
                members.append(f"{pid}_{scheme}")
            if not members:
                continue
            # the head's list: itself first (the installed scheme), then the others
            variants = "\n    <Variants>\n" + "".join(f'      <Part Ref="{m}" />\n' for m in [pid] + members) + "    </Variants>"
            head = re.compile(r'(<Part Id="%s"[^>]*>.*?</SubParts>)' % re.escape(pid), re.S)
            text, n = head.subn(lambda m: m.group(1) + variants, text, count=1)
            if n != 1:
                raise SystemExit(f"error: could not place the variants of {pid} in {name}")
            parts_made += 1
            variants_made += len(members)
        if added:
            text = text.replace("</Assets>", "  <!-- paint schemes as variants: tools/paint_variants.py -->\n" + "\n".join(added) + "\n</Assets>")
            open(path, "w", encoding="utf-8", newline="\n").write(text)
    print(f"paint variants: {parts_made} parts, {variants_made} variants (installed scheme '{installed}' first)")


def stale_check(sheet, stem, baked_dirs):
    """
    Stops the deploy when a scheme's sheet is older than the part's bake. A rebake can lay the part's texture out
    afresh, and a sheet painted from the bake before it then lands on the wrong places of the model (owner,
    2026-11-30: "the alternates aren't right, they look like the incorrect texture assignment": most cockpits and
    modules were rebaked on 2026-11-29, the sheets in blender/paint_schemes were from 2026-11-28). The cure is
    python tools/paint_cockpits.py after every bake (delete the old *_albedo.png in blender/paint_schemes first: a
    scheme that now comes out like another writes no file, and the old one would be used).
    """
    for d in baked_dirs:
        baked = os.path.join(d, f"{stem}_albedo.png")
        if os.path.exists(baked) and os.path.samefile(baked, sheet):
            return
        if os.path.exists(baked) and os.path.getmtime(sheet) + 60 < os.path.getmtime(baked):
            raise SystemExit(f"error: {sheet} is older than the bake {baked}; run tools/paint_cockpits.py again")


def sheet_for(stem, scheme, schemes_dir, report, baked_dirs):
    """The outside sheet for this scheme: its own, the one the paint report says serves it, or the baked one."""
    own = os.path.join(schemes_dir, f"{stem}_{scheme}_albedo.png")
    if os.path.exists(own):
        return own
    said = str(report.get(stem.replace("ProcAeroParts_", ""), {}).get(scheme, ""))
    m = re.search(r"served by '([^']+)'", said)
    served = m.group(1) if m else "as baked"
    if served != "as baked":
        other = os.path.join(schemes_dir, f"{stem}_{served}_albedo.png")
        if os.path.exists(other):
            return other
    for d in baked_dirs:
        baked = os.path.join(d, f"{stem}_albedo.png")
        if os.path.exists(baked):
            return baked
    return None


if __name__ == "__main__":
    main()
