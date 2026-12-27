#!/usr/bin/env bash
# Checks once a minute whether the person's video game is over, and ends when it is (#2611). A Claude session that was
# refused a launch runs this as a background command: its end wakes the session, which starts its own work again.
# Reads the gaming guard's state file only; no state, or one the service left behind, counts as no game.
state="${GAMING_GUARD_DIR:-$HOME/.unitsport-gaming-guard}/state"

playing() {
  local k v beat=0 game=
  while IFS='=' read -r k v; do
    case $k in beat) beat=${v%%.*} ;; game) game=$v ;; esac
  done 2>/dev/null < "$state"
  [ -n "$game" ] && [ $(( $(date +%s) - beat )) -le 60 ]
}

# twice in a row: a game that restarts itself, or a state file just being replaced, is not the end
while playing || { sleep "${GAMING_GUARD_RECHECK:-5}"; playing; }; do sleep "${GAMING_GUARD_POLL:-60}"; done
echo "[guard] the video game is over: start again what was refused or stopped, and only that. If it is refused again, run this wait again."
