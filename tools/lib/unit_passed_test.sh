#!/usr/bin/env bash
# unit_passed.sh on a small repository of its own: bash tools/lib/unit_passed_test.sh
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
d=$(mktemp -d); trap 'rm -rf "$d"' EXIT; cd "$d" || exit 1
unset TEST_UNIT_AGAIN UNIT_PASSED_FILE
source "$here/unit_passed.sh"
bad=0
is() { if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: '$2', wanted '$3'"; bad=1; fi; }
skips() { unit_passed_when "$1" "$(unit_tree)" > /dev/null && echo skip || echo run; }

git init -q . && git config user.email t@example.invalid && git config user.name t
printf 'test_output/\n*.log\n' > .gitignore; echo one > a.txt; git add -A; git commit -qm a
is "a suite never run runs" "$(skips unit)" run
t=$(unit_tree); unit_passed_note unit "$t"
is "passed on these files: skipped" "$(skips unit)" skip
is "another suite still runs" "$(skips other)" run
is "TEST_UNIT_AGAIN=1 runs it" "$(TEST_UNIT_AGAIN=1 skips unit)" run
echo x > y.log
is "an ignored file changes nothing" "$(skips unit)" skip
echo two > a.txt
is "an edit runs it" "$(skips unit)" run
t=$(unit_tree); unit_passed_note unit "$t"; git commit -qam b
is "a commit of what passed: skipped" "$(skips unit)" skip
echo new > b.txt
is "a new untracked file runs it" "$(skips unit)" run
is "nothing got staged" "$(git status --porcelain)" "?? b.txt"
rm b.txt
is "taken away again: skipped" "$(skips unit)" skip
git checkout -q HEAD~1 2>/dev/null
is "the files of an earlier pass: skipped" "$(skips unit)" skip
t=$(unit_tree); echo during > a.txt; unit_passed_note third "$t"
is "files changed during the run: not kept" "$(git checkout -q a.txt; skips third)" run
is "outside a repository there is no key" "$(cd / && GIT_DIR=/nowhere unit_tree)" ""
mkdir -p prog/fixtures; echo dll > prog/a.dll; echo data > prog/fixtures/x.json; p=$(unit_program prog); unit_passed_keep "unit program" "$p"
echo note > notes.md
is "the same program after an edit elsewhere" "$(unit_program prog)" "$p"
is "and its pass is known" "$(unit_passed_when "unit program" "$(unit_program prog)" > /dev/null && echo yes)" yes
echo data2 > prog/fixtures/x.json
is "a fixture changes the program" "$([ "$(unit_program prog)" = "$p" ] || echo other)" other
is "no program, no key" "$(unit_program nowhere)" ""
[ $bad = 0 ] && echo "RESULT: PASS" || { echo "RESULT: FAIL"; exit 1; }
