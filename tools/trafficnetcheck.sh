#!/usr/bin/env bash
# The server's traffic as two clients draw it (#2062 P3, src/World/TrafficNet.cs, TrafficView.cs, TrafficNetCheck.cs): a
# server with --servertraffic on the junction fixture, clients A and B on it. The server logs where its cars truly are, each
# client where it draws them; tools/trafficnetcheck.py pairs them: drawn within 0.5 m of the truth (95 %), A's and B's copies
# of the same car within 0.5 m of each other. Also the bytes a second each client received.
#   tools/trafficnetcheck.sh
#   BUS=1 [BUS_SECONDS=420] tools/trafficnetcheck.sh   with the fixture's bus line: also each bus's doors drawn open and shut within
#                                                     1 s of the server's, A's within 0.5 s of B's (#2062 P6)
#   TRAM=1 CHUNKS=<tiles with leaves> [TRANSIT=<dir of transit_lines.json>] [TRAM_AT=E,N] [TRAM_SECONDS=420] tools/trafficnetcheck.sh
#                                                     the server's trams (#2062 P4) on real tiles with tram lines (no fixture has
#                                                     tracks), the same bars, the timetabled trams' doors too
#   SERVER_ARGS="--traffic 70"                       more server arguments (#2717: the cars at a count)
#   REAL=1 CHUNKS=<tiles> [LEAVES=<leaf dir>] [TRANSIT=..] [TRAM_AT=..] [TRAM_SECONDS=..] tools/trafficnetcheck.sh
#                                                     the same on any real region, trams or not: every car and timetabled bus
#                                                     graded (#2239: London, Ontario's cars and LTC buses, LEAVES its region);
#                                                     real roads' bars: 95 % within 0.8 m, worst 4 m (#2351), doors only if a
#                                                     bus or tram passed near
# (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" trafficnet
PORT=${PORT:-7874}
WORLD=(--world fixture --chunks fixture:junction --date 2027-07-15 --systems network,physics,traffic)
# BUS=1: the fixture's timetabled bus line too (#2062 P6), the clients 420 s for a trip to pass its stops
CT=240
# (--noknock: the fixture run's knock and parked car (#2211) only, never with buses or trams)
if [ -n "${BUS:-}" ]; then WORLD+=(--busline fixture --noknock); CT=$((240 + ${BUS_SECONDS:-420})); fi
if [ -n "${TRAM:-}${REAL:-}" ]; then
  if [ -z "${CHUNKS:-}" ]; then echo "[trafficnet] RESULT: FAILED (TRAM=1 or REAL=1 needs CHUNKS=<tiles>)"; exit 1; fi
  # central Geneva by default (trams 12, 15, 17, 18); the clients' own trams stop with the server's first packet. The server's
  # traffic runs on the leaves (the earth frame, CHUNKS' _cube sibling or --leaves), never on --frame flat
  WORLD=(--globe off --chunks "$CHUNKS" --at "${TRAM_AT:-2500100,1117500}" --date 2027-07-15 --time 12 --noknock)
  [ -n "${TRANSIT:-}" ] && WORLD+=(--transit-dir "$TRANSIT")
  [ -n "${LEAVES:-}" ] && WORLD+=(--frame earth --leaves "$LEAVES")
  # the server the ground and the traffic; the clients only draw what it sends (three Geneva worlds overrun a 16 GB PC)
  # --seconds: the clients' run from their first cars; the server's outlasts them (it ends once both have left)
  SERVER_SYSTEMS=(--systems network,physics,terrain,traffic --serverstats --seconds $((${TRAM_SECONDS:-420} + 200)))
  CLIENT_SYSTEMS=(--systems network,traffic --seconds "${TRAM_SECONDS:-420}")
  CT=$((300 + ${TRAM_SECONDS:-420}))
fi
LISTEN=120; [ -n "${TRAM:-}${REAL:-}" ] && LISTEN=240
tc_server $((CT + 60)) $LISTEN "$OUT/trafficnet_server.log" --server --port $PORT "${WORLD[@]}" ${SERVER_SYSTEMS[@]+"${SERVER_SYSTEMS[@]}"} --servertraffic --trafficnetcheck server ${SERVER_ARGS:-}
tc_client $CT "$OUT/trafficnet_A.log" --connect 127.0.0.1:$PORT --name A "${WORLD[@]}" ${CLIENT_SYSTEMS[@]+"${CLIENT_SYSTEMS[@]}"} --trafficnetcheck a &
A=$!
sleep 6
tc_client $CT "$OUT/trafficnet_B.log" --connect 127.0.0.1:$PORT --name B "${WORLD[@]}" ${CLIENT_SYSTEMS[@]+"${CLIENT_SYSTEMS[@]}"} --trafficnetcheck b
wait $A
tc_stop
grep -ah "\[servertraffic\]" "$OUT/trafficnet_server.log" | tail -3
grep -ah "\[servertraffic\] .*bus lines" "$OUT/trafficnet_server.log" | head -1
grep -ah "\[trafficnetcheck [ab]\] \(RESULT\|bytes\|.*door\)" "$OUT/trafficnet_A.log" "$OUT/trafficnet_B.log"
# the fixture run (#2062 P5): the server's cars stop short of a parked car
PARK=ok
if [ -z "${TRAM:-}${BUS:-}${REAL:-}" ]; then
  grep -ah "\[trafficnetcheck server\] park:" "$OUT/trafficnet_server.log"
  grep -aq "\[trafficnetcheck server\] park: ok" "$OUT/trafficnet_server.log" || PARK=
fi
if [ -n "$PARK" ] && tc_ok 2 "$OUT/trafficnet_A.log" "$OUT/trafficnet_B.log" \
   && python tools/trafficnetcheck.py "$OUT/trafficnet_server.log" "$OUT/trafficnet_A.log" "$OUT/trafficnet_B.log" ${REAL:+--real}; then
  echo "[trafficnetcheck] RESULT: ok"; exit 0
fi
echo "[trafficnetcheck] RESULT: FAILED (see $OUT/trafficnet_*.log)"; exit 1
