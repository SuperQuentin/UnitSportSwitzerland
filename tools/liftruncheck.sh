#!/usr/bin/env bash
# One player runs a lift and the others see it (#3383, src/World/Ropeways/LiftRunProbe): a dedicated server and three
# clients on the fun fixture course's chairlift, no terrain data. C closes the lift from its control cabin while W rides
# it: W still reaches the top, then the lift stands. L joins only then and must see it closed, stopped and empty, every
# chair where the others have it. C opens it again. The ride and the emptying run at /speed 4.
#   GODOT=<exe> [PORT=] tools/liftruncheck.sh
. "$(dirname "$0")/lib/twoclient.sh" liftrun
PORT=${PORT:-7893}
WORLD=(--world fixture --chunks fixture:fun --systems lifts,physics,network --traffic 0)
tc_server 560 120 "$OUT/liftrun_server.log" --server --port $PORT --admin-password lift "${WORLD[@]}"
one() { # role
  mkdir -p "$OUT/userdata_liftrun_$1"
  ( tc_userdata "$OUT/userdata_liftrun_$1"; tc_client 520 "$OUT/liftrun_$1.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name "Lift$1" --liftrun "$1" --checkspeed 4 )
}
for r in C W L; do : > "$OUT/liftrun_$r.log"; done
one C & C=$!
# a client needs 2.8 GB while it loads and 1.9 after: one at a time
until grep -q "C stands at the station" "$OUT/liftrun_C.log" || ! kill -0 $C 2>/dev/null; do sleep 0.5; done
one W & W=$!
# L joins once the lift stands, or never when C has ended before that
until grep -q "\] stopped at" "$OUT/liftrun_C.log" || ! kill -0 $C 2>/dev/null; do sleep 0.5; done
if grep -q "\] stopped at" "$OUT/liftrun_C.log"; then one L & L=$!; wait $L; fi
wait $C $W
tc_stop
grep -h "\[liftrun" "$OUT"/liftrun_[CWL].log
if tc_ok 3 "$OUT"/liftrun_[CWL].log; then echo "[liftruncheck] RESULT: ok"; exit 0; fi
echo "[liftruncheck] RESULT: FAILED (see $OUT/liftrun_*.log)"; exit 1
