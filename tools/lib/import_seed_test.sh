#!/usr/bin/env bash
# Self-test of the copied Godot import cache (#2819): three small worktrees, a fake Godot, seconds.
#   bash tools/lib/import_seed_test.sh
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
D=$(mktemp -d); trap 'rm -rf "$D"' EXIT
export GUARD_OWN=1 GUARD_LOCK_DIR=$D/lock GUARD_QUEUE_DIR=$D/queue GUARD_NEED_MB=0 GUARD_GAME_DIR=$D/none
unset GUARD_LOCK_HELD GUARD_SLOT GUARD_SMALL GUARD_COPY
for py in python3 python; do "$py" -c '' 2>/dev/null && break; done
fails=0; ok() { if [ "$2" = "$3" ]; then echo "ok    $1"; else echo "FAIL  $1: got '$2', wanted '$3'"; fails=$((fails + 1)); fi; }
seed() { "$py" "$here/import_seed.py" "$1" > "$D/said" 2>&1; echo $?; }
md5() { printf '%s' "$1" | md5sum | cut -d' ' -f1; }

git init -q "$D/main"; cd "$D/main" || exit 1
git config user.email t@t; git config user.name t; git config core.autocrlf false; echo .godot > .gitignore; mkdir assets
for n in a b; do
  printf 'picture %s' $n > assets/$n.png
  printf '[remap]\n\n[deps]\n\nsource_file="res://assets/%s.png"\ndest_files=["res://.godot/imported/%s.png-%s.ctex"]\n' $n $n "$(md5 res://assets/$n.png)" > assets/$n.png.import
done
git add -A; git commit -qm assets
git worktree add -q "$D/w1" -b w1; git worktree add -q "$D/w2" -b w2

ok "nobody has imported: Godot is needed" "$(seed "$D/w1")" 3
mkdir -p .godot/imported; touch -d '1 minute ago' assets/*.import
for n in a b; do
  k=.godot/imported/$n.png-$(md5 res://assets/$n.png); echo "made of $n" > $k.ctex
  printf 'source_md5="%s"\ndest_md5="x"\n' "$(md5sum < assets/$n.png | cut -d' ' -f1)" > $k.md5
done
echo ids > .godot/uid_cache.bin
ok "all copied" "$(seed "$D/w1")" 0
ok "the same files" "$(diff -r .godot "$D/w1/.godot" && echo same)" same

# one file for both on a drive (#3189), the note apart; what Godot renames over one leaves the other as it was
kept() { stat -c %h "$1"/.godot/imported/a.png-*."$2"; }
ok "a result is shared, its note is not" "$(kept . ctex) $(kept . md5)" "2 1"
f=$(cd "$D/w1" && ls .godot/imported/a.png-*.ctex); cp "$D/w1/$f" "$D/w1/$f.own"; mv "$D/w1/$f.own" "$D/w1/$f"
ok "a new file here" "$(kept . ctex) $(cat "$f")" "1 made of a"
share() { SHARE_QUIET=${1:-0} "$py" "$here/import_seed.py" --share . | sed 's/.*] \([0-9]*\) files.*/\1/'; }
big() { head -c 70000 /dev/zero | tr '\0' "$1"; }   # smaller ones are not worth a link
for w in . "$D/w1"; do big x > "$w/$f"; printf 'source_md5="s"\ndest_md5="%s"\n' "$(big x | md5sum | cut -d' ' -f1)" > "$w/${f%.ctex}.md5"; done
ok "--share: a worktree importing just now is left alone" "$(share 300) $(kept . ctex)" "0 1"
ok "--share: identical ones become one" "$(share) $(kept . ctex)" "1 2"
ok "and nothing is left to share" "$(share)" 0
big y > "$D/w1/$f.own"; mv "$D/w1/$f.own" "$D/w1/$f"; printf 'source_md5="s"\ndest_md5="%s"\n' "$(big y | md5sum | cut -d' ' -f1)" > "$D/w1/${f%.ctex}.md5"
ok "--share: another result of the same size stays" "$(share) $(head -c 1 "$f")$(head -c 1 "$D/w1/$f")" "0 xy"
echo "made of a" > "$f"; printf 'source_md5="%s"\ndest_md5="x"\n' "$(md5sum < assets/a.png | cut -d' ' -f1)" > "${f%.ctex}.md5"
rm -rf "$D/w1/.godot"; seed "$D/w1" > /dev/null

