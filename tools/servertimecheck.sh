#!/usr/bin/env bash
# A dedicated server honours its command line's settings (#2478, GameSettings.LoadServer): before it, a server never read
# them and `--time 12` started the world's clock at 10:00, 24 min a day. Two headless servers on the junction fixture, no
# client: one with `--time 12` must log "the world's clock starts at 12:00, stopped" (the fixed hour of a shot, as on a
# client), one without must keep the code defaults ("10:00, 24 min a day"; never the machine's settings.json). ~1 min.
#   GODOT=<exe> [PORT=] tools/servertimecheck.sh
. "$(dirname "$0")/lib/twoclient.sh" servertime
PORT=${PORT:-7893}
WORLD=(--world fixture --chunks fixture:junction --date 2027-07-15 --occasion none --systems network)
fail=

# one server (never inside $(...): the subshell would wait on the server and run twoclient's EXIT trap): its clock line in CLOCK
clock_of() {
  local log=$1; shift
  CLOCK=
  if tc_server 300 240 "$log" --server --port $PORT "${WORLD[@]}" "$@"; then
    for _ in $(seq 1 150); do grep -q "the world's clock starts at" "$log" && break; guard_nap 0.2; done
  else
    echo "[servertimecheck] the server did not listen ($log)"
  fi
  tc_stop
  CLOCK=$(grep -m1 -o "the world's clock starts at .*" "$log")
}

clock_of "$OUT/servertime_fixed.log" --time 12
echo "[servertimecheck] --time 12: ${CLOCK:-no clock line}"
case "$CLOCK" in *"starts at 12:00, stopped"*) ;; *) fail="--time 12 gave '${CLOCK:-nothing}'";; esac

clock_of "$OUT/servertime_default.log"
echo "[servertimecheck] no --time: ${CLOCK:-no clock line}"
case "$CLOCK" in *"starts at 10:00, 24 min a day"*) ;; *) fail="${fail:+$fail; }no --time gave '${CLOCK:-nothing}'";; esac

clock_of "$OUT/servertime_moving.log" --time 7.5 --daylength 30
echo "[servertimecheck] --time 7.5 --daylength 30: ${CLOCK:-no clock line}"
case "$CLOCK" in *"starts at 07:30, 30 min a day"*) ;; *) fail="${fail:+$fail; }--time 7.5 --daylength 30 gave '${CLOCK:-nothing}'";; esac

if [ -n "$fail" ]; then echo "[servertimecheck] RESULT: FAILED ($fail; see $OUT/servertime_*.log)"; exit 1; fi
echo "[servertimecheck] RESULT: ok (--time 12 starts the server's clock at 12:00, stopped; with --daylength it goes on; the default 10:00, 24 min a day)"
exit 0
