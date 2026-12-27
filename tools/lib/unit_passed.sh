#!/usr/bin/env bash
# The unit suites that passed on exactly the files this checkout holds now (#2846): tools/test.sh skips them.
# The key is a git tree of every file git sees, committed or not, untracked ones too (ignored ones are not in it), so a
# commit of what was tested keeps it and any edit, note or merge changes it. It is kept per checkout, and only when the
# files are the same after the run as before it. TEST_UNIT_AGAIN=1 runs the suites whatever is kept.
UNIT_PASSED_FILE=${UNIT_PASSED_FILE:-test_output/tests/unit-passed.tsv}
UNIT_PASSED_KEEP=40

unit_tree() { # the tree's hash, or nothing (no git, a file that cannot be read, over a minute): then the suites run
  local d objects index tree
  objects=$(git rev-parse --path-format=absolute --git-path objects 2>/dev/null) || return 0
  index=$(git rev-parse --path-format=absolute --git-path index 2>/dev/null) || return 0
  d=$(mktemp -d) || return 0
  mkdir "$d/objects"
  cp "$index" "$d/index" 2>/dev/null
  # its own index and object folder: neither the checkout's staged files nor the repository see any of it
  tree=$(
    export GIT_INDEX_FILE="$d/index" GIT_OBJECT_DIRECTORY="$d/objects" GIT_ALTERNATE_OBJECT_DIRECTORIES="$objects"
    timeout 60 git -c core.looseCompression=0 -c core.safecrlf=false add -A . 2>/dev/null && git write-tree 2>/dev/null
  ) || tree=
  rm -rf "$d"
  printf '%s' "$tree"
}

unit_passed_when() { # suite tree: when it passed on that tree; 1 = it did not, or TEST_UNIT_AGAIN
  [ "${TEST_UNIT_AGAIN:-0}" = 1 ] && return 1
  [ -n "$2" ] && [ -f "$UNIT_PASSED_FILE" ] || return 1
  awk -F'\t' -v s="$1" -v t="$2" '$1 == s && $2 == t { when = $3 } END { if (when == "") exit 1; print when }' "$UNIT_PASSED_FILE"
}

unit_passed_note() { # suite tree-before-the-run: kept if the files are still those
  [ -n "$2" ] && [ "$(unit_tree)" = "$2" ] || return 0
  unit_passed_keep "$1" "$2"
}

unit_passed_keep() { # suite key
  [ -n "$2" ] || return 0
  mkdir -p "$(dirname "$UNIT_PASSED_FILE")"
  { [ -f "$UNIT_PASSED_FILE" ] && tail -n "$UNIT_PASSED_KEEP" "$UNIT_PASSED_FILE"
    printf '%s\t%s\t%s\n' "$1" "$2" "$(date '+%F %T')"; } > "$UNIT_PASSED_FILE.$$" && mv "$UNIT_PASSED_FILE.$$" "$UNIT_PASSED_FILE"
}

unit_program() { # folder: a hash of the built test program, its libraries and its fixtures; nothing without one
  [ -d "$1" ] || return 0
  ( cd "$1" && find . -type f ! -name '*.pdb' -print0 | LC_ALL=C sort -z | xargs -0 sha256sum | sha256sum | cut -c1-40 )
}
