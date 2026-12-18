#!/usr/bin/env bash
# Installed on the server as $DEPLOY_DIR/start-news.sh by tools/deploy-linux.sh (#2347, docs/notes/npc/news-service.md).
# Starts the news worker (news-service/app/NewsService: fetches Swiss open data, writes the packs the game downloads from
# /news/) in a detached tmux session, restarted in a loop if it stops. Its settings, the opentransportdata.swiss key included,
# are news-service/news.env (0600, written by the deploy).
#   tmux attach -t unitsport-news   (detach: Ctrl-b d); log: news-service/news.log
# Run by start-server.sh (so by cron @reboot and every deploy). A no-op when the session already exists.
set -eu
export PATH=/usr/local/bin:/usr/bin:/bin
N='@DEPLOY_DIR@/news-service'
SESSION=unitsport-news

if [ "${1-}" = run ]; then
  set -a; . "$N/news.env"; set +a
  cd "$N"
  while :; do
    echo "=== start $(date -Is) ==="
    "$N/app/NewsService" || true
    sleep 5
  done
fi

[ -x "$N/app/NewsService" ] || { echo "no news service in $N/app (deploy with --build)"; exit 0; }
tmux has-session -t "=$SESSION" 2>/dev/null && exit 0
tmux new-session -d -s "$SESSION" -x 200 -y 50 "bash '$0' run >> '$N/news.log' 2>&1"
echo "news service started (tmux attach -t $SESSION, log $N/news.log)"
