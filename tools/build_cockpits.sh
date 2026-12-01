#!/usr/bin/env bash
# The whole cockpit pipeline, start to finish (docs/parts/22_cockpits.md):
#
#     bash tools/build_cockpits.sh            build, unwrap, bake, assemble, export, part files
#     bash tools/build_cockpits.sh --from uv  start at a later step: build, uv, bake, assemble, export
#
# With PROCAERO_SET set to one module's letter (docs/parts/23_modules.md, blender/cockpit_set.py) the same
# steps run for that module alone, in files of its own; tools/build_modules.sh does that for a list of them.
#
# Nothing here touches the graphics card (the bake runs on the processor, the cockpits side by
# side) and nothing here touches the mod: the results are staged in blender/out/cockpits/ (modules:
# blender/out/modules/). Putting them in the mod is a separate, deliberate step:
#
#     blender -b blender/Cockpits_game_baked.blend --python blender/export_cockpits.py -- --install
#     python tools/gen_cockpit_xml.py --install
set -u
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BL="${BLENDER:-/c/Program Files (x86)/Steam/steamapps/common/Blender/blender.exe}"
cd "$HERE/blender" || exit 1
SET="${PROCAERO_SET:-}"
if [ -z "$SET" ]; then STEM=Cockpits; BD=bake_cockpits; LETTERS="A B C D E G"; THREADS=6
else STEM="Module_$SET"; BD=bake_modules; LETTERS="$SET"; THREADS=20; fi
# BAKE_THREADS=12 bash tools/build_modules.sh ...  when the machine is in use for something else (a game is open)
THREADS="${BAKE_THREADS:-$THREADS}"
mkdir -p "$BD"
steps=(build uv bake assemble export)
from=build
[ "${1:-}" = "--from" ] && from="$2"
run=0
for s in "${steps[@]}"; do
  [ "$s" = "$from" ] && run=1
  [ $run = 1 ] || continue
  echo "== $s"
  case $s in
    build)
      "$BL" -b --factory-startup --python build_cockpits.py -- > "$BD/build$SET.log" 2>&1
      grep -E "^\[cockpits\]" "$BD/build$SET.log" | cut -c1-160
      grep -qE "Traceback|Error:" "$BD/build$SET.log" && { echo "build failed, see blender/$BD/build$SET.log"; exit 1; } ;;
    uv)
      # no --factory-startup: UVPackmaster is an add-on
      "$BL" -b "${STEM}_design.blend" --python uv_cockpits.py -- > "$BD/uv$SET.log" 2>&1
      grep -E "^\[uv\] ._" "$BD/uv$SET.log" | sed 's/.packer.: "[^"]*", //' | cut -c1-200
      grep -q "^uv: " "$BD/uv$SET.log" || { echo "unwrap failed, see blender/$BD/uv$SET.log"; exit 1; } ;;
    bake)
      for X in $LETTERS; do
        "$BL" -b --factory-startup "${STEM}_game_uv.blend" --python bake_cockpits.py -- $X --threads $THREADS > "$BD/bake_$X.log" 2>&1 &
      done
      wait
      for X in $LETTERS; do grep -hE "^\[bake\] ._[a-z]+ \{" "$BD/bake_$X.log" | cut -c1-260; done
      for X in $LETTERS; do grep -q "^bake: " "$BD/bake_$X.log" || { echo "bake of $X failed, see blender/$BD/bake_$X.log"; exit 1; }; done ;;
    assemble)
      "$BL" -b --factory-startup "${STEM}_game_uv.blend" --python bake_cockpits.py -- --assemble 2>&1 | grep -E "^bake:|Traceback|Error:" ;;
    export)
      "$BL" -b --factory-startup "${STEM}_game_baked.blend" --python export_cockpits.py 2>&1 | grep -E "^export:|Traceback|Error|RuntimeError"
      [ -z "$SET" ] && python "$HERE/tools/gen_cockpit_xml.py"
      # the texels no bake ray reached (a few on a thin post or at a corner): from their neighbours, every map
      python "$HERE/tools/fill_bake_holes.py" | tail -4 ;;
  esac
done
exit 0
