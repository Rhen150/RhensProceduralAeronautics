#!/usr/bin/env bash
# The modules (docs/parts/23_modules.md): each letter given goes through the cockpit pipeline alone, in
# files of its own, one after the other; then the part files and the checks for every module exported so far.
#
#     bash tools/build_modules.sh K L             frames, start to finish
#     bash tools/build_modules.sh --from uv K     one module, from a later step (build, uv, bake, assemble, export)
#
# Nothing here touches the cockpits' files, the graphics card or the mod. Results: blender/out/modules/.
set -u
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
from=()
[ "${1:-}" = "--from" ] && { from=(--from "$2"); shift 2; }
for X in "$@"; do
  echo "==== module $X"
  PROCAERO_SET="$X" bash "$HERE/tools/build_cockpits.sh" "${from[@]}" || { echo "module $X stopped"; exit 1; }
done
PROCAERO_SET=modules python "$HERE/tools/gen_cockpit_xml.py" && PROCAERO_SET=modules python "$HERE/tools/check_cockpits.py"
