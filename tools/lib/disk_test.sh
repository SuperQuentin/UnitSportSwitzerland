#!/usr/bin/env bash
# Self-test of tools/disk.py (#3189): worktrees in every state, a junction to "map data"; seconds, no GitHub.
#   bash tools/lib/disk_test.sh
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
D=$(mktemp -d); trap '[ -n "${pid:-}" ] && kill "$pid" 2>/dev/null; rm -f "$D/done/terrain" 2>/dev/null; rm -rf "$D"' EXIT
command -v cygpath > /dev/null && D=$(cygpath -m "$D")
for py in python3 python; do "$py" -c 'import psutil' 2>/dev/null && break; done
fails=0; ok() { if [ "$2" = "$3" ]; then echo "ok    $1"; else echo "FAIL  $1: got '$2', wanted '$3'"; fails=$((fails + 1)); fi; }
export DISK_ROOT=$D/main DISK_ARCHIVE=$D/archive DISK_SCRATCH=$D/scratch DISK_SCRIPTS=$D/scripts DISK_STATE=$D/state DISK_MERGED=$D/merged.json
git init -q --bare "$D/hub"; git init -q -b main "$D/main"; cd "$D/main" || exit 1
git config user.email t@t; git config user.name t; git remote add origin "$D/hub"
printf '.godot\nbin/\nobj/\ntest_output\nterrain\n*.gpx\n*.log\n' > .gitignore; mkdir -p tools/T; touch tools/T/T.csproj; git add -A; git commit -qm one; git push -q origin main
json=; for n in done ride dirty ahead fresh busy lock open work; do
  git worktree add -q "$D/$n" -b $n; w=$D/$n; echo $n > "$w/f"; git -C "$w" add f; git -C "$w" commit -qm $n; git -C "$w" push -q origin $n
  case $n in open|work) ;; *) json="$json,{\"headRefName\":\"$n\",\"headRefOid\":\"$(git -C "$w" rev-parse HEAD)\"}" ;; esac
  mkdir -p "$w/.godot/mono/x" "$w/.godot/imported" "$w/tools/T/bin" "$w/tools/T/obj" "$w/test_output/userdata"
  touch "$w/.godot/mono/x/dll" "$w/.godot/imported/tex" "$w/tools/T/bin/t.dll" "$w/tools/T/obj/t" "$w/test_output/shot.png" "$w/test_output/userdata/big"
