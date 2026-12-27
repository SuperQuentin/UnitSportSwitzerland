#!/usr/bin/env bash
# The local editor of custom interiors end to end (#2486, docs/notes/tools/custom-interiors.md): open a building, save a layout to a
# temporary custom folder, read it back, a bad layout never written, a forged Host / X-Forwarded-For / foreign Origin refused, the
# service refusing to start on a non-loopback address or with the deployed settings, and the local endpoints absent in public mode.
# Usage: tools/layoutlocalcheck.sh [chunks dir]   Needs python and the building tile of Rue du Rhone 10, Sion (buildings_2594_1120.bldg).
set -uo pipefail
cd "$(dirname "$0")/.."
CHUNKS=${1:-terrain_chunks}
OUT=test_output/layoutlocal; rm -rf "$OUT"; mkdir -p "$OUT/custom"
PORT=${PORT:-5098}; PUBPORT=$((PORT + 1)); URL=http://127.0.0.1:$PORT
DLL=tools/LayoutService/bin/Debug/net8.0/LayoutService.dll
fail() { echo "[layoutlocal] RESULT: FAILED $*"; exit 1; }
cleanup() { [ -n "${PID:-}" ] && kill "$PID" 2>/dev/null; [ -n "${PUBPID:-}" ] && kill "$PUBPID" 2>/dev/null; }
trap cleanup EXIT
unset ADMIN_EMAILS SMTP_HOST SMTP_PORT SMTP_USER SMTP_PASS NAKAMA_URL NAKAMA_HTTP_KEY PUBLIC_URL LAYOUTS_DB LAYOUTS_LOCAL ASPNETCORE_URLS DOTNET_URLS
dotnet build tools/LayoutService -v q -nologo >"$OUT/build.log" 2>&1 || fail "build (see $OUT/build.log)"
export LAYOUTS_CHUNKS="$CHUNKS" LAYOUTS_CUSTOM="$OUT/custom" LAYOUTS_DATA="$OUT/data" LAYOUTS_WEB=tools/deploy/web

# --- it refuses to start: a non-loopback address, then each setting of the deployed service ---
refused() { # $1 what, the rest: env assignments
  local what=$1; shift
  env "$@" LAYOUTS_LOCAL=1 dotnet "$DLL" >"$OUT/refused.log" 2>&1; local code=$?
  [ "$code" = 2 ] && grep -q "refuses to start" "$OUT/refused.log" || fail "started anyway with $what (exit $code)"
}
refused "0.0.0.0" LAYOUTS_URLS=http://0.0.0.0:$PORT
refused "a public address" LAYOUTS_URLS=http://192.0.2.1:$PORT
refused "two addresses, one open" "LAYOUTS_URLS=http://127.0.0.1:$PORT;http://+:$PORT"
refused "SMTP_HOST" LAYOUTS_URLS=$URL SMTP_HOST=mail.example.ch
refused "ADMIN_EMAILS" LAYOUTS_URLS=$URL ADMIN_EMAILS=a@b.ch
refused "NAKAMA_URL" LAYOUTS_URLS=$URL NAKAMA_URL=https://unitsport.infrack.ch/nakama
refused "a public PUBLIC_URL" LAYOUTS_URLS=$URL PUBLIC_URL=https://unitsport.infrack.ch
refused "LAYOUTS_DB" LAYOUTS_URLS=$URL LAYOUTS_DB=postgres://x@y/z

