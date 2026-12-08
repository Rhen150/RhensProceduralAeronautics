"""Remove the stacked duplicate wings that the mirror bug of 2026-12-06/07 left in saved craft.

The bug (docs/OPEN_ISSUES.md item 0): a wing attached with symmetry on to a wing that is itself one of a mirrored
pair came as four parts, and WingPanelUi.MirrorPair put three of them (or two and two) at the same place and
attitude. The craft files keep those parts: invisible, as they sit exactly on top of each other, but each flown as a
lifting surface.

This finds, in each craft, mod wings standing exactly on another wing of the same kind (same position, rotation and
shape, whatever its paint scheme), keeps one of each stack and removes the rest, with their sub-parts. The kept wing's symmetry entry is
rewritten as the plain mirrored pair the game itself writes for a part on two mirrored parents (one Order 2 layer,
based on the parents' own layer), when exactly two wings are left of the group; otherwise it is left alone and the
craft is reported.

A craft is skipped, and said so, when a part to be removed carries other parts, or is referred to elsewhere in the
file. Dry run unless --write; --write keeps the original as vehicle.xml.before_unstack beside it.

    cd <this repository>
    python tools/unstack_mirrored_fins.py            # report
    python tools/unstack_mirrored_fins.py --write    # repair
"""
import os, re, sys, shutil
import xml.etree.ElementTree as ET

ROOT = os.path.expandvars(r"%USERPROFILE%\Documents\My Games\Kitten Space Agency\Vehicles")
WRITE = "--write" in sys.argv


def key(part):
    t = part.find("Transform")
    if t is None:
        return None
    vals = []
    for tag in ("Position", "Rotation", "Scale"):
        e = t.find(tag)
        if e is None:
            return None
        vals += [e.get("X"), e.get("Y"), e.get("Z")]
    # the paint scheme is part of the template id (ProcAeroParts_Wing_kestrel); a stack can mix schemes
    return ("_".join(part.get("InstanceOf").split("_")[:2]),) + tuple(vals)


def run(folder):
    path = os.path.join(ROOT, folder, "vehicle.xml")
    text = open(path, encoding="utf-8").read()
    tree = ET.ElementTree(ET.fromstring(text))
    parent_of, parts = {}, {}
    for el in tree.getroot().iter():
        for c in el:
            parent_of[c] = el
            if c.tag == "PartRef" and c.get("InstanceOf"):
                parts[c.get("LocalInstanceId")] = c
    wings = [p for p in parts.values() if p.get("InstanceOf", "").startswith("ProcAeroParts_Wing")]
    stacks = {}
    for w in wings:
        k = key(w)
        if k:
            stacks.setdefault(k, []).append(w)
    stacks = [v for v in stacks.values() if len(v) > 1]
    if not stacks:
        return None
    # the symmetry layers, from whichever part carries them
    layers = []  # (carrier, layer element, [ids])
    for p in parts.values():
        for l in p.findall("SymmetryRef/Layer"):
            layers.append((p, l, [x.text for x in l.findall("PartRef")]))

    def layer_pos(pid):
        for _, l, ids in layers:
            if pid in ids:
                return ids.index(pid)
        return 99

    remove = []
    for st in stacks:
        st.sort(key=lambda w: (layer_pos(w.get("LocalInstanceId")), int(w.get("LocalInstanceId"))))
        remove += st[1:]
    rid = {w.get("LocalInstanceId") for w in remove}
    notes = []
    for w in remove:
        kids = [c for c in w if c.tag == "PartRef"]
        if kids:
            return f"SKIPPED: wing {w.get('LocalInstanceId')} carries other parts ({len(kids)})"
    # referred to anywhere but symmetry lists and its own tag?
    sub_ids = {s.get("LocalInstanceId") for w in remove for s in w.findall("SubPartRef")}
    for el in tree.getroot().iter():
        if el in remove or any(el in list(w.iter()) for w in remove):
            continue
        if el.tag == "PartRef" and parent_of.get(el) is not None and parent_of[el].tag == "Layer":
            continue
        for a, v in el.attrib.items():
            if a != "LocalInstanceId" and v in rid | sub_ids and a.endswith("Id"):
                return f"SKIPPED: {el.tag} {a}={v} refers to a part to be removed"

    # the groups the removed wings were in: rewrite as one pair when two are left
    groups = {}
    for carrier, l, ids in layers:
        if rid & set(ids) or any(i in ids for i in rid):
            groups.setdefault(carrier, []).append((l, ids))
    for carrier, ls in groups.items():
        left = [i for l, ids in ls for i in ids if i not in rid]
        all_layers = carrier.findall("SymmetryRef/Layer")
        if len(left) == 2 and len(ls) == len(all_layers):
            a, b = (parts[i] for i in left)
            pa, pb = parent_of[a], parent_of[b]
            # the parents' own layer gives the base, as the game writes an inherited pair (e.g. FlyerTestB_001)
            base = None
            for _, l2, ids2 in layers:
                if pa.get("LocalInstanceId") in ids2 and pb.get("LocalInstanceId") in ids2:
                    base = l2.get("BaseLocalInstanceId")
            if base is None:
                notes.append(f"group of {carrier.get('LocalInstanceId')}: no common parent layer, symmetry left as it was")
                continue
            sym = carrier.find("SymmetryRef")
            for l in all_layers:
                sym.remove(l)
            new = ET.SubElement(sym, "Layer", {"BaseLocalInstanceId": base, "Order": "2"})
            for i in left:
                ET.SubElement(new, "PartRef").text = i
            notes.append(f"symmetry of {left[0]} and {left[1]} rewritten as one mirrored pair on base {base}")
        else:
            notes.append(f"group of {carrier.get('LocalInstanceId')}: {len(left)} left, symmetry left as it was")
    for w in remove:
        parent_of[w].remove(w)
    summary = f"remove {sorted(rid, key=int)} (stacked on {[st[0].get('LocalInstanceId') for st in stacks]}); " + "; ".join(notes)
    if WRITE:
        shutil.copy2(path, path + ".before_unstack")
        # keep the file's own declaration and indentation as far as ElementTree allows
        ET.indent(tree, space="  ")
        body = ET.tostring(tree.getroot(), encoding="unicode")
        # the game writes CRLF; the declaration line is taken from the old file
        head = (text[: text.index("<", 1)] if text.startswith("<?xml") else "").replace("\r\n", "\n")
        with open(path, "w", encoding="utf-8", newline="\r\n") as out:
            out.write(head + body + "\n")
    return summary


for d in sorted(os.listdir(ROOT)):
    if not os.path.isfile(os.path.join(ROOT, d, "vehicle.xml")):
        continue
    try:
        r = run(d)
    except Exception as e:
        r = f"ERROR {e}"
    if r:
        print(f"{d}: {r}")