done
echo "[${json#,}]" > "$DISK_MERGED"
echo home > "$D/ride/ride.gpx"; echo z > "$D/done/run.log"; echo tool > "$D/done/test_output/probe.py"
mkdir -p "$D"/scratch/7/{sub,bin,game}; echo a > "$D/scratch/7/sub/conv.py"; touch "$D"/scratch/7/{bin/b.cs,data.bin,game/project.godot,game/g.cs}
echo x > "$D/dirty/new"; echo y >> "$D/ahead/f"; git -C "$D/ahead" commit -qam more; git worktree lock "$D/lock"
mkdir "$D/data"; echo swiss > "$D/data/map"
if [ -n "${WINDIR:-}" ]; then MSYS_NO_PATHCONV=1 cmd /c mklink /J "$(cygpath -w "$D/done/terrain")" "$(cygpath -w "$D/data")" > /dev/null; else ln -s "$D/data" "$D/done/terrain"; fi
chmod a-w "$D/done/tools/T/T.csproj"
( cd "$D/busy" && exec "$py" -c 'import time; time.sleep(60)' ) & pid=$!
old() { for n; do find "$D/$n" "$D/main/.git/worktrees/$n" -not -path '*/terrain/*' -exec touch -h -d '9 days ago' {} + ; done; }
git worktree add -q --detach "$D/base" main; git worktree add -q --detach "$D/used" main; echo note > "$D/used/note"
old done ride dirty ahead busy lock open base used
said=$("$py" "$here/../disk.py"); line() { grep -c "/$1 .*$2" <<< "$said"; }
ok "the list deletes nothing" "$(ls -d "$D"/{done,open}/.godot/mono | wc -l | tr -d ' ')" 2
ok "a finished one" "$(line done 'merged, last change 9')" 1
ok "kept: uncommitted, unpushed, recent, in use, locked" "$(line dirty uncommitted)$(line ahead GitHub)$(line fresh 'h ago')$(line busy program)$(line lock locked)" 11111
ok "kept: a personal file git ignores" "$(line ride 'ride.gpx is ignored')" 1
ok "an old copy of main, unless something is in it" "$(line base 'main lacks')$(line used 'not merged')" 11
"$py" "$here/../disk.py" clean > "$D/said" || cat "$D/said"
ok "the finished one is gone, its branch is not" "$([ -e "$D/done" ] && echo there) $(git worktree list | grep -c /done) $(git branch --list done | wc -l | tr -d ' ')" " 0 1"
ok "so is the copy of main, not the one with a file" "$([ -e "$D/base" ] && echo there) $(cat "$D/used/note")" " note"
ok "the map data behind its junction is whole" "$(cat "$D/data/map")" swiss
ok "its test output is kept, its user:// is not" "$(ls "$D"/archive/*done | tr '\n' ' ')" "probe.py shot.png "
ok "scripts are saved, builds, data and game copies are not" "$(cd "$D/scripts" && find . -type f | sort | tr '\n' ' ')" "./7/sub/conv.py ./done/probe.py "
ok "the personal file is there" "$(cat "$D/ride/ride.gpx")" home
ok "every other worktree is there" "$(ls -d "$D"/{dirty,ahead,fresh,busy,lock,open,work}/f | wc -l | tr -d ' ')" 7
ok "an idle one loses its builds only" "$(ls -d "$D"/open/.godot/mono "$D"/open/tools/T/{bin,obj} 2>/dev/null | wc -l | tr -d ' ') $(ls "$D/open/.godot/imported")" "0 tex"
ok "uncommitted work stays when the builds go" "$(cat "$D/dirty/new") $(tail -n 1 "$D/ahead/f") $(ls -d "$D"/dirty/.godot/mono 2>/dev/null)" "x y "
ok "in use, locked or at work: builds and all" "$(ls -d "$D"/{busy,lock,fresh,work}/.godot/mono | wc -l | tr -d ' ')" 4
touch -d '40 days ago' "$D"/archive/*done; "$py" "$here/../disk.py" clean > "$D/said"
ok "an old archive goes, its scripts stay" "$(ls "$D/archive")$(cat "$D/scripts/done/probe.py")" tool
ok "a second clean copies no script again" "$(grep -c '] 0 new or changed' "$D/said")" 1
echo '[]' > "$DISK_MERGED"
ok "the automatic clean: off, on, off" "$("$py" "$here/../disk.py" auto | grep -o 'o[nf]*$')$("$py" "$here/../disk.py" auto on | grep -o 'o[nf]*$')$("$py" "$here/../disk.py" auto off | grep -o 'o[nf]*$')" "offonoff"

# a build starts it, once in half a day, and only when it is on
export GUARD_OWN=1; source "$here/guard.sh"; echo '[]' > "$DISK_MERGED"; GUARD_DISK_GB=0
_guard_disk 2> /dev/null; ok "off: a build starts nothing" "$(ls "$D/state")" ""
"$py" "$here/../disk.py" auto on > /dev/null
ok "on: the first build starts it, the next does not" "$(_guard_disk 2>&1 | grep -c started)$(_guard_disk 2>&1 | grep -c started)" 10
for _ in $(seq 100); do grep -q 'GB free$' "$D/state/clean.log" 2>/dev/null && [ "$(grep -c 'GB free$' "$D/state/clean.log")" -ge 2 ] && break; sleep 0.2; done
ok "and it runs" "$(grep -c -- '->' "$D/state/clean.log")" 1
ok "a nearly full drive is said" "$(GUARD_DISK_GB=999999 _guard_disk 2>&1 | grep -c 'GB free on this drive')" 1
[ $fails = 0 ] && echo "disk RESULT: ok" || echo "disk RESULT: $fails FAILED"
exit $(( fails > 0 ))
