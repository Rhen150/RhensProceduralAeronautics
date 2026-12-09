#!/usr/bin/env bash
#
# Installs the staged cockpits (blender/out/cockpits/) and, since 2026-11-28, the staged modules
# (blender/out/modules/: frames, half modules, the 1 m cabin, the inline cockpits) into KSA as a mod of
# their own, "ProcAeroPartsCockpits": part files, meshes and textures, no code. For trying them in the
# game without touching the main mod's source or its build (they were made while that source held
# another session's uncommitted work). The mod keeps its first name so the manifest's line stays good.
#
#   ./tools/deploy_cockpits_ksa.sh             install and enable
#   ./tools/deploy_cockpits_ksa.sh --remove    take the mod out and its line out of the manifest
#
# A mod with no DLL is fine: the loader (StarMap, RuntimeMod.TryCreateMod) skips a mod whose
# assembly is not there, and the game reads mod.toml's asset list by itself.
#
# When the cockpits move into the main mod (export_cockpits.py and gen_cockpit_xml.py with --install),
# run this with --remove first: the same part ids must not be declared twice.
#
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
USERDIR="${KSA_USER_DIR:-$USERPROFILE/Documents/My Games/Kitten Space Agency}"
STAGE="$REPO/blender/out/cockpits"
ID="ProcAeroPartsCockpits"
DEST="$USERDIR/mods/$ID"
MANIFEST="$USERDIR/manifest.toml"

if ps -W 2>/dev/null | grep -qiE '[\/](KSA|StarMap)(\.exe)?$'; then
    echo "error: KSA is running. Close it first." >&2
    exit 1
fi

if [[ "${1:-}" == "--remove" ]]; then
    rm -rf "$DEST"
    # the manifest's entry for this mod: its three lines and the blank one before them
    python - "$MANIFEST" "$ID" <<'EOF'
import re, sys
path, mod = sys.argv[1], sys.argv[2]
text = open(path, encoding="utf-8").read()
new = re.sub(r'\n*\[\[mods\]\]\nid = "%s"\nenabled = (true|false)\n?' % re.escape(mod), "\n", text)
open(path, "w", encoding="utf-8", newline="\n").write(new)
print("removed from the manifest" if new != text else "was not in the manifest")
EOF
    rm -rf "$USERDIR/Vehicles"/CockpitTest_? "$USERDIR/Vehicles"/ModuleTest_*
    echo "removed $DEST"
    exit 0
fi

python "$REPO/tools/check_cockpits.py" "$STAGE" >/dev/null || { echo "error: the staged export does not pass tools/check_cockpits.py; nothing installed" >&2; exit 1; }

MSTAGE="$REPO/blender/out/modules"
MODULES=0
if [[ -f "$MSTAGE/ProcAeroPartsModuleAssets.xml" ]]; then
    PROCAERO_SET=modules python "$REPO/tools/check_cockpits.py" >/dev/null || { echo "error: the staged modules do not pass tools/check_cockpits.py; nothing installed" >&2; exit 1; }
    MODULES=1
fi

