# Run on the host by tools/deploy-linux.sh --news (#2347), with S = start-server.sh and SUDO: adds the news worker's line to
# an installed start-server.sh and its path to the Caddyfile, when missing. The old Caddyfile comes back if the new one is not valid.
set -eu
if [ -f "$S" ] && ! grep -q start-news.sh "$S"; then
  sed -i '/^\[ -x "$DIR\/start-layouts.sh" \]/a [ -x "$DIR/start-news.sh" ] \&\& "$DIR/start-news.sh"' "$S"
  grep -q start-news.sh "$S" && echo "  start-server.sh    starts the worker after a reboot" || { echo "  start-server.sh has no line to add it after"; exit 1; }
fi
C=/etc/caddy/Caddyfile
if ! grep -qF '/news/*.json' "$C"; then
  $SUDO cp -p "$C" "$C.before-news"
  $SUDO sed -i '/@hidden not path .*\/status\.json/s|$| /news/*.json|; s|^\([[:space:]]*\)header /status\.json .*|&\n\1header /news/*.json Cache-Control "public, max-age=60"|' "$C"
  if grep -qF '/nakama.json /news/*.json' "$C" && $SUDO caddy validate --config "$C" --adapter caddyfile >/dev/null 2>&1; then $SUDO systemctl reload caddy; echo "  Caddyfile    serves /news/*.json (the old one: $C.before-news)"
  else $SUDO cp -p "$C.before-news" "$C"; echo "  Caddyfile: the change is not valid, the old one is back"; exit 1; fi
fi
