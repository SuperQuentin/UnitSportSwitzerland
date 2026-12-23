#!/usr/bin/env bash
# The airport terminal over loopback (#2579, src/Airports/Building/TerminalNetProbe): a dedicated server on the fixture
# airport and two clients. Each builds the terminal from the airport's network by itself (nothing is sent). A walks from
# the kerb through security to a gate and back; B, in the first hall, must see A's copy inside, on a floor and at the gate,
# and one of the server's bots on a visit of its own. B gets the server's network first and
# reads its own, the same, 15 s later: its terminal must be stood once. No terrain data needed. Output in test_output/terminalnet_*.log.
#   GODOT=<exe> [PORT=] tools/terminalnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" terminalnet
PORT=${PORT:-7874}
WORLD=(--world fixture --chunks fixture:airport --systems airports,physics,network,interiors --traffic 0 --date 2027-07-15 --time 12 --occasion off --infoboardlog)
tc_server 600 120 "$OUT/terminalnet_server.log" --server --port $PORT "${WORLD[@]}" --bots 1 --botsat "${BOT_AT:-2583410,1113185}" --botsindoors --botlog
tc_client 540 "$OUT/terminalnet_A.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name TermA --terminalnet A & A=$!
mkdir -p "$OUT/userdata_terminalnet_B"
( tc_userdata "$OUT/userdata_terminalnet_B"; tc_client 540 "$OUT/terminalnet_B.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name TermB --terminalnet B --terminalbot --terminallate 15 ) & B=$!
wait $A $B
tc_stop
grep -h "\[terminals\]\|\[bots\].*gate\|\[bots\].*visit\|\[bots\].*street" "$OUT/terminalnet_server.log" | grep -v "status" | head -12
grep -h "\[terminalnet" "$OUT/terminalnet_A.log" "$OUT/terminalnet_B.log"
# nothing is sent: all three must have planned the same terminal, to the last bit
plans() { for f in server A B; do grep -aoh "plan [0-9a-f]\{16\}" "$OUT/terminalnet_$f.log" | sort -u | sed "s/^/$f /"; done; }
if [ "$(plans | wc -l)" = 3 ] && [ "$(plans | cut -d' ' -f3 | sort -u | wc -l)" = 1 ]; then echo "[terminalnetcheck] ok   the same plan on the server and both clients"
else echo "[terminalnetcheck] FAIL the plans differ or are missing:"; plans; echo "[terminalnetcheck] RESULT: FAILED"; exit 1; fi
if [ "$(grep -ac "\[terminals\].* stands:" "$OUT/terminalnet_B.log")" != 1 ]; then echo "[terminalnetcheck] FAIL B did not stand its terminal once"; echo "[terminalnetcheck] RESULT: FAILED"; exit 1; fi
# the boards and the loudspeakers (#2608): at the same instant all three say the same, and the clients have drawn them
if awk '
  /^\[infoboard\]/ { k = $2 " " $3; if (!((FILENAME, k) in had)) { had[FILENAME, k] = 1; n[k]++; if (!(k in first)) first[k] = $4; else if (first[k] != $4) bad++ } if ($7 > most) most = $7; if (match($0, /drawn [0-9]+/)) { d = substr($0, RSTART + 6, RLENGTH - 6) + 0; if (d > drawn[FILENAME]) drawn[FILENAME] = d } }
  END { for (k in n) if (n[k] == 3) all++; for (f in drawn) if (drawn[f] > 0) with++
    ok = all >= 5 && !bad && most > 5 && with >= 1
    printf "[terminalnetcheck] %s %d instants of boards in all three, %d differ, %d lines at most, drawn on %d clients\n", ok ? "ok  " : "FAIL", all, bad, most, with; exit !ok }' \
  "$OUT/terminalnet_server.log" "$OUT/terminalnet_A.log" "$OUT/terminalnet_B.log"; then :
else echo "[terminalnetcheck] RESULT: FAILED"; exit 1; fi
if tc_ok 2 "$OUT/terminalnet_A.log" "$OUT/terminalnet_B.log"; then echo "[terminalnetcheck] RESULT: ok"; exit 0; fi
echo "[terminalnetcheck] RESULT: FAILED (see $OUT/terminalnet_*.log)"; exit 1
