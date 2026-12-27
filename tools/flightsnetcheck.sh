#!/usr/bin/env bash
# The airports' flights over loopback (#2581, src/Airports/Flights/FlightsNetProbe): a dedicated server, client A, client B who
# joins later and an offline game each write a hash of every airport's boards at the same instants: they must be equal.
#   real  the real clock, with a live pack (the recorded week cut to yesterday, today and tomorrow) served from this machine
#   game  the game's time of day, while A sets the time and the length of the day: the server and the two clients
#   GODOT=<exe> [PORT=] tools/flightsnetcheck.sh [real] [game]
. "$(dirname "$0")/lib/twoclient.sh" flightsnet
PORT=${PORT:-7894}
WORLD="--world fixture --chunks fixture:flat --flightsboard"
LIVE=$OUT/flightsnet_live; mkdir -p "$LIVE"; fail=0; WEB=
trap '[ -n "$WEB" ] && kill $WEB 2>/dev/null; _tc_cleanup' EXIT

# the live packs, and a web server on a port of its own for them
live() {
  python - "$LIVE" src/Airports/Flights/Data <<'PY'
import datetime, gzip, hashlib, json, os, sys
out, data = sys.argv[1:]
packs, now = {}, datetime.datetime.now(datetime.timezone.utc)
first = now.date() - datetime.timedelta(days=1)
key = lambda d, name: next(k for k in d if k.lower() == name)
for f in sorted(os.listdir(data)):
    p = json.loads(gzip.open(os.path.join(data, f)).read())
    p[key(p, 'source')] = 'Live'
    week = datetime.date.fromisoformat(p[key(p, 'firstday')])
    day = [((first - week).days + i) % 7 for i in range(3)]
    rows, at = [], {}
    for i, r in enumerate(p[key(p, 'flights')]):
        c = r.split('|'); t = c[5].split(',')
        d = [t[day[0]], t[day[1]], '?' if t[day[2]] else '']
        if any(d): at[i] = len(rows); rows.append('|'.join(c[:5] + [','.join(d)]))
    turns = []
    for l in p[key(p, 'turns')]:
        a, o, off, days = l.split(':')
        mask = sum(1 << i for i in range(3) if int(days, 16) >> day[i] & 1 and i + int(off) < 3)
        if mask and int(a) in at and int(o) in at: turns.append(f'{at[int(a)]}:{at[int(o)]}:{off}:{mask:x}')
    p[key(p, 'flights')], p[key(p, 'turns')], p[key(p, 'days')] = rows, turns, 3
    p[key(p, 'firstday')], p[key(p, 'asof')] = first.isoformat(), now.strftime('%Y-%m-%dT%H:%M:%SZ')
    b = json.dumps(p).encode()
    name = f.split('.')[0]
    packs[name] = hashlib.sha256(b).hexdigest().upper()
    open(os.path.join(out, name + '.json'), 'wb').write(b)
json.dump({'version': 1, 'made': now.strftime('%Y-%m-%dT%H:%M:%SZ'), 'packs': packs}, open(os.path.join(out, 'index.json'), 'w'))
PY
}

# <phase> <least instants in common> <logs...>: every (instant, airport) that all the logs have must have one hash
compare() {
  local phase=$1 least=$2; shift 2
  awk -v n=$# -v least="$least" -v phase="$phase" '
    /^\[flightsboard\]/ { k = $2 " " $4; if (!((FILENAME, k) in had)) { had[FILENAME, k] = 1; seen[k]++; v = $3 " " $5 " " $6 " " $7; if (!(k in first)) first[k] = v; else if (first[k] != v) bad[k] = bad[k] "\n    " FILENAME ": " v } if ($6 > most[$4]) most[$4] = $6; src[$7] = 1; mode[$3] = 1 }
    END { for (k in seen) if (seen[k] == n) { all++; split(k, p, " "); air[p[2]] = 1; if (k in bad) { wrong++; if (wrong <= 3) print "  " k " " first[k] bad[k] } }
      for (a in air) { airs++; list = list " " a "(" most[a] ")" } for (s in src) from = from " " s; for (m in mode) ms = ms " " m
      ok = all >= least * 3 && airs == 3 && !wrong
      printf "[flightsnet %s] %d boards compared in %d logs,%s mode, from%s, airports (most flights)%s: %d differ: %s\n", phase, all, n, ms, from, list, wrong, ok ? "ok" : "FAILED"; exit !ok }' "$@"
}

if [ $# = 0 ] || [[ " $* " == *" real "* ]]; then
  live || { echo "[flightsnetcheck] RESULT: FAILED (no live pack made)"; exit 1; }
  P=$(( PORT + 50 + TC_PORT_OFFSET ))
  python -m http.server $P --bind 127.0.0.1 --directory "$LIVE" > /dev/null 2>&1 & WEB=$!
  L="$OUT/flightsnet_real"; REAL="$WORLD --date today --flightsawait live"   # a test run's pinned June day would leave the live packs unused
  tc_server 300 120 ${L}_server.log --server --port $PORT $REAL --flights-url http://127.0.0.1:$P/
  tc_client 200 ${L}_O.log $REAL --flights-url http://127.0.0.1:$P/ --flightsnet O --flightsteps 4   # before the clients, not beside them: one Godot less in memory
  tc_client 200 ${L}_A.log --connect 127.0.0.1:$PORT --name FlightsA $REAL --flightsnet A --flightsteps 7 & A=$!
  for _ in $(seq 1 200); do grep -q "flightsnet A\]" ${L}_A.log 2>/dev/null && break; kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
  tc_client 200 ${L}_B.log --connect 127.0.0.1:$PORT --name FlightsB $REAL --flightsnet B --flightsteps 6 & B=$!
  wait $A $B; tc_stop
  tc_ok 3 ${L}_O.log ${L}_A.log ${L}_B.log || fail=1
  compare "real, offline" 3 ${L}_server.log ${L}_O.log || fail=1
  compare real 3 ${L}_server.log ${L}_A.log ${L}_B.log || fail=1
  grep -q "^\[flightsboard\].*Live" ${L}_B.log || { echo "  no live flights reached B"; fail=1; }
fi
if [ $# = 0 ] || [[ " $* " == *" game "* ]]; then
  L="$OUT/flightsnet_game"; GAME="$WORLD --flightsawait game"
  tc_server 300 120 ${L}_server.log --server --port $PORT $GAME --flightclock game --admin-password test
  tc_client 200 ${L}_A.log --connect 127.0.0.1:$PORT --name FlightsA $GAME --flightsnet A --flightsky --flightsteps 9 & A=$!
  for _ in $(seq 1 200); do grep -q "flightsnet A\]" ${L}_A.log 2>/dev/null && break; kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
  tc_client 200 ${L}_B.log --connect 127.0.0.1:$PORT --name FlightsB $GAME --flightsnet B --flightsteps 9 & B=$!
  wait $A $B; tc_stop
  tc_ok 2 ${L}_A.log ${L}_B.log || fail=1
  compare game 5 ${L}_server.log ${L}_A.log ${L}_B.log || fail=1
fi
[ $fail = 0 ] && { echo "[flightsnetcheck] RESULT: ok"; exit 0; }
echo "[flightsnetcheck] RESULT: FAILED (see $OUT/flightsnet_*.log)"; exit 1
