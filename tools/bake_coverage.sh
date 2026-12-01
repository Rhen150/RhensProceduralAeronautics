#!/usr/bin/env bash
# What the bakes did not reach (blender/bake_coverage.py has the why and the colours):
#
#     bash tools/bake_coverage.sh                 all 22 parts, then the scene to look at
#     bash tools/bake_coverage.sh A D H           these parts only, then the scene with all that have been checked
#     bash tools/bake_coverage.sh --scene-only    the scene from the numbers already on disk
#     COVERAGE_BLEND=Bake_coverage_v2.blend bash tools/bake_coverage.sh ...     another name for the scene
#
# Reads the pipeline's <STEM>_game_uv.blend files and bake folders, changes none of them. Processor only.
# Writes blender/bake_cockpits/coverage/, blender/bake_modules/coverage/ and blender/<COVERAGE_BLEND>.
set -u
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BL="${BLENDER:-/c/Program Files (x86)/Steam/steamapps/common/Blender/blender.exe}"
OUT="${COVERAGE_BLEND:-Bake_coverage_v1.blend}"
cd "$HERE/blender" || exit 1
COCKPITS="A B C D E G"
MODULES="K L M N O P S T Q R H F I J"
want="$*"
[ "$want" = "--scene-only" ] && want="none"
[ -z "$want" ] && want="$COCKPITS $MODULES"
ck=""; md=""
for X in $want; do
  case " $COCKPITS " in *" $X "*) ck="$ck $X";; esac
  case " $MODULES " in *" $X "*) md="$md $X";; esac
done
mkdir -p bake_cockpits/coverage bake_modules/coverage
if [ -n "$ck" ]; then
  ( env -u PROCAERO_SET "$BL" -b --factory-startup Cockpits_game_uv.blend --python bake_coverage.py -- $ck --threads 10 > bake_cockpits/coverage/run.log 2>&1 ) &
fi
for X in $md; do
  PROCAERO_SET="$X" "$BL" -b --factory-startup "Module_${X}_game_uv.blend" --python bake_coverage.py -- "$X" --threads 10 > "bake_modules/coverage/run_$X.log" 2>&1
  grep -q "^coverage: " "bake_modules/coverage/run_$X.log" || echo "coverage of $X FAILED, see blender/bake_modules/coverage/run_$X.log"
done
wait
[ -n "$ck" ] && { grep -q "^coverage: " bake_cockpits/coverage/run.log || echo "coverage of the cockpits FAILED, see blender/bake_cockpits/coverage/run.log"; }
env -u PROCAERO_SET "$BL" -b --factory-startup --python bake_coverage.py -- --overview "$OUT" 2>&1 | grep -E "^coverage:|Traceback|Error|no coverage"
python "$HERE/tools/coverage_report.py"
