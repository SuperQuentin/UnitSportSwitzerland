# Paint arena (`src/PaintArena/`)

Index only: one line per note in `docs/notes/combat/<name>.md`. Read a note only when the task
touches its topic; search with `grep -ril <word> docs/notes/combat`. Plan: `docs/plans/paint-arena.md`.

- `paint-arena` — the integer paint grid (`PaintGrid.Apply`, atlas, scoring counts), `ArenaLayout`/Dorfplatz (boxes to panels, symmetric, `Raycast`), `ArenaNode` (one mesh, one R8 texture), `paint_arena.gdshader`, the `--paintarena` sandbox and its pictures
- `paint-play` — the player side of phase 1: `PaintPlay` (intent, marker, tank, dummies, HUD), `FootPlayer.Paint.cs` (dive, swim, climb), the numbers in `PaintTuning`, `--paintcheck`, what phase 2 must replicate
- `paint-lobby` — `/paint`, `PaintLobbies` (pure) and `PaintManager` at `World/Paint`: games, invites, the `--paintmatch` flag (off by default), rate limit, the Activities tab, `tools/paintcheck.sh`
- `paint-enter` — step 10: the arena in the sky (`PaintSite`, 6000 m, 400 m slots), `PaintManager.Match.cs` / `.Enter.cs` (sent in, the way back, return places, `paint_returns.json`), who sees whom, `PaintBodyView` / `IPaintSource`
- `paint-fight` — steps 11 and 12: fire, splats, checks, snapshot, hits, down/up, move checks, refusals, `--paintlag`, cost, `tools/paintcheck.sh fight`
- `paint-match` — steps 13 and 15: the others' bodies from the pose (`PaintManager.Others.cs`, `PaintRemote`), what a swimmer hides, the exposed mask, team kit and badges, the match HUD, `PaintMatchScreen` (reveal, results, Again/Leave), the in-world shader, invites; `tools/paintcheck.sh` phase `match`.