# w2 holds a as the stub of a Git LFS file, and other settings for b
printf 'version https://git-lfs.github.com/spec/v1\noid sha256:%s\nsize 9\n' "$(sha256sum < assets/a.png | cut -d' ' -f1)" > "$D/w2/assets/a.png"
echo 'mipmaps=true' >> "$D/w2/assets/b.png.import"
ok "other settings: left for Godot" "$(seed "$D/w2")" 3
ok "a stub is the file it stands for" "$(ls "$D/w2/.godot/imported" | grep -c '^a.png')" 2
ok "nothing copied of the other" "$(ls "$D/w2/.godot/imported" | grep -c '^b.png')" 0

# a file changed since it was imported, in every worktree that has it
rm -rf "$D/w2/.godot"; git -C "$D/w2" checkout -q .
for w in "$D/main" "$D/w1" "$D/w2"; do printf 'new picture' > "$w/assets/a.png"; done
ok "an old result is not copied" "$(seed "$D/w2")" 3
ok "the unchanged one is" "$(ls "$D/w2/.godot/imported" | grep -c '^b.png')" 2

# guard_run: no Godot when the copy was whole; the real import when the cache already was
for w in "$D/main" "$D/w1" "$D/w2"; do git -C "$w" checkout -q .; done; touch -d '1 minute ago' "$D"/*/assets/*.import; rm -rf "$D/w2/.godot"
printf '#!/usr/bin/env bash\necho ran >> "%s/ran"\n' "$D" > "$D/fakegodot"; chmod +x "$D/fakegodot"
source "$here/guard.sh"
guard_run 60 "$D/log" "$D/fakegodot" --headless --path "$D/w2" --import > /dev/null 2>&1; code=$?
ok "guard_run copies" "$code $(ls "$D/w2/.godot/imported" 2>/dev/null | wc -l | tr -d ' ') $([ -e "$D/ran" ] && echo ran)" "0 4 "
guard_run 60 "$D/log" "$D/fakegodot" --headless --path "$D/w2" --import > /dev/null 2>&1
ok "a whole cache: Godot runs, for new .uid files" "$(cat "$D/ran" 2>/dev/null)" ran

# a file Godot has yet to see gets its .uid or .import from Godot only: the cache is copied, and Godot runs (#2907)
new() { # <file> [<what Godot made of it>]: files copied, and whether Godot ran, in a worktree without a cache
  rm -rf "$D/w2/.godot" "$D/ran"; mkdir -p "$(dirname "$D/w2/$1")"; echo new > "$D/w2/$1"; [ -n "${2:-}" ] && echo made > "$D/w2/$2"
  guard_run 60 "$D/log" "$D/fakegodot" --headless --path "$D/w2" --import > /dev/null 2>&1
  echo "$(ls "$D/w2/.godot/imported" 2>/dev/null | wc -l | tr -d ' ') $(cat "$D/ran" 2>/dev/null)"; rm -f "$D/w2/$1" "$D/w2/${2:-$1}"; }
ok "a new script without its .uid" "$(new src/New.cs)" "4 ran"
ok "a new shader without its .uid" "$(new shaders/new.gdshader)" "4 ran"
ok "a new picture without its .import" "$(new assets/new.png)" "4 ran"
ok "a script that has its .uid" "$(new src/New.cs src/New.cs.uid)" "4 "
mkdir -p "$D/w2/tools"; touch "$D/w2/tools/.gdignore"
ok "a script in a folder Godot ignores" "$(new tools/a/New.cs)" "4 "
[ $fails = 0 ] && echo "import_seed RESULT: ok" || echo "import_seed RESULT: $fails FAILED"
exit $(( fails > 0 ))
