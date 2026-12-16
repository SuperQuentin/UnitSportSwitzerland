#!/usr/bin/env bash
# A dedicated server honours its command line's settings (#2478, GameSettings.LoadServer): before it, a server never read
# them and `--time 12` started the world's clock at 10:00, 24 min a day. Two headless servers on the junction fixture, no
# client: one with `--time 12` must log "the world's clock starts at 12:00, stopped" (the fixed hour of a shot, as on a
# client), one without must keep the code defaults ("10:00, 24 min a day"; never the machine's settings.json). ~30 s.
#   GODOT=<exe> [PORT=] tools/servertimecheck.sh
. "$(dirname "$0")/lib/twoclient.sh" servertime
PORT=${PORT:-7893}
WORLD=(--world fixture --chunks fixture:junction --date 2027-07-15 --systems network)
fail=

# one server: its clock line, then stopped
clock_of() {
  local log=$1; shift
  tc_server 180 120 "$log" --server --port $PORT "${WORLD[@]}" "$@" || { echo "[servertimecheck] the server did not start ($log)"; return 1; }
  for _ in $(seq 1 150); do grep -q "the world's clock starts at" "$log" && break; guard_nap 0.2; done
  tc_stop
  grep -m1 -o "the world's clock starts at .*" "$log"
}

fixed=$(clock_of "$OUT/servertime_fixed.log" --time 12)
echo "[servertimecheck] --time 12: ${fixed:-no clock line}"
case "$fixed" in *"starts at 12:00, stopped"*) ;; *) fail="--time 12 gave '${fixed:-nothing}'";; esac

plain=$(clock_of "$OUT/servertime_default.log")
echo "[servertimecheck] no --time: ${plain:-no clock line}"
case "$plain" in *"starts at 10:00, 24 min a day"*) ;; *) fail="${fail:+$fail; }no --time gave '${plain:-nothing}'";; esac

if [ -n "$fail" ]; then echo "[servertimecheck] RESULT: FAILED ($fail; see $OUT/servertime_*.log)"; exit 1; fi
echo "[servertimecheck] RESULT: ok (--time 12 starts the server's clock at 12:00, stopped; the default 10:00, 24 min a day)"
exit 0
