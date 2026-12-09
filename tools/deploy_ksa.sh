#!/usr/bin/env bash
#
# Builds the KSA mod (src/ProcAeroParts.Ksa) and installs it into KSA's user mods folder, and makes sure
# the game's manifest enables it. Rhen's Airships deploy, for this mod.
#
#   ./tools/deploy_ksa.sh
#
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
USERDIR="${KSA_USER_DIR:-$USERPROFILE/Documents/My Games/Kitten Space Agency}"
export PATH="$USERPROFILE/.dotnet:$PATH"

if ps -W 2>/dev/null | grep -qiE '[\/](KSA|StarMap)(\.exe)?$'; then
    echo "error: KSA is running; it locks the mod DLL. Close it first." >&2
    exit 1
fi

# The door leaves (src/ProcAeroParts.Ksa/pods.json) are written by tools/export_ksa.py: the hand-made
# fairings' hinges where a gear has a fairing, the catalogue's generated pods otherwise.
[ -f "$REPO/src/ProcAeroParts.Ksa/pods.json" ] || cp "$REPO/blender/out/pods.json" "$REPO/src/ProcAeroParts.Ksa/pods.json"

if ! BUILD_LOG="$(dotnet build "$REPO/src/ProcAeroParts.Ksa/ProcAeroParts.Ksa.csproj" -c Release -v quiet -nologo 2>&1)"; then
    echo "$BUILD_LOG" | grep -E " error " | sort -u >&2
    echo "error: build failed; nothing deployed" >&2
    exit 1
fi
OUT="$REPO/src/ProcAeroParts.Ksa/bin/Release/net10.0"
DEST="$USERDIR/mods/ProcAeroParts"
rm -rf "$DEST"
mkdir -p "$DEST"
cp "$OUT/ProcAeroParts.dll" "$OUT/mod.toml" "$OUT"/ProcAeroParts*.xml "$OUT/parts.json" "$OUT/pods.json" "$OUT/jets.json" "$OUT/jet_intakes.json" "$DEST/"
cp -r "$OUT/Meshes" "$OUT/Textures" "$DEST/"
# The sample aircraft that ship with the mod (craft/, SampleAircraft.cs copies them into the player's library).
cp -r "$REPO/craft" "$DEST/SampleAircraft"

# The in-game test craft (tools/make_testcraft.py) into the vehicle library.
for craft in "$REPO"/tools/testcraft/*/; do
    name="$(basename "$craft")"
    mkdir -p "$USERDIR/Vehicles/$name"
    cp "$craft"/* "$USERDIR/Vehicles/$name/"
done

MANIFEST="$USERDIR/manifest.toml"
if ! grep -q 'id = "ProcAeroParts"' "$MANIFEST"; then
    printf '\n[[mods]]\nid = "ProcAeroParts"\nenabled = true\n' >> "$MANIFEST"
    echo "enabled ProcAeroParts in $MANIFEST"
fi
# The textures go to the game as compressed KTX2, as the stock parts' are: a PNG is held uncompressed, four times
# the video memory and program memory (KSA_Modding/CLAUDE.md, "Measuring what the mods cost"). The PNGs in the
# project stay as they are; this changes the installed copy only. Set KEEP_PNG=1 to install the PNGs as they are.
if [[ -z "${KEEP_PNG:-}" ]]; then
    python "$REPO/../scripts/compress_textures.py" "$DEST"
fi
echo "deployed to $DEST"