# --- the public service has no local endpoint ---
LAYOUTS_URLS=http://127.0.0.1:$PUBPORT PUBLIC_URL=http://127.0.0.1:$PUBPORT COOKIE_SECURE=0 LAYOUTS_DATA="$OUT/pubdata" dotnet "$DLL" >"$OUT/public.log" 2>&1 &
PUBPID=$!
for _ in $(seq 1 100); do curl -s "http://127.0.0.1:$PUBPORT/api/me" >/dev/null && break; sleep 0.2; done
H=(-H 'X-Requested-With: houses' -H 'Content-Type: application/json')
code() { curl -s -o /dev/null -w '%{http_code}' "$@"; }
[ "$(code "http://127.0.0.1:$PUBPORT/api/local/custom?egid=1")" = 404 ] || fail "public mode: /api/local/custom is mapped"
[ "$(code "${H[@]}" -d '{"egid":1,"e":2594004,"n":1120149}' "http://127.0.0.1:$PUBPORT/api/local/open")" = 404 ] || fail "public mode: /api/local/open is mapped"
[ "$(code "${H[@]}" -X DELETE "http://127.0.0.1:$PUBPORT/api/local/claims/1/game")" = 404 ] || fail "public mode: the local delete is mapped"
[ "$(code "http://127.0.0.1:$PUBPORT/api/me")" = 401 ] || fail "public mode: /api/me without a login is not 401"
curl -s "http://127.0.0.1:$PUBPORT/api/building?egid=954894&e=2594004.3&n=1120149.1" | grep -q '"claimable":true' || fail "public mode: the building lookup changed"
kill "$PUBPID"; PUBPID=

# --- the local editor ---
LAYOUTS_LOCAL=1 LAYOUTS_URLS=$URL dotnet "$DLL" >"$OUT/service.log" 2>&1 &
PID=$!
for _ in $(seq 1 100); do curl -s "$URL/api/me" >/dev/null && break; sleep 0.2; done
curl -s "$URL/api/me" | grep -q '"local":true' || fail "/api/me does not say local: $(curl -s "$URL/api/me")"
curl -s "$URL/api/me" | grep -q '"Gaststube"' || fail "/api/me lacks the custom room types"
curl -s "$URL/houses.html" | grep -q 'Save to game' || fail "the page is not served"
O=(-H "Origin: $URL")
E=2594004.3; N=1120149.1   # the address point of Rue du Rhone 10; the EGID is whatever the tiles carry there
R=$(curl -sf "${H[@]}" "${O[@]}" -d "{\"egid\":0,\"e\":$E,\"n\":$N}" "$URL/api/local/open") || fail "open: $R"
ID=$(echo "$R" | sed -n 's/.*"id":\([0-9]*\).*/\1/p'); echo "$R" | grep -q '"custom":false' || fail "a new building is not custom: $R"
CL=$(curl -sf "$URL/api/claims/$ID") || fail "read the claim"
EGID=$(echo "$CL" | python -c 'import json,sys;print(json.load(sys.stdin)["claim"]["egid"])')
[ "$EGID" -gt 0 ] || fail "no EGID in the claim"
read -r X0 Z0 < <(echo "$CL" | python -c '
import json,sys
c=json.load(sys.stdin); rings=[[tuple(p) for p in r] for r in c["footprint"]]
def inside(x,z):
    k=False
    for r in rings:
        for i in range(len(r)):
            (ax,az),(bx,bz)=r[i],r[i-1]
            if (az>z)!=(bz>z) and x<(bx-ax)*(z-az)/(bz-az)+ax: k=not k
    return k
for i in range(-60,61):
    for j in range(-60,61):
        x,z=i*0.5,j*0.5
        if all(inside(x+dx,z+dz) for dx in (0,1,2,3) for dz in (0,1,2)): print(x,z); sys.exit()
') || fail "no spot inside the outline"
layout() { # $1 the room's type, $2 x offset (0 = inside)
  python - "$X0" "$Z0" "$1" "$2" <<'P'
import json,sys
x,z,t,off=float(sys.argv[1])+float(sys.argv[4]),float(sys.argv[2]),sys.argv[3],0
print(json.dumps({"layout":{"storeyHeight":2.7,"floors":[{"level":0,"rooms":[{"points":[[x,z],[x+3,z],[x+3,z+2],[x,z+2]],"type":t}],
 "openings":[{"kind":"window","x0":x,"z0":z,"x1":x+1,"z1":z},{"kind":"door","x0":x+1,"z0":z+2,"x1":x+2,"z1":z+2}]}]},"plan":{"scale":0.01}}))
P
}
S=$(curl -sf -X PUT "${H[@]}" "${O[@]}" -d "$(layout Shop 0)" "$URL/api/claims/$ID/layout") || fail "save a draft"
echo "$S" | grep -q '"problems":\[\]' || fail "the custom type was refused in the draft: $S"
FILE="$OUT/custom/$EGID.json"
[ -e "$FILE" ] && fail "the draft was already written to the game folder"
G=$(curl -s "${H[@]}" "${O[@]}" -X POST "$URL/api/local/claims/$ID/game") ; [ -s "$FILE" ] || fail "Save to game wrote nothing: $G"
[ -e "$FILE.tmp" ] && fail "a temporary file is left behind"
grep -q "^  \"egid\": $EGID,\$" "$FILE" && grep -q '"type": "Shop"' "$FILE" || fail "the file is not indented JSON: $(head -c 300 "$FILE")"
dotnet "$DLL" --check "$FILE" >"$OUT/check.log" 2>&1 || fail "--check of the saved file: $(cat "$OUT/check.log")"
SUM=$(cksum < "$FILE")

# a bad layout stays a draft and the game's file is untouched
S=$(curl -sf -X PUT "${H[@]}" "${O[@]}" -d "$(layout Shop 500)" "$URL/api/claims/$ID/layout") || fail "save the bad draft"
echo "$S" | grep -q '"problems":\[\]' && fail "a room 500 m away has no problems"
[ "$(code "${H[@]}" "${O[@]}" -X POST "$URL/api/local/claims/$ID/game")" = 400 ] || fail "a layout with problems was written"
[ "$(cksum < "$FILE")" = "$SUM" ] || fail "the file changed under a bad save"
curl -s "$URL/api/claims/$ID" | python -c 'import json,sys;sys.exit(0 if max(p[0] for p in json.load(sys.stdin)["layout"]["floors"][0]["rooms"][0]["points"])>400 else 1)' || fail "the bad layout is not kept as a draft"
[ "$(code "${H[@]}" "${O[@]}" -d "$(layout Bank 0)" -X PUT "$URL/api/claims/$ID/layout")" = 200 ] || fail "save a draft with a type nobody has"
[ "$(code "${H[@]}" "${O[@]}" -X POST "$URL/api/local/claims/$ID/game")" = 400 ] || fail "a type outside the custom list was written"
[ "$(cksum < "$FILE")" = "$SUM" ] || fail "the file changed under a bad type"

# reload: the file is newer than the draft, so it is what opens; the same rooms come back
touch -d "now + 60 seconds" "$FILE"
R=$(curl -sf "${H[@]}" "${O[@]}" -d "{\"egid\":$EGID,\"e\":$E,\"n\":$N}" "$URL/api/local/open") || fail "reopen"
ID2=$(echo "$R" | sed -n 's/.*"id":\([0-9]*\).*/\1/p'); echo "$R" | grep -q '"custom":true' || fail "the file is not seen: $R"
[ "$ID2" != "$ID" ] || fail "the stale draft won over a newer file"
curl -sf "$URL/api/claims/$ID2" >"$OUT/claim.json"
python - "$FILE" "$OUT/claim.json" <<'P' || fail "the reloaded layout is not the file's"
import json,sys
f=json.load(open(sys.argv[1])); c=json.load(open(sys.argv[2]))["layout"]
for k in ("egid","e","n","yawDeg"): assert f[k]==c[k],(k,f[k],c[k])
assert f["floors"][0]["rooms"]==c["floors"][0]["rooms"] and f["floors"][0]["openings"]==c["floors"][0]["openings"]
P
[ "$(code "$URL/api/local/custom?egid=$EGID")" = 200 ] && curl -s "$URL/api/local/custom?egid=$EGID" | grep -q '"exists":true' || fail "the custom lookup"

# a file whose frame is not the outline's: kept as it is, with a notice, never rewritten
shift() { # $1 metres east: the saved file with its frame moved, newer than any draft
  python -c '
import json,sys
f=json.load(open(sys.argv[1])); f["e"]+=float(sys.argv[3]); json.dump(f,open(sys.argv[2],"w"))' "$OUT/saved.json" "$FILE" "$1"
  touch -d "now + $2 seconds" "$FILE"
}
cp "$FILE" "$OUT/saved.json"
shift 0.2 120
R=$(curl -sf "${H[@]}" "${O[@]}" -d "{\"egid\":$EGID,\"e\":$E,\"n\":$N}" "$URL/api/local/open") || fail "open a moved frame"
echo "$R" | grep -q 'still fit' || fail "a small move gave no notice: $R"
ID3=$(echo "$R" | sed -n 's/.*"id":\([0-9]*\).*/\1/p')
curl -sf "$URL/api/claims/$ID3" >"$OUT/claim.json"
python - "$FILE" "$OUT/claim.json" <<'P' || fail "the file's frame was not kept"
import json,sys
assert json.load(open(sys.argv[1]))["e"]==json.load(open(sys.argv[2]))["layout"]["e"]
P
shift 40 240; SUM=$(cksum < "$FILE")
R=$(curl -sf "${H[@]}" "${O[@]}" -d "{\"egid\":$EGID,\"e\":$E,\"n\":$N}" "$URL/api/local/open") || fail "open a far frame"
echo "$R" | grep -q 'no longer fit' || fail "rooms that no longer fit gave no notice: $R"
[ "$(code "${H[@]}" "${O[@]}" -X POST "$URL/api/local/claims/$(echo "$R" | sed -n 's/.*"id":\([0-9]*\).*/\1/p')/game")" = 400 ] || fail "rooms outside the footprint were written"
[ "$(cksum < "$FILE")" = "$SUM" ] || fail "opening rewrote the file"

# delete removes the file and the draft
curl -sf "${H[@]}" "${O[@]}" -X DELETE "$URL/api/local/claims/$ID3/game" >/dev/null || fail "delete"
[ -e "$FILE" ] && fail "delete left the file"
curl -s "$URL/api/local/custom?egid=$EGID" | grep -q '"exists":false' || fail "the custom lookup after the delete"

# --- the refusals, each on its own ---
[ "$(code -H 'Host: evil.example' "$URL/api/me")" = 403 ] || fail "a forged Host was served"
[ "$(code -H 'Host: 127.0.0.1.evil.example:'$PORT "$URL/api/me")" = 403 ] || fail "a look-alike Host was served"
[ "$(code -H 'X-Forwarded-For: 203.0.113.9' "$URL/api/me")" = 403 ] || fail "X-Forwarded-For was served"
[ "$(code -H 'Forwarded: for=203.0.113.9' "$URL/api/me")" = 403 ] || fail "Forwarded was served"
[ "$(code -H 'X-Forwarded-Host: evil.example' "$URL/api/me")" = 403 ] || fail "X-Forwarded-Host was served"
[ "$(code "${H[@]}" -H 'Origin: http://evil.example' -d '{"egid":0,"e":1,"n":1}' "$URL/api/local/open")" = 403 ] || fail "a foreign Origin changed state"
[ "$(code "${H[@]}" -H 'Origin: null' -X POST "$URL/api/local/claims/$ID/game")" = 403 ] || fail "Origin null changed state"
[ "$(code -H 'Content-Type: application/json' -H "Origin: $URL" -d '{}' "$URL/api/local/open")" = 403 ] || fail "a POST without X-Requested-With went through"
[ "$(code -H 'X-Forwarded-For: 203.0.113.9' -H 'Host: evil.example' "$URL/houses.html")" = 403 ] || fail "the page was served to a forged request"
[ "$(code "${H[@]}" "${O[@]}" -d '{"email":"a@b.ch"}' "$URL/api/login")" = 404 ] || fail "login exists in local mode"
[ "$(code "$URL/api/admin/claims")" = 404 ] || fail "the review exists in local mode"
[ "$(code "${H[@]}" "${O[@]}" -X POST "$URL/api/claims/$ID2/submit")" = 404 ] || fail "submit exists in local mode"
[ "$(code "$URL/api/me")" = 200 ] || fail "a plain local request is refused"

# --- the command line, no server ---
[ "$(dotnet "$DLL" --lookup 0 $E $N | python -c 'import json,sys;print(json.load(sys.stdin)["egid"])')" != "" ] || fail "--lookup"
dotnet "$DLL" --lookup 0 1 1 >/dev/null 2>&1; [ $? = 2 ] || fail "--lookup nowhere is not exit 2"
dotnet "$DLL" --lookup x 1 1 >/dev/null 2>&1; [ $? = 2 ] || fail "--lookup usage is not exit 2"
dotnet "$DLL" --check "$OUT/nothing.json" >/dev/null 2>&1; [ $? = 2 ] || fail "--check of a missing file is not exit 2"
echo "not json" > "$OUT/bad.json"; dotnet "$DLL" --check "$OUT/bad.json" >/dev/null 2>&1; [ $? = 1 ] || fail "--check of a non-layout is not exit 1"
echo "[layoutlocal] RESULT: ok (EGID $EGID)"
