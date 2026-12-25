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
[ $fails = 0 ] && echo "import_seed RESULT: ok" || echo "import_seed RESULT: $fails FAILED"
exit $(( fails > 0 ))
