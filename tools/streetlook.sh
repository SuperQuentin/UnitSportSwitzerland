#!/usr/bin/env bash
# Street look audit (#2321, street life S12, docs/notes/world/street-look-audit.md): the same street-level
# views of the four place types (city, small town, village, mountain village), by day and by night, so every
# street-life phase can be judged against the one before it.
#
#   tools/streetlook.sh <out_dir> [spot ...]     e.g. tools/streetlook.sh E:/UnitSportSwitzerland/streetlook/main-0aee348
#
# One launch per turn, going from spot to spot (the queue's "at E,N" lines, #2716: starting the game is most of a
# picture's time), Cartoon, 2027-07-15, occasions off, clear weather, --rings 3,
# every system on (walkers and traffic included: the audit judges what a player sees). Each spot takes the eye
# views (1.7 m over the ground) at 11:00, then a few spots a first-floor view (4.5 m), then the same at 21:30.
# Writes <out_dir>/<spot>-{day,night}[-high].png, turn-<n>.log, and sheet-day.png / sheet-night.png (a contact
# sheet of every view, with Python and Pillow). Env:
#   CHUNKS   the real terrain (D:/UnitSportSwitzerland/terrain_chunks)
#   GODOT    the Godot executable (as tools/test.sh)
#   SETTLE   least settle per view, s (8; each view also waits for its tiles, src/Core/ShotRunner.cs). 15, 8 and 4
#            gave the same 40 pictures with no walkers and no traffic: 4 is enough for an empty street (#2716)
#   SIZE     the window (1600x900)
#   PLAYER   the player's settings on top of the test profile (--walkers 120 --traffic 35 --detail high ...)
#   FRAME    the world: earth (the default, the game's own: the region's cube leaves) or flat (the LV95 tiles, for a rollback
#            or a pair with shots taken before Dec 23 2026, #2676)
#   LEAVES   the region's cube leaves (FRAME=earth; D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube, as the other
#            earth checks; LEAVES=auto: the game's own search, next to CHUNKS)
#   PER_SPOT 1: one launch per spot (<spot>.log), to compare with a launch that travels
#   ARGS     more game arguments
# Heavy: 9 min for 17 spots on an idle machine (Dec 24 2026; 12.5 min at SETTLE=15). Runs in turns of the machine-wide guard (tools/lib/guard.sh), 6 spots a
# turn, each launch waiting for GUARD_NEED_MB (5000 by default here) free; a launch the guard turned away (75) is taken
# again in a new turn. A launch that ended early keeps the spots it finished: the one it stopped at gets one more go if the
# guard killed it at the RAM floor (137), the ones behind it go to the next turn. A fresh, quiet user:// in <out_dir>/userdata.
set -uo pipefail
cd "$(dirname "$0")/.."
. tools/lib/guard.sh
out=${1:?usage: tools/streetlook.sh <out_dir> [spot ...]}
shift
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
SETTLE=${SETTLE:-8}
# what a player has by default, not the guard's test profile (GameSettings.TestProfile: no walkers, low detail,
# half render scale): the audit judges what a player sees
PLAYER=${PLAYER:---walkers 120 --traffic 35 --detail high --render-scale 1 --aa fxaa}
SIZE=${SIZE:-1600x900}
FRAME=${FRAME:-earth}
case $FRAME in
  # the globe is the far view of the earth world, so it stays on there; over flat tiles it is not needed
  earth)
    LEAVES=${LEAVES:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube}
    WORLD=(--frame earth)
    if [ "$LEAVES" != auto ]; then
      [ -d "$LEAVES" ] || { echo "[streetlook] no leaves at $LEAVES: set LEAVES (or FRAME=flat)"; exit 1; }
      WORLD+=(--leaves "$LEAVES")
    fi ;;
  flat)  WORLD=(--frame flat --globe off) ;;
  *) echo "[streetlook] FRAME is earth or flat, not '$FRAME'"; exit 2 ;;
esac
# a checkout Godot never imported starts and draws, with no font (every shop sign blank) and no imported picture (#2715)
for f in assets/fonts/Saira-Variable.ttf assets/space/mars_2k.jpg; do
  compgen -G ".godot/imported/$(basename $f)-*" > /dev/null && continue
  echo "[streetlook] $PWD was never imported ($f): run '<godot> --headless --import --path .' there first"; exit 1
done
export GUARD_NEED_MB=${GUARD_NEED_MB:-5000}
export GUARD_WHAT=${GUARD_WHAT:-"streetlook: street views, 6 spots a turn (~20 min)"}
if [ -z "${GODOT:-}" ] && _guard_windows; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
GODOT=${GODOT:-godot}