rm -rf "$DEST"
mkdir -p "$DEST"
cp "$STAGE"/ProcAeroPartsCockpit*.xml "$STAGE/cockpits.json" "$DEST/"
cp -r "$STAGE/Meshes" "$STAGE/Textures" "$DEST/"
{
    echo '# The ProcAeroParts cockpits and modules, as a content mod of their own (tools/deploy_cockpits_ksa.sh). No code.'
    echo 'name = "ProcAeroPartsCockpits"'
    echo
    echo '# Listed one by one: a file left out of this list is never loaded, and nothing reports it.'
    echo 'assets = ['
    echo '    "ProcAeroPartsCockpitAssets.xml",'
    echo '    "ProcAeroPartsCockpitGameData.xml",'
    if (( MODULES )); then
        echo '    "ProcAeroPartsModuleAssets.xml",'
        echo '    "ProcAeroPartsModuleGameData.xml",'
    fi
    echo ']'
} > "$DEST/mod.toml"
if (( MODULES )); then
    # the two sets' files have names of their own (ProcAeroParts_Cockpit_*, ProcAeroParts_Module_*): one folder holds both
    cp "$MSTAGE"/ProcAeroPartsModule*.xml "$MSTAGE/modules.json" "$DEST/"
    # the gear halves' fold, read by the main mod (src/ProcAeroParts.Ksa/Ksa/ModuleGear.cs) with modules.json
    cp "$MSTAGE"/module_*_gear_poses.json "$DEST/"
    cp "$MSTAGE"/Meshes/* "$DEST/Meshes/"
    # the gear halves' hulls cut back to the body, so folded gear lets the craft down onto its belly
    python "$REPO/tools/trim_half_hulls.py" "$DEST/Meshes"
    cp "$MSTAGE"/Textures/* "$DEST/Textures/"
fi

# ONE COLOUR FOR EVERY PART (Rhen, 2026-11-28, watching the first aircraft fly: "make sure to match the colors of all
# the parts to one color"). As baked, each cockpit wears its own colours (dark grey, near black, blue-grey) while the
# main mod's wings, gear pods, engine casings and intakes and the game's own tanks are white (sRGB 198 to 234). Until
# schemes can be picked in the game, every outside sheet is installed in ONE scheme: COCKPIT_SCHEME, "heron" unless
# set otherwise (white, sRGB 217, the nearest of the six to those parts; "baked" installs each part's own colours).
# The sheets are tools/paint_cockpits.py's, in blender/paint_schemes/; where that tool wrote none for a part because
# another sheet serves (its report says which), that sheet is used.
SCHEME="${COCKPIT_SCHEME:-heron}"
if [[ "$SCHEME" != "baked" ]]; then
    python - "$REPO/blender/paint_schemes" "$DEST/Textures" "$SCHEME" <<'PYEOF'
import json, os, shutil, sys
src, dest, scheme = sys.argv[1:4]
report = json.load(open(os.path.join(src, "cockpits_report.json"), encoding="utf-8")) if os.path.exists(os.path.join(src, "cockpits_report.json")) else {}
done = kept = 0
for f in sorted(os.listdir(dest)):
    if not f.endswith("_outside_albedo.png"):
        continue
    stem = f[:-len("_albedo.png")]
    use = os.path.join(src, f"{stem}_{scheme}_albedo.png")
    if not os.path.exists(use):
        # no sheet of its own: the report names what serves this scheme for this part ("as baked" or another scheme)
        import re
        said = str(report.get(stem.replace("ProcAeroParts_", ""), {}).get(scheme, ""))
        m = re.search(r"served by '([^']+)'", said)
        served = m.group(1) if m else None
        use = os.path.join(src, f"{stem}_{served}_albedo.png") if served and served != "as baked" else None
    if use and os.path.exists(use):
        shutil.copyfile(use, os.path.join(dest, f))
        done += 1
    else:
        kept += 1
print(f"paint: {done} outside sheets installed in '{scheme}', {kept} kept as baked (already that colour, or no sheet)")
PYEOF
    # The other five schemes as variants the editor can step through (tools/paint_variants.py has how; Rhen,
    # 2026-11-30: "can you fix the paint scheme switching"). The installed scheme stays the one a new part comes in.
    python "$REPO/tools/paint_variants.py" "$DEST" "$REPO/blender/paint_schemes" "$SCHEME" "$STAGE/Textures" "$MSTAGE/Textures"
    # kite is retired (Rhen, 2026-12-08): its parts stay for old saves, in the default paint, out of the editor
    python "$REPO/tools/retire_scheme.py" kite "$DEST"
fi

# the test craft (tools/make_cockpit_testcraft.py) into the vehicle library
for craft in "$REPO"/tools/testcraft/CockpitTest_*/ "$REPO"/tools/testcraft/ModuleTest_*/; do
    [[ -d "$craft" ]] || continue
    name="$(basename "$craft")"
    mkdir -p "$USERDIR/Vehicles/$name"
    cp "$craft"/* "$USERDIR/Vehicles/$name/"
done

if ! grep -q "id = \"$ID\"" "$MANIFEST"; then
    printf '\n[[mods]]\nid = "%s"\nenabled = true\n' "$ID" >> "$MANIFEST"
    echo "enabled $ID in $MANIFEST"
fi
# The textures go to the game as compressed KTX2, as the stock parts' are: a PNG is held uncompressed, four times
# the video memory and program memory (KSA_Modding/CLAUDE.md, "Measuring what the mods cost"). The PNGs in the
# project stay as they are; this changes the installed copy only. Set KEEP_PNG=1 to install the PNGs as they are.
if [[ -z "${KEEP_PNG:-}" ]]; then
    python "$REPO/../scripts/compress_textures.py" "$DEST"
fi
echo "deployed to $DEST ($(du -sh "$DEST" | cut -f1))"
