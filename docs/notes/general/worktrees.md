# Worktrees: the main checkout stays on main

- Leave the primary checkout (`UnitSportSwitzerland/`) on `main`, almost always. Several features
  run in parallel; switching branches there mixes up their uncommitted changes.
- Work on a branch in a sibling worktree: `git worktree add ../UnitSportSwitzerland-<issue#> -b feat/<issue#>-name main`
  (after `git pull` on `main`). Build, run and test from inside that worktree.
- **A new worktree may hold Git LFS pointer stubs, not the files** (Dec 13 2026: the app's `.claude/worktrees/*` had 291 each):
  `GlobeData.Earth` then throws "not a cube bundle", the model viewer crashes with the globe on, every world launch hangs
  until its timeout, and the import fails on the images. Run `git lfs pull` in the worktree before its first Godot run;
  `git lfs ls-files | grep ' - '` lists stubs (`*` = real file).
- **A new worktree has no Godot import cache** (`.godot/imported`): a run starts before the fonts and textures exist
  (Dec 14 2026: a refshots stage took 7 of 34 views in 40 min, with Saira and the moon texture missing). Before the first
  run: `bash tools/import.sh`. It copies each imported asset from another worktree with the same file and the same
  `.import` settings (`tools/lib/import_seed.py`, #2819), ~10 s, no queue; Godot starts, in the small-job slot, only for
  assets no worktree has. `tools/test.sh`, the launchers and any `guard_run ... --import` do the same by themselves.
  An import by Godot takes 1.5-4 min, over 10 on a busy PC: it scans every file, and starting from a copied cache saves
  only ~15 s of that (#2722). Godot also runs, after the copy, when a script has no `.uid` or an
  asset no `.import` yet (#2907: it was skipped, so new scripts got none), and with a cache that was whole already.
- Never `git checkout` / `git switch` in the main checkout. If you find it off `main`, say so
  instead of leaving it there.
- When the branch is merged: `git worktree remove ../UnitSportSwitzerland-<issue#>`.
- `git worktree list` shows what exists. To play a worktree's build: VS Code task `run: game from worktree`
  (`tools/run-worktree.ps1`, `.sh` on macOS/Linux) lists them, builds the one you pick and runs it.
- Checking a worktree by hand (Windows): `tools/wt.ps1 list` prints every worktree with its PR (number,
  state, title; `*` = uncommitted changes). `tools/wt.ps1 <issue#|list#|name> [play|net|two|server|editor]`
  builds it and starts Godot there with `--chunks` at the main checkout's terrain: `net` / `two` run a
  headless server on a free port (7800+) plus one or two clients (A, B) and stop it when they close;
  `-Clean` rebuilds `--no-incremental`, `-Scratch` keeps user:// out of the real save, `-- <args>` go to the game.
- Simple tasks (docs/notes tweaks, one-line fixes) need no branch or worktree: commit straight on
  `main` in the main checkout and push.
- **Never squash with `git reset --soft origin/main`** (#2035's PR #2041 reverted #2032, #2034 and #2038 that way):
  `refs/remotes/origin/main` is shared by every worktree, and another session's fetch moves it under you. A soft reset
  keeps your working tree (your old base plus your change) and records it on the new main: everything merged in between
  is silently undone. Squash onto your own base (`git reset --soft $(git merge-base HEAD origin/main)`), or merge or
  rebase onto main; and before merging, `git diff origin/main...HEAD --stat` must list only the files you meant.
- **Decision logs of coordinating sessions** go in `decisions/<topic>.md` of the main checkout (gitignored), never in
  `test_output/`: there that folder is a junction to another drive, outside a session's working folder, and a write to it
  waited for the owner's approval, twice over 10 hours (#2700).