# name  type  E,N (LV95, on the pavement or the lane)  yaw (degrees, 0 north, 90 west: along the street)  high (1: a first-floor view too)
# Picked from S1's settlement map (#2252) on the D: tiles: the densest cells of the type, the street through them.
SPOTS="
ge-oldtown        city      2500531,1117231  -27   0   Geneva Vieille-Ville, Promenade de la Treille / Bourg-de-Four
ge-paquis         city      2500468,1118741  156   1   Geneva Paquis, a block street (18 m back from the lamp by the eye, #3450)
ge-servette       city      2499452,1118551   63   0   Geneva Servette, a main street of shops
ge-eauxvives      city      2501264,1117823  -51   0   Geneva Eaux-Vives, a main street of shops
la-flon           city      2537799,1152496   71   1   Lausanne centre, Flon
la-resid          city      2537092,1151834 -126   0   Lausanne, a residential street west of the station
la-oldtown        city      2537581,1152946  151   0   Lausanne old town, a lane below the cathedral
nyon-grandrue     town      2507756,1137463 -115   1   Nyon old town, Grand-Rue
nyon-gare         town      2507560,1137702   38   0   Nyon, Rue de la Gare
carouge           town      2499851,1115696  -83   0   Carouge centre
lutry             town      2542174,1150446  -34   0   Lutry old town
hermance          village   2507835,1128637  168   0   Hermance (GE), the village core
jussy             village   2509605,1121125  -59   0   Jussy (GE), farming village
cheserex          village   2502840,1140197  138   0   Cheserex (VD), farming village
bretigny          village   2539081,1160631 -133   0   Bretigny-sur-Morrens (VD), farming village
iserables         mountain  2585761,1113850  122   0   Iserables (VS), the main street
iserables-east    mountain  2586891,1113730  121   0   Iserables (VS), the east end
ovronnaz          mountain  2584573,1110525   20   0   La Tzoumaz (VS, Riddes), Rue de la Biole (spot named ovronnaz before Dec 27 2026; kept for the audit history)
ovronnaz-chalets  mountain  2584462,1110464 -139   0   La Tzoumaz (VS, Riddes), Impasse de la Chapelle among the chalets (named as above)
"
mkdir -p "$out"
guard_test_userdata "$out/userdata"
want=" $* "
todo=()
while read -r name type at yaw high rest; do
  [ -z "$name" ] && continue
  [ $# -gt 0 ] && [[ "$want" != *" $name "* ]] && continue
  [ -f "$out/$name-night.png" ] && continue
  todo+=("$name|$at|$yaw|$high")
done <<< "$SPOTS"

shoot() { # log name, then spots "name|E,N|yaw|high": one launch through them all; returns guard_run's code
  local log=$1 q="$out/$1.queue" s name at yaw high t limit
  shift
  : > "$q"
  for s; do
    IFS='|' read -r name at yaw high <<< "$s"
    echo "at $at" >> "$q"
    for t in day night; do
      [ $t = day ] && echo "/time set 11:00" >> "$q" || echo "/time set 21:30" >> "$q"
      # the eye-level night view last: a spot that has it is done
      [ "$high" = 1 ] && [ $t = night ] && echo "0,g4.5,0,-10,$yaw,$SETTLE,$out/$name-$t-high.png" >> "$q"
      echo "0,g1.7,0,-3,$yaw,$SETTLE,$out/$name-$t.png" >> "$q"
      [ "$high" = 1 ] && [ $t = day ] && echo "0,g4.5,0,-10,$yaw,$SETTLE,$out/$name-$t-high.png" >> "$q"
    done
  done
  echo quit >> "$q"
  limit=$((600 + 300 * $#))
  IFS='|' read -r name at yaw high <<< "$1"
  guard_run "$limit" "$out/$log.log" "$GODOT" --resolution "$SIZE" --audio-driver Dummy --path . -- \
    --chunks "$CHUNKS" --at "$at" --origin "$at" "${WORLD[@]}" --nohud --style cartoon \
    --date 2027-07-15 --time 11 --occasion none --weather clear --rings 3 $PLAYER --title "streetlook $log" \
    ${ARGS:-} --shot-queue "$q" < /dev/null
}

# (#2709) is E,N inside the LV95 range of the leaves this log read? A region elsewhere leaves a Swiss spot on generated fill
on_leaves() { # log E,N
  local range e n w s ea no
  range=$(sed -nE 's/.*\[earth\] leaves from LV95 (-?[0-9]+)\/(-?[0-9]+) to (-?[0-9]+)\/(-?[0-9]+).*/\1 \2 \3 \4/p' "$1" | head -1)
  read -r w s ea no <<< "$range"; IFS=, read -r e n <<< "$2"
  [ -n "$no" ] && [ "$e" -ge "$w" ] && [ "$e" -le "$ea" ] && [ "$n" -ge "$s" ] && [ "$n" -le "$no" ]
}

declare -A tried=()
no_ram=0
settle_up() { # log name, launch's exit code, its spots: says what each came to, and leaves in left[] what the next turn takes
  local log=$1 rc=$2 s name at stopped=0
  shift 2
  # an earth world with no leaves draws the bare globe: stop rather than take every spot of it
  if [ "$FRAME" = earth ] && [ $rc != 75 ] && [ $rc != 137 ] && ! grep -q "\[earth\] [1-9][0-9]* leaves from" "$out/$log.log"; then
    echo "[streetlook] $log: no leaves were read ($out/$log.log): set LEAVES"; guard_unlock; exit 1
  fi
  for s; do
    IFS='|' read -r name at _ <<< "$s"
    if [ "$FRAME" = earth ] && [ -f "$out/$name-day.png" ] && ! on_leaves "$out/$log.log" "$at"; then
      echo "[streetlook] $name: FAILED: no real leaf under $at ($(grep -m1 -oE 'leaves from LV95 [^;]*' "$out/$log.log")); its pictures are deleted"
      rm -f "$out/$name-"{day,night}{,-high}.png; continue   # a gap in the contact sheet, not a view of the fill
    fi
    if [ -f "$out/$name-night.png" ]; then echo "[streetlook] $name ok"
    elif [ $rc = 75 ]; then echo "[streetlook] $name: no RAM (exit 75), again next turn"; left+=("$s"); no_ram=1
    elif [ $stopped = 1 ]; then left+=("$s")   # behind the spot it stopped at: not its fault
    elif [ $rc = 137 ] && [ -z "${tried[$name]:-}" ]; then
      echo "[streetlook] $name: no RAM (exit 137), again next turn"; tried[$name]=1; left+=("$s"); stopped=1; no_ram=1
    else echo "[streetlook] $name: exit $rc, no night view ($out/$log.log)"; stopped=1
    fi
  done
}

turn=0
while [ ${#todo[@]} -gt 0 ]; do
  guard_lock 21600 2700 || { echo "[streetlook] no heavy-run slot"; exit 1; }
  # a log per turn, none written over by a rerun into the same folder
  while turn=$((turn + 1)); [ -f "$out/turn-$turn.log" ]; do :; done
  now=("${todo[@]:0:6}")
  left=()
  no_ram=0
  if [ "${PER_SPOT:-0}" = 1 ]; then
    for s in "${now[@]}"; do
      [ $no_ram = 1 ] && { left+=("$s"); continue; }
      shoot "${s%%|*}" "$s"; settle_up "${s%%|*}" $? "$s"
    done
  else
    shoot "turn-$turn" "${now[@]}"; settle_up "turn-$turn" $? "${now[@]}"
  fi
  guard_unlock
  todo=(${left[@]+"${left[@]}"} "${todo[@]:6}")
done

# contact sheets: one per time of day, a row per place type, each view labelled
if command -v python >/dev/null 2>&1; then
  SPOTS="$SPOTS" python - "$out" <<'EOF' || echo "[streetlook] no contact sheet (needs Python with Pillow)"
import sys, os
from PIL import Image, ImageDraw
out = sys.argv[1]
rows = {}
for line in os.environ["SPOTS"].splitlines():
    f = line.split()
    if len(f) >= 5: rows.setdefault(f[1], []).append(f[0])
W, H = 480, 270
for t in ("day", "night"):
    cols = max(len(v) for v in rows.values())
    sheet = Image.new("RGB", (cols * (W + 6), len(rows) * (H + 6)), "white")
    d = ImageDraw.Draw(sheet)
    for r, (kind, names) in enumerate(rows.items()):
        for c, n in enumerate(names):
            x, y, png = c * (W + 6), r * (H + 6), os.path.join(out, f"{n}-{t}.png")
            if os.path.exists(png): sheet.paste(Image.open(png).convert("RGB").resize((W, H)), (x, y))
            d.rectangle((x, y, x + 8 + 7 * len(n), y + 16), fill="black")
            d.text((x + 4, y + 3), n, fill="white")
    sheet.save(os.path.join(out, f"sheet-{t}.png"))
EOF
fi
echo "[streetlook] done: $out"
