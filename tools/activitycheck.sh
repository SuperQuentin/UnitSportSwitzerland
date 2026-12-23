#!/usr/bin/env bash
# The one start flow of every activity over loopback (#2562, src/Ui/ActivityNetProbe, docs/notes/ui/activity-flow.md): per activity a
# dedicated server and three clients. A opens it from the phone's Activities (alone, the start is refused and the menu stays), B has the
# chat or the map open, C the phone out: at the takeover every one has the phone in the pocket, no page, the mouse back and walks at once.
#   GODOT=<exe> [PORT=] tools/activitycheck.sh [paint br versteckis race]   one part per activity, side by side with ACTIVITY_JOBS=<n> (default 1)
#   PICS=1 tools/activitycheck.sh paint   A in a window: test_output/activity_flow/*.png and the longest frame of the entry
. "$(dirname "$0")/lib/twoclient.sh" activity
PORT=${PORT:-7960}
CLIENT="--systems network,physics,ui,adventure"

part() {   # part <activity> <port>
  local act=$1 p=$2 S="$OUT/activity_$1_server.log" world
  case "$act" in
    versteckis) world=(--world fixture --chunks fixture:hamlet --pois fixture) ;;
    br) world=(--generated-world --chunks "$OUT/no_terrain") ;;
    race) world=(--world fixture --chunks fixture:hairpin --traffic 0) ;;
    *) world=(--world fixture --chunks fixture:flat --traffic 0) ;;
  esac
  rm -f "$OUT/activity_${act}_"[ABC].log
  tc_server 400 120 "$S" --server --port "$p" "${world[@]}" --systems network,adventure --adventure-test --admin-password actpw \
    --paintmatch --paintmin 2 --paintbots off --vsmin 2
  local pids=() r ud
  for r in A B C; do
    ud="$OUT/userdata_activity_${act}_$r"; rm -rf "$ud"; mkdir -p "$ud"
    local extra=() window=() engine=""
    if [ -n "${PICS:-}" ] && [ $r = A ]; then window=(--windowed); engine="--resolution 1280x720"; extra=(--activitypics "$OUT/activity_flow" --render-scale 1); fi
    ( tc_userdata "$ud"; TC_ENGINE_ARGS="$engine" tc_client 360 "$OUT/activity_${act}_$r.log" ${window[@]+"${window[@]}"} --connect 127.0.0.1:"$p" --name "Act$r" \
        "${world[@]}" $CLIENT ${extra[@]+"${extra[@]}"} --activitynet "$act:$r" ) &
    pids+=($!)
    if [ -n "${PICS:-}" ] && [ $r = A ]; then until grep -aq "A\] say ready" "$OUT/activity_${act}_A.log" 2>/dev/null || ! kill -0 $! 2>/dev/null; do sleep 2; done; fi   # the others' "ready" is lost on an A still loading
  done
  wait "${pids[@]}"
  tc_stop
  grep -ah "\[activitynet . \(FAIL\|RESULT\|longest\|picture\)\|\[activitynet\].*FAIL" "$OUT/activity_${act}_"[ABC].log
  grep -ah "FAIL" "$OUT/activity_${act}_"[ABC].log | sort -u | head -20
  if tc_ok 3 "$OUT/activity_${act}_"[ABC].log; then echo "[activitycheck] $act: ok"; else echo "[activitycheck] $act: FAILED"; return 1; fi
}

acts=("$@"); [ $# -eq 0 ] && acts=(paint br versteckis race)
jobs=${ACTIVITY_JOBS:-1}
fail=0; i=0; running=()
for act in "${acts[@]}"; do
  if [ "$jobs" -le 1 ]; then part "$act" $((PORT + i)) || fail=1
  else
    guard_wait_ram 4 600 || exit 1
    part "$act" $((PORT + i)) & running+=($!)
    if [ ${#running[@]} -ge "$jobs" ]; then wait "${running[0]}" || fail=1; running=("${running[@]:1}"); fi
  fi
  i=$((i + 1))
done
for p in ${running[@]+"${running[@]}"}; do wait "$p" || fail=1; done
if [ $fail = 0 ]; then echo "[activitycheck] RESULT: ok"; exit 0; fi
echo "[activitycheck] RESULT: FAILED (see $OUT/activity_*.log)"; exit 1
