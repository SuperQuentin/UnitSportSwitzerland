# Run on the host by tools/deploy-linux.sh's web_accounts() (#3113), with SUDO: adds /account.html and /reset.html to an installed
# Caddyfile's allow list, when missing. The old Caddyfile comes back if the new one is not valid or does not reload.
set -eu
C=${C:-/etc/caddy/Caddyfile}
line='^[[:space:]]*@hidden not path .*/status\.json'
[ -f "$C" ] || exit 0
edit= missing=
for p in /account.html /reset.html; do
  has="${p%.html}\\.html\\([[:space:]]\\|\$\\)"
  if sed -n "\\|$line|p" "$C" | grep -qv "$has"; then
    missing="$missing $p"
    edit="$edit\\|$line|{ \\|$has|!s|\$| $p| };"
  fi
done
[ -n "$missing" ] || exit 0
$SUDO cp -p "$C" "$C.before-pages"
$SUDO sed -i "$edit" "$C"
ok=1
for p in /account.html /reset.html; do
  if sed -n "\\|$line|p" "$C" | grep -qv "${p%.html}\\.html\\([[:space:]]\\|\$\\)"; then ok=0; fi
done
if [ $ok = 1 ] && $SUDO caddy validate --config "$C" --adapter caddyfile >/dev/null 2>&1 && $SUDO systemctl reload caddy; then
  echo "  Caddyfile    serves$missing (the old one: $C.before-pages)"
else
  $SUDO cp -p "$C.before-pages" "$C"; echo "  Caddyfile: the change is not valid or did not reload, the old one is back"; exit 1
fi
