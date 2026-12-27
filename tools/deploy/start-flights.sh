#!/usr/bin/env bash
# Installed on the server by hand as $DEPLOY_DIR/start-flights.sh (#2581, docs/notes/world/airport-flights.md, "Deploy").
# Starts the flight worker (flight-service/app/FlightService: polls adsb.lol, writes the packs the game downloads from /flights/)
# in a detached tmux session, restarted in a loop if it stops. Its settings are flight-service/flights.env (0600).
#   tmux attach -t unitsport-flights   (detach: Ctrl-b d); log: flight-service/flights.log
# Run by start-server.sh when it is there. A no-op when the session already exists.
set -eu
export PATH=/usr/local/bin:/usr/bin:/bin
N='@DEPLOY_DIR@/flight-service'
SESSION=unitsport-flights

if [ "${1-}" = run ]; then
  set -a; . "$N/flights.env"; set +a
  cd "$N"
  while :; do
    echo "=== start $(date -Is) ==="
    "$N/app/FlightService" || true
    sleep 30
  done
fi

[ -x "$N/app/FlightService" ] || { echo "no flight service in $N/app "; exit 0; }
tmux has-session -t "=$SESSION" 2>/dev/null && exit 0
tmux new-session -d -s "$SESSION" -x 200 -y 50 "bash '$0' run >> '$N/flights.log' 2>&1"
echo "flight service started (tmux attach -t $SESSION, log $N/flights.log)"
