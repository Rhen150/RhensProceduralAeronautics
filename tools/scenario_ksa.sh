#!/usr/bin/env bash
#
# Runs the in-game gear test unattended (GearScenario.cs) and exits 0 on PASS, 1 on FAIL or TIMEOUT.
# The owner's Airships scenario.sh, for this mod. KSA takes over the screen: ask the owner first.
#
#   ./tools/scenario_ksa.sh                 # GearPodTest1 by LC-39A: drop, retract, extend
#   ./tools/scenario_ksa.sh GearPodTest1 --no-deploy
#   ./tools/scenario_ksa.sh GearPodTest2 roll      # steerable nose: drop, tow, coast, brake, steer
#   ./tools/scenario_ksa.sh GearPodTest1 --keep    # leave KSA running afterwards, for the owner to look
#
# Several tests in one launch (each launch takes the owner's screen and slows the PC: batch them):
#   ./tools/scenario_ksa.sh batch JetFlyerTest_turbojet:jets JetFlyerTest_bigjet:jets JetFlyerTest_turbofan:fly
# Each is Craft:mode, run one after another at GEAR_LOCATION; the verdict is PASS only if every one passed.
#
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
USERDIR="${KSA_USER_DIR:-$USERPROFILE/Documents/My Games/Kitten Space Agency}"
STARMAP_DIR="${STARMAP_DIR:-$USERPROFILE/Tools/StarMap}"
CRAFT="${1:-GearPodTest1}"
MODE="full"
[[ "${2:-}" == "roll" ]] && MODE="roll"
[[ "${2:-}" == "seam" ]] && MODE="seam"
[[ "${2:-}" == "belly" ]] && MODE="belly"    # gear up on the ground: comes down on belly and wings
[[ "${2:-}" == "edit" ]] && MODE="edit"      # only open the vehicle editor with the craft loaded
[[ "${2:-}" == "attach" ]] && MODE="attach"  # in the editor: an intake and duct put on a loose engine's front the way the mod's window does it, and checked
[[ "${2:-}" == "warp" ]] && MODE="warp"      # stood on its gear through a time warp: 4x, 10x, 4x, then normal speed, and it must not sink or jump
[[ "${2:-}" == "ducts" ]] && MODE="ducts"    # a procedural duct reshaped in place through eight shapes, each checked and photographed
[[ "${2:-}" == "jets" ]] && MODE="jets"      # jet engines held on the runway and taken through thin air, Mach 1.6 and the edge of space
[[ "${2:-}" == "look" ]] && MODE="look"      # pictures of the first jet engine aboard from four sides, closed and opened (exports/screenshots)
[[ "${2:-}" == "spawn" ]] && MODE="spawn"    # only put the craft there, for the owner to fly
[[ "${2:-}" == "glimit" ]] && MODE="glimit"  # the flight, and twenty seconds in the stick held all the way back with the G limiter at 3 g: the wings must stay under it
[[ "${2:-}" == "wobble" ]] && MODE="wobble"  # the flight, then the stability assist's two loops turned down and up in turn and the craft's swinging measured in each
[[ "${2:-}" == "pulse" ]] && MODE="pulse"    # the flight, then the stick pushed for half a second on each axis and let go, under the first stability assist and the smooth one: the bounce and the swinging after
[[ "${2:-}" == "trail" ]] && MODE="trail"    # the flight, then every jet made to leave a contrail for fifteen seconds and a picture taken of it (exports/screenshots)
[[ "${2:-}" == "autoland" ]] && MODE="autoland"  # the take-off and a climb to 1500 m, then the automatic landing (AutoLand) back onto the strip: passes when the craft stands still on it, whole
[[ "${2:-}" == "catland" ]] && MODE="catland"  # with GEAR_LOCATION="site:Kilimanjaro_Catapult": a ride off the launch catapult, then the automatic landing back onto the runway beside it (GEAR_FUEL, GEAR_OXYGEN: the shares of its saved fuel and oxygen it is given, 0 to 1)
[[ "${2:-}" == "catapult" ]] && MODE="catapult"  # with GEAR_LOCATION="site:Kilimanjaro_Catapult": a ride off the launch catapult (the LaunchCatapult mod), engines lit at the release, and four minutes of climb flown and logged
[[ "${2:-}" == "flight" ]] && MODE="flight"  # the take-off, then two and a half minutes of climb with the nose held: height, speed, thrust and fuel logged
[[ "${2:-}" == "fly" ]] && MODE="fly"        # engines on, pull up at speed, watched until it is airborne      # a long straight run under tow, watched for breakage
BATCH=()
if [[ "${1:-}" == "batch" ]]; then
    for a in "${@:2}"; do [[ "$a" == --* ]] || BATCH+=("$a"); done
    (( ${#BATCH[@]} > 0 )) || { echo "batch: give at least one Craft:mode" >&2; exit 1; }
    CRAFT="${BATCH[0]%%:*}"
fi
DEPLOY=1
KEEP=0
for a in "$@"; do
    [[ "$a" == "--no-deploy" ]] && DEPLOY=0
    [[ "$a" == "--keep" ]] && KEEP=1
done
# Kennedy's Shuttle Landing Facility runway: open, flat ground with nothing to roll into for the braking
# check (by LC-39A the craft rolled into the pad). The springs read the height map.
LOCATION="${GEAR_LOCATION:-28.6150,-80.6945}"
TIMEOUT="${GEAR_TIMEOUT:-300}"
(( ${#BATCH[@]} > 1 )) && TIMEOUT=$(( TIMEOUT + 120 * (${#BATCH[@]} - 1) ))
LOG="$USERDIR/logs/ProcAeroParts.log"
SETTINGS="$USERDIR/settings.toml"
BACKUP="$(mktemp)"

if ps -W 2>/dev/null | grep -qiE '[\/](KSA|StarMap)(\.exe)?$'; then
    echo "error: KSA is already running; refusing to kill somebody's session." >&2
    exit 1
fi
(( DEPLOY )) && "$REPO/tools/deploy_ksa.sh"

cp "$SETTINGS" "$BACKUP"
MYPID=""
restore_settings() {
    [[ -f "$BACKUP" ]] || return 0
    cp "$BACKUP" "$SETTINGS"
    rm -f "$BACKUP"
}
cleanup() {
    # --keep: the game stays up. It has read its settings already, so they can go back now.
    # Only the game this script started is closed, by its process id, never every KSA there is: the owner
    # may have started a session of their own while a test ran (2026-11-25: asked for discretion between
    # "a user session and an automated session" after losing a build). No id, nothing is closed.
    if (( ! KEEP )) && [[ -n "$MYPID" ]]; then
        taskkill //PID "$MYPID" //T //F >/dev/null 2>&1 || true
        sleep 2
    fi
    restore_settings
}
trap cleanup EXIT

sed -i -e 's/^vsync = true/vsync = false/' -e 's/^welcomePopup = true/welcomePopup = false/' -e 's/^checkForUpdates = true/checkForUpdates = false/' "$SETTINGS"
# A test run is silent (owner, 2026-11-24: "can you mute KSA for now?"): the game's own master volume, for this
# launch only. The settings file goes back as it was afterwards. With --keep the owner is about to fly it: sound stays.
(( KEEP )) || sed -i -e 's/^masterVolume = .*/masterVolume = 0/' "$SETTINGS"
# A test launch is small and light (owner, 2026-11-25: "when you launch KSA it's super slow"). The game takes
# 12 GB of the graphics card at the owner's full-screen settings, and with Unreal, SketchUp, Blender and
# Discord open the card's 24 GB was full: the game ran at a quarter speed. For this launch only: a
# 1920 x 1080 window in the screen's corner and the three big shadow maps at a quarter of their size.
# GEAR_FULL=1 keeps the owner's own display settings (for pictures at full size). --keep keeps them too.
if (( ! KEEP )) && [[ "${GEAR_FULL:-0}" != "1" ]]; then
    sed -i -e 's/^width = .*/width = 1920/' -e 's/^height = .*/height = 1080/' -e 's/^mode = "Borderless"/mode = "Windowed"/' \
           -e 's/^terrainShadowMapSize = .*/terrainShadowMapSize = 2048/' -e 's/^cascadedShadowMapSize = .*/cascadedShadowMapSize = 2048/' \
           -e 's/^LightAtlasShadowMapSize = .*/LightAtlasShadowMapSize = 2048/' "$SETTINGS"
fi
command -v nvidia-smi >/dev/null 2>&1 && echo "graphics card before the launch: $(nvidia-smi --query-gpu=memory.used,memory.total --format=csv,noheader | head -1) in use"
if (( ${#BATCH[@]} > 0 )); then
    : > "$USERDIR/logs/procaeroparts_scenario.txt"
    for b in "${BATCH[@]}"; do echo "${b%%:*} $LOCATION ${b#*:}" >> "$USERDIR/logs/procaeroparts_scenario.txt"; done
else
    echo "$CRAFT $LOCATION $MODE" > "$USERDIR/logs/procaeroparts_scenario.txt"
fi
rm -f "$LOG"
echo "launching $STARMAP_DIR/StarMap.exe: ${BATCH[*]:-$CRAFT} at $LOCATION"
( cd "$STARMAP_DIR" && ./StarMap.exe >/dev/null 2>&1 & )
# the id of the game just started: there was none a moment ago (checked above), so the first one seen is it
for _ in 1 2 3 4 5 6 7 8 9 10; do
    MYPID="$(tasklist //FI "IMAGENAME eq StarMap.exe" //FO CSV //NH 2>/dev/null | grep -i '^"StarMap.exe"' | head -1 | cut -d, -f2 | tr -d '"')"
    [[ -n "$MYPID" ]] && break
    sleep 1
done
echo "started as process ${MYPID:-unknown}"

start=$(date +%s)
verdict=TIMEOUT
while (( $(date +%s) - start < TIMEOUT )); do
    sleep 3
    [[ -f "$LOG" ]] || continue
    # The mod's log is there, so the game has read its settings: the owner's own go back at once, not at
    # the end, so that a game they start meanwhile is not small and silent.
    restore_settings
    if grep -q "SCENARIO END" "$LOG"; then
        grep -q "SCENARIO PASS [a-z]" "$LOG" && ! grep -q "SCENARIO FAIL" "$LOG" && verdict=PASS || verdict=FAIL
        break
    fi
done
grep -E "SCENARIO|ERROR|patched|gear " "$LOG" 2>/dev/null || echo "(no mod log at $LOG)"
if grep -qE "patch .* failed|loading failed" "$LOG" 2>/dev/null; then
    echo "a mod hook failed to install; see $LOG" >&2
    verdict=FAIL
fi
echo "VERDICT $verdict"
[[ "$verdict" == PASS ]]
