#!/usr/bin/env bash
# Self-test of "one guard.sh for every worktree" (#2700, _guard_copy_into in guard.sh; ~20 s): in a scratch repository, an
# outdated checkout runs origin/main's guard.sh, sourced and run; one that changed the file, or is up to date, its own.
# Usage: bash tools/lib/guard_copy_test.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
D=$(mktemp -d) || exit 1
export GAMING_GUARD_DIR=/nonexistent GUARD_LOCK_DIR=$D/heavy.lock
unset GUARD_OWN GUARD_COPY GIT_DIR GIT_WORK_TREE
fails=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fails=$((fails + 1)); fi; }
g() { git -C "$D/repo" -c core.autocrlf=false -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false -c core.hooksPath=/dev/null "$@"; }
mkdir -p "$D/repo/tools/lib"; git init -q "$D/repo"
f=$D/repo/tools/lib/guard.sh
put() { { cat tools/lib/guard.sh; echo "WHO=$1"; } > "$f"; }   # a guard.sh that says which one it is
for v in old new; do put $v; g add -A; g commit -qm $v; done
g update-ref refs/remotes/origin/main HEAD
who() { bash -c 'set -eu; cd "$1"; . tools/lib/guard.sh; echo "$WHO"' _ "$D/repo" 2>&1; }
got=$(who); check "up to date: its own ($got)" '[ "$got" = new ] && [ ! -d "$D/repo/.git/unitsport-guard" ]'
put old
got=$(who); check "outdated: origin/main's, under set -eu too ($got)" '[ "$got" = new ]'
got=$(cd "$D" && bash -c '. "$1"; echo "$WHO"; type -t guard_build' _ "$f" | tr '\n' ' '); check "by its full path, from elsewhere, with its functions ($got)" '[ "$got" = "new function " ]'
got=$(bash "$f" status 2>&1 | head -1); check "run, not sourced ($got)" '[[ $got == *"lock free"* ]]'
got=$(GUARD_OWN=1 who); check "GUARD_OWN=1: its own ($got)" '[ "$got" = old ]'
mkdir -p "$D/bin"; printf '#!/bin/sh\necho asked >> "%s"\nexit 1\n' "$D/asked" > "$D/bin/git"; chmod +x "$D/bin/git"
got=$(cd "$D/repo" && bash -c '. tools/lib/guard.sh; PATH="$1:$PATH" bash -c ". tools/lib/guard.sh; echo \$WHO"' _ "$(cd "$D/bin" && pwd)" 2>&1); check "a child takes its parent's copy, asking git nothing ($got)" '[ "$got" = new ] && [ ! -e "$D/asked" ]'
put mine; got=$(who); check "changed by the branch: its own ($got)" '[ "$got" = mine ]'
put old; put newer; g add -A; g commit -qm newer; g update-ref refs/remotes/origin/main HEAD; put old
got=$(who); check "main moved on: the newest ($got)" '[ "$got" = newer ]'
g update-ref -d refs/remotes/origin/main; got=$(who); check "no origin/main: its own ($got)" '[ "$got" = old ]'
rm -rf "$D/repo/.git"; got=$(who); check "no git: its own ($got)" '[ "$got" = old ]'
rm -rf "$D"
[ "$fails" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($fails)"
