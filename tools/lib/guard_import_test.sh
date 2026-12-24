#!/usr/bin/env bash
# Self-test of the import cache a new worktree takes from the main checkout (_guard_seed_imports in guard.sh; ~10 s).
# Usage: bash tools/lib/guard_import_test.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
D=$(mktemp -d) || exit 1
export GAMING_GUARD_DIR=/nonexistent GUARD_LOCK_DIR=$D/heavy.lock GUARD_OWN=1 GUARD_NEED_MB=1 GUARD_MIN_FREE_MB=1
unset GIT_DIR GIT_WORK_TREE GUARD_LOCK_HELD
fails=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fails=$((fails + 1)); fi; }
g() { git -C "$D/main" -c core.autocrlf=false -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false -c core.hooksPath=/dev/null "$@"; }
git init -q "$D/main"; echo x > "$D/main/project.godot"; echo .godot > "$D/main/.gitignore"; g add -A; g commit -qm one
mkdir -p "$D/main/.godot/imported" "$D/main/.godot/mono"; echo tex > "$D/main/.godot/imported/a.ctex"; echo uid > "$D/main/.godot/uid_cache.bin"
for w in one two three; do g worktree add -q "$D/$w" -b "$w" 2>/dev/null; done
printf '#!/bin/sh\nls "$PWD/.godot/imported" 2>/dev/null\n' > "$D/godot-stub"; chmod +x "$D/godot-stub"
. tools/lib/guard.sh
guard_lock 60 60 2>/dev/null || exit 1
( cd "$D/one" && guard_run 20 "$D/one.log" "$D/godot-stub" --headless --import --path . 2> "$D/one.err" )
check "a new worktree: the run finds the cache" 'grep -q a.ctex "$D/one.log" && grep -q "import cache" "$D/one.err"'
check "the uid cache too, nothing half-copied left, the build output not taken" '[ -f "$D/one/.godot/uid_cache.bin" ] && [ -z "$(ls "$D/one/.godot" | grep seed)" ] && [ ! -e "$D/one/.godot/mono" ]'
echo mine > "$D/one/.godot/imported/a.ctex"
( cd "$D/one" && guard_run 20 "$D/one2.log" "$D/godot-stub" --path . 2>/dev/null )
check "a worktree with a cache keeps its own" '[ "$(cat "$D/one/.godot/imported/a.ctex")" = mine ]'
( cd "$D/two" && guard_run 20 "$D/two.log" ls 2>/dev/null )
check "not a Godot run: nothing copied" '[ ! -d "$D/two/.godot" ]'
( cd "$D" && guard_run 20 "$D/three.log" "$D/godot-stub" --path "$D/three" -- --path elsewhere 2>/dev/null )
check "--path elsewhere: that project's; the game's own arguments are not read" '[ -f "$D/three/.godot/imported/a.ctex" ] && [ ! -e "$D/elsewhere" ]'
( cd "$D/main" && guard_run 20 "$D/main.log" "$D/godot-stub" --path . 2> "$D/main.err" )
check "the main checkout: untouched" '! grep -q "import cache" "$D/main.err"'
guard_unlock
rm -rf "${D:?}"
[ "$fails" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($fails)"
